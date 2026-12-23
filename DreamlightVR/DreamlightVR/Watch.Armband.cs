using System;
using System.Collections.Generic;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The armband slate (watch41; the only arm display since watch43): the arm display as a small slate floating over the back of
// the left forearm instead of the watch. Everything the watch does is done on it (the same display, touch, pages,
// notes, pick-up list and timer, from its spot): only its body, its place and the drawing of its screen differ.
//
// Its place: on the forearm's line (elbow bone to hand bone of the drawn body, in the twist bone's space, where the
// watch is), [UI] ArmbandAlong cm more than 11 cm up from the wrist; out on the side the watch's face is on (its
// shape's outward way), turned [UI] ArmbandRound degrees round the arm; [UI] ArmbandLift cm clear of the outermost
// surface there. That surface is measured on the game's body baked as posed (FullBody.ArmReach: skin or cloth,
// whichever is outermost) each time the body is built (a character or an outfit), as a share of the forearm's length,
// so it fits the drawn arm's size. Long side along the arm; its top the side away from the thumb, as the watch's.
// Tipped along the arm to follow the forearm's taper under it (the surface measured at its two halves), then by
// [UI] ArmbandTilt, and turned on its face by [UI] ArmbandSpin, round its middle (each frame, in Place); [UI]
// WatchTwistFollow: how much of the forearm's twist it turns with. Size 12 x 6.5 x 0.8 cm ([UI] ArmbandSize scales
// it), screen 11 x 5.6 cm, no strap (watch43). The worn wrist item stays plain clothing (the game's own, not hidden).
//
// Its screen is always lit: the HUD's own energy bar along the top, lying as in the flat HUD (its icon at the left),
// and under it the pages (tracked quest or duty, effects, wallet) always shown on the screen, turned by sliding along
// the arm. The missed-notes badge and the online dot sit in its lower corners.
internal static partial class Watch
{
	// watch48: the watch is the arm display again (the owner's choice); the slate is kept on the armband-slate branch
	// and this code is never reached
	internal static bool ArmbandOn => false;

	// the armband is what is drawn now
	private static bool armApplied;
	private static bool armDirty = true, armHooked;
	private static int armBuilds = -1;
	private static Mesh armMesh, armFace;
	private static string armLast = "";
	private static Material armMat;
	private const int ArmTexW = 512;
	// the bar's band at the top of the screen, as a share of the screen's width (the pages are under it)
	private const float ArmBarBand = 0.13f;

	// the watch's own shape (Shape), kept to go back to and to build the armband from
	private static Mesh wModel, wFace;
	private static Material[] wMats;
	private static Vector3 wAt, wOut, wUp;
	private static float wHalfW, wHalfH;
	private static int wTexW, wTexH;
	private static bool wSaved;

	private static void SaveWatchShape()
	{
		wModel = model;
		wFace = faceMesh;
		wMats = modelMats;
		wAt = faceAt;
		wOut = faceOut;
		wUp = faceUp;
		wHalfW = faceHalfW;
		wHalfH = faceHalfH;
		wTexW = texW;
		wTexH = texH;
		wSaved = true;
		armApplied = false;
		armDirty = true;
	}

	private static void RestoreWatchShape()
	{
		model = wModel;
		faceMesh = wFace;
		modelMats = wMats;
		faceAt = wAt;
		faceOut = wOut;
		faceUp = wUp;
		faceHalfW = wHalfW;
		faceHalfH = wHalfH;
		texW = wTexW;
		texH = wTexH;
		armApplied = false;
		upChosen = false;
		faceDrawn = null;
		Redraw();
		Plugin.L.LogInfo("Watch: the watch is the arm display again");
	}

	// the model's object is made again with the new mesh (its display and spot with it)
	private static void Redraw()
	{
		if (drawn != null && !drawn.WasCollected)
		{
			Object.Destroy(drawn.gameObject);
		}
		drawn = null;
	}

	private static void HookArm()
	{
		if (armHooked)
		{
			return;
		}
		armHooked = true;
		EventHandler again = (EventHandler)((object s, EventArgs e) => armDirty = true);
		Plugin.ArmbandAlong.SettingChanged += again;
		Plugin.ArmbandRound.SettingChanged += again;
		Plugin.ArmbandLift.SettingChanged += again;
		Plugin.ArmbandSize.SettingChanged += again;
	}

	// Place: the armband in the watch's place when it is the arm display (built again on a change of its settings or
	// of the body), the watch back when it isn't
	private static void ArmShape(Transform hand, Transform twist, Vector3 thumb)
	{
		HookArm();
		if (!wSaved)
		{
			return;
		}
		if (!ArmbandOn)
		{
			if (armApplied)
			{
				RestoreWatchShape();
			}
			return;
		}
		if (FullBody.Builds != armBuilds)
		{
			armDirty = true;
		}
		if (armDirty)
		{
			armDirty = false;
			armBuilds = FullBody.Builds;
			BuildArmband(hand, twist, thumb);
		}
		// the lit shader comes later than the first build (Tablet.SharedBody tries again)
		Material m = Tablet.SharedBody();
		if (armApplied && !ReferenceEquals(m, armMat))
		{
			armMat = m;
			modelMats = new[] { m };
			if (drawn != null && !drawn.WasCollected)
			{
				drawn.GetComponent<MeshRenderer>().sharedMaterials = modelMats;
			}
		}
	}

