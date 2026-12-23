using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The ingredients in the crate as real bodies: they lie on each other, roll, and your hands push them.
//
// They live in a scene with physics of its own, stepped here each frame: nothing of the game can touch them nor they the
// game, and the game's own step (0.06 s) would be far too coarse. In there everything is in the crate's own space and in
// real metres; the models (Backpack.Pot.Crate.cs) take over where the bodies are. Each kind's shape is the hull round its
// own mesh, read back once (Backpack.Hold.cs). When any of this fails they lie still, as with [UI] PotCrateRoll off.
internal static partial class Backpack
{
	private const float RollStepTime = 1f / 90f, ContactGap = 0.002f;
	private const int HandParts = 7, SettleSteps = 160;
	// the palm; the ends of the thumb, the index, the others; half way to each
	private static readonly float[] handSize = { 0.034f, 0.011f, 0.010f, 0.013f, 0.013f, 0.012f, 0.016f };

	private static Scene rollScene;
	private static PhysicsScene rollPhysics;
	private static Transform rollRoot;
	private static readonly List<GameObject> rollLids = new List<GameObject>();
	private static readonly Rigidbody[,] rollHands = new Rigidbody[2, HandParts];
	private static readonly Vector3[] handAt = new Vector3[HandParts];
	private static readonly float[] rollHandFrom = new float[2];
	private static bool rollBroken, rollAwake;
	private static int rollFrame, rollScenes;
	// for the log, a second at a time
	private static float rollSaidAt;
	private static double rollMs, rollMost;
	private static int rollFrames, rollSteps, rollMoving;

	private static bool RollOn => crateAs.Roll && !Gone(rollRoot);

	private static void RollFail(string doing, Exception ex)
	{
		rollBroken = true;
		Plugin.L.LogWarning("Crate: " + doing + " failed, the ingredients lie still from now on: " + (ex != null ? ex.ToString() : "its scene is gone"));
		CrateForget();
	}

	// ---- shapes

	// the hull's corners: the mesh's furthest points in directions all round
	private static Vector3[] rollWays;

	private static void RollShape(CrateItem c, Transform t)
	{
		var w = Stopwatch.StartNew();
		string how = "its box";
		try
		{
			var pts = new List<Vector3>();
			Transform body = t.Find("Model")?.Find("Meshes");
			Matrix4x4 into = t.worldToLocalMatrix;
			if (body != null)
			{
				foreach (MeshFilter mf in body.GetComponentsInChildren<MeshFilter>(true))
				{
					MeshShape s = mf.sharedMesh != null ? ShapeOf(mf.sharedMesh) : null;
					if (s?.V == null)
					{
						continue;
					}
					Matrix4x4 m = into * mf.transform.localToWorldMatrix;
					foreach (Vector3 v in s.V)
					{
						// (written out: Unity's own is a call into the game for each point)
						Vector3 p = default;
						p.x = m.m00 * v.x + m.m01 * v.y + m.m02 * v.z + m.m03;
						p.y = m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13;
						p.z = m.m20 * v.x + m.m21 * v.y + m.m22 * v.z + m.m23;
						pts.Add(p);
					}
				}
			}
			float thin = Mathf.Min(c.Box.x, Mathf.Min(c.Box.y, c.Box.z));
			if (pts.Count >= 8 && thin > 0.006f)
			{
				List<Vector3> corners = Corners(pts);
				if (corners.Count >= 6)
				{
					c.Hull = Util.Keep(new Mesh { name = "VR_Hull " + c.Id });
					c.Hull.vertices = corners.ToArray();
					// (the hull is made round the points; the triangles only have to use each of them)
					var tris = new int[corners.Count * 3];
					for (int i = 0; i < corners.Count; i++)
					{
						tris[i * 3] = i;
						tris[i * 3 + 1] = (i + 1) % corners.Count;
						tris[i * 3 + 2] = (i + 2) % corners.Count;
					}
					c.Hull.triangles = tris;
					how = "a hull of " + corners.Count + " corners from " + pts.Count + " vertices";
				}
			}
			else
			{
				how += pts.Count < 8 ? " (no mesh)" : " (thin)";
			}
		}
		catch (Exception ex)
		{
			c.Hull = null;
			how = "its box (" + ex.Message + ")";
		}
		Plugin.L.LogInfo("Crate: shape of " + NameOf(c.Id) + ": " + how + ", " + w.Elapsed.TotalMilliseconds.ToString("F1") + " ms");
	}

