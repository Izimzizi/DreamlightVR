using System;
using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

// What is in the pot floats in it ([UI] PotItems InPot; AbovePot: the slots over the pot, Backpack.Pot.cs).
//
// The soup is a mesh of the station's own: the drop target "Pot_Top2", a flat disc drawn as solid, or on stations with a
// pot of their own an object called soup or liquid beside it. Its bounds give the level and the opening. The ingredients
// are drawn with the world, as the spoon is, so the soup covers what is under it. A station without such a mesh keeps the
// slots.
//
// They move by code of our own, not by physics: discs on the soup that keep off each other, the pot's wall and the spoon,
// and a spring up and down. Stirred, they go round at the wall, and back to their places when it stops early (PotStir.cs). Everything is in real metres from the soup's middle.
internal static partial class Backpack
{
	private const float FloatWall = 0.92f, SinkTime = 0.7f;

	private static Transform floatRoot;
	private static Vector3 soupAt;
	// the opening (real metres from its middle)
	private static float soupWide;
	private static bool soupKnown, soupThere, floatBroken, floatStill;
	private static float soupLookAt, floatSize, floatSwirl, floatSpoonWas;
	private static bool floatSpoonIn;
	private static readonly PotStir potStir = new PotStir();
	private static readonly List<PotStir.Bit> floatBits = new List<PotStir.Bit>();
	private static int potForm = -2, floatFrame, floatFrames;
	// for the log
	private static double floatMs, floatMost;
	private static bool potRebuild;
	// under way to the bottom: the meal is made of them
	private static readonly List<PotSpot> floatSunk = new List<PotSpot>();
	// where those that just fell in came down
	private static readonly List<(int Id, Vector3 At, Quaternion Turn)> floatFell = new List<(int, Vector3, Quaternion)>();
	private static readonly PotSpot[] floatNear = new PotSpot[2];
	private static readonly SpriteRenderer[] floatRings = new SpriteRenderer[2];

	private static bool Floats => potForm == 1;

	// 1: they float in the pot, 0: the slots above it, -1: not known yet
	private static int PotForm()
	{
		if (Plugin.PotItems.Value != "InPot" || floatBroken)
		{
			return 0;
		}
		if (!soupKnown && Time.unscaledTime >= soupLookAt)
		{
			soupLookAt = Time.unscaledTime + 0.1f;
			FindSoup();
		}
		return !soupKnown ? -1 : soupThere ? 1 : 0;
	}

	private static void FindSoup()
	{
		Transform target = PotTarget(potStall);
		MeshRenderer soup = target.GetComponent<MeshRenderer>();
		if (Gone(soup) || !SoupDrawn(soup))
		{
			soup = null;
			float near = 0.3f;
			foreach (MeshRenderer r in potStall.GetComponentsInChildren<MeshRenderer>(false))
			{
				if (!SoupDrawn(r) || r.name.IndexOf("liquid", StringComparison.OrdinalIgnoreCase) < 0 && r.name.IndexOf("soup", StringComparison.OrdinalIgnoreCase) < 0)
				{
					continue;
				}
				Bounds x = r.bounds;
				float d = (x.center - target.position).magnitude;
				if (x.size.y < 0.12f && d < near)
				{
					near = d;
					soup = r;
				}
			}
		}
		if (soup == null)
		{
			// (the pot may still be on its way in)
			if (Time.unscaledTime - potMadeAt > 1f)
			{
				soupKnown = true;
				soupThere = false;
				Plugin.L.LogInfo("Cooking: no soup found in this pot: its ingredients show above it");
			}
			return;
		}
		Bounds b = soup.bounds;
		soupAt = b.center;
		soupWide = Mathf.Min(b.extents.x, b.extents.z) * FloatWall / VRRig.S;
		soupKnown = true;
		soupThere = soupWide > 0.08f;
		Plugin.L.LogInfo("Cooking: the soup is " + soup.name + " at " + soupAt.ToString("F3") + ", " + b.size.ToString("F3") + " large; the pot's opening " + soupWide.ToString("F2") + " m round its middle" + (soupThere ? "" : ": too small, the ingredients show above it"));
	}

	private static bool SoupDrawn(Renderer r) => r.enabled && r.gameObject.activeInHierarchy;

