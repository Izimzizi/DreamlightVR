using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

// The spoon takes something out of the pot: lifted out of the soup with its hollow upwards, what floats nearest lies in it
// (ScoopRule, PotStir.cs); under the soup it only pushes them about. Up to 10 cm over the soup it is still in the pot, dipped
// back in it floats again. Beyond that it is out, as if a hand had taken it out: the other hand takes it off the spoon, or the
// spoon is tipped over the crate, the pot, or anywhere (it flies back), or flicked (Flick.cs). Let go of the spoon and it goes
// back into the pot.
//
// Only what has a place in the crate is scooped (that is where it goes). A part of the pot of its own: failing, the spoon only
// stirs.
internal static partial class Backpack
{
	// read from the spoon's mesh, in its lengths: the bowl's deepest place from its tip, and how far under its middle that is
	private const float BowlAt = 0.22f, BowlDeep = 0.058f;

	private static readonly ScoopRule scoop = new ScoopRule();
	// in the pot: one of potSpots; out of it: a stand-in, so that the hand finds it and the ring goes round it
	private static PotSpot scoopSpot;
	private static CrateHold scoopHold;
	private static Quaternion scoopTurn;
	// the way the bowl's hollow faces, in the spoon's space
	private static Vector3 spoonHollow = Vector3.forward;
	// smaller in the pot than in the crate: they grow once they have landed
	private static readonly List<(Transform T, float From, float At)> scoopGrows = new List<(Transform, float, float)>();

	// under the soup: what would come up with it; where the bowl is (real metres from the soup's middle) and how fast it moves
	private static PotSpot scoopNear;
	private static Vector2 scoopAt;
	private static float scoopLevel, scoopGotAt;
	// how fast the bowl goes, and round the hand (real metres a second)
	private static readonly Flick flick = new Flick();
	private static Vector3 scoopWas, scoopHandWas, scoopV, scoopWhip;
	private static bool scoopMoves;

	private static void ScoopTick()
	{
		float s = VRRig.S;
		if (scoop.Loaded && (scoopSpot == null || Gone(scoopSpot.T) || !scoop.Away && !potSpots.Contains(scoopSpot) || scoop.Away && (!CrateReady || Gone(crateRoot))))
		{
			ScoopForget();
		}
		if (!Floats || spoonHand < 0 || Gone(spoon) || Cooking)
		{
			scoopNear = null;
			scoopMoves = false;
			flick.Reset();
			ScoopBack();
			return;
		}
		Hand h = (Hand)spoonHand;
		SpoonHeld(out Vector3 tip, out Quaternion turn);
		Vector3 bowl = tip + turn * (Vector3.up * BowlAt - spoonHollow * BowlDeep) * (spoonLength * s), off = (bowl - soupAt) / s;
		float dt = Mathf.Max(1e-4f, Time.unscaledDeltaTime);
		scoopAt = new Vector2(off.x, off.z);
		Vector3 hand = HandT(h).position / s, from = bowl / s;
		float k = 1f - Mathf.Exp(-dt / 0.025f);
		scoopV = scoopMoves ? Vector3.Lerp(scoopV, (from - scoopWas) / dt, k) : Vector3.zero;
		scoopWhip = scoopMoves ? Vector3.Lerp(scoopWhip, (from - hand - (scoopWas - scoopHandWas)) / dt, k) : Vector3.zero;
		scoopWas = from;
		scoopHandWas = hand;
		scoopMoves = true;
		scoopLevel = (turn * spoonHollow).y;
		bool over = Flat(off) < soupWide * 1.1f;
		scoopNear = over && !scoop.Loaded && !potStir.Round && CrateReady ? ScoopFind() : null;
		ScoopRule.Event what = scoop.Tick(over, off.y, scoopLevel, scoopV.y, new Vector2(scoopV.x, scoopV.z).magnitude, potStir.Round, Time.unscaledTime, dt);
		if (!scoop.Away)
		{
			flick.Reset();
		}
		else if (flick.Tick(scoopV, scoopWhip.magnitude, Vector3.Dot(scoopV, turn * spoonHollow), dt, out Vector3 thrown))
		{
			ScoopFlick(h, thrown);
			return;
		}
		switch (what)
		{
			case ScoopRule.Event.Catch:
				ScoopCatch(h, turn);
				break;
			case ScoopRule.Event.Missed:
				if (potSpots.Count > 0)
				{
					float least = float.MaxValue;
					potSpots.ForEach(x => least = Mathf.Min(least, ScoopGap(x)));
					Plugin.L.LogInfo("Cooking: the spoon came up empty: the nearest " + least.ToString("F2") + " m beside its bowl, level " + scoopLevel.ToString("F2"));
				}
				break;
			case ScoopRule.Event.Left:
				ScoopOut(h);
				break;
			case ScoopRule.Event.Dipped:
			case ScoopRule.Event.Tipped:
				if (!scoop.Away)
				{
					ScoopFloat();
					break;
				}
				CrateHold g = scoopHold;
				Vector3 slide = turn * spoonHollow;
				slide.y = 0f;
				ScoopLost();
				CrateLeave(h, g, slide * 0.25f);
				break;
		}
	}

