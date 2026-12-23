using Il2CppInterop.Runtime;
using System.Collections.Generic;
using System.Text;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The armband's tracker and effects pages are the game's own pieces, fitted to the slate's screen (watch47).
//
// How the game sizes them (read from HudMenu.prefab, HudQuestObjective.prefab and BuffItem.prefab in the game's
// assets, .decomp/ui/out3, and the game's code):
// - The quest tracker (HudQuestTracker) is 500 px wide, its height from a ContentSizeFitter (vertical: preferred).
//   Its parts have fixed widths of their own (CurrentQuest 500, the objectives 424, each HudQuestObjective 400, the
//   name's label 180 to 300), so a wider or narrower tracker doesn't wrap its text again: the widths aren't driven
//   by the tracker's. Its objectives sit in ScrollMaskObjectives (500 x 150, a RectMask2D).
// - The duty tracker (ActivityTracker) is 500 px wide too, a vertical layout of its header (the title a fixed 360 px,
//   LayoutElement), the rows (ActivityContent, sized by SetupActivityContent from the row count:
//   GetWrappedContentSize) and the shortcut.
// - An effect (BuffItem) is a 500 x 100 row: the 76 px icon with its time under it (TimeText, 18 px, auto-sized)
//   and the name and description in one text (BuffTitleAndDescription, 370 x 100, 24 px, auto-sized: a long text
//   shrinks to fit the box), in the list BuffTip builds (_buffItems).
// So the pages are fitted by scaling the game's piece as a whole, never cropped: the tracker whole in the room under
// the bar (FitWhole), each effect alone in a window of exactly its own size (FitEffect), the list behind it clipped
// to that window, a slide up or down moving one effect.
internal static partial class Watch
{
	// below this capital height a tracker too long for the screen slides instead of shrinking further
	private static float roomCentre;
	private static int fxIndex, fxCount, fxLast, fxMaxStart;
	private static bool fxPast;
	private static RectTransform fxWindow;
	private static TextMeshProUGUI fxCounter;
	private static BuffItem fxShown;
	private static string fitWholeKey = "", fxKey = "";
	private static float fitLogAt, fxLogAt;

	// which of a piece's graphics reach furthest left and right (a tracker wider than its 500 px)
	private static void LogWidest(RectTransform h)
	{
		var sb = new StringBuilder("Watch: the tracker's widest parts:");
		foreach (Graphic g in h.GetComponentsInChildren<Graphic>(false))
		{
			if (g == null || !g.enabled || g.color.a <= 0.01f)
			{
				continue;
			}
			UnityEngine.Rect r = g.rectTransform.rect;
			Vector3 a = h.InverseTransformPoint(g.rectTransform.TransformPoint(r.min)), b = h.InverseTransformPoint(g.rectTransform.TransformPoint(r.max));
			if (Mathf.Min(a.x, b.x) < -260f || Mathf.Max(a.x, b.x) > 260f)
			{
				sb.Append(' ').Append(g.transform.parent != null ? g.transform.parent.name + "/" : "").Append(g.name).Append(" x ").Append(Mathf.Min(a.x, b.x).ToString("F0")).Append("..").Append(Mathf.Max(a.x, b.x).ToString("F0"))
					.Append(" a ").Append(g.color.a.ToString("F2")).Append(';');
			}
		}
		Plugin.L.LogInfo(sb.ToString());
	}