	private static void BuildArmband(Transform hand, Transform twist, Vector3 thumb)
	{
		Transform lower = hand.parent;
		if (lower == null)
		{
			return;
		}
		float s = VRRig.S;
		float unit = s / Mathf.Max(1e-4f, Mathf.Abs(twist.lossyScale.x));
		float size = Mathf.Clamp(Plugin.ArmbandSize.Value, 0.5f, 2f);
		Vector3 handT = twist.InverseTransformPoint(hand.position), lowT = twist.InverseTransformPoint(lower.position);
		float len = (handT - lowT).magnitude;
		if (len < 1e-5f)
		{
			return;
		}
		Vector3 axisT = (handT - lowT) / len;
		Vector3 o = Vector3.ProjectOnPlane(wOut, axisT);
		o = o.sqrMagnitude > 1e-8f ? o.normalized : Vector3.Cross(axisT, Vector3.up).normalized;
		o = Quaternion.AngleAxis(Plugin.ArmbandRound.Value, axisT) * o;
		float up = (0.11f + Plugin.ArmbandAlong.Value * 0.01f) * unit;
		float half = 0.06f * size * unit;
		float mid = Mathf.Clamp01((len - up) / len), span = half / len;
		// the outermost surface round the arm there, on the drawn body
		float back, round;
		string how;
		// under the slab's length, short of the wrist (the hand's bulk there pushed it out: watch41's test pictures,
		// the strap a loose bangle 7 cm from the arm's line), and the strap's own width for its radius
		Vector3 outW = twist.TransformDirection(o);
		bool measured = FullBody.ArmReach(outW, Mathf.Max(0.2f, mid - span), Mathf.Min(0.85f, mid + span), out back, out _, out how);
		round = back;
		// the forearm's taper: the surface over its elbow half (25 to 50 % from the elbow bone) against its wrist half
		// (50 to 75 %), the same for the whole forearm, so moving the slate along the arm doesn't change its tip
		// (watch43 measured it under the slate itself: "moving along my arm keeps tilting it different ways"); + its
		// wrist end out, as the surface rises toward the wrist
		taper = 0f;
		float bElbowAt = 0f;
		if (measured && FullBody.ArmReach(outW, 0.25f, 0.5f, out float bElbow, out _, out _)
			&& FullBody.ArmReach(outW, 0.5f, 0.75f, out float bWrist, out _, out _))
		{
			taper = Mathf.Clamp(Mathf.Atan2(bWrist - bElbow, 0.25f) * Mathf.Rad2Deg, -20f, 20f);
			bElbowAt = bElbow;
			how += "; the forearm's taper " + taper.ToString("F0") + " degrees (" + (bElbow * len / unit * 100f).ToString("F1") + " cm over its elbow half, "
				+ (bWrist * len / unit * 100f).ToString("F1") + " cm over its wrist half)";
		}
		// the height under the slate on that straight line (its elbow half's middle at 37.5 %, its wrist half's at 62.5 %
		// from the elbow bone), raised to clear the highest of five pieces of the forearm above it: the slate slides along
		// the arm parallel to it, at the same lift (watch43 took the height under the slate itself)
		if (measured && taper != 0f)
		{
			float slope = Mathf.Tan(taper * Mathf.Deg2Rad), clear = 0f;
			for (int w = 0; w < 5; w++)
			{
				float f0 = 0.2f + w * 0.13f;
				if (FullBody.ArmReach(outW, f0, f0 + 0.13f, out float bw, out _, out _))
				{
					clear = Mathf.Max(clear, bw - (bElbowAt + slope * (f0 + 0.065f - 0.375f)));
				}
			}
			// mid counts from the elbow bone
			back = bElbowAt + slope * (mid - 0.375f) + clear;
			round = back;
			how += "; on the forearm's line " + (back * len / unit * 100f).ToString("F1") + " cm here (clearing it by " + (clear * len / unit * 100f).ToString("F1") + " cm)";
		}
		if (!measured)
		{
			back = round = 0.035f * unit / len;
			how = "not measured (" + how + "): 3.5 cm taken";
		}
		float rBack = back * len, rRound = round * len;
		float lift = Mathf.Max(0f, Plugin.ArmbandLift.Value) * 0.01f * unit;
		float thick = 0.008f * size * unit;
		float rc = rBack + lift + thick * 0.5f;
		Vector3 centre = handT - axisT * up + o * rc;
		Vector3 right = axisT;
		Vector3 top = Vector3.Cross(-o, right).normalized;
		// its top away from the thumb (as the watch's): read from the side, the text runs along the arm
		Vector3 thumbT = Quaternion.Inverse(twist.rotation) * (hand.rotation * thumb);
		if (Vector3.Dot(top, thumbT) > 0f)
		{
			right = -right;
			top = -top;
		}
		Quaternion rot = Quaternion.LookRotation(-o, top);
		Matrix4x4 toTwist = Matrix4x4.TRS(centre, rot, Vector3.one);
		float cm = 0.01f * size * unit, mm = 0.001f * size * unit;
		const bool strap = false;
		float rs = rRound + 0.0015f * unit + 0.002f * size * unit;
		Mesh body = Tablet.ArmbandMesh(cm, mm, new Vector2(12f * cm, 6.5f * cm), new Vector2(11f * cm, 5.6f * cm), thick, rc, rs, 2.7f * cm, strap, toTwist, out float frontZ);

		// the display: the screen's part, at the bottom of the screen's recess, with the texture's clear border round it
		texW = ArmTexW;
		texH = Mathf.RoundToInt(ArmTexW * 5.6f / 11f);
		faceHalfW = 5.5f * cm;
		faceHalfH = 2.8f * cm;
		// 0.8 mm out from the slab's front (outward is -z), 1.1 mm over the screen recess's floor (0.3 mm deep). watch43
		// put it at frontZ + 0.2 mm: 0.1 mm over that floor, the two fighting in depth (the flicker in the headset); a
		// test at frontZ + 1.5 mm, under the floor, hid it whole
		float zf = frontZ - 0.8f * mm;
		float pw = faceHalfW * (texW + 2f * TexPad) / texW, ph = faceHalfH * (texH + 2f * TexPad) / texH;
		Mesh face = new Mesh { name = "VR_ArmbandDisplay" };
		face.vertices = new[]
		{
			toTwist.MultiplyPoint3x4(new Vector3(-pw, -ph, zf)), toTwist.MultiplyPoint3x4(new Vector3(pw, -ph, zf)),
			toTwist.MultiplyPoint3x4(new Vector3(pw, ph, zf)), toTwist.MultiplyPoint3x4(new Vector3(-pw, ph, zf))
		};
		face.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
		face.colors = new[] { Color.white, Color.white, Color.white, Color.white };
		face.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
		face.RecalculateBounds();
		faceAt = toTwist.MultiplyPoint3x4(new Vector3(0f, 0f, zf));
		faceOut = o;
		faceUp = top;
		upChosen = true;
		flip = false;
		faceDrawn = null;

		foreach (Mesh old in new[] { armMesh, armFace })
		{
			if (old != null && !old.WasCollected)
			{
				Object.Destroy(old);
			}
		}
		armMesh = body;
		armFace = face;
		model = body;
		faceMesh = face;
		armMat = Tablet.SharedBody();
		modelMats = new[] { armMat };
		armApplied = true;
		Redraw();
		armLast = "surface " + (rBack / unit * 100f).ToString("F1") + " cm from the arm's line in front, " + (rRound / unit * 100f).ToString("F1") + " cm round, the back "
			+ ((rBack + lift) / unit * 100f).ToString("F1") + " cm; " + how;
		Plugin.L.LogInfo("Watch: the armband slate on the forearm, " + ((0.11f + Plugin.ArmbandAlong.Value * 0.01f) * 100f).ToString("F1") + " cm up from the wrist (forearm "
			+ (len / unit * 100f).ToString("F1") + " cm drawn), turned " + Plugin.ArmbandRound.Value.ToString("F0") + " degrees, its back "
			+ ((rBack + lift) / unit * 100f).ToString("F1") + " cm from the arm's line (outermost surface " + (rBack / unit * 100f).ToString("F1") + " cm + lift "
			+ (lift / unit * 100f).ToString("F1") + "), size x" + size.ToString("F2") + ", strap " + (strap ? "on, radius " + (rs / unit * 100f).ToString("F1") + " cm" : "off")
			+ "; the surface: " + how);
	}

