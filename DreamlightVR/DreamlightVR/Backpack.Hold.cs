using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// How something from the world sits in the hand (Backpack.Grab.cs), and what the fingers close round (Fingers.cs), for
// the bag's items too.
//
// The hand used to be put at the middle of the item's box. The items' own meshes (soil: six clumps; soft wood: seven
// sticks; a daisy: a stem beside its box's middle) have nothing there: 3 to 5 cm of air at their real size, so the item
// hung in the air beside the fist. (The bag's items are drawn 6 cm large, where that is a few millimetres.) Now the
// hand holds the item's surface: the line out of the palm that meets the item nearest to its middle. Something thin
// there lies in the middle of the fist; something thick rests on the palm.
internal static partial class Backpack
{
	// the fist's half: from the grip point (inside it) to the palm's skin (real metres)
	private const float FistHalf = 0.025f;
	// the fingertips' own thickness
	private const float FingerPad = 0.008f;

	/// <summary>Where the hand holds an item, in the item's own space (real metres).</summary>
	private sealed class HoldPoint
	{
		public Vector3 At;
		// the way out of the palm, and half of what the fist closes round along it
		public Vector3 Out;
		public float Half;
		public bool Thick;
		public string How;
	}

	private sealed class MeshShape
	{
		public Vector3[] V;
		public int[] T;
		public string How;
	}

	private static readonly Dictionary<int, MeshShape> shapes = new Dictionary<int, MeshShape>();

	// out of that hand's palm (world), and the middle of its fist where the hand is drawn
	private static Vector3 PalmOut(Hand h, out Vector3 fist)
	{
		bool left = h == Hand.Off;
		HeldItem.GripPoseOn(left, out fist, out Quaternion w);
		return w * (left ? Vector3.right : Vector3.left);
	}

	// where the held item's hold point goes
	private static Vector3 FistSpot(Hand h)
	{
		PalmOut(h, out Vector3 fist);
		return fist + HandT(h).rotation * new Vector3(Plugin.PickupHoldSide.Value, Plugin.PickupHoldUp.Value, Plugin.PickupHoldForward.Value) * VRRig.S;
	}

	// the model (ItemModel) in t; n: out of the palm, in t's space
	private static HoldPoint FindHold(Transform t, Transform model, Vector3 n)
	{
		var none = new HoldPoint { Out = n, Half = FistHalf, How = "no mesh: its middle" };
		Transform body = model != null ? model.Find("Meshes") : null;
		if (body == null)
		{
			return none;
		}
		var tris = new List<Vector3>();
		string how = "";
		Vector3 part = Vector3.zero;
		float partAt = float.MaxValue;
		Matrix4x4 into = t.worldToLocalMatrix;
		foreach (MeshFilter mf in body.GetComponentsInChildren<MeshFilter>(true))
		{
			Mesh mesh = mf.sharedMesh;
			if (mesh == null)
			{
				continue;
			}
			Matrix4x4 m = into * mf.transform.localToWorldMatrix;
			Vector3 mid = m.MultiplyPoint3x4(mesh.bounds.center);
			if (mid.magnitude < partAt)
			{
				partAt = mid.magnitude;
				part = mid;
			}
			MeshShape s = ShapeOf(mesh);
			how = s.How;
			if (s.V == null)
			{
				continue;
			}
			var v = new Vector3[s.V.Length];
			for (int i = 0; i < v.Length; i++)
			{
				v[i] = m.MultiplyPoint3x4(s.V[i]);
			}
			foreach (int i in s.T)
			{
				tris.Add(v[i]);
			}
		}
		if (tris.Count < 3)
		{
			none.At = partAt < float.MaxValue ? part : Vector3.zero;
			none.How = "its nearest part's middle (" + how + ")";
			return none;
		}
		// the line through the item's middle; if it meets nothing, the one through the surface nearest to it
		Vector3 on = Vector3.zero;
		float beside = 0f;
		if (!Through(tris, on, n, out float from, out float to))
		{
			float best = float.MaxValue;
			for (int i = 0; i + 2 < tris.Count; i += 3)
			{
				for (int a = 0; a <= 4; a++)
				{
					for (int b = 0; b <= 4 - a; b++)
					{
						// (written out: Unity's own operators are calls into the game, too slow for thousands)
						Vector3 u = tris[i], v = tris[i + 1], w = tris[i + 2], p = default;
						int c = 4 - a - b;
						p.x = (u.x * a + v.x * b + w.x * c) * 0.25f;
						p.y = (u.y * a + v.y * b + w.y * c) * 0.25f;
						p.z = (u.z * a + v.z * b + w.z * c) * 0.25f;
						float along = p.x * n.x + p.y * n.y + p.z * n.z;
						float d = p.x * p.x + p.y * p.y + p.z * p.z - along * along;
						if (d < best)
						{
							best = d;
							on = p;
						}
					}
				}
			}
			beside = Mathf.Sqrt(best);
			if (!Through(tris, on, n, out from, out to))
			{
				from = to = 0f;
			}
		}
		bool thick = to - from > FistHalf * 2f;
		float half = thick ? FistHalf : (to - from) * 0.5f;
		return new HoldPoint
		{
			At = on + n * (from + half),
			Out = n,
			Half = half,
			Thick = thick,
			How = (thick ? "resting on the palm" : "in the fist, " + ((to - from) * 100f).ToString("F1") + " cm thick there") + ", " + (beside * 100f).ToString("F1") + " cm beside its middle (" + how + ")",
		};
	}