	// the drawn bounds of what a piece shows (its active graphics, in holder's space), and its smallest text
	private static bool Bounds(RectTransform holder, Transform under, out UnityEngine.Rect b, out float font)
	{
		float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
		font = float.MaxValue;
		foreach (Graphic g in under.GetComponentsInChildren<Graphic>(false))
		{
			if (g == null || !g.enabled || g.color.a <= 0.01f)
			{
				continue;
			}
			TMP_Text tx = g.TryCast<TMP_Text>();
			if (tx != null)
			{
				if (string.IsNullOrWhiteSpace(tx.text))
				{
					continue;
				}
				font = Mathf.Min(font, tx.fontSize * Mathf.Abs(tx.rectTransform.lossyScale.y / holder.lossyScale.y));
				// the letters too: a long text the game sizes down can still run past its own box (watch47's rig)
				Bounds tb = tx.textBounds;
				if (tb.size.x > 0f)
				{
					foreach (Vector3 c in new[] { tb.min, tb.max })
					{
						Vector3 p = holder.InverseTransformPoint(tx.rectTransform.TransformPoint(c));
						x0 = Mathf.Min(x0, p.x);
						x1 = Mathf.Max(x1, p.x);
						y0 = Mathf.Min(y0, p.y);
						y1 = Mathf.Max(y1, p.y);
					}
				}
			}
			UnityEngine.Rect r = g.rectTransform.rect;
			RectTransform gr = g.rectTransform;
			if (gr.anchorMin == Vector2.zero && gr.anchorMax == Vector2.one && (gr.sizeDelta.x > 0f || gr.sizeDelta.y > 0f))
			{
				// a backdrop stretched over its panel and set to reach past it (the duty tracker's Background: 220 x 40 px
				// more than the panel, its soft glow): measured as the panel it backs, so its glow can't shrink the panel
				r = new UnityEngine.Rect(r.x + Mathf.Max(0f, gr.sizeDelta.x) / 2f, r.y + Mathf.Max(0f, gr.sizeDelta.y) / 2f,
					r.width - Mathf.Max(0f, gr.sizeDelta.x), r.height - Mathf.Max(0f, gr.sizeDelta.y));
			}
			foreach (Vector2 c in new[] { r.min, r.max, new Vector2(r.xMin, r.yMax), new Vector2(r.xMax, r.yMin) })
			{
				Vector3 p = holder.InverseTransformPoint(g.rectTransform.TransformPoint(c));
				x0 = Mathf.Min(x0, p.x);
				x1 = Mathf.Max(x1, p.x);
				y0 = Mathf.Min(y0, p.y);
				y1 = Mathf.Max(y1, p.y);
			}
		}
		b = UnityEngine.Rect.MinMaxRect(x0, y0, x1, y1);
		return x0 <= x1;
	}

	/// <summary>The tracker as the game draws it, scaled whole into the room and centred (never cut at a side); only
	/// if that would bring its smallest text under [UI] ArmbandTrackerText mm does it stay at that size, its top first, sliding up or
	/// down through the rest.</summary>
	private static void FitWhole(RectTransform h, float roomW, float roomH, out bool above, out bool below)
	{
		above = below = false;
		h.localScale = Vector3.one;
		if (!Bounds(h, h, out UnityEngine.Rect b, out float font))
		{
			return;
		}
		float w = Mathf.Max(1f, b.width), ht = Mathf.Max(1f, b.height);
		float sc = Mathf.Min(2f, Mathf.Min(roomW / w, roomH / ht));
		float least = font < float.MaxValue ? Plugin.ArmbandTrackerText.Value / (font * 0.7f * mmPerPx) : 0f;
		if (sc < least)
		{
			// never wider than the room: a long one slides up and down only
			sc = Mathf.Min(roomW / w, least);
		}
		h.localScale = new Vector3(sc, sc, 1f);
		float drawnH = ht * sc;
		if (drawnH <= roomH + 1f)
		{
			scroll = scrollMax = 0f;
			h.anchoredPosition = new Vector2(-b.center.x * sc, -b.center.y * sc);
		}
		else
		{
			scrollMax = drawnH - roomH;
			scrollStep = roomH * 0.85f;
			scroll = atEnd && scroll > 0f ? scrollMax : Mathf.Clamp(scroll, 0f, scrollMax);
			h.anchoredPosition = new Vector2(-b.center.x * sc, roomH * 0.5f - b.yMax * sc + scroll);
			above = scroll > 0.5f;
			below = scroll < scrollMax - 0.5f;
		}
		string key = (int)(sc * 20f) + "/" + (int)(w / 8f) + "x" + (int)(ht / 8f) + "/" + (int)(scrollMax / 8f);
		if (key != fitWholeKey && Time.unscaledTime >= fitLogAt)
		{
			fitWholeKey = key;
			fitLogAt = Time.unscaledTime + 2f;
			if (w > ArmPageWidth)
			{
				LogWidest(h);
			}
			Plugin.L.LogInfo("Armband page: tracker, the game's panel " + w.ToString("F0") + " x " + ht.ToString("F0") + " px, in the room " + roomW.ToString("F0") + " x " + roomH.ToString("F0")
				+ " px: scaled " + sc.ToString("F2") + " (whole: " + Mathf.Min(roomW / w, roomH / ht).ToString("F2") + "), its smallest text " + (font < float.MaxValue ? font.ToString("F0") + " px, "
				+ (font * 0.7f * sc * mmPerPx).ToString("F1") + " mm capitals" : "-") + (scrollMax > 0f ? ", " + scrollMax.ToString("F0") + " px more under it to slide to (taller than the screen; never wider)" : ", all of it inside the screen")
				+ (w * sc > roomW + 1f ? ", WIDER than the screen by " + (w * sc - roomW).ToString("F0") + " px" : ""));
		}
	}