	// off the spoon at that speed: into the pot or the crate, bent a little towards it; else it flies back once it is seen to miss
	private static void ScoopFlick(Hand h, Vector3 v)
	{
		CrateHold g = scoopHold;
		float s = VRRig.S, help = Mathf.Clamp01(Plugin.PotFlickHelp.Value), best = float.MaxValue;
		Vector3 at = g.T.position, pot = PotCentre, go = v, w;
		pot.y += potStall.CookingDragAndDropSettings.inOffset;
		ScoopLost();
		string where = "misses";
		float time = 0.6f;
		float beside = 180f;
		if (potIn.Count + potDrops.Count < PotMost && CrateLeft(g.Of.Id) > 0 && Flick.Aim((at - pot) / s, v, potStall.CookingDragAndDropSettings.inRadius / s, help, out w, out float t, out float off))
		{
			best = off;
			go = w;
			time = t;
			where = "into the pot";
		}
		foreach (CrateBox b in crateBoxes)
		{
			bool goes = Flick.Aim((at - crateRoot.TransformPoint(new Vector3(b.Rim.x, 0f, b.Rim.z))) / s, v, Mathf.Min(b.W, b.D) * 0.5f, help, out w, out t, out off);
			beside = Mathf.Min(beside, off);
			if (RollOn && goes && off < best)
			{
				best = off;
				go = w;
				time = t;
				where = "into the crate";
			}
		}
		Plugin.L.LogInfo("Cooking: flicked " + NameOf(g.Of.Id) + " off the spoon at " + v.magnitude.ToString("F1") + " m/s, up " + v.y.ToString("F1") + ": " + where + (where == "misses" ? "" : " at " + go.magnitude.ToString("F1") + " m/s") + ", " + beside.ToString("F0") + " degrees beside the crate" + ", " + time.ToString("F2") + " s");
		Controls.Haptic(h, 0.4f, 0.03f);
		if (where == "into the pot")
		{
			CrateLeave(h, g, go, true, time);
			return;
		}
		RollHandOff(h);
		g.From = at;
		g.FromTurn = g.T.rotation;
		g.Fly = go;
		g.FlyTime = time;
		g.FlyIn = where == "into the crate";
		g.BackAt = Time.unscaledTime;
		crateBack.Add(g);
		CrateCount();
	}