	// so large that five fit side by side
	private static float FloatSizeAsked => Mathf.Min(Mathf.Clamp(Plugin.PotItemSize.Value, 0.04f, 0.25f), 0.74f * soupWide);

	private static void FloatReset()
	{
		ScoopForget();
		potStir.Reset();
		foreach (PotSpot x in floatSunk)
		{
			Destroy(x.T);
		}
		floatSunk.Clear();
		floatFell.Clear();
		Destroy(floatRoot);
		floatRoot = null;
		floatNear[0] = floatNear[1] = null;
		FloatRings(false);
		floatSwirl = 0f;
	}

	private static void FloatFail()
	{
		potRebuild = true;
		if (!floatStill)
		{
			floatStill = true;
			Plugin.L.LogInfo("Cooking: the ingredients float at fixed places from now on");
			return;
		}
		floatBroken = true;
		Plugin.L.LogInfo("Cooking: the ingredients show above the pot for this visit");
	}

	// ---- what floats is what the game says is in the pot

	private static void FloatSync()
	{
		if (Gone(floatRoot))
		{
			floatRoot = NewPart("VR_PotFloat", null);
			floatRoot.gameObject.layer = 0;
			floatSize = FloatSizeAsked;
		}
		var want = new List<int>(potIn);
		for (int i = potSpots.Count - 1; i >= 0; i--)
		{
			PotSpot x = potSpots[i];
			if (!want.Remove(x.Id))
			{
				// (what your hand took is out of the list already: this went into a meal)
				potSpots.RemoveAt(i);
				x.SunkAt = Time.unscaledTime;
				floatSunk.Add(x);
			}
		}
		foreach (int id in want)
		{
			var x = new PotSpot { Id = id, T = NewPart("Item " + id, floatRoot) };
			x.T.gameObject.layer = 0;
			float a = potSpots.Count * 72f * Mathf.Deg2Rad;
			x.P = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * (soupWide * 0.6f);
			x.Yaw = id * 7919L % 360;
			x.R = floatSize * 0.5f;
			int k = floatFell.FindIndex(f => f.Id == id);
			if (k >= 0)
			{
				Vector3 at = (floatFell[k].At - soupAt) / VRRig.S;
				x.P = new Vector2(at.x, at.z);
				x.Vy = -0.9f;
				x.From = floatFell[k].Turn;
				x.FromAt = Time.unscaledTime;
				floatFell.RemoveAt(k);
			}
			x.T.position = soupAt + new Vector3(x.P.x, 0f, x.P.y) * VRRig.S;
			potSpots.Add(x);
		}
		floatFell.Clear();
	}

	// their models, one a frame
	private static void FloatLoad()
	{
		if (Mathf.Abs(FloatSizeAsked - floatSize) > 0.001f)
		{
			floatSize = FloatSizeAsked;
			foreach (PotSpot x in potSpots)
			{
				Destroy(x.Model);
				x.Model = null;
			}
		}
		foreach (PotSpot x in potSpots)
		{
			if (x.Model != null)
			{
				continue;
			}
			GameObject prefab = PotPrefab(PrefabOf(x.Id), out bool ready);
			if (!ready)
			{
				continue;
			}
			x.Model = prefab != null ? ItemModel(prefab, x.T, floatSize, "in the pot: " + x.Id) : null;
			if (x.Model == null)
			{
				TextMeshProName(x);
				return;
			}
			InWorld(x.T, x.Model);
			Vector3 b = modelBox.size;
			b *= floatSize / Mathf.Max(1e-4f, Mathf.Max(b.x, Mathf.Max(b.y, b.z)));
			// flat on the soup: its thinnest side upwards, when that is clearly thinner
			x.Lies = Quaternion.identity;
			if (b.x < 0.75f * b.y && b.x <= b.z)
			{
				x.Lies = Quaternion.Euler(0f, 0f, 90f);
				b = new Vector3(b.y, b.x, b.z);
			}
			else if (b.z < 0.75f * b.y)
			{
				x.Lies = Quaternion.Euler(90f, 0f, 0f);
				b = new Vector3(b.x, b.z, b.y);
			}
			x.High = b.y;
			x.R = 0.5f * Mathf.Max(b.x, b.z);
			return;
		}
	}