	// the badge and the online dot: their size unit and corners (on the armband the lower corners: the bar is at the top)
	private static float DotUnit => armApplied ? faceHalfH * 0.3f : faceHalfW;

	private static Vector3 DotPlace(bool right)
	{
		float u = DotUnit;
		if (armApplied)
		{
			return new Vector3((right ? 1f : -1f) * (faceHalfW - u * 0.9f), -faceHalfH + u * 0.9f, -0.0005f);
		}
		return right ? new Vector3(faceHalfW * 0.55f, faceHalfH - faceHalfW * 0.6f, -0.0005f) : new Vector3(-faceHalfW * 0.6f, faceHalfH - faceHalfW * 0.45f, -0.0005f);
	}

	// the game's worn watch stays plain clothing under the armband
	private static void ShowGameWatch()
	{
		if (gameWatch != null && !gameWatch.WasCollected && !gameWatch.enabled)
		{
			gameWatch.enabled = true;
		}
	}

	// The armband's screen (its width's units: x from the middle, y down from the top, t its height): the navy face in
	// a lavender rim, round cornered; the energy bar along the top, its icon at the left, as the flat HUD lays it out.
	private static void DrawArmFace() => DrawScreen(ref faceTex, texW, texH, "VR_ArmbandFaceTex");

	// the corner radius and where the bar may reach (shares of the width): the phone's screen sets its own (Watch.Screens)
	private static float screenCorner = 0.05f, screenBarEnd = 0.46f, screenIconX = -0.44f, screenIconY = 0.075f;

	// (watch50: also the chest phone's screen, Watch.Screens)
	private static void DrawScreen(ref Texture2D tex, int texW, int texH, string name)
	{
		int w = texW + 2 * TexPad, h = texH + 2 * TexPad;
		if (tex == null || tex.WasCollected || tex.width != w || tex.height != h)
		{
			if (tex != null && !tex.WasCollected)
			{
				Object.Destroy(tex);
			}
			tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
			tex.name = name;
			tex.wrapMode = TextureWrapMode.Clamp;
			tex.filterMode = FilterMode.Trilinear;
			tex.anisoLevel = 4;
			tex.hideFlags = HideFlags.HideAndDontSave;
		}
		float px = texW;
		float t = (float)texH / texW;
		// the track 4.5 % of the width thick (5 mm), the icon's middle 7.5 % down, 6 % in from the left
		float k = 0.045f / 20f;
		float iconX = screenIconX, iconY = screenIconY;
		float reach = 0f;
		foreach (BarPart p in barParts)
		{
			reach = Mathf.Max(reach, p.X1 - iconAt.x);
		}
		float ka = reach > 1f ? Mathf.Min(k, (screenBarEnd - iconX) / reach) : k;
		foreach (BarPart p in barParts)
		{
			float mid = ((p.X0 + p.X1) * 0.5f - iconAt.x) * ka, half = (p.X1 - p.X0) * 0.5f * (p.Stretch ? ka : k);
			if (p.Stretch)
			{
				p.A0 = (p.X0 - iconAt.x) * ka;
				p.A1 = (p.X1 - iconAt.x) * ka;
			}
			else
			{
				p.A0 = mid - half;
				p.A1 = mid + half;
			}
			p.C0 = (p.Y0 - iconAt.y) * k;
			p.C1 = (p.Y1 - iconAt.y) * k;
		}
		var pix = new Color[w * h];
		Color clear = new Color(UiLook.Frame.r, UiLook.Frame.g, UiLook.Frame.b, 0f);
		int n = barParts.Count;
		for (int yy = 0; yy < h; yy++)
		{
			for (int xx = 0; xx < w; xx++)
			{
				float x = (xx + 0.5f - TexPad) / px - 0.5f;
				float y = (h - TexPad - (yy + 0.5f)) / px;
				float outer = Cover(RoundRect(x, y - t * 0.5f, 0.5f, t * 0.5f, screenCorner), px);
				if (outer <= 0f)
				{
					pix[yy * w + xx] = clear;
					continue;
				}
				Color c = UiLook.Frame;
				c = Over(c, UiLook.Face, Cover(RoundRect(x, y - t * 0.5f, 0.5f - 0.012f, t * 0.5f - 0.012f, Mathf.Max(0.004f, screenCorner - 0.01f)), px));
				if (n > 0)
				{
					float al = x - iconX, ac = iconY - y;
					for (int i = 0; i < n; i++)
					{
						BarPart p = barParts[i];
						if (al < p.A0 || al >= p.A1 || ac < p.C0 || ac >= p.C1)
						{
							continue;
						}
						float pw = p.A1 - p.A0, ph = p.C1 - p.C0;
						Color sc = Sample(p, (al - p.A0) / pw, (ac - p.C0) / ph, pw, ph, k);
						c = Over(c, sc, sc.a);
					}
				}
				c.a = outer;
				pix[yy * w + xx] = c;
			}
		}
		tex.SetPixels(pix);
		tex.Apply(true, false);
	}