	// where the line through p along n goes into the shape first and out of it again
	private static bool Through(List<Vector3> tris, Vector3 p, Vector3 n, out float from, out float to)
	{
		from = to = 0f;
		var hits = new List<float>();
		for (int i = 0; i + 2 < tris.Count; i += 3)
		{
			Vector3 a = tris[i], b = tris[i + 1], c = tris[i + 2];
			float ax = b.x - a.x, ay = b.y - a.y, az = b.z - a.z, bx = c.x - a.x, by = c.y - a.y, bz = c.z - a.z;
			float qx = n.y * bz - n.z * by, qy = n.z * bx - n.x * bz, qz = n.x * by - n.y * bx;
			float det = ax * qx + ay * qy + az * qz;
			if (Math.Abs(det) < 1e-12f)
			{
				continue;
			}
			float sx = p.x - a.x, sy = p.y - a.y, sz = p.z - a.z;
			float rx = sy * az - sz * ay, ry = sz * ax - sx * az, rz = sx * ay - sy * ax;
			float u = (sx * qx + sy * qy + sz * qz) / det, v = (n.x * rx + n.y * ry + n.z * rz) / det;
			if (u >= -1e-4f && v >= -1e-4f && u + v <= 1.0002f)
			{
				hits.Add((bx * rx + by * ry + bz * rz) / det);
			}
		}
		if (hits.Count == 0)
		{
			return false;
		}
		hits.Sort();
		from = to = hits[0];
		foreach (float x in hits)
		{
			if (x > from + 0.002f)
			{
				to = x;
				break;
			}
		}
		return true;
	}