	// the game's effect rows shown now, in the list's order
	private static List<BuffItem> EffectRows()
	{
		var r = new List<BuffItem>();
		if (!pieces.TryGetValue("buffs", out Piece p) || p.T == null || p.T.WasCollected || TestNoEffects)
		{
			return r;
		}
		BuffTip bt = p.T.GetComponent<BuffTip>();
		var items = bt != null ? bt._buffItems : null;
		if (items == null)
		{
			return r;
		}
		for (int i = 0; i < items.Count; i++)
		{
			BuffItem bi = items[i];
			if (bi != null && bi.gameObject.activeInHierarchy)
			{
				r.Add(bi);
			}
		}
		return r;
	}

	/// <summary>One effect on the screen: the game's own entry, scaled whole to the room, in a window its own size (the
	/// rows above and below it, and the list round it, clipped away); its place in the list under it ("2 / 5").</summary>
	private static void FitEffect(float roomW, float roomH, float dotsY, out bool above, out bool below)
	{
		above = below = false;
		if (fxWindow == null || fxWindow.WasCollected)
		{
			fxWindow = Child("EffectWindow", clipRoom, Vector2.zero, Vector2.one);
			fxWindow.gameObject.AddComponent<RectMask2D>();
			fxCounter = Label(pagesRoot, "EffectCount", Vector2.zero, 24f, UiLook.Frame);
			fxCounter.rectTransform.sizeDelta = new Vector2(130f, 30f);
			fxCounter.alignment = TextAlignmentOptions.Right;
		}
		if (buffHolder.parent == null || buffHolder.parent.Pointer != fxWindow.Pointer)
		{
			buffHolder.SetParent(fxWindow, false);
		}
		bool on = PagesOnScreen && page == 1 && buffHolder.gameObject.activeSelf;
		List<BuffItem> rows = on ? EffectRows() : new List<BuffItem>();
		fxCount = rows.Count;
		fxCounter.gameObject.SetActive(on && fxCount > 1);
		if (!on || fxCount == 0)
		{
			fxShown = null;
			return;
		}
		buffHolder.localScale = Vector3.one;
		// each row's rectangle (its graphics and its own rect: the game lays the next row against it), the list's space
		var rects = new List<UnityEngine.Rect>();
		float font = float.MaxValue;
		foreach (BuffItem bi in rows)
		{
			UnityEngine.Rect rr = default;
			if (Bounds(buffHolder, bi.transform, out UnityEngine.Rect gb, out float f1))
			{
				font = Mathf.Min(font, f1);
				RectTransform ir = bi.GetComponent<RectTransform>();
				UnityEngine.Rect r = ir.rect;
				Vector3 a = buffHolder.InverseTransformPoint(ir.TransformPoint(r.min)), c = buffHolder.InverseTransformPoint(ir.TransformPoint(r.max));
				rr = UnityEngine.Rect.MinMaxRect(Mathf.Min(gb.xMin, a.x, c.x), Mathf.Min(gb.yMin, a.y, c.y), Mathf.Max(gb.xMax, a.x, c.x), Mathf.Max(gb.yMax, a.y, c.y));
			}
			rects.Add(rr);
		}
		float fill = Mathf.Clamp(Plugin.ArmbandEffectFit.Value, 10f, 100f) / 100f;
		fxIndex = Mathf.Clamp(fxIndex, 0, fxCount - 1);
		UnityEngine.Rect b;
		float sc;
		if (OnPhone)
		{
			// the phone (watch50): as many whole entries as fit, stacked as the game lays them out, each scaled to the
			// room's width; a slide steps one entry and never past the last screenful (no half entry ever shows)
			float wMax = 1f;
			foreach (UnityEngine.Rect r in rects)
			{
				wMax = Mathf.Max(wMax, r.width);
			}
			sc = fill * Mathf.Min(2f, roomW / wMax);
			fxMaxStart = fxCount - 1;
			UnityEngine.Rect tail = rects[fxCount - 1];
			for (int i = fxCount - 2; i >= 0; i--)
			{
				UnityEngine.Rect u = Union(tail, rects[i]);
				if (u.height * sc > roomH)
				{
					break;
				}
				tail = u;
				fxMaxStart = i;
			}
			fxIndex = Mathf.Min(fxIndex, fxMaxStart);
			b = rects[fxIndex];
			fxLast = fxIndex;
			for (int i = fxIndex + 1; i < fxCount; i++)
			{
				UnityEngine.Rect u = Union(b, rects[i]);
				if (u.height * sc > roomH)
				{
					break;
				}
				b = u;
				fxLast = i;
			}
			if (b.height * sc > roomH)
			{
				// one entry taller than the room: shrunk to fit it whole
				sc = roomH / Mathf.Max(1f, b.height);
			}
		}
		else
		{
			b = rects[fxIndex];
			fxLast = fxMaxStart = fxIndex;
			sc = fill * Mathf.Min(2f, Mathf.Min(roomW / Mathf.Max(1f, b.width), roomH / Mathf.Max(1f, b.height)));
		}
		BuffItem item = rows[fxIndex];
		fxShown = item;
		buffHolder.localScale = new Vector3(sc, sc, 1f);
		buffHolder.anchoredPosition = -b.center * sc;
		// on the phone the window at the room's top, else in its middle
		fxWindow.anchoredPosition = OnPhone ? new Vector2(0f, (roomH - b.height * sc) * 0.5f) : Vector2.zero;
		fxWindow.sizeDelta = new Vector2(b.width * sc + 2f, b.height * sc + 2f);
		fxPast = b.width * sc > roomW + 1f || b.height * sc > roomH + 1f;
		above = fxIndex > 0;
		below = OnPhone ? fxLast < fxCount - 1 : fxIndex < fxCount - 1;
		fxCounter.text = fxLast > fxIndex ? (fxIndex + 1) + "-" + (fxLast + 1) + " / " + fxCount : (fxIndex + 1) + " / " + fxCount;
		// left of the screen's rounded corner and the gold more mark (watch47's rig: "2 / 2" ran into the corner)
		fxCounter.rectTransform.anchoredPosition = new Vector2(ArmPageWidth * 0.5f - 110f, dotsY);
		string key = fxIndex + "/" + fxCount + "/" + (int)(sc * 20f) + "/" + (int)(b.width / 8f) + "x" + (int)(b.height / 8f);
		if (key != fxKey && Time.unscaledTime >= fxLogAt)
		{
			fxKey = key;
			fxLogAt = Time.unscaledTime + 2f;
			TMP_Text td = item._titleAndDescription != null ? item._titleAndDescription._tmp : null;
			Plugin.L.LogInfo("Armband page: effect " + (fxIndex + 1) + " of " + fxCount + " (" + (td != null ? td.GetParsedText().Replace("\n", " / ") : "?") + "), the game's entry "
				+ b.width.ToString("F0") + " x " + b.height.ToString("F0") + " px in the room " + roomW.ToString("F0") + " x " + roomH.ToString("F0") + " px: scaled " + sc.ToString("F2")
				+ ", its smallest text " + (font < float.MaxValue ? font.ToString("F0") + " px, " + (font * 0.7f * sc * mmPerPx).ToString("F1") + " mm capitals" : "-")
				+ (b.width * sc > roomW + 1f || b.height * sc > roomH + 1f ? ", PAST the screen" : ", inside the screen"));
		}
	}