	// flying off the spoon; false: it isn't, or no more
	private static bool ScoopFlies(CrateHold g)
	{
		if (g.FlyTime <= 0f)
		{
			return false;
		}
		float s = VRRig.S, t = Time.unscaledTime - g.BackAt;
		if (t < g.FlyTime)
		{
			g.T.localScale = Vector3.one * (s * g.Small);
			g.T.SetPositionAndRotation(g.From + (g.Fly * t + Vector3.down * (4.905f * t * t)) * s, Quaternion.AngleAxis(t * 300f, Vector3.Cross(Vector3.up, g.Fly)) * g.FromTurn);
			return true;
		}
		t = g.FlyTime;
		g.FlyTime = 0f;
		if (g.FlyIn)
		{
			crateBack.Remove(g);
			g.T.position = g.From + (g.Fly * t + Vector3.down * (4.905f * t * t)) * s;
			CrateLand(g, Quaternion.Inverse(crateRoot.rotation) * Vector3.ClampMagnitude(g.Fly + Vector3.down * (9.81f * t), 1.5f));
			return true;
		}
		g.From = g.T.position;
		g.FromTurn = g.T.rotation;
		g.BackAt = Time.unscaledTime;
		return false;
	}

	// from the bowl to its edge
	private static float ScoopGap(PotSpot x) => Mathf.Max(0f, (x.P - scoopAt).magnitude - x.R * 0.7f);

	private static PotSpot ScoopFind()
	{
		PotSpot best = null;
		float near = Mathf.Clamp(Plugin.PotScoopWithin.Value, 0.01f, 0.3f);
		foreach (PotSpot x in potSpots)
		{
			// (the one it has already, unless another is clearly nearer)
			float d = ScoopGap(x) + (x.P - scoopAt).magnitude * 0.01f - (x == scoopNear ? 0.02f : 0f);
			if (d < near && !Gone(x.T) && crate.Exists(c => c.Id == x.Id))
			{
				near = d;
				best = x;
			}
		}
		return best;
	}

	private static void ScoopCatch(Hand h, Quaternion turn)
	{
		PotSpot x = scoopNear;
		if (x == null)
		{
			return;
		}
		Plugin.L.LogInfo("Cooking: the spoon lifts " + NameOf(x.Id) + ", " + ScoopGap(x).ToString("F2") + " m beside its bowl, level " + scoopLevel.ToString("F2"));
		scoop.Got();
		scoopGotAt = Time.unscaledTime;
		scoopSpot = x;
		scoopNear = null;
		scoopTurn = Quaternion.Inverse(turn) * x.T.rotation;
		Controls.Haptic(h, 0.35f, 0.03f);
	}

	// still in the pot: it floats again, from where it is
	private static void ScoopFloat()
	{
		PotSpot x = scoopSpot;
		ScoopLost();
		if (x == null || Gone(x.T))
		{
			return;
		}
		Vector3 off = (x.T.position - soupAt) / VRRig.S;
		x.P = Vector2.ClampMagnitude(new Vector2(off.x, off.z), Mathf.Max(0f, soupWide - x.R));
		x.V = Vector2.zero;
		x.Y = off.y;
		x.Vy = 0f;
		// (lifted while it still came up from a stir, it stayed under the soup)
		x.Sink = x.Hid = 0f;
		x.Homed = false;
		x.From = x.T.rotation;
		x.FromAt = Time.unscaledTime;
	}

	// out of the pot, as TakeOutOfPot does for a hand
	private static void ScoopOut(Hand h)
	{
		PotSpot x = scoopSpot;
		CrateItem home = crate.Find(c => c.Id == x.Id);
		if (home == null || !TakeOut(x.Id))
		{
			PotNo(h, "Can't be taken out");
			ScoopFloat();
			return;
		}
		int k = potCame.FindIndex(c => c.Id == x.Id);
		if (k >= 0)
		{
			potCame.RemoveAt(k);
		}
		potSpots.Remove(x);
		CrateBody b = CrateNew(home, Vector3.zero, Quaternion.identity);
		if (b == null)
		{
			// (it is out all the same: one more to take from the crate)
			Destroy(x.T);
			ScoopLost();
			CrateCount();
			return;
		}
		crateBodies.Remove(b);
		b.T.SetParent(null, true);
		b.T.SetPositionAndRotation(x.T.position, x.T.rotation);
		float small = floatSize / crateItemSize;
		b.T.localScale = Vector3.one * (VRRig.S * small);
		b.T.gameObject.SetActive(true);
		scoopHold = new CrateHold { Of = home, H = h, T = b.T, Small = small };
		scoopSpot = new PotSpot { Id = x.Id, T = b.T, R = x.R, High = x.High };
		Destroy(x.T);
		CrateCount();
	}