	// a mesh's triangles; one the game doesn't keep in memory is read back from the graphics card (once)
	private static MeshShape ShapeOf(Mesh m)
	{
		int id = m.GetInstanceID();
		if (shapes.TryGetValue(id, out MeshShape s))
		{
			return s;
		}
		if (shapes.Count > 60)
		{
			shapes.Clear();
		}
		s = new MeshShape();
		try
		{
			if (m.isReadable)
			{
				s.V = m.vertices;
				s.T = m.triangles;
				s.How = "mesh " + m.name + " read, " + s.V.Length + " vertices";
			}
			else
			{
				string not = null;
				try
				{
					ReadBack(m, s);
					s.How = "mesh " + m.name + " read back, " + s.V.Length + " vertices";
					not = Fits(s, m.bounds) ? null : "came back outside its own box";
				}
				catch (Exception ex)
				{
					not = ex.Message;
				}
				if (not != null)
				{
					Plugin.L.LogWarning("Pickup: mesh " + m.name + " can't be read back (" + not + "): drawn in slices");
					Slices(m, s);
					s.How = "mesh " + m.name + " drawn in slices, " + s.V.Length / 12 + " cells";
				}
			}
			if (!Fits(s, m.bounds))
			{
				s.V = null;
				s.How = "mesh " + m.name + " came back wrong: nothing, or outside its own box";
			}
		}
		catch (Exception ex)
		{
			s.V = null;
			s.How = "mesh " + m.name + " can't be read: " + ex.Message;
			Plugin.L.LogWarning("Pickup: " + s.How);
		}
		shapes[id] = s;
		return s;
	}

	private static bool Fits(MeshShape s, Bounds b)
	{
		b.Expand(b.size.magnitude * 0.02f + 0.001f);
		foreach (Vector3 v in s.V)
		{
			if (!b.Contains(v))
			{
				return false;
			}
		}
		foreach (int i in s.T)
		{
			if (i < 0 || i >= s.V.Length)
			{
				return false;
			}
		}
		return s.V.Length > 0;
	}

	private static void ReadBack(Mesh m, MeshShape s)
	{
		VertexAttributeFormat f = m.GetVertexAttributeFormat(VertexAttribute.Position);
		if (f != VertexAttributeFormat.Float32 && f != VertexAttributeFormat.Float16)
		{
			throw new NotSupportedException("positions as " + f);
		}
		int stream = m.GetVertexAttributeStream(VertexAttribute.Position), at = m.GetVertexAttributeOffset(VertexAttribute.Position), stride = m.GetVertexBufferStride(stream);
		byte[] v = BytesOf(m.GetVertexBuffer(stream)), x = BytesOf(m.GetIndexBuffer());
		s.V = new Vector3[Mathf.Min(m.vertexCount, v.Length / stride)];
		for (int i = 0; i < s.V.Length; i++)
		{
			int o = i * stride + at;
			s.V[i] = f == VertexAttributeFormat.Float32
				? new Vector3(BitConverter.ToSingle(v, o), BitConverter.ToSingle(v, o + 4), BitConverter.ToSingle(v, o + 8))
				: new Vector3((float)BitConverter.ToHalf(v, o), (float)BitConverter.ToHalf(v, o + 2), (float)BitConverter.ToHalf(v, o + 4));
		}
		bool wide = m.indexFormat == IndexFormat.UInt32;
		var tris = new List<int>();
		for (int k = 0; k < m.subMeshCount; k++)
		{
			if (m.GetTopology(k) != MeshTopology.Triangles)
			{
				continue;
			}
			int start = (int)m.GetIndexStart(k), n = (int)m.GetIndexCount(k), add = (int)m.GetBaseVertex(k);
			for (int i = start; i < start + n; i++)
			{
				tris.Add(add + (wide ? BitConverter.ToInt32(x, i * 4) : BitConverter.ToUInt16(x, i * 2)));
			}
		}
		s.T = tris.ToArray();
	}

	// The other way to a mesh's shape: drawn flat in thin slices of its box, along each of its axes, into a small
	// texture that is read back. Every cell something was drawn in becomes three small crossed faces.
	private const int Cells = 40, SliceCols = 8, SliceRows = Cells / SliceCols;
	// where the graphics card's picture has its rows: found out once with a mark drawn in a known corner
	private static bool sliceKnown, rowsTurned, cellsTurned;