	private static void TextMeshProName(PotSpot x)
	{
		var t = Text(x.T, NameOf(x.Id), 0.09f, new Vector2(0.12f, 0.05f), Vector3.zero);
		t.enableWordWrapping = true;
		x.Model = t.transform;
		x.Named = true;
		x.High = 0.05f;
		ToPanelLayer(x.T);
	}

	// where something falling into the pot at that place lands: on the soup, inside the wall
	private static Vector3 FloatLand(Vector3 at)
	{
		float s = VRRig.S;
		Vector3 off = (at - soupAt) / s;
		off.y = 0f;
		return soupAt + Vector3.ClampMagnitude(off, Mathf.Max(0f, soupWide - floatSize * 0.5f)) * s;
	}

	// ---- each frame, just before drawing (after the spoon)

	private static void FloatFrame()
	{
		if (!Floats || Gone(floatRoot) || floatFrame == Time.frameCount)
		{
			return;
		}
		floatFrame = Time.frameCount;
		if (potSpots.Count == 0 && floatSunk.Count == 0 && !scoop.Loaded)
		{
			floatSpoonIn = false;
			floatNear[0] = floatNear[1] = null;
			FloatRings(false);
			return;
		}
		var w = System.Diagnostics.Stopwatch.StartNew();
		float dt = Mathf.Min(Time.unscaledDeltaTime, 0.045f), now = Time.unscaledTime, s = VRRig.S;
		if (floatStill)
		{
			for (int i = 0; i < potSpots.Count; i++)
			{
				float a = i * 72f * Mathf.Deg2Rad;
				potSpots[i].P = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * (soupWide * 0.6f);
			}
		}
		else if (dt > 0f)
		{
			FloatMove(dt, now);
		}
		float deep = Mathf.Clamp01(Plugin.PotItemDeep.Value);
		foreach (PotSpot x in potSpots)
		{
			if (x == scoopSpot)
			{
				continue;
			}
			// (a cook on its way: under; refused, they come up again)
			FloatDraw(x, Cooking ? -x.High * 0.5f - 0.03f : x.High * (0.5f - deep), dt, now, s);
		}
		for (int i = floatSunk.Count - 1; i >= 0; i--)
		{
			PotSpot x = floatSunk[i];
			if (now - x.SunkAt > SinkTime)
			{
				Destroy(x.T);
				floatSunk.RemoveAt(i);
				continue;
			}
			FloatDraw(x, -x.High * 0.5f - 0.04f, dt, now, s);
		}
		for (int i = 0; i < 2; i++)
		{
			PotSpot was = floatNear[i];
			floatNear[i] = !SettingsMenu.Open && PotAt((Hand)i, out PotSpot spot) == 1 ? spot : null;
			if (floatNear[i] != null && floatNear[i] != was)
			{
				Controls.Haptic((Hand)i, 0.25f, 0.02f);
			}
		}
		FloatRings(true);
		floatMs += w.Elapsed.TotalMilliseconds;
		floatMost = Math.Max(floatMost, w.Elapsed.TotalMilliseconds);
		if (++floatFrames >= 720)
		{
			Plugin.L.LogInfo("Cooking: " + potSpots.Count + " float in the pot, " + floatSize.ToString("F2") + " m large; " + (floatMs / floatFrames).ToString("F2") + " ms a frame, most " + floatMost.ToString("F2"));
			floatFrames = 0;
			floatMs = floatMost = 0.0;
		}
	}

	private static void FloatDraw(PotSpot x, float to, float dt, float now, float s)
	{
		if (Gone(x.T))
		{
			return;
		}
		float phase = x.Id % 17 + x.R * 100f;
		to += Mathf.Sin(now * 1.7f + phase) * 0.003f;
		x.Vy += ((to - x.Y) * 70f - x.Vy * 6f) * dt;
		x.Y += x.Vy * dt;
		Vector3 at = soupAt + new Vector3(x.P.x, x.Y, x.P.y) * s;
		Quaternion turn;
		if (x.Named)
		{
			at.y = soupAt.y + 0.06f * s;
			turn = Quaternion.LookRotation(potWay, Vector3.up);
		}
		else
		{
			turn = Quaternion.Euler(Mathf.Sin(now * 1.3f + phase) * 4f, x.Yaw, Mathf.Cos(now * 1.1f + phase) * 4f) * x.Lies;
			float t = x.FromAt > 0f ? Mathf.Clamp01((now - x.FromAt) / 0.5f) : 1f;
			if (t < 1f)
			{
				turn = Quaternion.Slerp(x.From, turn, t * t * (3f - 2f * t));
			}
		}
		x.T.SetPositionAndRotation(at, turn);
		x.T.localScale = Vector3.one * s;
	}