	// the distance from a rounded rectangle round the middle (half sizes hx, hy, corners r); - inside
	private static float RoundRect(float x, float y, float hx, float hy, float r)
	{
		float qx = Mathf.Abs(x) - hx + r, qy = Mathf.Abs(y) - hy + r;
		return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
	}

	// The pages on the armband's screen, under the bar: as wide as the screen, as tall as is left; the tracked quest
	// scaled down if it is taller than that.
	private static float pageH = PageWidth;
	private const float ArmPageWidth = 520f;

	// the forearm's taper (degrees, + its wrist end out), measured when it is built
	private static float taper;

	/// <summary>After the drawn body is posed (VRRig.BeforeRender, after PoseUpdated: FullBody.Pose): the armband's pages
	/// put on its screen again, in the same step as the body and the slate, so they don't trail it a frame behind
	/// (watch42 in the headset: the wallet and effects lagged behind the slate as the arm moved).</summary>
	internal static void AfterPose()
	{
		if (TestOldPlace)
		{
			return;
		}
		// watch49: the palm display and the phone are put in their place here too, after the body's pose
		ScreensAfterPose();
		if (PagesOnScreen && pages != null && !pages.WasCollected && pages.gameObject.activeSelf && ScreenT != null && !ScreenT.WasCollected && Shown)
		{
			SlatePages();
			if (TestRig.On)
			{
				float d = (spot.position - tickSpot).magnitude / VRRig.S * 1000f;
				lagMax = Mathf.Max(lagMax, d);
				lagSum += d;
				lagFrames++;
			}
		}
	}

	internal static bool TestOldPlace;
	private static float lagMax, lagSum;
	private static Vector3 tickSpot;

	/// <summary>The test rig: where the slate's screen is in the game's update (the step the pages were placed in up
	/// to watch42).</summary>
	internal static void TestTickSpot()
	{
		if (spot != null && !spot.WasCollected)
		{
			tickSpot = spot.position;
		}
	}
	private static int lagFrames;

	internal static string TestPagesLag()
	{
		string r = lagFrames == 0 ? "INFO pages: no frames with the pages shown"
			: "PASS pages on the slate's screen, put there after the body's pose in each of " + lagFrames + " frames; in the game's update (where they were placed up to watch42) the slate's screen was off by up to "
				+ lagMax.ToString("F1") + " mm, " + (lagSum / lagFrames).ToString("F1") + " mm on average";
		lagMax = lagSum = 0f;
		lagFrames = 0;
		return r;
	}

	private static void SlatePages()
	{
		Transform st = ScreenT;
		float screenW = ScreenW;
		float bar = ArmBarBand * screenW;
		float follow = touching && !slid ? Mathf.Clamp(drag * VRRig.S * 2f, -screenW / 3f, screenW / 3f) : 0f;
		float lift = screenSpot != null ? 0.0015f * VRRig.S : 0.0015f * VRRig.S * Mathf.Clamp(Plugin.ArmbandSize.Value, 0.5f, 2f);
		pages.transform.SetPositionAndRotation(st.position - st.up * (bar * 0.5f) - st.forward * lift + st.right * follow, st.rotation);
	}

