using System;
using System.Collections.Generic;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The pages on a screen (watch50: the chest phone's, Watch.Screens): the screen's drawing (its frame, face and the
// energy bar along the top), the pages laid out under the bar and put on the screen after the body's pose, each page
// fitted to the room left (Watch.PageFit), a slide up or down through a page taller than that; and the watch's own
// layout of the pages over it, put back when they leave a screen. The badge and the online dot's place on the watch.
internal static partial class Watch
{
	// the bar's band at the top of the screen, as a share of the screen's width (the pages are under it)
	private const float ScreenBarBand = 0.13f;

	// the badge and the online dot: their size unit and corners on the watch's face
	private static float DotUnit => faceHalfW;

	private static Vector3 DotPlace(bool right)
	{
		return right ? new Vector3(faceHalfW * 0.55f, faceHalfH - faceHalfW * 0.6f, -0.0005f) : new Vector3(-faceHalfW * 0.6f, faceHalfH - faceHalfW * 0.45f, -0.0005f);
	}

	// the game's worn watch left as it is (only the phone's pages: the watch not drawn)
	private static void ShowGameWatch()
	{
		if (gameWatch != null && !gameWatch.WasCollected && !gameWatch.enabled)
		{
			gameWatch.enabled = true;
		}
		// (looked for again when ours is drawn)
		gameWatch = null;
		gameWatchLookAt = 0f;
	}

	// the corner radius and where the bar may reach (shares of the width): the phone's screen sets its own (Watch.Screens)
	private static float screenCorner = 0.05f, screenBarEnd = 0.46f, screenIconX = -0.44f, screenIconY = 0.075f;

	// A screen's face (its width's units: x from the middle, y down from the top, t its height): the navy face in a
	// lavender rim, round cornered; the energy bar along the top, its icon at the left, as the flat HUD lays it out.
	private static void DrawScreen(ref Texture2D tex, int texW, int texH, string name)
	{
		int w = texW + 2 * TexPad, h = texH + 2 * TexPad;
		bool fresh = false;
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
			fresh = true;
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
		Rgba frameC = Rgba.Of(UiLook.Frame), faceC = Rgba.Of(UiLook.Face);
		Rgba clear = new Rgba(frameC.R, frameC.G, frameC.B, 0f);
		float corner = screenCorner, inner = Math.Max(0.004f, screenCorner - 0.01f);
		int n = barParts.Count;
		Rgba BasePx(int xx, int yy)
		{
			float x = (xx + 0.5f - TexPad) / px - 0.5f;
			float y = (h - TexPad - (yy + 0.5f)) / px;
			float outer = Cover(RoundRect(x, y - t * 0.5f, 0.5f, t * 0.5f, corner), px);
			if (outer <= 0f)
			{
				return clear;
			}
			Rgba c = Over(frameC, faceC, Cover(RoundRect(x, y - t * 0.5f, 0.5f - 0.012f, t * 0.5f - 0.012f, inner), px));
			c.A = outer;
			return c;
		}
		Rgba PartsPx(int xx, int yy, Rgba c)
		{
			float x = (xx + 0.5f - TexPad) / px - 0.5f;
			float y = (h - TexPad - (yy + 0.5f)) / px;
			float al = x - iconX, ac = iconY - y;
			for (int i = 0; i < n; i++)
			{
				BarPart p = barParts[i];
				if (al < p.A0 || al >= p.A1 || ac < p.C0 || ac >= p.C1)
				{
					continue;
				}
				float pw = p.A1 - p.A0, ph = p.C1 - p.C0;
				Rgba sc = Sample(p, (al - p.A0) / pw, (ac - p.C0) / ph, pw, ph, k);
				c = Over(c, sc, sc.A);
			}
			return c;
		}
		// the bar's rectangle on the texture: x = iconX + al, y = iconY - ac
		int bx0 = 0, by0 = 0, bx1 = 0, by1 = 0;
		if (n > 0)
		{
			float a0 = float.MaxValue, a1 = float.MinValue, c0 = float.MaxValue, c1 = float.MinValue;
			foreach (BarPart p in barParts)
			{
				a0 = Math.Min(a0, p.A0);
				a1 = Math.Max(a1, p.A1);
				c0 = Math.Min(c0, p.C0);
				c1 = Math.Max(c1, p.C1);
			}
			PixelBox(iconX + a0, iconX + a1, iconY - c1, iconY - c0, px, h, out bx0, out by0, out bx1, out by1);
		}
		if (!screenPaint.TryGetValue(name, out Painter pt))
		{
			screenPaint[name] = pt = new Painter();
		}
		string key = w + "x" + h + "/" + corner + "/" + ColourKey(UiLook.Frame) + "/" + ColourKey(UiLook.Face);
		Paint(pt, tex, fresh, w, h, key, BasePx, PartsPx, bx0, by0, bx1, by1);
	}

	private static readonly Dictionary<string, Painter> screenPaint = new Dictionary<string, Painter>();

	// the distance from a rounded rectangle round the middle (half sizes hx, hy, corners r); - inside
	private static float RoundRect(float x, float y, float hx, float hy, float r)
	{
		float qx = Math.Abs(x) - hx + r, qy = Math.Abs(y) - hy + r;
		float ox = Math.Max(qx, 0f), oy = Math.Max(qy, 0f);
		return MathF.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0f) - r;
	}

	// The pages on the screen, under the bar: as wide as the screen, as tall as is left.
	private static float pageH = PageWidth;
	private const float ScreenPageWidth = 520f;

	/// <summary>After the drawn body is posed (VRRig.BeforeRender, after PoseUpdated: FullBody.Pose): the pages put on
	/// the screen again, in the same step as the body and the screen, so they don't trail it a frame behind (watch42 in
	/// the headset: the pages lagged behind the screen as the arm moved).</summary>
	internal static void AfterPose()
	{
		// watch49: the phone is put in its place here too, after the body's pose
		ScreensAfterPose();
		if (PagesOnScreen && pages != null && !pages.WasCollected && pages.gameObject.activeSelf && ScreenT != null && !ScreenT.WasCollected && Shown)
		{
			PutPagesOnScreen();
		}
	}

	private static void PutPagesOnScreen()
	{
		Transform st = ScreenT;
		float screenW = ScreenW;
		float bar = ScreenBarBand * screenW;
		float follow = touching && !slid ? Mathf.Clamp(drag * VRRig.S * 2f, -screenW / 3f, screenW / 3f) : 0f;
		float lift = 0.0015f * VRRig.S;
		pages.transform.SetPositionAndRotation(st.position - st.up * (bar * 0.5f) - st.forward * lift + st.right * follow, st.rotation);
	}

	private static void ScreenPageLayout()
	{
		float screenW = ScreenW, screenH = ScreenH;
		// (the pages' 600 px drawn over 520 px of the screen's width: watch41's test, "Nothing tracked" was 3.7 mm high)
		float k = screenW / ScreenPageWidth;
		float bar = ScreenBarBand * screenW;
		pageH = Mathf.Max(60f, (screenH - bar) / k);
		pagesRoot.sizeDelta = new Vector2(ScreenPageWidth, pageH);
		Transform t = pages.transform;
		// placed only after the body's pose (AfterPose): here, in the game's update, the drawn arm still has the
		// animation's pose (the test: 30 to 50 cm from where it is drawn)
		t.localScale = new Vector3(k, k, k);

		float y = 8f, dots = -pageH * 0.5f + 14f;
		questHolder.anchoredPosition = new Vector2(0f, y);
		buffHolder.anchoredPosition = new Vector2(0f, y);
		emptyText.rectTransform.anchoredPosition = new Vector2(0f, y);
		dot0.rectTransform.anchoredPosition = new Vector2(-32f, dots);
		dot1.rectTransform.anchoredPosition = new Vector2(0f, dots);
		dot2.rectTransform.anchoredPosition = new Vector2(32f, dots);
		// each page inside the screen under the energy bar, above the dots, cut at its edges, and no text under 4 mm (MinText): a page
		// that doesn't fit at that size shows its top part, with a mark at the edge with more, and a slide up or down
		// moves through it (Scroll)
		float roomW = ScreenPageWidth - 24f, roomH = pageH - 44f, centreY = 12f;
		if (page != 2)
		{
			// watch47: the tracker and an effect get the screen from just under the bar to just over the page dots,
			// nearly the screen's full width (the wallet keeps watch46's room)
			// (an effect: nearly the screen's full width, its place shown by "2 / 5" under it instead of the marks; the
			// tracker: a margin at the right for the gold marks, should it need a slide)
			roomW = page == 1 ? ScreenPageWidth - 20f : ScreenPageWidth - 60f;
			roomH = pageH - 30f;
			centreY = 11f;
		}
		bool phone = OnPhone;
		if (phone)
		{
			// the phone (Watch.Screens): the page from just under the status row to the bottom row (the dots and the
			// camera icon), nearly the screen's full width; the dots in the bottom row
			roomW = ScreenPageWidth - 28f;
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
		t.rectTransform.anchoredPosition = new Vector2(ScreenPageWidth * 0.5f - 16f, y);
		t.gameObject.SetActive(on);
	}

	/// <summary>A slide up (+1) or down (-1) on the screen's page: through a page taller than the screen.</summary>
	private static void Scroll(int dir)
	{
		if (PagesOnScreen && page == 1 && EffectStep(dir))
		{
			ScreenPageLayout();
			return;
		}
		float was = scroll;
		scroll = Mathf.Clamp(scroll + dir * scrollStep, 0f, scrollMax);
		atEnd = scroll >= scrollMax - 0.5f;
		Plugin.L.LogInfo("Watch: slid " + (dir > 0 ? "up" : "down") + " on the page: " + (scroll == was ? "at its " + (dir > 0 ? "end" : "top") : "moved to " + scroll.ToString("F0") + " of " + scrollMax.ToString("F0") + " px"));
		ScreenPageLayout();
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
			Plugin.L.LogInfo("Watch: on the screen the page " + h.name + " is " + w.ToString("F0") + " x " + ht.ToString("F0") + " px, the room " + roomW.ToString("F0") + " x "
				+ roomH.ToString("F0") + " px, its smallest text " + (font < float.MaxValue ? font.ToString("F0") : "-") + " px: scaled " + sc.ToString("F2")
				+ " (fitting: " + fit.ToString("F2") + ", the least for " + MinText + " mm text: " + least.ToString("F2") + ")"
				+ (scrollMax > 0f ? ", " + scrollMax.ToString("F0") + " px more under it to slide to" : "") + " (1 px = " + mmPerPx.ToString("F3") + " mm)");
		}
	}

	private static string fitKey = "";

	// the watch's layout of the pages (over the watch), put back when they leave a screen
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

	/// <summary>The test rig's target on the watch's display: x, y cm from its face's middle (x along its width, y up),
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

	internal static string TestState => "watch page " + page + " (" + (page == 0 ? "tracker" : page == 1 ? "effects" : "wallet") + "), pages shown "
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