	private static List<Vector3> Corners(List<Vector3> pts)
	{
		if (rollWays == null)
		{
			rollWays = new Vector3[72];
			for (int i = 0; i < rollWays.Length; i++)
			{
				double y = 1.0 - 2.0 * (i + 0.5) / rollWays.Length, r = Math.Sqrt(1.0 - y * y), a = i * 2.399963;
				rollWays[i].x = (float)(Math.Cos(a) * r);
				rollWays[i].y = (float)y;
				rollWays[i].z = (float)(Math.Sin(a) * r);
			}
		}
		var took = new HashSet<int>();
		var to = new List<Vector3>();
		foreach (Vector3 w in rollWays)
		{
			int best = 0;
			float far = float.MinValue;
			for (int i = 0; i < pts.Count; i++)
			{
				Vector3 p = pts[i];
				float d = p.x * w.x + p.y * w.y + p.z * w.z;
				if (d > far)
				{
					far = d;
					best = i;
				}
			}
			if (!took.Add(best))
			{
				continue;
			}
			// (the same corner twice, as a seam of the mesh has it)
			Vector3 q = pts[best];
			if (!to.Exists(o => Math.Abs(o.x - q.x) + Math.Abs(o.y - q.y) + Math.Abs(o.z - q.z) < 0.0005f))
			{
				to.Add(q);
			}
		}
		return to;
	}

	// ---- the scene, the crates' sides, the bodies