	private static void Slices(Mesh m, MeshShape s)
	{
		Shader ui = Shader.Find("UI/Default");
		if (ui == null)
		{
			throw new NotSupportedException("no plain shader");
		}
		Material flat = new Material(ui) { color = Color.white };
		flat.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
		RenderTexture rt = RenderTexture.GetTemporary(Cells * SliceCols, Cells * SliceRows, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
		Texture2D t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, true);
		Mesh mark = null;
		var v = new List<Vector3>();
		var tris = new List<int>();
		try
		{
			if (!sliceKnown)
			{
				// a square in the upper half of the first slice
				mark = new Mesh();
				mark.vertices = new[] { new Vector3(-0.5f, 0f, -0.01f), new Vector3(0.5f, 0f, -0.01f), new Vector3(0.5f, 0.5f, -0.01f), new Vector3(-0.5f, 0.5f, -0.01f) };
				mark.colors = new[] { Color.white, Color.white, Color.white, Color.white };
				mark.triangles = new[] { 0, 1, 2, 0, 2, 3 };
				Color32[] p = DrawSlices(mark, Matrix4x4.identity, flat, rt, t);
				rowsTurned = !Lit(p, Cells / 2, Cells / 4) && !Lit(p, Cells / 2, Cells * 3 / 4);
				int at = rowsTurned ? (SliceRows - 1) * Cells : 0;
				bool low = Lit(p, Cells / 2, at + Cells / 4), high = Lit(p, Cells / 2, at + Cells * 3 / 4);
				if (low == high)
				{
					throw new NotSupportedException("the slices can't be read");
				}
				cellsTurned = low;
				sliceKnown = true;
			}
			Bounds b = m.bounds;
			Vector3 size = Vector3.Max(b.size, Vector3.one * 1e-4f), cell = size / Cells;
			var seen = new HashSet<int>();
			for (int axis = 0; axis < 3; axis++)
			{
				// (its box to: across x and y from -0.5 to 0.5, away along z from 0 to -1)
				int ax = (axis + 1) % 3, ay = (axis + 2) % 3;
				Matrix4x4 to = Matrix4x4.zero;
				to[0, ax] = 1f / size[ax];
				to[0, 3] = -b.center[ax] / size[ax];
				to[1, ay] = 1f / size[ay];
				to[1, 3] = -b.center[ay] / size[ay];
				to[2, axis] = 1f / size[axis];
				to[2, 3] = -b.center[axis] / size[axis] - 0.5f;
				to[3, 3] = 1f;
				Color32[] p = DrawSlices(m, to, flat, rt, t);
				for (int i = 0; i < Cells; i++)
				{
					int row = i / SliceCols;
					int x0 = i % SliceCols * Cells, y0 = (rowsTurned ? SliceRows - 1 - row : row) * Cells;
					for (int y = 0; y < Cells; y++)
					{
						for (int x = 0; x < Cells; x++)
						{
							if (!Lit(p, x0 + x, y0 + (cellsTurned ? Cells - 1 - y : y)))
							{
								continue;
							}
							var c = new int[3];
							c[ax] = x;
							c[ay] = y;
							c[axis] = Cells - 1 - i;
							if (seen.Add((c[0] * Cells + c[1]) * Cells + c[2]))
							{
								Cell(b.min + Vector3.Scale(cell, new Vector3(c[0] + 0.5f, c[1] + 0.5f, c[2] + 0.5f)), cell * 0.5f, v, tris);
							}
						}
					}
				}
			}
			s.V = v.ToArray();
			s.T = tris.ToArray();
		}
		finally
		{
			RenderTexture.ReleaseTemporary(rt);
			Object.Destroy(t);
			Object.Destroy(flat);
			if (mark != null)
			{
				Object.Destroy(mark);
			}
		}
	}

	private static bool Lit(Color32[] p, int x, int y) => p[y * Cells * SliceCols + x].a > 0;