	private static void ArmPageLayout()
	{
		float screenW = ScreenW, screenH = ScreenH;
		// (the pages' 600 px drawn over 520 px of the screen's width: watch41's test, "Nothing tracked" was 3.7 mm high)
		float k = screenW / ArmPageWidth;
		float bar = ArmBarBand * screenW;
		pageH = Mathf.Max(60f, (screenH - bar) / k);
		pagesRoot.sizeDelta = new Vector2(ArmPageWidth, pageH);
		Transform t = pages.transform;
		// placed only after the body's pose (AfterPose): here, in the game's update, the drawn arm still has the
		// animation's pose (the test: 30 to 50 cm from where it is drawn)
		if (TestOldPlace)
		{
			SlatePages();
		}
		t.localScale = new Vector3(k, k, k);

		float y = 8f, dots = -pageH * 0.5f + 14f;
		questHolder.anchoredPosition = new Vector2(0f, y);
		buffHolder.anchoredPosition = new Vector2(0f, y);
		emptyText.rectTransform.anchoredPosition = new Vector2(0f, y);
		dot0.rectTransform.anchoredPosition = new Vector2(-32f, dots);
		dot1.rectTransform.anchoredPosition = new Vector2(0f, dots);
		dot2.rectTransform.anchoredPosition = new Vector2(32f, dots);
		// each page inside the screen under the energy bar, above the dots, cut at its edges (watch43 in the headset:
		// the wallet and the effects spilled over the bar and past the slate), and no text under 4 mm (MinText): a page
		// that doesn't fit at that size shows its top part, with a mark at the edge with more, and a slide up or down
		// moves through it (Scroll)
		float roomW = ArmPageWidth - 24f, roomH = pageH - 44f, centreY = 12f;
		if (page != 2)
		{
			// watch47: the tracker and an effect get the screen from just under the bar to just over the page dots,
			// nearly the screen's full width (the wallet keeps watch46's room)
			// (an effect: nearly the screen's full width, its place shown by "2 / 5" under it instead of the marks; the
			// tracker: a margin at the right for the gold marks, should it need a slide)
			roomW = page == 1 ? ArmPageWidth - 20f : ArmPageWidth - 60f;
			roomH = pageH - 30f;
			centreY = 11f;
		}
		bool phone = OnPhone;
		if (phone)
		{
			// the phone (Watch.Screens): the page from just under the status row to the bottom row (the dots and the
			// camera icon), nearly the screen's full width; the dots in the bottom row
			roomW = ArmPageWidth - 28f;
			roomH = pageH - PhoneBottomRow - 14f;
			centreY = (PhoneBottomRow - 14f) * 0.5f;
			dots = -pageH * 0.5f + PhoneBottomRow * 0.5f;
			PhoneRows();
		}
		roomCentre = centreY;
		mmPerPx = k / VRRig.S * 1000f;
		// the pages in a room of their own, cut at its edges: not over the bar, the page dots or the marks
		if (clipRoom == null || clipRoom.WasCollected)
		{
			clipRoom = Child("Room", pagesRoot, Vector2.zero, Vector2.one);
			clipRoom.gameObject.AddComponent<RectMask2D>();
		}
		clipRoom.anchoredPosition = new Vector2(0f, centreY);
		clipRoom.sizeDelta = new Vector2(roomW, roomH);
		foreach (RectTransform c in new[] { questHolder, walletHolder, emptyText.rectTransform, pickupHolder })
		{
			if (c != null && (c.parent == null || c.parent.Pointer != clipRoom.Pointer))
			{
				c.SetParent(clipRoom, false);
			}
		}
		centreY = 0f;
		emptyText.fontSize = 40f;
		emptyText.enableWordWrapping = true;
		emptyText.overflowMode = TextOverflowModes.Ellipsis;
		emptyText.rectTransform.sizeDelta = new Vector2(roomW, roomH);
		emptyText.rectTransform.anchoredPosition = Vector2.zero;
		if (TestRig.On && TestRig.StandIn != null && emptyText.gameObject.activeSelf && page == 0)
		{
			emptyText.text = TestRig.StandIn;
		}
		bool above = false, below = false;
		// watch47: the tracker as the game draws it, whole, scaled to the room (FitWhole); one effect at a time, the
		// game's own entry (FitEffect); the wallet as before (FitPage)
		if (questHolder != null && questHolder.gameObject.activeSelf)
		{
			FitWhole(questHolder, roomW, roomH, out above, out below);
		}
		FitEffect(roomW, roomH, dots, out bool fxAbove, out bool fxBelow);
		if (page == 1)
		{
			above = below = false;
			if (fxCount == 0 && !emptyText.gameObject.activeSelf)
			{
				emptyText.text = "No active effects";
				emptyText.gameObject.SetActive(true);
			}
			else if (fxCount > 0 && emptyText.gameObject.activeSelf)
			{
				emptyText.gameObject.SetActive(false);
			}
		}
		if (walletHolder != null && walletHolder.gameObject.activeSelf)
		{
			FitPage(walletHolder, roomW, roomH, centreY, out above, out below);
		}
		if (pickupHolder != null && pickupHolder.gameObject.activeSelf)
		{
			// the pick-up list in the page's room too (watch49 left it at the watch's size)
			FitPage(pickupHolder, roomW, roomH, centreY, out above, out below);
		}
		if (phone)
		{
			PhonePageLog(roomW, roomH);
		}
		MoreMark(ref moreUp, "▲", roomCentre + roomH * 0.5f - 12f, above);
		MoreMark(ref moreDown, "▼", roomCentre - roomH * 0.5f + 12f, below);
	}

	private static RectTransform clipRoom;
	private static string phonePageKey = "";
	private static float phonePageAt;

