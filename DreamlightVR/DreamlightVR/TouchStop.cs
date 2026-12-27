using UnityEngine;

namespace DreamlightVR;

// The touch surfaces are solid for the drawn finger (docs/DESIGN_LANGUAGE.md, "Touch"): the watch face, the tablet and
// the VR screen (menus on the panel or the tablet). Each frame a surface under a fingertip asks for its hand to be held
// back along its normal by the depth the fingertip is under it (Want); the drawn hand's target is moved by that, eased
// in and out (FullBody.HandTarget adds Push), so the drawn fingertip rests on the glass while your hand goes on. The
// surfaces measure your fingertip without that (Tip: the drawn tip minus the push it was drawn with), in their own
// space, so a contact holds while the watch arm moves. Past 6 cm deep the hold lets go and the touch is cancelled.
// A hand within 12 cm of a surface, holding nothing, points (Near; Fingers.cs, [Hands] PointNearTouch), until it is
// clearly farther away. What touches is the tip of the stretched finger, stretched or not yet (Steady), else the pose
// would move the very point it depends on: at a surface's edge the hand opened and pointed in turns. The approach
// ring, the contact flash and the ticks are here too (one look for every surface), and the "show the finger touch
// point" dot ([Hands] ShowTouchPoint). No touch starts while the drawn fingertip is far from its controller (the body
// not placed yet).
internal static class TouchStop
{
	public const float MaxDepth = 0.06f;
	private static readonly Vector3[] want = new Vector3[2], applied = new Vector3[2];
	private static readonly int[] wantFrame = { -10, -10 };
	private static readonly float[] nearAt = { -10f, -10f };
	// pointing goes on this much farther out (real metres), and this long after (seconds)
	private const float NearMore = 0.04f, NearHold = 0.2f;
	private static readonly Transform[] rings = new Transform[2], flashes = new Transform[2], points = new Transform[2];
	private static readonly SpriteRenderer[] ringR = new SpriteRenderer[2], flashR = new SpriteRenderer[2];
	private static readonly float[] flashAt = { -10f, -10f };
	private static readonly int[] ringFrame = { -10, -10 };
	private static Sprite ringSprite;

	// 0 the left (off) hand, 1 the right (main)
	private static int I(Hand h) => h == Hand.Main ? 1 : 0;

	/// <summary>The fingertip for touching: the drawn index tip without the hold-back it is drawn with; false while it
	/// is far from its controller (the body not placed).</summary>
	public static bool Tip(Hand h, out Vector3 tip)
	{
		tip = Steady(h) - applied[I(h)];
		VRRig rig = VRRig.I;
		Transform c = rig == null ? null : (h == Hand.Main ? rig.MainHand : rig.OffHand);
		return c != null && (tip - c.position).sqrMagnitude < 0.25f * 0.25f * VRRig.S * VRRig.S;
	}

	// where the drawn fingertip is, or will be once it points (the hand holds something, or never points here: as drawn)
	private static Vector3 Steady(Hand h)
	{
		VRRig rig = VRRig.I;
		Transform c = rig == null ? null : (h == Hand.Main ? rig.MainHand : rig.OffHand);
		return Plugin.PointNearTouch.Value && c != null && FullBody.PointingTip(c.position, out Vector3 tip) ? tip : FingerPoint.Of(h);
	}

	/// <summary>For the touch records: how far the drawn fingertip is from where it is once it points (real metres; 0 while it does).</summary>
	public static float PoseGap(Hand h) => (Steady(h) - FingerPoint.Of(h)).magnitude / Mathf.Max(1e-4f, VRRig.S);

	/// <summary>How far the hand's drawn finger is held back now (world): the test rig's fingertip.</summary>
	internal static Vector3 HeldBack(Hand h) => applied[I(h)];

	/// <summary>This frame: hold the hand's drawn finger back by this (world).</summary>
	public static void Want(Hand h, Vector3 back)
	{
		int i = I(h);
		if (wantFrame[i] != Time.frameCount || back.sqrMagnitude > want[i].sqrMagnitude)
		{
			want[i] = back;
		}
		wantFrame[i] = Time.frameCount;
	}