	private static bool RollStart()
	{
		try
		{
			var w = Stopwatch.StartNew();
			bool made = false;
			if (!rollScene.IsValid() || !rollScene.isLoaded)
			{
				rollScene = SceneManager.CreateScene("VR_Crate" + (rollScenes++ > 0 ? " " + rollScenes : ""), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
				made = true;
			}
			rollPhysics = rollScene.GetPhysicsScene();
			if (!rollPhysics.IsValid())
			{
				throw new InvalidOperationException("the scene has no physics of its own");
			}
			GameObject root = new GameObject("VR_Roll");
			SceneManager.MoveGameObjectToScene(root, rollScene);
			rollRoot = root.transform;
			rollLids.Clear();
			foreach (CrateBox b in crateBoxes)
			{
				float wall = Mathf.Max(0.02f, b.Wall), x = b.W * 0.5f + wall * 0.5f, z = b.D * 0.5f + wall * 0.5f;
				RollWall(b.Rim + new Vector3(0f, -b.Deep - 0.1f, 0f), new Vector3(b.W + 2f * wall, 0.2f, b.D + 2f * wall));
				foreach (int side in new[] { -1, 1 })
				{
					foreach (bool lid in new[] { false, true })
					{
						// (while they settle the sides go on upwards: none falls out)
						float y = lid ? 0.5f : -b.Deep * 0.5f, high = lid ? 1f : b.Deep;
						GameObject g1 = RollWall(b.Rim + new Vector3(side * x, y, 0f), new Vector3(wall, high, b.D + 2f * wall));
						GameObject g2 = RollWall(b.Rim + new Vector3(0f, y, side * z), new Vector3(b.W + 2f * wall, high, wall));
						if (lid)
						{
							rollLids.Add(g1);
							rollLids.Add(g2);
						}
					}
				}
			}
			int hulls = 0;
			foreach (CrateBody b in crateBodies)
			{
				RollBody(b, Vector3.zero);
				hulls += b.Of.Hull != null ? 1 : 0;
			}
			if (!RollOn)
			{
				return false;
			}
			RollCount();
			Plugin.L.LogInfo("Crate: " + crateBodies.Count + " bodies made, " + hulls + " as hulls, the others as boxes, " + w.Elapsed.TotalMilliseconds.ToString("F1") + " ms; scene " + rollScene.name + (made ? " new" : " kept") + ", " + crateBoxes.Count + " crate(s), the first inside " + crateBoxes[0].W.ToString("F2") + " x " + crateBoxes[0].D.ToString("F2") + " x " + crateBoxes[0].Deep.ToString("F2") + " m");
			return true;
		}
		catch (Exception ex)
		{
			RollFail("making the bodies", ex);
			return false;
		}
	}

	private static void RollCount()
	{
		rollSaidAt = Time.unscaledTime;
		rollMs = rollMost = 0.0;
		rollFrames = rollSteps = 0;
	}

	private static GameObject RollWall(Vector3 at, Vector3 size)
	{
		GameObject g = new GameObject("Wall");
		g.transform.SetParent(rollRoot, false);
		g.transform.localPosition = at;
		BoxCollider c = g.AddComponent<BoxCollider>();
		c.size = size;
		c.contactOffset = ContactGap;
		return g;
	}

	// a body for one that lies there, where its model is, moving with v
	private static void RollBody(CrateBody b, Vector3 v)
	{
		if (Gone(rollRoot))
		{
			return;
		}
		try
		{
			GameObject g = new GameObject("Body " + b.Of.Id);
			g.transform.SetParent(rollRoot, false);
			g.transform.localPosition = b.T.localPosition;
			g.transform.localRotation = b.T.localRotation;
			Collider c = null;
			if (b.Of.Hull != null)
			{
				MeshCollider m = g.AddComponent<MeshCollider>();
				m.convex = true;
				m.sharedMesh = b.Of.Hull;
				c = m;
				Vector3 size = m.bounds.size;
				if (size.x + size.y + size.z < 0.3f * (b.Of.Box.x + b.Of.Box.y + b.Of.Box.z))
				{
					Plugin.L.LogWarning("Crate: no hull could be made for " + NameOf(b.Of.Id) + ": its box");
					Object.DestroyImmediate(m);
					Object.Destroy(b.Of.Hull);
					b.Of.Hull = null;
				}
			}
			if (b.Of.Hull == null)
			{
				BoxCollider x = g.AddComponent<BoxCollider>();
				x.size = Vector3.Max(b.Of.Box, Vector3.one * 0.008f);
				c = x;
			}
			c.contactOffset = ContactGap;
			Rigidbody r = g.AddComponent<Rigidbody>();
			r.mass = 0.2f;
			r.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
			r.solverIterations = 12;
			r.maxAngularVelocity = 14f;
			RollFeel(r);
			float most = Mathf.Max(0.2f, Plugin.PotCrateSpeed.Value);
			r.linearVelocity = v.magnitude > most ? v * (most / v.magnitude) : v;
			b.Rb = r;
			rollAwake = true;
		}
		catch (Exception ex)
		{
			RollFail("a body", ex);
		}
	}

	private static void RollFeel(Rigidbody r)
	{
		float damp = Mathf.Max(0f, Plugin.PotCrateDamp.Value);
		r.linearDamping = damp;
		r.angularDamping = damp * 1.5f;
		r.maxLinearVelocity = Mathf.Max(0.2f, Plugin.PotCrateSpeed.Value);
		// (out of a hand that closed round it: not shot away)
		r.maxDepenetrationVelocity = 0.5f;
	}

	private static void RollGone(CrateBody b)
	{
		Rigidbody r = b.Rb;
		b.Rb = null;
		if (!Gone(r))
		{
			r.gameObject.SetActive(false);
			Object.Destroy(r.gameObject);
			RollWake();
		}
	}

	// what lay on or against something that is gone falls
	private static void RollWake()
	{
		foreach (CrateBody b in crateBodies)
		{
			if (!Gone(b.Rb))
			{
				b.Rb.WakeUp();
			}
		}
		rollAwake = true;
	}

	private static void RollClear()
	{
		foreach (CrateBody b in crateBodies)
		{
			b.Rb = null;
		}
		Destroy(rollRoot);
		rollRoot = null;
		rollLids.Clear();
		Array.Clear(rollHands, 0, rollHands.Length);
		rollAwake = false;
	}

	// before they are shown: let fall until they lie, some steps a frame; true: done
	private static bool RollSettle(ref int done)
	{
		if (!RollOn)
		{
			return true;
		}
		try
		{
			var w = Stopwatch.StartNew();
			while (done < SettleSteps && w.Elapsed.TotalMilliseconds < 3.0)
			{
				rollPhysics.Simulate(RollStepTime * 1.3f);
				done++;
			}
			if (done < SettleSteps)
			{
				return false;
			}
			foreach (GameObject g in rollLids)
			{
				Object.Destroy(g);
			}
			rollLids.Clear();
			RollTake(true);
			return true;
		}
		catch (Exception ex)
		{
			RollFail("letting them settle", ex);
			return false;
		}
	}

	// ---- each frame, just before drawing

	private static void RollFrame()
	{
		if (!crateAs.Roll || !CrateReady || rollFrame == Time.frameCount)
		{
			return;
		}
		rollFrame = Time.frameCount;
		if (Gone(rollRoot))
		{
			RollFail("rolling", null);
			return;
		}
		try
		{
			float dt = Mathf.Min(Time.unscaledDeltaTime, 0.045f);
			int n = Mathf.Clamp(Mathf.CeilToInt(dt / RollStepTime - 0.3f), 1, 4);
			bool near = RollHandTargets(Hand.Main, dt, n) | RollHandTargets(Hand.Off, dt, n);
			if (dt <= 0f || !near && !rollAwake)
			{
				if (rollFrames == 0)
				{
					rollSaidAt = Time.unscaledTime;
				}
				return;
			}
			var w = Stopwatch.StartNew();
			for (int k = 0; k < n; k++)
			{
				RollHandMove(dt / n);
				rollPhysics.Simulate(dt / n);
			}
			rollMoving = RollTake(false);
			rollAwake = rollMoving > 0;
			double ms = w.Elapsed.TotalMilliseconds;
			rollMs += ms;
			rollMost = Math.Max(rollMost, ms);
			rollFrames++;
			rollSteps += n;
			if (Time.unscaledTime - rollSaidAt >= 1f)
			{
				Plugin.L.LogInfo("Crate: " + rollMoving + " of " + crateBodies.Count + " moving" + (near ? ", a hand near" : "") + "; " + (rollMs / rollFrames).ToString("F2") + " ms a frame, most " + rollMost.ToString("F2") + ", " + rollSteps + " steps in " + rollFrames + " frames");
				RollCount();
				foreach (CrateBody b in crateBodies)
				{
					// (the sliders)
					if (!Gone(b.Rb))
					{
						RollFeel(b.Rb);
					}
				}
			}
		}
		catch (Exception ex)
		{
			RollFail("rolling", ex);
		}
	}

	// the models where the bodies are; one that is out of its crate flies back. How many still move
	private static int RollTake(bool settled)
	{
		int moving = 0;
		for (int i = crateBodies.Count - 1; i >= 0; i--)
		{
			CrateBody b = crateBodies[i];
			if (Gone(b.Rb) || Gone(b.T))
			{
				continue;
			}
			if (!settled && b.Rb.IsSleeping())
			{
				continue;
			}
			moving++;
			Vector3 p = b.Rb.position;
			bool lost = float.IsNaN(p.x + p.y + p.z);
			if (!lost)
			{
				b.T.localPosition = p;
				b.T.localRotation = b.Rb.rotation;
			}
			if (!lost && !RollOut(p))
			{
				continue;
			}
			if (settled || lost)
			{
				// (didn't fit: again from above)
				b.Rb.gameObject.SetActive(false);
				Object.Destroy(b.Rb.gameObject);
				b.Rb = null;
				b.T.localPosition = new Vector3(b.Of.Home.x, crateItemSize * 0.6f, b.Of.Home.z);
				b.T.localRotation = b.Of.Lies;
				RollBody(b, Vector3.zero);
				Plugin.L.LogInfo("Crate: " + NameOf(b.Of.Id) + " was " + (lost ? "nowhere" : "out of the crate after settling") + ": let fall in again");
				if (!RollOn)
				{
					return 0;
				}
				continue;
			}
			Plugin.L.LogInfo("Crate: " + NameOf(b.Of.Id) + " fell out at " + p.ToString("F2") + ": flies back");
			CrateGone(b);
			b.T.SetParent(null, true);
			CrateFlyBack(new CrateHold { Of = b.Of, T = b.T });
			CrateCount();
		}
		return moving;
	}

	// out of every crate: beside them, or under the floor
	private static bool RollOut(Vector3 p)
	{
		foreach (CrateBox b in crateBoxes)
		{
			float beside = b.Wall + 0.03f;
			if (Mathf.Abs(p.x - b.Rim.x) < b.W * 0.5f + beside && Mathf.Abs(p.z - b.Rim.z) < b.D * 0.5f + beside && p.y > -b.Deep - 0.03f)
			{
				return false;
			}
		}
		return true;
	}

	// something let go there (the crate's space) falls into it
	private static bool RollOver(Vector3 p)
	{
		return RollOn && CrateReady && p.y < 0.45f && crateBoxes.Exists(b => Mathf.Abs(p.x - b.Rim.x) < b.W * 0.5f && Mathf.Abs(p.z - b.Rim.z) < b.D * 0.5f && p.y > -b.Deep);
	}

	// ---- the hands: small balls on the drawn palm and fingers

	// a hand that just let go doesn't push what it let go
	private static void RollHandOff(Hand h) => rollHandFrom[(int)h] = Time.unscaledTime + 0.35f;

	private static readonly Vector3[,] handTo = new Vector3[2, HandParts];
	private static readonly bool[,] handOn = new bool[2, HandParts];

	// where that hand's parts should be by the end of the frame; false: it doesn't push (away, or holding something)
	private static bool RollHandTargets(Hand h, float dt, int n)
	{
		int i = (int)h, has = 0;
		if (crateHeld[i] != null)
		{
			RollHandOff(h);
		}
		if (Time.unscaledTime >= rollHandFrom[i] && !Stirs(h) && !SettingsMenu.Open && RollNear(crateRoot.InverseTransformPoint(HandT(h).position)) && PotFree(h))
		{
			has = FullBody.PushPoints(HandT(h).position, handAt);
			if (has == 0)
			{
				handAt[0] = HandT(h).position;
				has = 1;
			}
		}
		for (int k = 0; k < HandParts; k++)
		{
			bool on = (has >> k & 1) != 0;
			Rigidbody r = rollHands[i, k];
			bool was = handOn[i, k] && !Gone(r);
			handOn[i, k] = on;
			if (!on)
			{
				if (was)
				{
					r.gameObject.SetActive(false);
				}
				continue;
			}
			Vector3 to = handTo[i, k] = crateRoot.InverseTransformPoint(handAt[k]);
			if (Gone(r))
			{
				GameObject g = new GameObject("Hand " + i + " " + k);
				g.SetActive(false);
				g.transform.SetParent(rollRoot, false);
				SphereCollider c = g.AddComponent<SphereCollider>();
				c.radius = handSize[k];
				c.contactOffset = ContactGap;
				rollHands[i, k] = r = g.AddComponent<Rigidbody>();
				r.isKinematic = true;
				r.useGravity = false;
				r.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
			}
			if (!was || (r.position - to).sqrMagnitude > 0.25f * 0.25f)
			{
				r.gameObject.SetActive(false);
				r.transform.localPosition = to;
				r.gameObject.SetActive(true);
			}
		}
		return has != 0;
	}

	// (a fast hand passes through rather than flinging them: at most so fast)
	private static void RollHandMove(float dt)
	{
		float most = Mathf.Max(0.1f, Plugin.PotCratePush.Value) * dt;
		for (int i = 0; i < 2; i++)
		{
			for (int k = 0; k < HandParts; k++)
			{
				if (handOn[i, k])
				{
					Rigidbody r = rollHands[i, k];
					r.MovePosition(Vector3.MoveTowards(r.position, handTo[i, k], most));
				}
			}
		}
	}

	private static bool RollNear(Vector3 p)
	{
		foreach (CrateBox b in crateBoxes)
		{
			if (Mathf.Abs(p.x - b.Rim.x) < b.W * 0.5f + 0.2f && Mathf.Abs(p.z - b.Rim.z) < b.D * 0.5f + 0.2f && p.y > -b.Deep - 0.1f && p.y < 0.35f)
			{
				return true;
			}
		}
		return false;
	}
}