	// the other hand takes it off the spoon
	private static void ScoopTake(Hand h)
	{
		CrateHold g = scoopHold;
		ScoopLost();
		g.H = h;
		g.At = Time.unscaledTime;
		g.From = g.T.position;
		g.Turn = Quaternion.Inverse(HandT(h).rotation) * g.T.rotation;
		g.Hold = FindHold(g.T, g.T.Find("Model"), Quaternion.Inverse(g.T.rotation) * PalmOut(h, out _));
		g.Grow = g.Small;
		g.Small = 1f;
		crateHeld[(int)h] = g;
		cratePointed[(int)h] = null;
		CrateCount();
		Controls.Haptic(h, 0.3f, 0.03f);
		Plugin.L.LogInfo("Cooking: took " + NameOf(g.Of.Id) + " off the spoon with the " + (h == Hand.Main ? "main" : "off") + " hand");
	}

	// the spoon is let go: back into the pot
	private static void ScoopBack()
	{
		if (!scoop.Loaded)
		{
			scoop.Empty();
			return;
		}
		if (!scoop.Away)
		{
			ScoopFloat();
			return;
		}
		CrateHold g = scoopHold;
		if (spoonThrown is Vector3 v)
		{
			// (thrown with the spoon: as flicked)
			spoonThrown = null;
			ScoopFlick(g.H, v);
			return;
		}
		ScoopLost();
		CrateLeave(g.H, g, Vector3.up * 1.5f, true);
	}

	// nothing on the spoon any more; what was there is the caller's
	private static void ScoopLost()
	{
		scoop.Empty();
		scoopSpot = scoopNear = null;
		scoopHold = null;
	}

	// gone at once
	private static void ScoopForget()
	{
		Destroy(scoopHold?.T);
		bool some = scoopHold != null;
		ScoopLost();
		if (some)
		{
			CrateCount();
		}
	}

	// just before drawing, once the spoon is at its place: it rides in the bowl, a little behind
	private static void ScoopPlace()
	{
		for (int i = scoopGrows.Count - 1; i >= 0; i--)
		{
			var (t, from, at) = scoopGrows[i];
			float e = Mathf.Clamp01((Time.unscaledTime - at) / 0.25f);
			if (!Gone(t) && t.parent == crateRoot)
			{
				t.localScale = Vector3.one * Mathf.Lerp(from, 1f, e);
			}
			if (e >= 1f || Gone(t) || t.parent != crateRoot)
			{
				scoopGrows.RemoveAt(i);
			}
		}
		if (!scoop.Loaded || scoopSpot == null || Gone(scoopSpot.T) || Gone(spoon))
		{
			return;
		}
		float s = VRRig.S, k = 1f - Mathf.Exp(-Mathf.Lerp(8f, 40f, (Time.unscaledTime - scoopGotAt) / 0.4f) * Mathf.Min(Time.unscaledDeltaTime, 0.05f));
		Vector3 to = spoon.position + spoon.rotation * (Vector3.up * (BowlAt * spoonLength) + spoonHollow * (scoopSpot.High * 0.45f - BowlDeep * spoonLength)) * s;
		scoopSpot.T.SetPositionAndRotation(Vector3.Lerp(scoopSpot.T.position, to, k), Quaternion.Slerp(scoopSpot.T.rotation, spoon.rotation * scoopTurn, k));
		scoopSpot.T.localScale = Vector3.one * (scoopHold != null ? s * scoopHold.Small : s);
	}
}