	private static Color32[] DrawSlices(Mesh m, Matrix4x4 to, Material flat, RenderTexture rt, Texture2D t)
	{
		CommandBuffer cmd = new CommandBuffer { name = "DreamlightVR item shape" };
		RenderTexture was = RenderTexture.active;
		try
		{
			cmd.SetRenderTarget(new RenderTargetIdentifier(rt));
			cmd.ClearRenderTarget(false, true, new Color(0f, 0f, 0f, 0f));
			for (int i = 0; i < Cells; i++)
			{
				cmd.SetViewport(new Rect(i % SliceCols * Cells, i / SliceCols * Cells, Cells, Cells));
				cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-0.5f, 0.5f, -0.5f, 0.5f, (float)i / Cells, (i + 1f) / Cells));
				for (int k = 0; k < m.subMeshCount; k++)
				{
					cmd.DrawMesh(m, to, flat, k, 0);
				}
			}
			Graphics.ExecuteCommandBuffer(cmd);
			RenderTexture.active = rt;
			t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
			return t.GetPixels32();
		}
		finally
		{
			RenderTexture.active = was;
			cmd.Release();
		}
	}

	private static void Cell(Vector3 c, Vector3 h, List<Vector3> v, List<int> tris)
	{
		for (int axis = 0; axis < 3; axis++)
		{
			Vector3 a = Vector3.zero, b = Vector3.zero;
			a[(axis + 1) % 3] = h[(axis + 1) % 3];
			b[(axis + 2) % 3] = h[(axis + 2) % 3];
			int n = v.Count;
			v.Add(c - a - b);
			v.Add(c + a - b);
			v.Add(c + a + b);
			v.Add(c - a + b);
			tris.AddRange(new[] { n, n + 1, n + 2, n, n + 2, n + 3 });
		}
	}

	private static byte[] BytesOf(GraphicsBuffer b)
	{
		try
		{
			var data = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(b.count * b.stride);
			// (GetData itself asks for a type by a method this game was built without)
			b.InternalGetData(data.Cast<Il2CppSystem.Array>(), 0, 0, data.Length, 1);
			return data;
		}
		finally
		{
			b.Dispose();
		}
	}

	/// <summary>Fingers: what the hand on that bone holds (from the world, or from the bag), where the game's bone is: a
	/// round thing (line through at along dir, radius) or, plane, a face the hand lies on.</summary>
	internal static bool FingerGrip(Transform bone, out Vector3 at, out Vector3 dir, out float radius, out bool plane)
	{
		at = dir = Vector3.zero;
		radius = 0f;
		plane = false;
		VRRig rig = VRRig.I;
		if (bone == null || rig == null)
		{
			return false;
		}
		bool left = HeldItem.OnLeftController(bone);
		Hand h = left ? Hand.Off : Hand.Main;
		Grab g = grabs[(int)h];
		if (Stirs(h) && Tablet.ToBone(bone, out Matrix4x4 to))
		{
			at = to.MultiplyPoint3x4(FistSpot0(h));
			dir = to.MultiplyVector(spoonAxis).normalized;
			radius = 2f * FingerPad * VRRig.S;
			return true;
		}
		// (from the ground or a shelf, or from the crate by the pot)
		CrateHold cr = crateHeld[(int)h];
		HoldPoint hold = cr != null ? cr.Hold : g != null && g.P == Phase.Held ? g.Hold : null;
		Quaternion held0 = cr != null ? cr.Turn : g != null ? g.Turn : Quaternion.identity;
		bool world = hold != null, bag = !world && held[(int)h] != null && !Gone(held[(int)h].T);
		if (!world && !bag || !Tablet.ToBone(bone, out Matrix4x4 m))
		{
			return false;
		}
		float s = VRRig.S;
		if (bag)
		{
			at = held[(int)h].T.position;
			radius = Plugin.BackpackItemSize.Value * 0.35f;
		}
		else
		{
			at = FistSpot(h);
			radius = hold.Half;
			plane = hold.Thick;
		}
		HeldItem.GripPoseOn(left, out _, out Quaternion w);
		dir = m.MultiplyVector(plane ? HandT(h).rotation * held0 * hold.Out : w * Vector3.up).normalized;
		at = m.MultiplyPoint3x4(at);
		radius = (radius + FingerPad) * s;
		return true;
	}
}