	/// <summary>A slide up (+1: the next effect) or down (-1) on the effects page: one effect a slide.</summary>
	private static bool EffectStep(int dir)
	{
		if (fxCount == 0)
		{
			return false;
		}
		int was = fxIndex;
		fxIndex = Mathf.Clamp(fxIndex + dir, 0, OnPhone ? Mathf.Clamp(fxMaxStart, 0, fxCount - 1) : fxCount - 1);
		Plugin.L.LogInfo("Watch: slid " + (dir > 0 ? "up" : "down") + " on the effects page: " + (fxIndex == was ? "at the " + (dir > 0 ? "last" : "first") + " effect" : "effect " + (fxIndex + 1) + " of " + fxCount));
		return true;
	}

	private static UnityEngine.Rect Union(UnityEngine.Rect a, UnityEngine.Rect b) =>
		UnityEngine.Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

	// ---- the test rig ----

	/// <summary>The test rig: the armband screen's four corners in the world (false when it isn't shown).</summary>
	internal static bool TestScreenCorners(out Vector3[] c)
	{
		c = null;
		if (!armApplied || spot == null || spot.WasCollected || !Shown)
		{
			return false;
		}
		float sc = spot.lossyScale.x;
		Vector3 r = spot.right * (faceHalfW * sc), u = spot.up * (faceHalfH * sc);
		c = new[] { spot.position - r - u, spot.position + r - u, spot.position + r + u, spot.position - r + u };
		return true;
	}