	// "Phone page:": what is on the phone's screen, its size and scale, its smallest text, whether it is past the screen
	private static void PhonePageLog(float roomW, float roomH)
	{
		RectTransform h = pickupHolder != null && pickupHolder.gameObject.activeSelf ? pickupHolder : page == 0 ? questHolder : page == 1 ? buffHolder : walletHolder;
		string name = h == pickupHolder ? "pick-up list" : page == 0 ? "tracker" : page == 1 ? "effects" : "wallet";
		if (emptyText != null && emptyText.gameObject.activeSelf)
		{
			name += " (\"" + emptyText.text + "\")";
		}
		if (h == null || !h.gameObject.activeInHierarchy || !Bounds(h, h, out UnityEngine.Rect b, out float font))
		{
			string k0 = name + "/none";
			if (k0 != phonePageKey)
			{
				phonePageKey = k0;
				Plugin.L.LogInfo("Phone page: " + name + ", nothing drawn of it, the room " + roomW.ToString("F0") + " x " + roomH.ToString("F0") + " px");
			}
			return;
		}
		float sc = h.localScale.x, w = b.width * sc, ht = b.height * sc;
		string fx = page == 1 && h == buffHolder ? ", effects " + (fxIndex + 1) + " to " + fxLast + " of " + fxCount + " shown whole" : "";
		string key = name + "/" + (int)(sc * 50f) + "/" + (int)(b.width / 8f) + "x" + (int)(b.height / 8f) + "/" + fxIndex + "/" + fxLast + "/" + (int)scroll;
		if (key == phonePageKey || Time.unscaledTime < phonePageAt)
		{
			return;
		}
		phonePageKey = key;
		phonePageAt = Time.unscaledTime + 1f;
		bool past = page == 1 && h == buffHolder ? fxPast : (w > roomW + 1f || (ht > roomH + 1f && scrollMax <= 0f));
		Plugin.L.LogInfo("Phone page: " + name + ", the panel " + b.width.ToString("F0") + " x " + b.height.ToString("F0") + " px scaled " + sc.ToString("F2") + " in the room " + roomW.ToString("F0") + " x "
			+ roomH.ToString("F0") + " px (1 px = " + mmPerPx.ToString("F3") + " mm), its smallest text " + (font < float.MaxValue ? (font * 0.7f * sc * mmPerPx).ToString("F1") + " mm capitals" : "-")
			+ fx + (scrollMax > 0f && !(page == 1 && h == buffHolder) ? ", " + scrollMax.ToString("F0") + " px more to slide to" : "") + (past ? ", PAST the screen" : ", inside the screen"));
	}

	private const float MinText = 4.2f;
	private static float mmPerPx = 0.18f, scroll, scrollMax, scrollStep;
	private static bool atEnd;
	private static TextMeshProUGUI moreUp, moreDown;

	private static void MoreMark(ref TextMeshProUGUI t, string mark, float y, bool on)
	{
		if (t == null || t.WasCollected)
		{
			t = Label(pagesRoot, "More" + mark, Vector2.zero, 22f, UiLook.Gold);
			t.rectTransform.sizeDelta = new Vector2(26f, 26f);
		}
		t.text = mark;
		// in the margin right of the room (watch47: watch46's sat over the text's right end)
		t.rectTransform.anchoredPosition = new Vector2(ArmPageWidth * 0.5f - 16f, y);
		t.gameObject.SetActive(on);
	}

	/// <summary>A slide up (+1) or down (-1) on the armband's page: through a page taller than the screen.</summary>
	private static void Scroll(int dir)
	{
		if (PagesOnScreen && page == 1 && EffectStep(dir))
		{
			ArmPageLayout();
			return;
		}
		float was = scroll;
		scroll = Mathf.Clamp(scroll + dir * scrollStep, 0f, scrollMax);
		atEnd = scroll >= scrollMax - 0.5f;
		Plugin.L.LogInfo("Watch: slid " + (dir > 0 ? "up" : "down") + " on the page: " + (scroll == was ? "at its " + (dir > 0 ? "end" : "top") : "moved to " + scroll.ToString("F0") + " of " + scrollMax.ToString("F0") + " px"));
		ArmPageLayout();
	}