	private static void FloatMove(float dt, float now)
	{
		// the swirl: as fast as the spoon goes round, soon; without it, it dies away slowly
		bool stirs = spoonHand >= 0 && spoonIn && !Gone(spoon);
		float round = 0f;
		if (stirs)
		{
			// (over the very middle the angle means nothing)
			float a = !floatSpoonIn || Flat(spoon.position - PotCentre) > 0.02f * VRRig.S ? AngleOf(spoon.position) : floatSpoonWas;
			round = floatSpoonIn ? Mathf.Clamp(Mathf.DeltaAngle(floatSpoonWas, a) * Mathf.Deg2Rad / dt, -9f, 9f) : 0f;
			floatSpoonWas = a;
		}
		floatSpoonIn = stirs;
		floatBits.Clear();
		foreach (PotSpot x in potSpots)
		{
			if (x != scoopSpot)
			{
				floatBits.Add(x);
			}
		}
		bool gone = potStir.Free;
		bool placed = potStir.Tick(floatBits, round * dt, stirs ? floatSpoonWas * Mathf.Deg2Rad : float.NaN, spoonHand >= 0, soupWide, dt);
		if (gone && potStir.Round)
		{
			Plugin.L.LogInfo("Cooking: stirring: " + floatBits.Count + " go out to the wall");
		}
		if (potStir.Stopped)
		{
			Plugin.L.LogInfo("Cooking: the stirring stopped at " + (SweepPart() * 100f).ToString("F0") + "%: they go back to their places");
			spoonSweep = spoonTick = 0f;
		}
		if (placed)
		{
			floatSwirl = 0f;
			FloatSure();
			return;
		}
		floatSwirl += (round * 0.7f - floatSwirl) * Mathf.Min(1f, dt * (stirs ? 2.5f : 0.8f));

		bool rod = SpoonAtSoup(out Vector2 spoonP);
		int n = floatBits.Count;
		foreach (PotStir.Bit b0 in floatBits)
		{
			var x = (PotSpot)b0;
			float phase = x.Id % 13;
			var flow = new Vector2(x.P.y, -x.P.x) * floatSwirl;
			flow += new Vector2(Mathf.Sin(now * 0.4f + phase), Mathf.Cos(now * 0.31f + phase * 2f)) * 0.006f;
			x.V += (flow - x.V) * Mathf.Min(1f, dt * 3f);
			x.Yaw += (floatSwirl * 0.8f * Mathf.Rad2Deg + Mathf.Sin(phase) * 6f) * dt;
		}
		// (a little room between them, so that each can be taken)
		for (int i = 0; i < n; i++)
		{
			for (int k = i + 1; k < n; k++)
			{
				PotStir.Bit a = floatBits[i], b = floatBits[k];
				Vector2 d = Apart(a.P - b.P, i);
				float gap = d.magnitude - a.R - b.R;
				if (gap < 0.03f)
				{
					Vector2 push = d.normalized * ((0.03f - gap) * 4f * dt);
					a.V += push;
					b.V -= push;
				}
			}
		}
		foreach (PotStir.Bit x in floatBits)
		{
			x.V = Vector2.ClampMagnitude(x.V, 1.5f);
			x.P += x.V * dt;
		}
		for (int round2 = 0; round2 < 2; round2++)
		{
			for (int i = 0; i < n; i++)
			{
				PotStir.Bit a = floatBits[i];
				for (int k = i + 1; k < n; k++)
				{
					PotStir.Bit b = floatBits[k];
					Vector2 d = Apart(a.P - b.P, i);
					float in1 = a.R + b.R - d.magnitude;
					if (in1 > 0f)
					{
						// (gently: one that fell in on another moves it aside)
						Vector2 way = d.normalized, by = way * (in1 * 0.5f * Mathf.Min(1f, dt * 12f));
						a.P += by;
						b.P -= by;
						float close = Vector2.Dot(a.V - b.V, way);
						if (close < 0f)
						{
							a.V -= way * (close * 0.5f);
							b.V += way * (close * 0.5f);
						}
					}
				}
				if (rod)
				{
					Vector2 d = Apart(a.P - spoonP, i);
					float in2 = a.R * 0.8f + 0.012f - d.magnitude;
					if (in2 > 0f)
					{
						a.P += d.normalized * (in2 * Mathf.Min(1f, dt * 20f));
					}
				}
				float most = Mathf.Max(0f, soupWide - a.R), far = a.P.magnitude;
				if (far > most)
				{
					Vector2 way = a.P / far;
					a.P = way * most;
					float outwards = Vector2.Dot(a.V, way);
					if (outwards > 0f)
					{
						a.V -= way * outwards;
					}
				}
			}
		}
		FloatSure();
	}

