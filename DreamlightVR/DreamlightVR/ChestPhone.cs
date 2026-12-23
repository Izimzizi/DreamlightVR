using System;
using Mdl.Avatar;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The phone at your chest (watch50; [UI] ChestPhone): our own copy of the game's phone model hangs in front of the
// drawn body's chest, upright, its back outward and its screen toward you. Grip it with either free hand near it and it
// is in that hand, held as a phone is (its back in the palm, the fingers round its far long edge, the thumb along the
// near one); let go and it glides back to the chest. Its screen shows the watch's pages (Watch.Screens.cs), touched with
// the other hand's index finger while it is in a hand; a camera icon on it opens the game's camera (CameraTick).
//
// The screen is the model's own: acc_Shanks_Phone (the phone tool's mesh, 132 vertices) carries the lit screen in its
// texture acc_phone_df on its +y face (16 of its vertices, flat at y = 15.8 mm, UVs linear in x and z: u = 0.7739 -
// 4.3183 x, v = 0.4055 - 4.3190 z). The screen's glass (the black-edged rectangle in the texture, x 285..507, y 102..506
// px of 512) is x -50.5..50.3 mm, z -91.5..91.6 mm: 100.8 x 183.1 mm, corners 4.1 mm round, its top the -z end (the
// front camera's dot, at x 39.0 mm, z -87.9 mm). The body is 104 x 16.8 x 187 mm, its back at y = -1 mm. Measured on
// the exported model (.decomp/tools/phone, dist/ui-rework/phone-screen-watch50.png). watch49 guessed the side facing
// your head as the screen: the game holds the phone with its back toward you, so the pages were on its back.
internal static class ChestPhone
{
	private enum State { Chest, Held, Back }

	// the screen's glass and the body, mesh space (m)
	private const float GlassCx = -0.0001f, GlassCz = 0.0001f, GlassW = 0.1008f, GlassH = 0.1831f, GlassY = 0.0158f, Corner = 0.0041f;
	private const float BodyW = 0.104f, BodyT = 0.0168f, BodyH = 0.187f, BackY = -0.001f;
	private const string MeasuredMesh = "acc_Shanks_Phone";

	private static State state = State.Chest;
	private static Hand holder = Hand.Off;
	private static Transform root, screen;
	private static MeshRenderer modelR;
	private static float meshScale = 1f, glassW = GlassW, glassH = GlassH, glassY = GlassY, backY = BackY;
	private static Vector3 glassC = new Vector3(GlassCx, GlassY, GlassCz);
	private static bool shown, logged;
	private static float findAt;
	private static string modelInfo = "";

	// the chest's front, measured on the drawn body (FullBody.ChestFront) only when the body is built again, the
	// phone's size, height or sideways place or the body's scale changes, taken in an upright pose (a measure due while
	// you lean or crouch waits for upright; the very first is taken at once and again when you are upright). Up to
	// watch53 it was measured again whenever the live torso length changed by a fraction of a millimetre (388 times in
	// one session: a bake of the body's meshes each time, frame peaks up to 8 ms, the phone moving up to 1 cm).
	private static float front;
	private static bool frontMeasured, frontHave, frontUpright, frontWaitLogged;
	private static int frontBuilds;
	private static float frontMesh, frontHeight, frontSide, frontS;
	// the most the torso's line (bottom of the spine to the collarbones) may lean from upright for a measure (degrees)
	private const float UprightTilt = 10f;

	private static Vector3 backFrom;
	private static Quaternion backRot;
	private static float backStart;

	/// <summary>The phone is drawn now (at the chest or in a hand).</summary>
	internal static bool Shows => shown;

	/// <summary>The phone is in a hand.</summary>
	internal static bool Held => state == State.Held && shown;

	internal static bool HeldBy(Hand h) => Held && holder == h;

	/// <summary>The hand that touches its screen: the one not holding it.</summary>
	internal static Hand FingerHand => holder == Hand.Main ? Hand.Off : Hand.Main;

	/// <summary>Its screen (forward into the glass, up its top, 0.8 mm out from the glass) and its half size (world);
	/// null while it isn't drawn.</summary>
	internal static Transform Screen(out float halfW, out float halfH)
	{
		halfW = glassW * meshScale * 0.5f;
		halfH = glassH * meshScale * 0.5f;
		return shown && screen != null && !screen.WasCollected ? screen : null;
	}