	private static readonly int[] holdFrame = { -10, -10 };
	private static readonly Vector3[] hold = new Vector3[2];

	/// <summary>This frame: the hand is drawn that far beside its place (world), at once: it holds something that can't follow it.</summary>
	public static void Hold(Hand h, Vector3 by)
	{
		hold[I(h)] = by;
		holdFrame[I(h)] = Time.frameCount;
	}

	/// <summary>Where the hand's fingertip (Tip) is to a touch surface: how far outside its outline (0: over it) and how high above
	/// it, real metres. Near it, the hand points.</summary>
	public static void Near(Hand h, float beside, float off)
	{
		int i = I(h);
		float more = Time.unscaledTime - nearAt[i] <= NearHold ? NearMore : 0f;
		if (beside <= more && off < 0.12f + more && off > -0.1f - more)
		{
			nearAt[i] = Time.unscaledTime;
		}
	}

	/// <summary>Fingers.cs: the hand on that controller (0 left, 1 right) points.</summary>
	public static bool Pointing(int controller)
	{
		int i = controller == 1 ? 1 : 0;
		// (Hand.Main is the right controller)
		return Plugin.PointNearTouch.Value && Time.unscaledTime - nearAt[i] <= NearHold;
	}

	/// <summary>FullBody.HandTarget: the hold-back for the drawn hand on that side, eased.</summary>
	public static Vector3 Push(bool left)
	{
		int i = left ? 0 : 1;
		if (Time.frameCount - holdFrame[i] <= 1)
		{
			return applied[i] = hold[i];
		}
		Vector3 to = Time.frameCount - wantFrame[i] <= 1 ? want[i] : Vector3.zero;
		applied[i] = Vector3.Lerp(applied[i], to, 1f - Mathf.Exp(-30f * Time.unscaledDeltaTime));
		if (applied[i].sqrMagnitude < 1e-8f && to == Vector3.zero)
		{
			applied[i] = Vector3.zero;
		}
		return applied[i];
	}

	/// <summary>The hand's fingertip (as drawn) in the controller's axes and the plain [UI] FingerTip estimate, for
	/// the touch records.</summary>
	public static string Where(Hand h, Vector3 tip)
	{
		VRRig rig = VRRig.I;
		Transform aim = h == Hand.Main ? rig.MainAim : rig.OffAim;
		return "fingertip " + aim.InverseTransformPoint(tip).ToString("F3") + " m from the controller (estimate " + Plugin.Vec(Plugin.FingerTip.Value).ToString("F3")
			+ "), " + Fingers.PoseOf(h == Hand.Off ? 0 : 1) + ", " + FullBody.TipGap(h == Hand.Off, FingerPoint.Of(h));
	}

	// ---- the look: a ring where the fingertip will land, a flash at contact, ticks ----

	/// <summary>The approach ring at the point under the fingertip, `above` metres away (real), on a surface facing
	/// `normal` (towards you).</summary>
	public static void Ring(Hand h, Vector3 at, Vector3 normal, float above)
	{
		int i = I(h);
		if (rings[i] == null || rings[i].WasCollected)
		{
			rings[i] = MakeSprite("VR_TouchRing", Hollow(), out ringR[i], 3110);
		}
		ringFrame[i] = Time.frameCount;
		float s = VRRig.S;
		float k = Mathf.Clamp01(above / 0.02f);
		float d = (0.006f + 0.014f * k) * s;
		rings[i].gameObject.SetActive(true);
		rings[i].SetPositionAndRotation(at + normal * 0.0008f * s, Quaternion.LookRotation(-normal));
		rings[i].localScale = new Vector3(d / 1.28f, d / 1.28f, 1f);
		ringR[i].color = UiLook.Faded(UiLook.GoldLight, 0.95f - 0.5f * k);
	}