	private static void FloatSure()
	{
		foreach (PotStir.Bit x in floatBits)
		{
			if (float.IsNaN(x.P.x + x.P.y + x.V.x + x.V.y))
			{
				throw new InvalidOperationException("an ingredient is nowhere");
			}
		}
	}

	// (two on the very same spot: any way apart)
	private static Vector2 Apart(Vector2 d, int i) => d.sqrMagnitude > 1e-8f ? d : new Vector2(Mathf.Sin(i + 1f), Mathf.Cos(i + 1f)) * 1e-3f;

	// where the spoon goes through the soup
	private static bool SpoonAtSoup(out Vector2 p)
	{
		p = default;
		if (Gone(spoon) || spoonAxis.y < 0.2f)
		{
			return false;
		}
		float s = VRRig.S;
		Vector3 bowl = spoon.position;
		float along = (soupAt.y - bowl.y) / spoonAxis.y;
		if (along < 0f || along > spoonLength * s)
		{
			return false;
		}
		Vector3 at = (bowl + spoonAxis * along - soupAt) / s;
		p = new Vector2(at.x, at.z);
		return p.magnitude < soupWide * 1.1f;
	}

	// PotAt: the nearest one within reach (world metres to its surface)
	private static PotSpot FloatAt(Vector3 p, out float best)
	{
		float s = VRRig.S;
		best = Mathf.Max(0.03f, Plugin.PickupNearReach.Value) * s;
		PotSpot at = null;
		foreach (PotSpot x in potSpots)
		{
			float d = Gone(x.T) ? float.MaxValue : Mathf.Max(0f, (x.T.position - p).magnitude - x.R * 0.7f * s);
			if (d < best)
			{
				best = d;
				at = x;
			}
		}
		if (scoop.Away && scoopSpot != null && !Gone(scoopSpot.T))
		{
			// (out of the pot, on the spoon)
			float d = Mathf.Max(0f, (scoopSpot.T.position - p).magnitude - scoopSpot.R * 0.7f * s);
			if (d < best)
			{
				best = d;
				at = scoopSpot;
			}
		}
		return at;
	}

	private static void FloatRings(bool on)
	{
		float strength = Mathf.Clamp01(Plugin.PickupRing.Value);
		for (int i = 0; i < 2; i++)
		{
			PotSpot x = on && strength > 0f ? floatNear[i] : null;
			SpriteRenderer r = floatRings[i];
			if (x == null || Gone(x.T) || i == 1 && floatNear[0] == x)
			{
				if (!Gone(r) && r.gameObject.activeSelf)
				{
					r.gameObject.SetActive(false);
				}
				continue;
			}
			if (Gone(r))
			{
				floatRings[i] = r = ThinRing("VR_PotFloatRing");
			}
			r.color = UiLook.Faded(UiLook.Frame, strength);
			r.gameObject.SetActive(true);
			Vector3 at = x.T.position, look = at - VRRig.I.Head.position;
			r.transform.SetPositionAndRotation(at, Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : Vector3.forward, Vector3.up));
			r.transform.localScale = Vector3.one * (floatSize * 1.15f * VRRig.S / RingUnits);
		}
	}
}
