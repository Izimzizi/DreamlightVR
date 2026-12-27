using UnityEngine;

namespace DreamlightVR;

// The spoon in the hand and the pot (SpoonHold, PotHold.cs: anchored in the soup, a clear pull up takes it out, the pot is solid
// for it), thrown away and back (SpoonFly), and the soup turning with it (SoupTurn). Here is what they need of the world.
//
// The soup of the usual pot is a flat round disc of its own, turned about its middle; a pot whose soup is part of its own mesh
// leaves it still.
internal static partial class Backpack
{
	// the usual pot, read from the game's mesh (real metres): its soup's drawn width, how high its rim is over it, floor and outer
	// bottom under it. Another pot: a round wall from its soup's width, a low rim and floor
	private const float PotWide = 0.186f, PotRim = 0.138f, PotFloor = 0.27f, PotBottom = 0.3f;

	private static readonly SpoonHold spoonHold = new SpoonHold { Line = SpoonLine };
	private static readonly SpoonFly spoonFly = new SpoonFly();
	private static readonly SoupTurn soupTurn = new SoupTurn();
	private static readonly (Vector3 At, float R)[] spoonAsideOf = new (Vector3, float)[2];
	// where the hand grips it, up its handle; the hand let go of it at that speed, with something in its bowl
	private static float spoonUp, spoonBuzz;
	private static Vector3? spoonThrown;
	// how fast it turns in the hand (degrees a second)
	private static Vector3 spoonSpin;
	private static Quaternion spoonWas;

	private static Transform soupT;
	private static bool soupUsual;
	private static Vector3 soupHome, soupOff;
	private static Quaternion soupLay;

	private static Vector3 SoupMid => soupKnown && soupThere ? soupAt : PotCentre;

	private static Vector3 FromSoup(Vector3 p) => (p - SoupMid) / VRRig.S;

	private static void SpoonSolve(Hand h, float dt)
	{
		SpoonHold o = spoonHold;
		bool soup = soupKnown && soupThere;
		float wide = soup ? soupWide / FloatWall * 0.968f : potStall.CookingDragAndDropSettings.inRadius / VRRig.S, k = wide / PotWide;
		o.Wide = wide;
		o.RimWide = wide + 0.011f * k;
		o.OutWide = wide + 0.023f * k;
		o.RimHigh = soup && soupUsual ? PotRim * k : 0.05f;
		o.Floor = soup && soupUsual ? -PotFloor * k : -0.12f;
		o.Bottom = soup && soupUsual ? -PotBottom * k : -0.15f;
		o.BowlSpot = (Vector3.up * BowlAt - spoonHollow * BowlDeep) * spoonLength;
		SpoonFree(h, out Vector3 tip, out Quaternion turn);
		tip = FromSoup(tip);
		o.Tick(tip + turn * SpoonLine(spoonUp), tip, turn, Mathf.Clamp(Plugin.PotStirThick.Value, 0f, 2f), dt);
	}

	// the spoon as it lies in that hand, without the pot
	private static void SpoonFree(Hand h, out Vector3 tip, out Quaternion turn)
	{
		Transform hand = HandT(h);
		tip = hand.position + hand.rotation * spoonAt * VRRig.S;
		turn = hand.rotation * spoonTurn;
	}

	// as the pot lets it be
	private static void SpoonHeld(out Vector3 tip, out Quaternion turn)
	{
		tip = SoupMid + spoonHold.Tip * VRRig.S;
		turn = spoonHold.Turn;
	}

	// what the hand feels: a knock on the pot, sliding along it, the soup
	private static void SpoonFeel(Hand h, float dt)
	{
		SpoonHold o = spoonHold;
		Quaternion by = o.Turn * Quaternion.Inverse(spoonWas);
		spoonWas = o.Turn;
		by.ToAngleAxis(out float angle, out Vector3 axis);
		if (angle > 180f)
		{
			angle -= 360f;
		}
		if (dt > 0f && Mathf.Abs(angle) < 90f && axis.sqrMagnitude < 2f)
		{
			spoonSpin = Vector3.Lerp(spoonSpin, axis * (angle / dt), 1f - Mathf.Exp(-dt / 0.04f));
		}
		if (o.Took || o.Gave)
		{
			Controls.Haptic(h, 0.2f, 0.02f);
			spoonBuzz = Time.unscaledTime + 0.05f;
		}
		if (o.Knock > 0f)
		{
			Controls.Haptic(h, 0.15f + 0.35f * Mathf.Clamp01(o.Knock), 0.02f);
			spoonBuzz = Time.unscaledTime + 0.05f;
		}
		else if (Time.unscaledTime >= spoonBuzz && o.Speed > 0.06f && (o.Now == SpoonHold.Step.Soup || o.Touches))
		{
			spoonBuzz = Time.unscaledTime + 0.04f;
			Controls.Haptic(h, 0.02f + 0.07f * Mathf.Clamp01(o.Speed) + (o.Touches ? 0.04f : 0f), 0.03f);
		}
	}