	/// <summary>PhoneCamera: a lens of the phone (world): the back camera (the model's camera bump, the phone's back
	/// top corner, measured offline on acc_Shanks_Phone: x -1.5 to -4.0, z -5.8 to -8.3 cm) or the front one (the
	/// glass's top middle, 0.75 cm in), its outward direction, the phone's top and its side (mesh +x).</summary>
	internal static bool Lens(bool front, out Vector3 pos, out Vector3 dir, out Vector3 top, out Vector3 side)
	{
		pos = dir = top = side = default;
		if (!shown || root == null || root.WasCollected)
		{
			return false;
		}
		pos = root.TransformPoint(front ? new Vector3(GlassCx, glassY + 0.0005f, -glassH * 0.5f + 0.0075f) : new Vector3(-0.0278f, backY - 0.0005f, -0.0704f));
		dir = root.rotation * (front ? Vector3.up : Vector3.down);
		top = root.rotation * Vector3.back;
		side = root.rotation * Vector3.right;
		return true;
	}

	/// <summary>PhoneCamera: the hand holding it.</summary>
	internal static Hand Holder => holder;

	/// <summary>The screen's corner radius as a share of its width.</summary>
	internal static float CornerShare => Corner / GlassW;

	public static void Tick()
	{
		try
		{
			Step();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Phone: " + ex);
			state = State.Chest;
			Show(false);
		}
		PhoneCamera.Tick();
	}

	private static void Step()
	{
		CameraTick();
		VRRig rig = VRRig.I;
		bool on = Plugin.ChestPhone.Value && VRRig.Ready && rig != null && rig.TrackingValid && Game.InWorld && !MenuTheater.Active && Game.FirstPerson
			&& (!InPhotoMenu || PhoneCamera.Busy) && FullBody.Chest(out _, out _, out _);
		if (!on)
		{
			if (state == State.Held && shown)
			{
				Plugin.L.LogInfo("Phone: released (" + (!Plugin.ChestPhone.Value ? "switched off" : InPhotoMenu ? "the game's camera is open" : "not in play") + "), back to the chest");
			}
			state = State.Chest;
			Show(false);
			return;
		}
		if (!Make())
		{
			Show(false);
			return;
		}
		Show(true);
		switch (state)
		{
		case State.Chest:
		case State.Back:
			foreach (Hand h in new[] { Hand.Main, Hand.Off })
			{
				if (Controls.Pressed(h, Btn.Grip) && OwnsHand(h))
				{
					holder = h;
					state = State.Held;
					Controls.Haptic(h, 0.35f, 0.04f);
					Plugin.L.LogInfo("Phone: grabbed with your " + (h == Hand.Off ? "left" : "right") + " hand, " + (Reach(h) / VRRig.S * 100f).ToString("F1") + " cm from it");
					break;
				}
			}
			break;
		case State.Held:
			if (!Controls.Held(holder, Btn.Grip))
			{
				Plugin.L.LogInfo("Phone: released from your " + (holder == Hand.Off ? "left" : "right") + " hand, back to the chest");
				state = State.Back;
				backStart = Time.unscaledTime;
				backFrom = root.position;
				backRot = root.rotation;
			}
			break;
		}
		Refused(rig);
	}

	// ---- taking it ----

	/// <summary>That hand's grip belongs to the phone: it holds it, or it is a free hand near it hanging at the chest
	/// (and nearer to it than to the floating tool or the tablet's spot).</summary>
	internal static bool OwnsHand(Hand h)
	{
		if (!shown)
		{
			return false;
		}
		if (state == State.Held)
		{
			return holder == h;
		}
		float d = Reach(h);
		if (d > 0.05f * VRRig.S || !Free(h))
		{
			return false;
		}
		if (HeldItem.FloatTakes(h, out float tool) && tool < d)
		{
			return false;
		}
		return !(h == Hand.Off && Tablet.SpotNearer(d));
	}