	// a page's drawn bounds (its graphics, in its own space): scaled to fit the room, but not so small its smallest
	// text is under MinText; centred when it fits, else its top shown, moved by the slides
	private static void FitPage(RectTransform h, float roomW, float roomH, float centreY, out bool above, out bool below)
	{
		above = below = false;
		float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, font = float.MaxValue;
		foreach (Graphic g in h.GetComponentsInChildren<Graphic>(false))
		{
			if (g == null || !g.enabled || g.color.a <= 0.01f)
			{
				continue;
			}
			// the effects list from its first row: the game's panel has an empty band over the rows, which left a
			// gap over a lone effect (watch45's rig pictures)
			if (h == buffHolder && g.GetComponentInParent<BuffItem>() == null)
			{
				continue;
			}
			TMP_Text tx = g.TryCast<TMP_Text>();
			if (tx != null && !string.IsNullOrWhiteSpace(tx.text))
			{
				font = Mathf.Min(font, tx.fontSize * Mathf.Abs(tx.rectTransform.lossyScale.y / h.lossyScale.y));
			}
			Rect r = g.rectTransform.rect;
			foreach (Vector2 c in new[] { r.min, r.max, new Vector2(r.xMin, r.yMax), new Vector2(r.xMax, r.yMin) })
			{
				Vector3 p = h.InverseTransformPoint(g.rectTransform.TransformPoint(c));
				x0 = Mathf.Min(x0, p.x);
				x1 = Mathf.Max(x1, p.x);
				y0 = Mathf.Min(y0, p.y);
				y1 = Mathf.Max(y1, p.y);
			}
		}
		if (x0 > x1)
		{
			return;
		}
		float w = x1 - x0, ht = y1 - y0;
		float fit = Mathf.Min(roomW / Mathf.Max(1f, w), roomH / Mathf.Max(1f, ht));
		// the capital height is about 0.7 of the font size
		float least = font < float.MaxValue ? MinText / (font * 0.7f * mmPerPx) : 0.25f;
		float sc = Mathf.Clamp(Mathf.Max(fit, least), 0.25f, 1.5f);
		if (fit >= least)
		{
			sc = Mathf.Min(fit, 1f);
		}
		h.localScale = new Vector3(sc, sc, 1f);
		// wider than the screen at that size (the effects' descriptions): each line wrapped inside the screen's right
		// edge by a right margin on its text (watch45's test: "Grants Speed Boosts and Lu" ran off it). The margin
		// is worked out from the text's own rectangle, which stays the game's, so it doesn't add up frame to frame.
		if (w * sc > roomW + 1f && clipRoom != null)
		{
			float edge = roomW * 0.5f - 6f;
			foreach (TMP_Text tx in h.GetComponentsInChildren<TMP_Text>(false))
			{
				RectTransform tr = tx.rectTransform;
				float xEdge = tr.InverseTransformPoint(clipRoom.TransformPoint(new Vector3(edge, 0f, 0f))).x;
				float cut = Mathf.Max(0f, tr.rect.xMax - xEdge);
				Vector4 m = tx.margin;
				if (Mathf.Abs(m.z - cut) > 0.5f && tr.rect.width - m.x - cut > 60f)
				{
					tx.margin = new Vector4(m.x, m.y, cut, m.w);
					tx.overflowMode = TextOverflowModes.Ellipsis;
				}
			}
		}
		float drawnH = ht * sc;
		if (drawnH <= roomH + 1f)
		{
			scroll = scrollMax = 0f;
			h.anchoredPosition = new Vector2(-(x0 + x1) * 0.5f * sc, centreY - (y0 + y1) * 0.5f * sc);
		}
		else
		{
			scrollMax = drawnH - roomH;
			// a screenful less a line per slide, so the last line seen stays in sight (0.6 took 15 slides through
			// six long effects in the rig)
			scrollStep = roomH * 0.85f;
			// at the end it stays at the end: the game's list changes its height by a few dozen px from frame to
			// frame (timers), which left the last line half under the screen's edge (watch46's rig, ten effects)
			scroll = atEnd && scroll > 0f ? scrollMax : Mathf.Clamp(scroll, 0f, scrollMax);
			// its top at the room's top, moved up by the scroll
			h.anchoredPosition = new Vector2(-(x0 + x1) * 0.5f * sc, centreY + roomH * 0.5f - y1 * sc + scroll);
			above = scroll > 0.5f;
			below = scroll < scrollMax - 0.5f;
		}
		string key = h.name + (int)(sc * 20f) + (int)scrollMax;
		if (key != fitKey)
		{
			fitKey = key;
			Plugin.L.LogInfo("Watch: on the armband the page " + h.name + " is " + w.ToString("F0") + " x " + ht.ToString("F0") + " px, the room " + roomW.ToString("F0") + " x "
				+ roomH.ToString("F0") + " px, its smallest text " + (font < float.MaxValue ? font.ToString("F0") : "-") + " px: scaled " + sc.ToString("F2")
				+ " (fitting: " + fit.ToString("F2") + ", the least for " + MinText + " mm text: " + least.ToString("F2") + ")"
				+ (scrollMax > 0f ? ", " + scrollMax.ToString("F0") + " px more under it to slide to" : "") + " (1 px = " + mmPerPx.ToString("F3") + " mm)");
		}
	}

	private static string fitKey = "";

	// the watch's layout of the pages (over the watch), put back when the watch is the arm display again
	private static void WatchPageLayout()
	{
		// watch49: back from a screen (the palm display or the phone): the pages out of the screen's room, at their
		// own size, the wallet's rows made again in the watch's layout
		foreach (RectTransform c in new[] { questHolder, walletHolder, buffHolder, emptyText != null ? emptyText.rectTransform : null })
		{
			if (c != null && (c.parent == null || c.parent.Pointer != pagesRoot.Pointer))
			{
				c.SetParent(pagesRoot, false);
			}
		}
		walletHolder.localScale = Vector3.one;
		walletHolder.anchoredPosition = new Vector2(0f, 40f);
		if (pickupHolder != null)
		{
			if (pickupHolder.parent == null || pickupHolder.parent.Pointer != pagesRoot.Pointer)
			{
				pickupHolder.SetParent(pagesRoot, false);
			}
			pickupHolder.localScale = Vector3.one;
			pickupHolder.anchoredPosition = new Vector2(0f, 40f);
		}
		buffHolder.localScale = Vector3.one;
		emptyText.fontSize = 34f;
		emptyText.rectTransform.sizeDelta = new Vector2(PageWidth, 60f);
		foreach (Component c in new Component[] { fxCounter, moreUp, moreDown, phoneClock, phoneBadge, cameraIcon })
		{
			if (c != null && !c.WasCollected)
			{
				c.gameObject.SetActive(false);
			}
		}
		foreach (WalletRowUi r in walletRows)
		{
			if (r.T != null && !r.T.WasCollected)
			{
				Object.Destroy(r.T.gameObject);
			}
		}
		walletRows.Clear();
		scroll = 0f;
		pagesRoot.sizeDelta = new Vector2(PageWidth, PageWidth);
		questHolder.anchoredPosition = new Vector2(0f, 40f);
		buffHolder.anchoredPosition = new Vector2(0f, 40f);
		emptyText.rectTransform.anchoredPosition = new Vector2(0f, 40f);
		questHolder.localScale = Vector3.one;
		dot0.rectTransform.anchoredPosition = new Vector2(-32f, -PageWidth * 0.5f + 40f);
		dot1.rectTransform.anchoredPosition = new Vector2(0f, -PageWidth * 0.5f + 40f);
		dot2.rectTransform.anchoredPosition = new Vector2(32f, -PageWidth * 0.5f + 40f);
	}