	/// <summary>Contact: a tick and a short flash.</summary>
	public static void Contact(Hand h, Vector3 at, Vector3 normal)
	{
		int i = I(h);
		if (flashes[i] == null || flashes[i].WasCollected)
		{
			flashes[i] = MakeSprite("VR_TouchFlash", Shapes.Circle, out flashR[i], 3111);
		}
		flashes[i].SetPositionAndRotation(at + normal * 0.001f * VRRig.S, Quaternion.LookRotation(-normal));
		flashAt[i] = Time.unscaledTime;
		if (Plugin.Haptics.Value)
		{
			Controls.Haptic(h, 0.18f, 0.012f);
		}
	}

	/// <summary>A tap fired: a second, stronger tick.</summary>
	public static void Fired(Hand h)
	{
		if (Plugin.Haptics.Value)
		{
			Controls.Haptic(h, 0.4f, 0.025f);
		}
	}

	/// <summary>Each frame (VrHost, after the surfaces): rings not asked for this frame go, flashes fade, the touch point dots.</summary>
	public static void Tick()
	{
		for (int i = 0; i < 2; i++)
		{
			if (rings[i] != null && !rings[i].WasCollected && ringFrame[i] != Time.frameCount && rings[i].gameObject.activeSelf)
			{
				rings[i].gameObject.SetActive(false);
			}
			if (flashes[i] != null && !flashes[i].WasCollected)
			{
				float e = (Time.unscaledTime - flashAt[i]) / 0.25f;
				bool on = e < 1f;
				if (flashes[i].gameObject.activeSelf != on)
				{
					flashes[i].gameObject.SetActive(on);
				}
				if (on)
				{
					float d = (0.008f + 0.012f * e) * VRRig.S;
					flashes[i].localScale = new Vector3(d / 1.28f, d / 1.28f, 1f);
					flashR[i].color = UiLook.Faded(UiLook.GoldLine, 0.8f * (1f - e));
				}
			}
			PointDot(i);
		}
	}

	// [Hands] ShowTouchPoint: a bright dot at the exact point used for touch, on both hands
	private static void PointDot(int i)
	{
		bool on = Plugin.ShowTouchPoint.Value && VRRig.Ready && VRRig.I != null;
		if (!on)
		{
			if (points[i] != null && !points[i].WasCollected && points[i].gameObject.activeSelf)
			{
				points[i].gameObject.SetActive(false);
			}
			return;
		}
		if (points[i] == null || points[i].WasCollected)
		{
			points[i] = MakeSprite("VR_TouchPoint", Shapes.Circle, out SpriteRenderer r, 3120);
			r.color = new Color(1f, 0.2f, 0.9f, 1f);
		}
		Hand h = i == 0 ? Hand.Off : Hand.Main;
		Vector3 p = Steady(h);
		points[i].gameObject.SetActive(true);
		Transform head = VRRig.I.Head;
		points[i].SetPositionAndRotation(p, Quaternion.LookRotation(p - head.position));
		float d = 0.004f * VRRig.S;
		points[i].localScale = new Vector3(d / 1.28f, d / 1.28f, 1f);
	}

	private static Transform MakeSprite(string name, Sprite sprite, out SpriteRenderer r, int queue)
	{
		GameObject g = new GameObject(name);
		g.layer = UiPass.Layer;
		KeepOnReset.Keep(g);
		r = g.AddComponent<SpriteRenderer>();
		r.sprite = sprite;
		Material m = UiLook.OnTopMaterial(queue, Color.white);
		if (m != null)
		{
			r.sharedMaterial = m;
		}
		g.SetActive(false);
		return g.transform;
	}

	/// <summary>The thin ring's sprite (1.28 units across), shared.</summary>
	public static Sprite RingSprite => Hollow();

	// a thin ring (Shapes.Circle's size: 1.28 units across)
	private static Sprite Hollow() => ringSprite ??= Shapes.Make(128, (u, v) => 5f - Mathf.Abs(new Vector2(u - 0.5f, v - 0.5f).magnitude * 128f - 56f));
}