	private static bool Free(Hand h)
	{
		if (Backpack.OwnsHand(h) || Backpack.HandHolds(h) || ToolRing.WheelOpen || SettingsMenu.Open || HeldItem.HandHoldsTool(h))
		{
			return false;
		}
		return !(h == Hand.Off && Tablet.Held);
	}

	// the hand's grip point from the phone's body (0 inside it), world
	private static float Reach(Hand h)
	{
		if (root == null || root.WasCollected)
		{
			return float.MaxValue;
		}
		HeldItem.GripPoseOn(h == Hand.Off, out Vector3 g, out _);
		Vector3 l = root.InverseTransformPoint(g);
		Vector3 c = new Vector3(Mathf.Clamp(l.x, -BodyW * 0.5f, BodyW * 0.5f), Mathf.Clamp(l.y, backY, backY + BodyT), Mathf.Clamp(l.z, -BodyH * 0.5f, BodyH * 0.5f));
		return (l - c).magnitude * meshScale;
	}

	// ---- placing it (VRRig, before the fingers and after the body's pose) ----

	/// <summary>VRRig.BeforeRender, before Fingers: the held phone in the hand where it is now (the fingers close on it
	/// in this pose).</summary>
	internal static void BeforeFingers()
	{
		if (Held && root != null && !root.WasCollected)
		{
			try
			{
				InHand();
			}
			catch (Exception ex)
			{
				Plugin.L.LogWarning("Phone: in the hand: " + ex.Message);
			}
		}
	}