	// let go of: thrown it flies off and comes back, outside the pot it goes back over the rim, in it it glides to its place
	private static void SpoonLeave(Hand h)
	{
		Vector3 v = HandVelocity(h);
		SpoonHold.Step at = spoonHold.Now;
		// (stirring fast is no throw)
		bool thrown = v.magnitude > Plugin.BackpackThrowSpeed.Value && (at == SpoonHold.Step.Out || at == SpoonHold.Step.Over && v.y > 0.5f * v.magnitude);
		spoonThrown = thrown ? v : null;
		spoonAngle = AngleOf(VRRig.I.Head.position) - 35f;
		if (thrown || at == SpoonHold.Step.Out)
		{
			spoonFly.Throw(spoonHold.Tip, spoonHold.Turn, thrown ? Vector3.ClampMagnitude(v, 6f) : Vector3.ClampMagnitude(v, 0.6f), Vector3.ClampMagnitude(spoonSpin, 900f), SpoonLine(0.5f));
			if (!thrown)
			{
				spoonFly.Turnback();
			}
		}
		else
		{
			Glide();
		}
		Plugin.L.LogInfo("Cooking: the spoon let go at " + (SweepPart() * 100f).ToString("F0") + "%, " + (at == SpoonHold.Step.Soup ? "in the soup" : at == SpoonHold.Step.Over ? "in the pot" : "out of the pot") + ", " + v.magnitude.ToString("F1") + " m/s" + (thrown ? ": thrown" : ""));
	}

	// just before drawing; false: it doesn't fly
	private static bool SpoonFlies(Vector3 rest, Quaternion restTurn)
	{
		if (!spoonFly.On)
		{
			return false;
		}
		float s = VRRig.S;
		Vector3 mid = SoupMid, from = mid + (spoonFly.Tip + spoonFly.Turn * SpoonLine(0.5f)) * s;
		spoonAsideOf[0] = (FromSoup(VRRig.I.Head.position), 0.4f);
		spoonAsideOf[1] = book != null && !Gone(book.Root) ? (FromSoup(book.Root.position), Plugin.PotBookSize.Value * 0.6f) : (Vector3.zero, 0f);
		bool on = spoonFly.Tick(FromSoup(rest), restTurn, spoonAsideOf, Mathf.Min(Time.unscaledDeltaTime, 0.05f));
		if (on && !spoonFly.Returns)
		{
			Vector3 way = mid + (spoonFly.Tip + spoonFly.Turn * SpoonLine(0.5f)) * s - from;
			float far = way.magnitude;
			// (into something of the world: from there it comes back)
			if (far > 1e-4f && Physics.Raycast(from, way / far, out RaycastHit hit, far + 0.05f * s, Physics.DefaultRaycastLayers & ~(1 << 5), QueryTriggerInteraction.Ignore))
			{
				spoonFly.Turnback();
			}
		}
		spoon.SetPositionAndRotation(mid + spoonFly.Tip * s, spoonFly.Turn);
		return on;
	}

	// ---- the soup turns

	private static void SoupFound(MeshRenderer r)
	{
		SoupHome();
		soupTurn.Reset();
		Vector3 e = r.bounds.extents;
		soupUsual = r.name == "Pot_Top2";
		// (only a round one of its own can)
		if (Mathf.Abs(e.x - e.z) > 0.06f * Mathf.Max(e.x, e.z) || r.isPartOfStaticBatch)
		{
			Plugin.L.LogInfo("Cooking: this pot's soup can't turn");
			return;
		}
		soupT = r.transform;
		soupHome = soupT.position;
		soupLay = soupT.rotation;
		soupOff = soupHome - soupAt;
	}

	private static void SoupHome()
	{
		if (!Gone(soupT) && soupTurn.Angle != 0f)
		{
			soupT.SetPositionAndRotation(soupHome, soupLay);
		}
		soupT = null;
	}

	private static void SoupPlace()
	{
		if (Gone(soupT))
		{
			return;
		}
		Vector3 b = spoonHold.Bowl;
		soupTurn.Tick(spoonHand >= 0 && spoonIn, b.x, b.z, Mathf.Clamp(Plugin.PotSoupTurn.Value, 0f, 2f), Mathf.Min(Time.unscaledDeltaTime, 0.05f));
		if (soupTurn.Rate == 0f)
		{
			return;
		}
		Quaternion q = Quaternion.AngleAxis(soupTurn.Angle * Mathf.Rad2Deg, Vector3.up);
		soupT.SetPositionAndRotation(soupAt + q * soupOff, q * soupLay);
	}
}