	/// <summary>The test rig's armband check: which way its top is in your view, the text's height, its lift.</summary>
	internal static List<string> TestArmband(VRRig rig)
	{
		var r = new List<string>();
		if (!armApplied || spot == null || spot.WasCollected || !Shown)
		{
			r.Add("FAIL armband: not drawn (armband " + armApplied + ", shown " + Shown + ")");
			return r;
		}
		Transform head = rig.Head;
		Vector3 view = (spot.position - head.position).normalized;
		Vector3 up = Vector3.ProjectOnPlane(spot.up, view).normalized, headUp = Vector3.ProjectOnPlane(head.up, view).normalized;
		float ang = Vector3.Angle(up, headUp);
		float facing = Vector3.Angle(-spot.forward, -view);
		r.Add((ang < 60f ? "PASS" : "FAIL") + " armband top: " + ang.ToString("F0") + " degrees from your view's up (its face " + facing.ToString("F0") + " degrees from facing you, "
			+ ((spot.position - head.position).magnitude / VRRig.S * 100f).ToString("F0") + " cm away)");
		TestTextCheck(r);
		r.Add("INFO armband: " + armLast);
		return r;
	}

	/// <summary>The test rig's target on the arm display: x, y cm from its face's middle (x along its width, y up),
	/// and its outward way.</summary>
	internal static bool TestFace(float x, float y, out Vector3 at, out Vector3 normal)
	{
		at = normal = Vector3.zero;
		if (spot == null || spot.WasCollected || !Shown)
		{
			return false;
		}
		float s = VRRig.S * 0.01f;
		at = spot.position + spot.right * (x * s) + spot.up * (y * s);
		normal = -spot.forward;
		return true;
	}

	internal static int TestPage => page;

	internal static void TestRebuild() => armDirty = true;

	internal static string TestState => (armApplied ? "armband" : "watch") + " page " + page + " (" + (page == 0 ? "tracker" : page == 1 ? "effects" : "wallet") + "), pages shown "
		+ (pages != null && !pages.WasCollected && pages.gameObject.activeSelf) + ", lit " + bright.ToString("F2");

	/// <summary>The test rig's stand-in of no effects: the page as the game shows it with none.</summary>
	internal static bool TestNoEffects;

	private static System.Collections.Generic.List<BuffItemModel> realEffects;

	/// <summary>The test rig only: the effects page built by the game from n stand-in entries (copies of the active
	/// ones, with a long description when asked), put into the list the page is built from and laid out by the
	/// game itself (copies of the drawn rows never laid out as rows: the game places only its own). The effects in
	/// the save are not touched; -1 puts the real entries back.</summary>
	internal static string TestEffects(int n, bool longText)
	{
		if (!pieces.TryGetValue("buffs", out Piece p) || p.T == null || p.T.WasCollected)
		{
			return "FAIL stand-in effects: the effects list isn't on the page (open the effects page first)";
		}
		BuffTip bt = p.T.GetComponent<BuffTip>();
		BuffContent content = Object.FindObjectOfType<BuffContent>();
		if (bt == null || bt.Model == null || content == null)
		{
			return "FAIL stand-in effects: no effects list or HUD button";
		}
		var set = bt.Model.BuffItemModels;
		if (realEffects == null)
		{
			realEffects = new System.Collections.Generic.List<BuffItemModel>();
			foreach (BuffItemModel m in set)
			{
				realEffects.Add(m);
			}
		}
		if (realEffects.Count == 0)
		{
			return "FAIL stand-in effects: none active in the save to copy";
		}
		set.Clear();
		TestNoEffects = n == 0;
		if (n < 0)
		{
			foreach (BuffItemModel m in realEffects)
			{
				set.Add(m);
			}
			realEffects = null;
		}
		for (int i = 0; i < n; i++)
		{
			BuffItemModel src = realEffects[i % realEffects.Count];
			var m = new BuffItemModel();
			m.TitleStringID = src.TitleStringID;
			m.DescriptionStringID = longText ? null : src.DescriptionStringID;
			m.DescriptionText = longText ? "Stand-in " + (i + 1) + ": a long description that runs over several lines, to show how the page "
				+ "wraps it inside the screen and slides through it." : src.DescriptionText;
			m.Percentage = src.Percentage;
			m.IconAddress = src.IconAddress;
			m.EndTime = src.EndTime;
			m.CharacterIconAddress = src.CharacterIconAddress;
			m.NumberOfUsesLeft = src.NumberOfUsesLeft;
			m.UseCountDownTimerStyle = src.UseCountDownTimerStyle;
			m.UseGoldenVisuals = src.UseGoldenVisuals;
			m.TextDict = src.TextDict;
			m.ImageAddressDict = src.ImageAddressDict;
			set.Add(m);
		}
		bt.RefreshDisplay(content, bt._topPositionPlaceholder);
		fxIndex = 0;
		if (longText && n > 0 && bt._buffItems.Count > 0)
		{
			// a long name on the first stand-in, put into its own text as UpdateTitleAndDescription writes it (the name
			// in its colour tag, a line break, the description): the game's text then sizes itself as it does
			TMPro.TMP_Text td = bt._buffItems[0]._titleAndDescription != null ? bt._buffItems[0]._titleAndDescription._tmp : null;
			if (td != null)
			{
				string t = td.text ?? "";
				int nl = t.IndexOf('\n');
				int close = t.IndexOf('>');
				string open = close > 0 && t.StartsWith("<color") ? t.Substring(0, close + 1) : "";
				td.text = open + "A VERY LONG STAND-IN EFFECT NAME THAT RUNS ON AND ON" + (open.Length > 0 ? "</color>" : "") + (nl >= 0 ? t.Substring(nl) : "");
			}
		}
		scroll = 0f;
		if (n != 0 && buffHolder != null)
		{
			buffHolder.gameObject.SetActive(true);
		}
		return n < 0 ? "stand-in effects off (" + set.Count + " real)" : "stand-in effects: " + n + " entries" + (longText ? ", long descriptions" : "") + ", " + bt._buffItems.Count + " rows built by the game";
	}
}