	/// <summary>VRRig.BeforeRender, after the drawn body is posed and before Watch.AfterPose: at the chest (or gliding
	/// back to it), or in the hand again.</summary>
	internal static void AfterPose()
	{
		if (!shown || root == null || root.WasCollected)
		{
			PhoneCamera.AfterPose();
			return;
		}
		try
		{
			if (state == State.Held)
			{
				InHand();
			}
			else if (ChestPose(out Vector3 p, out Quaternion r))
			{
				AtChest(p, r);
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Phone: placing: " + ex.Message);
		}
		PhoneCamera.AfterPose();
	}

	private static void AtChest(Vector3 p, Quaternion r)
	{
		if (state == State.Back)
		{
			float e = Mathf.Clamp01((Time.unscaledTime - backStart) / 0.18f);
			p = Vector3.Lerp(backFrom, p, e * e);
			r = Quaternion.Slerp(backRot, r, e);
			if (e >= 1f)
			{
				state = State.Chest;
			}
		}
		root.SetPositionAndRotation(p, r);
		PlaceScreen();
	}

	// upright in front of the chest: its top up the torso, its back outward (screen toward you), the screen's face
	// [UI] PhoneForward cm clear of the chest's front; [UI] PhoneHeight / Sideways / Tilt
	private static bool ChestPose(out Vector3 pos, out Quaternion rot)
	{
		pos = Vector3.zero;
		rot = Quaternion.identity;
		if (!FullBody.Chest(out Vector3 at, out Quaternion frame, out float len))
		{
			return false;
		}
		float s = VRRig.S;
		// its middle a third of the torso's length under the collarbones
		float down = 0.33f * len - Plugin.PhoneHeight.Value * 0.01f * s;
		float halfH = BodyH * meshScale * 0.5f, halfW = BodyW * meshScale * 0.5f;
		float tilt = Vector3.Angle(frame * Vector3.up, Vector3.up);
		bool upright = tilt <= UprightTilt;
		string why = !frontHave ? "the first measure"
			: FullBody.Builds != frontBuilds ? "the body was built again"
			: Mathf.Abs(meshScale - frontMesh) > 1e-4f ? "the phone's size changed"
			: Plugin.PhoneHeight.Value != frontHeight ? "the phone's height changed"
			: Plugin.PhoneSideways.Value != frontSide ? "the phone's sideways place changed"
			: Mathf.Abs(s - frontS) > 0.02f * frontS ? "the body's scale changed"
			: !frontUpright && upright ? "upright now (the last measure was taken bent)"
			: null;
		if (why != null && !upright && frontHave)
		{
			// due, but bent: the last measure is kept until you are upright
			if (!frontWaitLogged)
			{
				frontWaitLogged = true;
				Plugin.L.LogInfo("Phone: the chest's front to be measured again (" + why + "), waiting for an upright pose (the torso " + tilt.ToString("F0") + " degrees from upright)");
			}
			why = null;
		}
		if (why != null)
		{
			frontHave = true;
			frontUpright = upright;
			frontWaitLogged = false;
			frontBuilds = FullBody.Builds;
			frontMesh = meshScale;
			frontHeight = Plugin.PhoneHeight.Value;
			frontSide = Plugin.PhoneSideways.Value;
			frontS = s;
			frontMeasured = FullBody.ChestFront(down, halfW + 0.02f * s, halfH, out front, out string what);
			if (!frontMeasured)
			{
				// not measured: a tenth of the torso's length (said so in the log)
				front = 0.1f * len;
			}
			Plugin.L.LogInfo("Phone: on the chest (" + why + (upright ? "" : "; not upright, the torso " + tilt.ToString("F0") + " degrees from upright: measured again when upright") + "), its middle "
				+ (down / s * 100f).ToString("F1") + " cm under the collarbones (torso " + (len / s * 100f).ToString("F0") + " cm), the chest's front "
				+ (front / s * 100f).ToString("F1") + " cm out from the torso's line (" + (frontMeasured ? "measured: " + what : "NOT measured (" + what + "): a tenth of the torso taken") + "), the screen's face "
				+ Plugin.PhoneForward.Value.ToString("F1") + " cm clear of it, the phone " + (BodyT * meshScale / s * 100f).ToString("F1") + " cm thick");
		}
		Vector3 right = frame * Vector3.right, up = frame * Vector3.up, fwd = frame * Vector3.forward;
		// mesh z (its bottom) down the torso, mesh y (its screen) toward the body; tipped round the body's right
		rot = frame * Quaternion.AngleAxis(Plugin.PhoneTilt.Value, Vector3.right) * Quaternion.LookRotation(Vector3.down, Vector3.back);
		Vector3 face = at - up * down + right * (Plugin.PhoneSideways.Value * 0.01f * s) + fwd * (front + Mathf.Max(0f, Plugin.PhoneForward.Value) * 0.01f * s);
		pos = face - rot * (new Vector3(GlassCx, glassY, GlassCz) * meshScale);
		return true;
	}

	// In the hand, rigid (watch51): a phone cradled as people hold one, proven offline on the character's own hand
	// before it was built (.decomp/avatar export, the mod's finger code replayed; dist/ui-rework/phone-hold-watch51-
	// left/right.png): its back on the pads of the fingers, which lie behind it and hook their tips round the far long
	// edge; the near long edge against the base of the thumb, the thumb up along it; the little finger 1 cm over its
	// bottom end; its long side 17 degrees off the knuckle line toward the fingertips (parallel to where the fingers
	// bend). The screen faces the palm's way, as in watch50 (toward you when you look at your hand). The numbers are in
	// the left hand's grip frame (HeldItem.GripPoseOn: +y toward the thumb, +z the knuckles, +x the palm), the phone's
	// mesh origin, cm at a hand 12.3 cm from wrist to knuckles (yours, log "Hand grip of"); the right hand is the mirror
	// image. Then the sliders.
	private static readonly Quaternion HoldRot = new Quaternion(0.56841f, 0.56841f, -0.42060f, 0.42060f);
	private static readonly Vector3 HoldPos = new Vector3(-1.500f, 0.070f, 5.129f);
	private const float HoldHand = 0.123f;

	private static void InHand()
	{
		bool left = holder == Hand.Off;
		HeldItem.GripPoseOn(left, out Vector3 g, out Quaternion w);
		float pal = left ? 1f : -1f, s = VRRig.S;
		Quaternion q = left ? HoldRot : new Quaternion(HoldRot.x, -HoldRot.y, -HoldRot.z, HoldRot.w);
		Vector3 p = new Vector3(HoldPos.x * pal, HoldPos.y, HoldPos.z) * (0.01f * HandScale(left));
		Quaternion local = q * Quaternion.AngleAxis(-Plugin.PhoneGripTip.Value, Vector3.right)
			* Quaternion.AngleAxis(pal * Plugin.PhoneGripLong.Value, Vector3.forward)
			* Quaternion.AngleAxis(pal * Plugin.PhoneGripFace.Value, Vector3.up);
		Vector3 off = new Vector3(pal * Plugin.PhoneGripPalm.Value, Plugin.PhoneGripUp.Value, Plugin.PhoneGripAlong.Value) * (0.01f * s);
		root.SetPositionAndRotation(g + w * (p + off), w * local);
		PlaceScreen();
	}

	// the drawn hand's size against the one the hold was fitted to: its knuckles from the wrist (HeldItem.Grip: the grip
	// point is 0.7 of that along and 0.35 toward the palm, so |G| = 0.7826 of it), in the world
	private static float HandScale(bool left)
	{
		Transform bone = HeldItem.BoneOn(left);
		HeldItem.GripFrame gf = bone != null ? HeldItem.Grip(bone) : null;
		if (gf == null || !gf.Ok)
		{
			return 1f;
		}
		float l = gf.G.magnitude / 0.7826f * Mathf.Abs(bone.lossyScale.x);
		return l > 0.03f && l < 0.5f ? l / HoldHand : 1f;
	}

	/// <summary>Fingers' record: the drawn hand's knuckles from the wrist (m) and its scale against the fitted one.</summary>
	internal static string HandSize(bool left) => (HandScale(left) * HoldHand).ToString("F3") + " m (x" + HandScale(left).ToString("F2") + " of the fitted hand)";

	// the screen's spot: on the glass's middle, 0.8 mm out (0.1 mm flickered in depth, watch44), looking into it,
	// its up the phone's top (-z)
	private static void PlaceScreen()
	{
		Vector3 c = root.TransformPoint(glassC + Vector3.up * (0.0008f * VRRig.S / Mathf.Max(1e-5f, meshScale)));
		screen.SetPositionAndRotation(c, root.rotation * Quaternion.LookRotation(Vector3.down, Vector3.back));
	}

	/// <summary>Fingers: the held phone's front (screen) and back faces for the hand on that bone, in the game bone's
	/// space (as the tablet's, Tablet.FingerGrip); false when it isn't in that hand.</summary>
	internal static bool FingerGrip(Transform bone, out Vector3 frontAt, out Vector3 frontOut, out Vector3 backAt, out Vector3 backOut)
	{
		frontAt = frontOut = backAt = backOut = Vector3.zero;
		if (!Held || root == null || root.WasCollected || bone == null || HeldItem.OnLeftController(bone) != (holder == Hand.Off) || !Tablet.ToBone(bone, out Matrix4x4 m))
		{
			return false;
		}
		frontAt = m.MultiplyPoint3x4(root.TransformPoint(new Vector3(0f, glassY, 0f)));
		backAt = m.MultiplyPoint3x4(root.TransformPoint(new Vector3(0f, backY, 0f)));
		frontOut = m.MultiplyVector(root.up).normalized;
		backOut = m.MultiplyVector(-root.up).normalized;
		return true;
	}

	/// <summary>Fingers' record: a point of the game's bone (world) where it is drawn, from the phone's surface (cm, +
	/// outside its body) and where on it.</summary>
	internal static string FromSurface(Transform bone, Vector3 world)
	{
		if (root == null || root.WasCollected || !Tablet.ToBone(bone, out Matrix4x4 m))
		{
			return "-";
		}
		Vector3 l = root.InverseTransformPoint(m.inverse.MultiplyPoint3x4(world));
		Vector3 c = new Vector3(Mathf.Clamp(l.x, -BodyW * 0.5f, BodyW * 0.5f), Mathf.Clamp(l.y, backY, backY + BodyT), Mathf.Clamp(l.z, -BodyH * 0.5f, BodyH * 0.5f));
		bool inside = c == l;
		float d = inside ? -Mathf.Min(Mathf.Min(l.y - backY, backY + BodyT - l.y), Mathf.Min(BodyW * 0.5f - Mathf.Abs(l.x), BodyH * 0.5f - Mathf.Abs(l.z))) : (l - c).magnitude;
		string side = l.y >= backY + BodyT ? "over the screen" : l.y <= backY ? "behind the back" : Mathf.Abs(l.x) >= BodyW * 0.5f ? "at a long edge" : "at an end";
		// (watch52) where exactly, in the phone model's own frame (cm: x across, y out of the screen, z along it with
		// its top at -z), and whether it is over the glass itself
		bool overGlass = l.y >= glassY && Mathf.Abs(l.x - glassC.x) < glassW * 0.5f && Mathf.Abs(l.z - glassC.z) < glassH * 0.5f;
		float k = meshScale / VRRig.S * 100f;
		return (d * k).ToString("F1") + " cm (" + side + (overGlass ? ", OVER THE GLASS" : "") + ", at " + (l.x * k).ToString("F1") + ", " + (l.y * k).ToString("F1") + ", " + (l.z * k).ToString("F1") + ")";
	}

	/// <summary>Fingers' record: the palm (the fist's middle) from the phone's back (cm, + away from it).</summary>
	internal static string PalmToBack(Transform bone, Vector3 world)
	{
		if (root == null || root.WasCollected || !Tablet.ToBone(bone, out Matrix4x4 m))
		{
			return "-";
		}
		Vector3 l = root.InverseTransformPoint(m.inverse.MultiplyPoint3x4(world));
		return ((backY - l.y) * meshScale / VRRig.S * 100f).ToString("F1") + " cm";
	}

	// ---- the model ----

	// our copy of the phone tool's mesh with its own materials (as the tool ring copies the tools)
	private static bool Make()
	{
		if (root != null && !root.WasCollected && modelR != null && !modelR.WasCollected)
		{
			Scale();
			return true;
		}
		if (Time.unscaledTime < findAt)
		{
			return false;
		}
		findAt = Time.unscaledTime + 2f;
		Toolbox box = Game.LocalPlayer?.Toolbox;
		Tool tool = null;
		try
		{
			if (box != null && box.toolsByType.ContainsKey(Toolbox.ToolType.CameraTool))
			{
				tool = box.toolsByType[Toolbox.ToolType.CameraTool];
			}
		}
		catch
		{
		}
		if (tool == null)
		{
			if (!logged)
			{
				logged = true;
				Plugin.L.LogInfo("Phone: model: the phone tool isn't loaded yet (" + (box == null ? "no toolbox" : "not in the toolbox") + "), trying again");
			}
			return false;
		}
		MeshFilter pick = null;
		MeshRenderer pickR = null;
		foreach (MeshRenderer mr in tool.GetComponentsInChildren<MeshRenderer>(true))
		{
			MeshFilter mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
			if (mf == null || mf.sharedMesh == null || mf.sharedMesh.name.StartsWith("vfx", StringComparison.OrdinalIgnoreCase) || mr.name.StartsWith("vfx", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			if (pick == null || mf.sharedMesh.name == MeasuredMesh || (pick.sharedMesh.name != MeasuredMesh && mf.sharedMesh.vertexCount > pick.sharedMesh.vertexCount))
			{
				pick = mf;
				pickR = mr;
			}
		}
		if (pick == null)
		{
			Plugin.L.LogWarning("Phone: model: the phone tool has no mesh of its own to copy");
			findAt = Time.unscaledTime + 30f;
			return false;
		}
		Mesh mesh = pick.sharedMesh;
		GameObject go = new GameObject("VR_ChestPhone");
		KeepOnReset.Keep(go);
		root = go.transform;
		GameObject mg = new GameObject("Model");
		mg.transform.SetParent(root, false);
		mg.AddComponent<MeshFilter>().sharedMesh = mesh;
		modelR = mg.AddComponent<MeshRenderer>();
		modelR.sharedMaterials = pickR.sharedMaterials;
		modelR.shadowCastingMode = ShadowCastingMode.Off;
		modelR.receiveShadows = false;
		screen = new GameObject("VR_ChestPhoneScreen").transform;
		KeepOnReset.Keep(screen.gameObject);
		string source;
		if (mesh.name == MeasuredMesh)
		{
			glassW = GlassW;
			glassH = GlassH;
			glassY = GlassY;
			backY = BackY;
			glassC = new Vector3(GlassCx, GlassY, GlassCz);
			source = "the model's lit-screen texture region (measured offline on " + MeasuredMesh + ")";
		}
		else
		{
			// another phone model: the measured one's screen, in the same share of this one's box
			Bounds b = mesh.bounds;
			glassW = b.size.x * GlassW / BodyW;
			glassH = b.size.z * GlassH / BodyH;
			glassY = b.max.y;
			backY = b.min.y;
			glassC = new Vector3(b.center.x, glassY, b.center.z);
			source = "NOT the measured model: " + MeasuredMesh + "'s screen in the same share of this one's box";
		}
		Scale();
		string mats = "";
		foreach (Material mt in pickR.sharedMaterials)
		{
			mats += (mats.Length > 0 ? ", " : "") + (mt != null ? mt.name + " (" + (mt.shader != null ? mt.shader.name : "?") + ")" : "none");
		}
		modelInfo = mesh.name;
		Plugin.L.LogInfo("Phone: model " + mesh.name + " from the phone tool (" + mesh.vertexCount + " vertices, materials " + mats + "), drawn x" + meshScale.ToString("F3")
			+ ": " + Cm(BodyW) + " x " + Cm(BodyH) + " x " + Cm(BodyT) + " cm");
		Plugin.L.LogInfo("Phone: screen " + Cm(glassW) + " x " + Cm(glassH) + " cm, corners " + Cm(Corner) + " cm round, its middle (" + (glassC.x * 1000f).ToString("F1") + ", "
			+ (glassC.y * 1000f).ToString("F1") + ", " + (glassC.z * 1000f).ToString("F1") + ") mm in the mesh, facing its +y, its top the -z end; from " + source);
		return true;
	}

	private static string Cm(float meshMetres) => (meshMetres * meshScale / VRRig.S * 100f).ToString("F1");

	// the size the character's hand holds the game's phone at (its hand bone's scale), times [UI] PhoneSize
	private static void Scale()
	{
		Transform hb = HeldItem.LeftHandBone;
		float hand = hb != null && !hb.WasCollected ? Mathf.Abs(hb.lossyScale.x) : 1f;
		if (hand < 0.1f || hand > 10f)
		{
			hand = 1f;
		}
		float k = hand * Mathf.Clamp(Plugin.PhoneSize.Value, 0.5f, 2f);
		if (Mathf.Abs(k - meshScale) > 1e-4f)
		{
			meshScale = k;
			if (root != null && !root.WasCollected)
			{
				root.localScale = new Vector3(k, k, k);
			}
		}
	}

	private static void Show(bool on)
	{
		shown = on && root != null && !root.WasCollected;
		if (root != null && !root.WasCollected && root.gameObject.activeSelf != shown)
		{
			root.gameObject.SetActive(shown);
		}
	}

	// ---- touches it doesn't take ----

	private static float refusedAt;

	// a fingertip on its glass while it hangs at the chest, or the holding hand's own finger: said in the log
	private static void Refused(VRRig rig)
	{
		if (Time.unscaledTime < refusedAt || screen == null)
		{
			return;
		}
		Screen(out float hw, out float hh);
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			if (state == State.Held && h != holder)
			{
				continue;
			}
			if (!TouchStop.Tip(h, out Vector3 tip))
			{
				continue;
			}
			Vector3 rel = tip - screen.position;
			float off = Vector3.Dot(rel, -screen.forward);
			if (off > 0.01f * VRRig.S || off < -0.01f * VRRig.S || Mathf.Abs(Vector3.Dot(rel, screen.right)) > hw || Mathf.Abs(Vector3.Dot(rel, screen.up)) > hh)
			{
				continue;
			}
			refusedAt = Time.unscaledTime + 3f;
			Plugin.L.LogInfo("Phone touch: refused (" + (state == State.Held ? "the finger of the hand holding it" : "it hangs at the chest: take it in a hand to use it") + ", the "
				+ (h == Hand.Off ? "left" : "right") + " index " + (off / VRRig.S * 100f).ToString("F1") + " cm over the glass)");
			return;
		}
	}

	// ---- the camera ----

	private enum Cam { Idle, Equipping, Using, Open }
	private static Cam cam;
	private static float camAt;
	private static Toolbox.ToolType camPrev;
	private static bool photoWas;

	private static bool InPhotoMenu
	{
		get
		{
			try
			{
				return BaseUiRoot.Instance != null && BaseUiRoot.Instance.IsInPhotoMenu;
			}
			catch
			{
				return false;
			}
		}
	}

	/// <summary>The camera icon on its screen (Watch.CameraTap): the game's camera as its phone tool opens it: the phone
	/// tool equipped (Toolbox.EquippedToolType, the game's own equip), its use pressed once (ToolSwing.PressUse, as the
	/// button: Phone.UseTool then opens the photo menu), and when the camera closes the tool you had before equipped
	/// again.</summary>
	internal static void CameraIcon()
	{
		if (Plugin.PhoneCamera.Value && Held)
		{
			PhoneCamera.Open();
			return;
		}
		if (cam != Cam.Idle)
		{
			Plugin.L.LogInfo("Phone camera: icon tapped, the camera is already on its way (" + cam + ")");
			return;
		}
		Toolbox box = Game.LocalPlayer?.Toolbox;
		if (box == null)
		{
			Plugin.L.LogInfo("Phone camera: icon tapped, no toolbox");
			return;
		}
		camPrev = box.EquippedToolType;
		camAt = Time.unscaledTime;
		if (camPrev == Toolbox.ToolType.CameraTool)
		{
			Plugin.L.LogInfo("Phone camera: icon tapped, the phone tool is already out: its use pressed");
			ToolSwing.PressUse();
			cam = Cam.Using;
			return;
		}
		bool can = box.IsToolTypeEquippable(Toolbox.ToolType.CameraTool);
		Plugin.L.LogInfo("Phone camera: icon tapped, the tool out now " + camPrev + "; the phone tool " + (can ? "equipped" : "NOT equippable now (the game says), nothing done"));
		if (!can)
		{
			return;
		}
		box.EquippedToolType = Toolbox.ToolType.CameraTool;
		cam = Cam.Equipping;
	}

	private static void CameraTick()
	{
		bool photo = InPhotoMenu;
		if (photo != photoWas)
		{
			photoWas = photo;
			if (cam == Cam.Idle && !PhoneCamera.Busy)
			{
				Plugin.L.LogInfo("Phone camera: the game's camera " + (photo ? "opened (not from the icon): the chest phone hidden" : "closed: the chest phone back"));
			}
		}
		if (cam == Cam.Idle)
		{
			return;
		}
		Toolbox box = Game.LocalPlayer?.Toolbox;
		float t = Time.unscaledTime - camAt;
		if (box == null)
		{
			cam = Cam.Idle;
			return;
		}
		switch (cam)
		{
		case Cam.Equipping:
			if (box.EquippedToolType == Toolbox.ToolType.CameraTool && !box.IsChangingTool && box.EquippedTool != null)
			{
				Plugin.L.LogInfo("Phone camera: the phone tool is out after " + t.ToString("F2") + " s: its use pressed (as the button)");
				ToolSwing.PressUse();
				cam = Cam.Using;
				camAt = Time.unscaledTime;
			}
			else if (t > 4f)
			{
				Plugin.L.LogInfo("Phone camera: the phone tool not out after 4 s (equipped " + box.EquippedToolType + ", changing " + box.IsChangingTool + "): given up");
				Restore(box);
			}
			break;
		case Cam.Using:
			if (photo)
			{
				Plugin.L.LogInfo("Phone camera: the game's camera open after " + t.ToString("F2") + " s: the chest phone hidden");
				cam = Cam.Open;
			}
			else if (t > 5f)
			{
				Plugin.L.LogInfo("Phone camera: the game's camera didn't open within 5 s of the press (the tool in use: " + (box.EquippedTool != null && box.EquippedTool.IsUsingTool) + ")");
				Restore(box);
			}
			break;
		case Cam.Open:
			if (!photo)
			{
				Plugin.L.LogInfo("Phone camera: the game's camera closed");
				Restore(box);
			}
			break;
		}
	}

	private static void Restore(Toolbox box)
	{
		cam = Cam.Idle;
		if (camPrev == Toolbox.ToolType.CameraTool)
		{
			return;
		}
		try
		{
			box.EquippedToolType = camPrev;
			Plugin.L.LogInfo("Phone camera: the tool you had before (" + camPrev + ") equipped again (now " + box.EquippedToolType + ")");
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Phone camera: the tool you had before (" + camPrev + ") not equipped again: " + ex.Message);
		}
	}
}