	// the texts the page shows now (the effect shown, the tracker, the wallet, or the empty line)
	private static List<TMP_Text> PageTexts()
	{
		var r = new List<TMP_Text>();
		Transform under = page == 1 ? (fxShown != null && !fxShown.WasCollected ? fxShown.transform : null) : page == 0 ? questHolder : walletHolder;
		if (under != null && under.gameObject.activeInHierarchy)
		{
			foreach (TMP_Text t in under.GetComponentsInChildren<TMP_Text>(false))
			{
				if (t != null && t.enabled && !string.IsNullOrWhiteSpace(t.text) && t.color.a > 0.1f)
				{
					r.Add(t);
				}
			}
		}
		if (emptyText != null && emptyText.gameObject.activeInHierarchy)
		{
			r.Add(emptyText);
		}
		return r;
	}

	// a text's drawn letters inside the screen's room (or the effect's window)? false: some are cut at an edge
	private static bool TextInside(TMP_Text t, out string where)
	{
		where = "";
		RectTransform room = page == 1 && fxWindow != null && t.transform.IsChildOf(fxWindow) ? fxWindow : clipRoom;
		t.ForceMeshUpdate();
		Bounds tb = t.textBounds;
		if (tb.size.x <= 0f)
		{
			return true;
		}
		UnityEngine.Rect rr = room.rect;
		float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
		foreach (Vector3 c in new[] { tb.min, tb.max, new Vector3(tb.min.x, tb.max.y, 0f), new Vector3(tb.max.x, tb.min.y, 0f) })
		{
			Vector3 p = room.InverseTransformPoint(t.rectTransform.TransformPoint(c));
			x0 = Mathf.Min(x0, p.x);
			x1 = Mathf.Max(x1, p.x);
			y0 = Mathf.Min(y0, p.y);
			y1 = Mathf.Max(y1, p.y);
		}
		var cut = new List<string>();
		if (x0 < rr.xMin - 1f)
		{
			cut.Add("left");
		}
		if (x1 > rr.xMax + 1f)
		{
			cut.Add("right");
		}
		if (y1 > rr.yMax + 1f)
		{
			cut.Add("top");
		}
		if (y0 < rr.yMin - 1f)
		{
			cut.Add("bottom");
		}
		where = string.Join(", ", cut);
		return cut.Count == 0;
	}

