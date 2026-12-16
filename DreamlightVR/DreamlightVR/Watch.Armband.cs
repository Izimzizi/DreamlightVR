using System;
using System.Collections.Generic;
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
	internal static bool ArmbandOn => true;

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
		// the forearm's taper under it: the surface at its elbow half against its wrist half, the slate tipped to match
		// (watch42 in the headset: "sits way too flat on my forearm, not following its angles")
		taper = 0f;
		if (measured && FullBody.ArmReach(outW, Mathf.Max(0.2f, mid - span), mid, out float bWrist, out _, out _)
			&& FullBody.ArmReach(outW, mid, Mathf.Min(0.85f, mid + span), out float bElbow, out _, out _))
		{
			// mid - span is toward the elbow (mid counts from the elbow bone): its half minus the wrist's
			taper = Mathf.Clamp(Mathf.Atan2((bWrist - bElbow) * len, half) * Mathf.Rad2Deg, -25f, 25f);
			how += "; the taper under it " + taper.ToString("F0") + " degrees (" + (bElbow * len / unit * 100f).ToString("F1") + " cm at the elbow end, "
				+ (bWrist * len / unit * 100f).ToString("F1") + " cm at the wrist end)";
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
		float zf = frontZ + 0.2f * mm;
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
	private static void DrawArmFace()
	{
		int w = texW + 2 * TexPad, h = texH + 2 * TexPad;
		if (faceTex == null || faceTex.WasCollected || faceTex.width != w || faceTex.height != h)
		{
			if (faceTex != null && !faceTex.WasCollected)
			{
				Object.Destroy(faceTex);
			}
			faceTex = new Texture2D(w, h, TextureFormat.RGBA32, true);
			faceTex.name = "VR_ArmbandFaceTex";
			faceTex.wrapMode = TextureWrapMode.Clamp;
			faceTex.filterMode = FilterMode.Trilinear;
			faceTex.anisoLevel = 4;
			faceTex.hideFlags = HideFlags.HideAndDontSave;
		}
		float px = texW;
		float t = (float)texH / texW;
		// the track 4.5 % of the width thick (5 mm), the icon's middle 7.5 % down, 6 % in from the left
		float k = 0.045f / 20f;
		float iconX = -0.44f, iconY = 0.075f;
		float reach = 0f;
		foreach (BarPart p in barParts)
		{
			reach = Mathf.Max(reach, p.X1 - iconAt.x);
		}
		float ka = reach > 1f ? Mathf.Min(k, (0.46f - iconX) / reach) : k;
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
				float outer = Cover(RoundRect(x, y - t * 0.5f, 0.5f, t * 0.5f, 0.05f), px);
				if (outer <= 0f)
				{
					pix[yy * w + xx] = clear;
					continue;
				}
				Color c = UiLook.Frame;
				c = Over(c, UiLook.Face, Cover(RoundRect(x, y - t * 0.5f, 0.5f - 0.012f, t * 0.5f - 0.012f, 0.04f), px));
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
		faceTex.SetPixels(pix);
		faceTex.Apply(true, false);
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
	private static float fitLogged = -1f;

	// the forearm's taper under the slate (degrees, + its elbow end out), measured when it is built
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
		if (armApplied && pages != null && !pages.WasCollected && pages.gameObject.activeSelf && spot != null && !spot.WasCollected && Shown)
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
		float screenW = 2f * faceHalfW * spot.lossyScale.x;
		float bar = ArmBarBand * screenW;
		float follow = touching && !slid ? Mathf.Clamp(drag * VRRig.S * 2f, -screenW / 3f, screenW / 3f) : 0f;
		pages.transform.SetPositionAndRotation(spot.position - spot.up * (bar * 0.5f) - spot.forward * (0.0015f * VRRig.S) + spot.right * follow, spot.rotation);
	}

	private static void ArmPageLayout()
	{
		float screenW = 2f * faceHalfW * spot.lossyScale.x, screenH = 2f * faceHalfH * spot.lossyScale.x;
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
		// the quest (and the duty under it) fitted into the room above the dots
		float room = pageH - 40f;
		float y0 = float.MaxValue, y1 = float.MinValue;
		foreach (UnityEngine.UI.Graphic g in questHolder.GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
		{
			if (g == null || !g.enabled)
			{
				continue;
			}
			Rect rect = g.rectTransform.rect;
			float a = questHolder.InverseTransformPoint(g.rectTransform.TransformPoint(rect.min)).y, b = questHolder.InverseTransformPoint(g.rectTransform.TransformPoint(rect.max)).y;
			y0 = Mathf.Min(y0, a, b);
			y1 = Mathf.Max(y1, a, b);
		}
		float sc = y0 <= y1 && y1 - y0 > room ? Mathf.Max(0.3f, room / (y1 - y0)) : 1f;
		questHolder.localScale = new Vector3(sc, sc, 1f);
		if (y0 <= y1 && Mathf.Abs(sc - fitLogged) > 0.05f)
		{
			fitLogged = sc;
			Plugin.L.LogInfo("Watch: on the armband the tracked quest is " + (y1 - y0).ToString("F0") + " px tall, the room " + room.ToString("F0") + " px: scaled "
				+ sc.ToString("F2") + " (1 px = " + (k / VRRig.S * 1000f).ToString("F3") + " mm)");
		}
	}

	// the watch's layout of the pages (over the watch), put back when the watch is the arm display again
	private static void WatchPageLayout()
	{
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
		float big = 0f, small = float.MaxValue;
		int n = 0;
		foreach (TMPro.TextMeshProUGUI t in pagesRoot.GetComponentsInChildren<TMPro.TextMeshProUGUI>(false))
		{
			if (t == null || !t.enabled || string.IsNullOrEmpty(t.text) || t.color.a < 0.1f)
			{
				continue;
			}
			float mm = t.fontSize * t.rectTransform.lossyScale.y / VRRig.S * 1000f * 0.7f;
			big = Mathf.Max(big, mm);
			small = Mathf.Min(small, mm);
			n++;
		}
		r.Add(n == 0 ? "FAIL armband text: none shown on page " + page : (big >= 4f ? "PASS" : "FAIL") + " armband text: " + n + " lines, capital height " + big.ToString("F1") + " mm the biggest, "
			+ small.ToString("F1") + " mm the smallest (want 4 mm for the main lines)");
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
}