	/// <summary>The test rig: each text the page shows, its capital height and whether any of it is cut at an edge.</summary>
	internal static string TestPageText()
	{
		var sb = new StringBuilder("page " + page + (page == 1 ? " effect " + (fxIndex + 1) + " of " + fxCount : "") + ": ");
		foreach (TMP_Text t in PageTexts())
		{
			bool ok = TextInside(t, out string where);
			float mm = t.fontSize * t.rectTransform.lossyScale.y / VRRig.S * 1000f * 0.7f;
			sb.Append(" | ").Append(t.name).Append(" \"").Append(t.GetParsedText().Replace("\n", " / ")).Append("\" ").Append(mm.ToString("F1")).Append(" mm")
				.Append(t.isTextTruncated ? " (cut short with ...)" : "").Append(ok ? "" : " CUT at the " + where);
		}
		return sb.ToString();
	}

	/// <summary>The test rig's text check: the smallest and biggest capital height, and nothing cut.</summary>
	private static void TestTextCheck(List<string> r)
	{
		float big = 0f, small = float.MaxValue;
		int n = 0;
		var cuts = new List<string>();
		foreach (TMP_Text t in PageTexts())
		{
			float mm = t.fontSize * t.rectTransform.lossyScale.y / VRRig.S * 1000f * 0.7f;
			big = Mathf.Max(big, mm);
			small = Mathf.Min(small, mm);
			n++;
			if (!TextInside(t, out string where))
			{
				cuts.Add(t.name + " at the " + where);
			}
		}
		if (n == 0)
		{
			r.Add("FAIL armband text: none shown on page " + page);
			return;
		}
		r.Add((cuts.Count == 0 ? "PASS" : "FAIL") + " armband text inside the screen: " + n + " texts" + (cuts.Count == 0 ? ", none cut" : ", cut: " + string.Join("; ", cuts))
			+ (page == 0 && scrollMax > 0f ? " (a slide shows more: " + scrollMax.ToString("F0") + " px)" : ""));
		r.Add("INFO armband text height: capitals " + small.ToString("F1") + " mm the smallest, " + big.ToString("F1") + " mm the biggest" + (small < 3f ? " (the smallest under 3 mm)" : ""));
		r.Add("INFO armband text drawn: " + TestPageText());
	}

	private static List<List<string>> dutySaved;
	private static string dutyTitleSaved;
	private static bool dutyShown;
	private static UnityEngine.Events.UnityAction<ListBase.ListEventData> dutyRowFill;

	/// <summary>The test rig only: the tracked duty's rows replaced by n stand-in rows in the lists the game's duty
	/// tracker (ActivityTracker) builds its rows from (_desc, _progr, _completionStates, _titleRows, ...), laid out by
	/// the game (SetupActivityContent); long: a long name and long rows. Only its UI, never the save; -1 puts the
	/// game's rows back.</summary>
	internal static string TestDuty(int n, bool longText)
	{
		ActivityTracker at = hud != null && !hud.WasCollected ? hud._activityTracker : null;
		if (at == null || activityHolder == null || !activityHolder.gameObject.activeInHierarchy)
		{
			return "FAIL stand-in duty: the duty tracker isn't on the tracker page (open page 0 first)";
		}
		if (n >= 0 && !at.gameObject.activeSelf)
		{
			// nothing tracked in the save: the game's duty tracker shown for the stand-in only (hidden again by "off")
			at.gameObject.SetActive(true);
			dutyShown = true;
			// its row height, which the game sets when it starts tracking (Init...: DefaultRowHeight 48); 0 left the
			// stand-in's rows 0 px tall (watch47's rig)
			if (at._rowHeight < 1f)
			{
				at._rowHeight = 48f;
			}
			// and its row filler, which the game hooks to the row list only when it starts tracking (TryShow:
			// OnItemData += OnObjectiveItemData); without it the stand-in's rows stayed blank (watch47's rig)
			if (at._objectiveProgress != null && dutyRowFill == null)
			{
				ActivityTracker owner = at;
				dutyRowFill = DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<ListBase.ListEventData>>(
					new System.Action<ListBase.ListEventData>(e => owner.OnObjectiveItemData(e)));
				at._objectiveProgress.OnItemData.AddListener(dutyRowFill);
			}
		}
		TMP_Text name = at._trackedName != null ? at._trackedName._tmp : null;
		var desc = at._desc;
		var progr = at._progr;
		var states = at._completionStates;
		var heads = at._titleRows;
		var extra = at._extra;
		var icons = at._icons;
		var colours = at._colorPresets;
		if (n < 0)
		{
			if (dutySaved == null)
			{
				return "stand-in duty: was off";
			}
			desc.Clear();
			progr.Clear();
			extra.Clear();
			icons.Clear();
			foreach (string s in dutySaved[0])
			{
				desc.Add(s);
			}
			foreach (string s in dutySaved[1])
			{
				progr.Add(s);
			}
			foreach (string s in dutySaved[2])
			{
				extra.Add(s);
			}
			foreach (string s in dutySaved[3])
			{
				icons.Add(s);
			}
			states.Clear();
			heads.Clear();
			colours.Clear();
			foreach (string s in dutySaved[4])
			{
				states.Add((ObjectiveProgress.CompletionState)int.Parse(s));
			}
			foreach (string s in dutySaved[5])
			{
				heads.Add(s == "1");
			}
			foreach (string s in dutySaved[6])
			{
				colours.Add((ObjectiveProgress.ColorPreset)int.Parse(s));
			}
			if (name != null)
			{
				name.text = dutyTitleSaved;
			}
			at.SetupActivityContent(desc.Count, 48f);
			dutySaved = null;
			if (dutyShown)
			{
				dutyShown = false;
				if (dutyRowFill != null && at._objectiveProgress != null)
				{
					at._objectiveProgress.OnItemData.RemoveListener(dutyRowFill);
				}
				dutyRowFill = null;
				at.gameObject.SetActive(false);
			}
			return "stand-in duty off: the game's " + desc.Count + " rows back";
		}
		if (dutySaved == null)
		{
			dutySaved = new List<List<string>>();
			for (int i = 0; i < 7; i++)
			{
				dutySaved.Add(new List<string>());
			}
			for (int i = 0; i < desc.Count; i++)
			{
				dutySaved[0].Add(desc[i]);
			}
			for (int i = 0; i < progr.Count; i++)
			{
				dutySaved[1].Add(progr[i]);
			}
			for (int i = 0; i < extra.Count; i++)
			{
				dutySaved[2].Add(extra[i]);
			}
			for (int i = 0; i < icons.Count; i++)
			{
				dutySaved[3].Add(icons[i]);
			}
			for (int i = 0; i < states.Count; i++)
			{
				dutySaved[4].Add(((int)states[i]).ToString());
			}
			for (int i = 0; i < heads.Count; i++)
			{
				dutySaved[5].Add(heads[i] ? "1" : "0");
			}
			for (int i = 0; i < colours.Count; i++)
			{
				dutySaved[6].Add(((int)colours[i]).ToString());
			}
			dutyTitleSaved = name != null ? name.text : "";
		}
		desc.Clear();
		progr.Clear();
		extra.Clear();
		icons.Clear();
		states.Clear();
		heads.Clear();
		colours.Clear();
		for (int i = 0; i < n; i++)
		{
			desc.Add(longText ? "Stand-in row " + (i + 1) + ": gather what the villager asked for and bring it back to them" : "Stand-in row " + (i + 1));
			progr.Add((i + 1) + "/5");
			extra.Add("");
			icons.Add(i < dutySaved[3].Count ? dutySaved[3][0] : "");
			states.Add(i == 0 ? ObjectiveProgress.CompletionState.Complete : ObjectiveProgress.CompletionState.Incomplete);
			heads.Add(false);
			colours.Add(dutySaved[6].Count > 0 ? (ObjectiveProgress.ColorPreset)int.Parse(dutySaved[6][0]) : default);
		}
		if (name != null)
		{
			name.text = longText ? "A stand-in duty with a long name that runs over two lines" : "Stand-in duty";
		}
		// laid out first: the rows take their width from their parent (OnObjectiveItemData), 0 before a layout pass
		LayoutRebuilder.ForceRebuildLayoutImmediate(at.GetComponent<RectTransform>());
		at.SetupActivityContent(n, 48f);
		LayoutRebuilder.ForceRebuildLayoutImmediate(at.GetComponent<RectTransform>());
		at.SetupActivityContent(n, 48f);
		scroll = 0f;
		return "stand-in duty: " + n + " rows" + (longText ? ", long texts" : "") + " in the game's duty tracker";
	}
}
