using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The armband's own tracker and effects pages (watch47). Up to watch46 these two pages were the game's HUD pieces
// (HudQuestTracker, ActivityTracker, BuffTip) scaled onto the slate's screen; laid out for a wide flat HUD, they were
// cut at the screen's sides and needed slides to read (his test of watch46: "barely anything is visible on effect or
// tracked activities"). Now they are laid out here for the screen, in the wallet page's style: text at the 4 mm
// least (MinText), wrapped inside the screen's width, never cut at its sides. The game's pieces stay where they were
// taken (still running, so their data stays live) but are not drawn (a CanvasGroup at alpha 0 over each).
//
// Where each piece of data comes from (read from the game's code in .decomp, see CLAUDE.md):
// - The tracked quest's name: HudQuestTracker._currentQuest (a CustomElement), its Texts[TextType.Title], which
//   SetCurrentQuestTitleAndImage fills with MissionSlotExtenstions.ResolveString of the mission's name.
// - Its steps: each shown HudQuestObjective under HudQuestTracker._content (RefreshCurrentQuestDisplay makes one per
//   MissionSlot.GetCurrentDescriptions entry and calls SetData): the text its own TextMeshPro shows, and from its
//   DescriptionInfo the progress (CurrentAmount / TargetAmount when HasProgress), Completed and Indentation.
// - A tracked duty (Dreamlight duty, event, collection, crafting, story, keyholes: ActivityTracker): its name is what
//   ActivityTracker._trackedName shows; its rows are the lists the tracker builds its rows from (OnObjectiveItemData
//   hands each index to ObjectiveProgress.Init): _desc (text), _progr (the progress, already formatted by the game),
//   _completionStates (2 = complete), _titleRows (a heading row), _extra (an extra label, e.g. "Claim").
// - Each active effect: the rows the game builds (BuffTip._buffItems, a BuffItem each). Its name and description are
//   what BuffItem.UpdateTitleAndDescription writes into _titleAndDescription: "<color=#..>NAME</color>" + newline +
//   description; its time left is what BuffItem.UpdateTime writes into _time ("1h30m", or "mm:ss" in the countdown
//   style; called here each half second so it ticks), else its uses left (_iconAmount); its icon is the texture the
//   game loaded into _iconAtlas (or _iconCharacterAtlas for a character's effect).
internal static partial class Watch
{
	private static RectTransform armTrack, armFx, fxDetail;
	private static TextMeshProUGUI trackTitle, fxDetailTitle, fxDetailText;
	private static Image trackRule, fxDetailBack, fxDetailRule;
	private static readonly List<TrackLineUi> trackLines = new List<TrackLineUi>();
	private static readonly List<FxRowUi> fxRows = new List<FxRowUi>();
	private static float ownReadAt, ownScroll, ownContentH, ownRoomH;
	private static readonly List<Vector2> ownStops = new List<Vector2>();
	private static string ownKey = "", ownLogged = "";
	// the effect whose description is open over the page (-1: none)
	private static int fxOpen = -1;
	private static float fontPx = 28f;

	private sealed class TrackLineUi
	{
		public RectTransform T;
		public TextMeshProUGUI Text, Count;
	}

	private sealed class FxRowUi
	{
		public RectTransform T;
		public RawImage Icon;
		public TextMeshProUGUI Name, Time;
	}

	/// <summary>What the tracker page shows, read from the game (or the test rig's stand-in).</summary>
	internal sealed class TrackData
	{
		public string Kind = "", Title = "";
		public readonly List<TrackRow> Rows = new List<TrackRow>();
		public TMP_SpriteAsset Sprites;
	}

	internal struct TrackRow
	{
		public string Text, Count;
		public bool Done, Heading;
		public int Indent;
	}

	private struct FxData
	{
		public string Name, Desc, Time;
		public Texture Icon;
		public Rect Uv;
	}

	private static readonly List<FxData> fxData = new List<FxData>();

	/// <summary>The test rig's stand-in tracked quest (cases his save lacks: long names, many steps); null: the game's.</summary>
	internal static TrackData TestTrack;

	/// <summary>The test rig: the stand-in effects get long names (their rows show them cut with "...").</summary>
	internal static bool TestLongNames;

	private static readonly Regex Tags = new Regex("<[^>]+>");

	// the game's piece stays live under its holder but isn't drawn
	private static void Undrawn(RectTransform holder)
	{
		if (holder == null || holder.WasCollected)
		{
			return;
		}
		CanvasGroup g = holder.GetComponent<CanvasGroup>() ?? holder.gameObject.AddComponent<CanvasGroup>();
		g.alpha = 0f;
		g.interactable = false;
		g.blocksRaycasts = false;
	}

	private static TextMeshProUGUI OwnText(RectTransform parent, string name, float size, Color color, TextAlignmentOptions align)
	{
		TextMeshProUGUI t = Child(name, parent, Vector2.zero, new Vector2(100f, 30f)).gameObject.AddComponent<TextMeshProUGUI>();
		RectTransform r = t.rectTransform;
		r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
		r.pivot = new Vector2(0f, 1f);
		t.alignment = align;
		t.fontSize = size;
		t.color = color;
		t.raycastTarget = false;
		t.richText = true;
		UiLook.UseGameFont(t);
		return t;
	}

	private static void BuildOwnPages()
	{
		if (armTrack != null && !armTrack.WasCollected)
		{
			return;
		}
		armTrack = Child("OwnTracker", clipRoom, Vector2.zero, Vector2.zero);
		armTrack.anchorMin = armTrack.anchorMax = new Vector2(0.5f, 1f);
		armTrack.pivot = new Vector2(0.5f, 1f);
		trackTitle = OwnText(armTrack, "Title", 30f, UiLook.QuestMark, TextAlignmentOptions.TopLeft);
		trackTitle.fontStyle = FontStyles.Bold;
		trackRule = Child("Rule", armTrack, Vector2.zero, Vector2.zero).gameObject.AddComponent<Image>();
		trackRule.color = UiLook.GoldLine;
		trackRule.raycastTarget = false;
		RectTransform rr = trackRule.rectTransform;
		rr.anchorMin = rr.anchorMax = new Vector2(0.5f, 1f);
		rr.pivot = new Vector2(0f, 1f);

		armFx = Child("OwnEffects", clipRoom, Vector2.zero, Vector2.zero);
		armFx.anchorMin = armFx.anchorMax = new Vector2(0.5f, 1f);
		armFx.pivot = new Vector2(0.5f, 1f);

		// the description of one effect, over the page: the face's navy, a gold line under its name
		fxDetail = Child("EffectDetail", clipRoom, Vector2.zero, Vector2.zero);
		fxDetail.anchorMin = Vector2.zero;
		fxDetail.anchorMax = Vector2.one;
		fxDetail.offsetMin = fxDetail.offsetMax = Vector2.zero;
		fxDetailBack = fxDetail.gameObject.AddComponent<Image>();
		fxDetailBack.color = UiLook.Face;
		fxDetailBack.raycastTarget = false;
		RectTransform body = Child("Body", fxDetail, Vector2.zero, Vector2.zero);
		body.anchorMin = body.anchorMax = new Vector2(0.5f, 1f);
		body.pivot = new Vector2(0.5f, 1f);
		fxDetailTitle = OwnText(body, "Name", 30f, UiLook.QuestMark, TextAlignmentOptions.TopLeft);
		fxDetailTitle.fontStyle = FontStyles.Bold;
		fxDetailRule = Child("Rule", body, Vector2.zero, Vector2.zero).gameObject.AddComponent<Image>();
		fxDetailRule.color = UiLook.GoldLine;
		fxDetailRule.raycastTarget = false;
		RectTransform dr = fxDetailRule.rectTransform;
		dr.anchorMin = dr.anchorMax = new Vector2(0.5f, 1f);
		dr.pivot = new Vector2(0f, 1f);
		fxDetailText = OwnText(body, "Text", 30f, UiLook.DescInk, TextAlignmentOptions.TopLeft);
		armTrack.gameObject.SetActive(false);
		armFx.gameObject.SetActive(false);
		fxDetail.gameObject.SetActive(false);
	}

	// which of our pages shows (0 tracker, 1 effects, else none)
	private static void OwnPage(int which)
	{
		if (armTrack == null || armTrack.WasCollected)
		{
			return;
		}
		armTrack.gameObject.SetActive(which == 0);
		armFx.gameObject.SetActive(which == 1);
		if (which != 1)
		{
			fxOpen = -1;
		}
		fxDetail.gameObject.SetActive(which == 1 && fxOpen >= 0);
	}

	// ---- reading the game ----

	private static TMP_Text TmpOf(TextBase b)
	{
		try
		{
			return b != null ? b._tmp : null;
		}
		catch
		{
			return null;
		}
	}

	private static string Clean(string s) => s == null ? "" : s.Trim();

	private static string Count(float v) => Mathf.Approximately(v, Mathf.Round(v)) ? ((int)Mathf.Round(v)).ToString("N0") : v.ToString("0.#");

	private static TrackData ReadQuest()
	{
		HudQuestTracker qt = hud != null && !hud.WasCollected ? hud._questTracker : null;
		if (qt == null)
		{
			return null;
		}
		var d = new TrackData { Kind = "quest" };
		try
		{
			CustomElement ce = qt._currentQuest;
			var texts = ce != null ? ce.Texts : null;
			if (texts != null && texts.ContainsKey(TextType.Title))
			{
				d.Title = Clean(texts[TextType.Title]);
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: the quest's name: " + ex.Message);
		}
		RectTransform content = qt._content;
		if (content == null)
		{
			return d;
		}
		foreach (HudQuestObjective o in content.GetComponentsInChildren<HudQuestObjective>(false))
		{
			if (o == null)
			{
				continue;
			}
			Meta.Missions.DescriptionInfo info = o.DescriptionInfo;
			TMP_Text pr = TmpOf(o.Progress), tot = TmpOf(o.Total);
			string text = null;
			foreach (TMP_Text t in o.GetComponentsInChildren<TMP_Text>(false))
			{
				if (t == null || (pr != null && t.Pointer == pr.Pointer) || (tot != null && t.Pointer == tot.Pointer) || string.IsNullOrWhiteSpace(t.text))
				{
					continue;
				}
				text = t.text;
				d.Sprites ??= t.spriteAsset;
				break;
			}
			if (string.IsNullOrWhiteSpace(text))
			{
				text = info != null ? info.Description : null;
			}
			if (string.IsNullOrWhiteSpace(text))
			{
				continue;
			}
			var row = new TrackRow { Text = Clean(text), Count = "" };
			if (info != null)
			{
				row.Done = info.Completed;
				row.Indent = Mathf.Clamp(info.Indentation, 0, 3);
				try
				{
					if (info.HasProgress && info.CurrentAmount.HasValue && info.TargetAmount.HasValue)
					{
						row.Count = Count(info.CurrentAmount.Value) + " / " + Count(info.TargetAmount.Value);
					}
				}
				catch
				{
				}
			}
			d.Rows.Add(row);
		}
		return d;
	}

	private static TrackData ReadDuty()
	{
		ActivityTracker at = hud != null && !hud.WasCollected ? hud._activityTracker : null;
		if (at == null)
		{
			return null;
		}
		var d = new TrackData { Kind = "duty" };
		TMP_Text name = TmpOf(at._trackedName);
		d.Title = name != null ? Clean(name.text) : "";
		var desc = at._desc;
		var progr = at._progr;
		var states = at._completionStates;
		var heads = at._titleRows;
		var extra = at._extra;
		int n = desc != null ? desc.Count : 0;
		for (int i = 0; i < n; i++)
		{
			string text = desc[i];
			if (string.IsNullOrWhiteSpace(text))
			{
				continue;
			}
			var row = new TrackRow { Text = Clean(text), Count = progr != null && i < progr.Count ? Clean(progr[i]) : "" };
			row.Heading = heads != null && i < heads.Count && heads[i];
			row.Done = states != null && i < states.Count && (int)states[i] == 2;
			if (row.Count.Length == 0 && extra != null && i < extra.Count)
			{
				row.Count = Clean(extra[i]);
			}
			d.Rows.Add(row);
		}
		foreach (TMP_Text t in at.GetComponentsInChildren<TMP_Text>(true))
		{
			if (t != null && t.spriteAsset != null)
			{
				d.Sprites = t.spriteAsset;
				break;
			}
		}
		return d;
	}

	private static void ReadEffects()
	{
		fxData.Clear();
		if (!pieces.TryGetValue("buffs", out Piece p) || p.T == null || p.T.WasCollected || TestNoEffects)
		{
			return;
		}
		BuffTip bt = p.T.GetComponent<BuffTip>();
		var items = bt != null ? bt._buffItems : null;
		if (items == null)
		{
			return;
		}
		for (int i = 0; i < items.Count; i++)
		{
			BuffItem bi = items[i];
			if (bi == null || !bi.gameObject.activeInHierarchy)
			{
				continue;
			}
			var e = new FxData { Name = "", Desc = "", Time = "", Uv = new Rect(0f, 0f, 1f, 1f) };
			try
			{
				// the game's own timer text, brought up to date (its UpdateTime: EndTime against the server's time)
				bi.UpdateTime();
			}
			catch
			{
			}
			TMP_Text td = TmpOf(bi._titleAndDescription);
			string all = td != null ? td.text ?? "" : "";
			int nl = all.IndexOf('\n');
			e.Name = Clean(Tags.Replace(nl >= 0 ? all.Substring(0, nl) : all, ""));
			e.Desc = nl >= 0 ? Clean(all.Substring(nl + 1)) : "";
			if (TestRig.On && TestLongNames)
			{
				e.Name += " AND A LONG STAND-IN NAME " + (i + 1);
			}
			TMP_Text tt = TmpOf(bi._time);
			e.Time = tt != null && tt.gameObject.activeInHierarchy ? Clean(tt.text) : "";
			if (e.Time.Length == 0)
			{
				TMP_Text am = TmpOf(bi._iconAmount);
				string uses = am != null && am.gameObject.activeInHierarchy ? Clean(am.text) : "";
				e.Time = uses.Length > 0 ? "x" + uses : "";
			}
			try
			{
				Gameloft.UI.AsyncRawImage a = bi._icon != null && bi._icon.activeInHierarchy ? bi._iconAtlas
					: bi._iconCharacter != null && bi._iconCharacter.activeInHierarchy ? bi._iconCharacterAtlas : bi._iconAtlas;
				RawImage raw = a != null ? a._rawImage : null;
				if (raw != null && raw.texture != null)
				{
					e.Icon = raw.texture;
					e.Uv = raw.uvRect;
				}
			}
			catch
			{
			}
			if (e.Name.Length > 0)
			{
				fxData.Add(e);
			}
		}
	}

	// ---- laying out ----

	// a text's height at a width (its lines as TextMeshPro wraps them), and one line's height
	private static float TextHeight(TextMeshProUGUI t, string s, float width, out float line)
	{
		line = t.GetPreferredValues("Ag", width, 0f).y;
		return Mathf.Max(line, t.GetPreferredValues(s, width, 0f).y);
	}

	private static void Place(RectTransform r, float x, float y, float w, float h)
	{
		r.anchoredPosition = new Vector2(x, -y);
		r.sizeDelta = new Vector2(w, h);
	}

	/// <summary>The tracker page: false when nothing is tracked.</summary>
	private static bool OwnTracker(bool quest, bool activity, float roomW, float roomH)
	{
		BuildOwnPages();
		TrackData d = TestRig.On && TestTrack != null ? TestTrack : quest ? ReadQuest() : activity ? ReadDuty() : null;
		if (d == null || (d.Title.Length == 0 && d.Rows.Count == 0))
		{
			OwnPage(-1);
			LogOwn("the tracker page: nothing tracked");
			return false;
		}
		OwnPage(0);
		float f = fontPx, gap = Mathf.Round(f * 0.3f);
		var key = new StringBuilder(d.Kind).Append('|').Append(d.Title).Append('|').Append(f.ToString("F1")).Append('|').Append(roomW.ToString("F0"));
		foreach (TrackRow r in d.Rows)
		{
			key.Append('|').Append(r.Text).Append('#').Append(r.Count).Append(r.Done ? "+" : "-").Append(r.Heading ? "h" : "");
		}
		string k = key.ToString();
		if (k != ownKey)
		{
			ownKey = k;
			ownStops.Clear();
			float x0 = -roomW * 0.5f, y = 0f;
			// the name across the full width, two lines at most, then "..."
			trackTitle.fontSize = f * 1.1f;
			trackTitle.spriteAsset = d.Sprites;
			trackTitle.enableWordWrapping = true;
			trackTitle.overflowMode = TextOverflowModes.Ellipsis;
			string title = d.Title.Length > 0 ? d.Title : d.Kind == "quest" ? "Quest" : "Duty";
			trackTitle.text = title;
			float th = TextHeight(trackTitle, title, roomW, out float tl);
			th = Mathf.Min(th, tl * 2.05f);
			Place(trackTitle.rectTransform, x0, y, roomW, th);
			ownStops.Add(new Vector2(y, th));
			y += th + gap * 0.6f;
			// the gold line under it (no thinner than 1 mm)
			float rule = Mathf.Max(3f, 1f / Mathf.Max(0.01f, mmPerPx));
			Place(trackRule.rectTransform, x0, y, roomW * 0.5f, rule);
			y += rule + gap;
			while (trackLines.Count < d.Rows.Count)
			{
				var l = new TrackLineUi { T = Child("Line" + trackLines.Count, armTrack, Vector2.zero, Vector2.zero) };
				l.T.anchorMin = l.T.anchorMax = new Vector2(0.5f, 1f);
				l.T.pivot = new Vector2(0f, 1f);
				l.Text = OwnText(l.T, "Text", f, UiLook.DescInk, TextAlignmentOptions.TopLeft);
				l.Count = OwnText(l.T, "Count", f, UiLook.Frame, TextAlignmentOptions.TopRight);
				l.Count.fontStyle = FontStyles.Bold;
				trackLines.Add(l);
			}
			for (int i = 0; i < trackLines.Count; i++)
			{
				TrackLineUi l = trackLines[i];
				bool on = i < d.Rows.Count;
				l.T.gameObject.SetActive(on);
				if (!on)
				{
					continue;
				}
				TrackRow r = d.Rows[i];
				float indent = r.Indent * f * 0.8f;
				l.Text.fontSize = l.Count.fontSize = f;
				l.Text.spriteAsset = l.Count.spriteAsset = d.Sprites;
				l.Text.enableWordWrapping = true;
				l.Text.overflowMode = TextOverflowModes.Overflow;
				l.Text.fontStyle = r.Heading ? FontStyles.Bold : FontStyles.Normal;
				l.Text.color = r.Heading ? UiLook.QuestMark : r.Done ? UiLook.SoftInk : UiLook.DescInk;
				l.Count.color = r.Done ? UiLook.SoftInk : UiLook.Frame;
				l.Count.enableWordWrapping = false;
				l.Count.text = r.Count;
				float cw = r.Count.Length > 0 ? l.Count.GetPreferredValues(r.Count, 1000f, 0f).x + 2f : 0f;
				float tw = roomW - indent - (cw > 0f ? cw + gap : 0f);
				l.Text.text = r.Text;
				float h = TextHeight(l.Text, r.Text, tw, out _);
				Place(l.T, x0, y, roomW, h);
				l.Text.rectTransform.anchoredPosition = new Vector2(-roomW * 0.5f + indent, 0f);
				l.Text.rectTransform.sizeDelta = new Vector2(tw, h);
				l.Count.rectTransform.anchoredPosition = new Vector2(roomW * 0.5f - cw, 0f);
				l.Count.rectTransform.sizeDelta = new Vector2(cw, h);
				ownStops.Add(new Vector2(y, h));
				y += h + gap;
			}
			ownContentH = y - gap;
			ownScroll = Mathf.Clamp(ownScroll, 0f, MaxOwnScroll(roomH));
			var log = new StringBuilder("the tracker page (" + d.Kind + (TestRig.On && TestTrack != null ? ", the test rig's stand-in" : "") + "): \"" + title + "\"");
			foreach (TrackRow r in d.Rows)
			{
				log.Append("; ").Append(r.Heading ? "[heading] " : "").Append(r.Text).Append(r.Count.Length > 0 ? " (" + r.Count + ")" : "").Append(r.Done ? " [done]" : "");
			}
			log.Append("; ").Append(ownContentH.ToString("F0")).Append(" px of ").Append(roomH.ToString("F0")).Append(" px, text ").Append((f * 0.7f * mmPerPx).ToString("F1")).Append(" mm capitals");
			LogOwn(log.ToString());
		}
		ownRoomH = roomH;
		armTrack.anchoredPosition = new Vector2(0f, ownScroll);
		return true;
	}

	/// <summary>The effects page: false when there are none.</summary>
	private static bool OwnEffects(float roomW, float roomH)
	{
		BuildOwnPages();
		if (Time.unscaledTime >= ownReadAt || fxData.Count == 0)
		{
			ownReadAt = Time.unscaledTime + 0.5f;
			ReadEffects();
		}
		if (fxData.Count == 0)
		{
			OwnPage(-1);
			LogOwn("the effects page: none active");
			return false;
		}
		if (fxOpen >= fxData.Count)
		{
			fxOpen = -1;
		}
		OwnPage(1);
		float f = fontPx, row = Mathf.Round(f * 1.15f), icon = row - 4f, gap = Mathf.Round(f * 0.35f);
		while (fxRows.Count < fxData.Count)
		{
			var r = new FxRowUi { T = Child("Row" + fxRows.Count, armFx, Vector2.zero, Vector2.zero) };
			r.T.anchorMin = r.T.anchorMax = new Vector2(0.5f, 1f);
			r.T.pivot = new Vector2(0f, 1f);
			RectTransform ic = Child("Icon", r.T, Vector2.zero, Vector2.zero);
			ic.anchorMin = ic.anchorMax = new Vector2(0.5f, 1f);
			ic.pivot = new Vector2(0f, 1f);
			r.Icon = ic.gameObject.AddComponent<RawImage>();
			r.Icon.raycastTarget = false;
			r.Name = OwnText(r.T, "Name", f, UiLook.DescInk, TextAlignmentOptions.Left);
			r.Name.enableWordWrapping = false;
			r.Name.overflowMode = TextOverflowModes.Ellipsis;
			r.Time = OwnText(r.T, "Time", f, UiLook.Ink, TextAlignmentOptions.Right);
			r.Time.fontStyle = FontStyles.Bold;
			r.Time.enableWordWrapping = false;
			fxRows.Add(r);
		}
		float x0 = -roomW * 0.5f, y = 0f;
		ownStops.Clear();
		var log = new StringBuilder("the effects page: " + fxData.Count + " effect(s)");
		for (int i = 0; i < fxRows.Count; i++)
		{
			FxRowUi r = fxRows[i];
			bool on = i < fxData.Count;
			r.T.gameObject.SetActive(on);
			if (!on)
			{
				continue;
			}
			FxData e = fxData[i];
			r.Name.fontSize = r.Time.fontSize = f;
			Place(r.T, x0, y, roomW, row);
			r.Icon.texture = e.Icon;
			r.Icon.uvRect = e.Uv;
			r.Icon.color = e.Icon != null ? Color.white : Color.clear;
			RectTransform ic = r.Icon.rectTransform;
			ic.anchoredPosition = new Vector2(-roomW * 0.5f, -2f);
			ic.sizeDelta = new Vector2(icon, icon);
			r.Time.text = e.Time;
			float tw = e.Time.Length > 0 ? r.Time.GetPreferredValues(e.Time, 1000f, 0f).x + 2f : 0f;
			r.Time.rectTransform.anchoredPosition = new Vector2(roomW * 0.5f - tw, 0f);
			r.Time.rectTransform.sizeDelta = new Vector2(tw, row);
			r.Name.text = e.Name;
			float nx = icon + gap * 0.6f;
			r.Name.rectTransform.anchoredPosition = new Vector2(-roomW * 0.5f + nx, 0f);
			r.Name.rectTransform.sizeDelta = new Vector2(roomW - nx - (tw > 0f ? tw + gap : 0f), row);
			ownStops.Add(new Vector2(y, row));
			y += row;
			log.Append("; ").Append(e.Name).Append(" (").Append(e.Time).Append(')').Append(e.Icon != null ? "" : " [no icon]");
		}
		ownContentH = y;
		ownRoomH = roomH;
		ownScroll = Mathf.Clamp(ownScroll, 0f, MaxOwnScroll(roomH));
		armFx.anchoredPosition = new Vector2(0f, ownScroll);
		log.Append("; ").Append(ownContentH.ToString("F0")).Append(" px of ").Append(roomH.ToString("F0")).Append(" px (").Append(Mathf.FloorToInt(roomH / row)).Append(" rows fit), text ")
			.Append((f * 0.7f * mmPerPx).ToString("F1")).Append(" mm capitals");
		LogOwn(log.ToString());
		if (fxOpen >= 0)
		{
			OwnDetail(roomW, roomH);
		}
		return true;
	}

	private static float detailScroll, detailMax, detailLine;
	private static int detailFor = -2;

	// one effect's description over the page: its name, a gold line, the text wrapped inside the screen
	private static void OwnDetail(float roomW, float roomH)
	{
		FxData e = fxData[fxOpen];
		float f = fontPx, pad = Mathf.Round(f * 0.3f), w = roomW - 2f * pad;
		fxDetailTitle.fontSize = f;
		fxDetailTitle.enableWordWrapping = true;
		fxDetailTitle.text = e.Name;
		float th = TextHeight(fxDetailTitle, e.Name, w, out _);
		Place(fxDetailTitle.rectTransform, -w * 0.5f, pad, w, th);
		float rule = Mathf.Max(3f, 1f / Mathf.Max(0.01f, mmPerPx));
		Place(fxDetailRule.rectTransform, -w * 0.5f, pad + th + pad * 0.5f, w * 0.5f, rule);
		string text = e.Desc.Length > 0 ? e.Desc : "-";
		fxDetailText.fontSize = f;
		fxDetailText.enableWordWrapping = true;
		fxDetailText.text = text;
		float top = pad + th + pad + rule;
		float dh = TextHeight(fxDetailText, text, w, out detailLine);
		Place(fxDetailText.rectTransform, -w * 0.5f, top, w, dh);
		detailMax = Mathf.Max(0f, top + dh + pad - roomH);
		// the end: the last line at the bottom, a whole number of lines on (no line cut at the top: slides move by lines)
		if (detailMax > 0f && detailLine > 1f)
		{
			detailMax = Mathf.Ceil(detailMax / detailLine) * detailLine;
		}
		if (detailFor != fxOpen)
		{
			detailFor = fxOpen;
			detailScroll = 0f;
			Plugin.L.LogInfo("Watch: the effect's description open: \"" + e.Name + "\": " + Tags.Replace(text, "") + " (" + (top + dh + pad).ToString("F0") + " px of " + roomH.ToString("F0") + " px)");
		}
		detailScroll = Mathf.Clamp(detailScroll, 0f, detailMax);
		RectTransform body = fxDetailText.rectTransform.parent.GetComponent<RectTransform>();
		body.anchoredPosition = new Vector2(0f, detailScroll);
		body.sizeDelta = new Vector2(roomW, roomH);
	}

	private static void LogOwn(string s)
	{
		if (s != ownLogged)
		{
			ownLogged = s;
			Plugin.L.LogInfo("Watch: " + s);
		}
	}

	// ---- sliding up and down, by whole rows ----

	// the furthest it goes: the first row from which the rest fits the room
	private static float MaxOwnScroll(float roomH)
	{
		foreach (Vector2 s in ownStops)
		{
			if (ownContentH - s.x <= roomH + 0.5f)
			{
				return s.x;
			}
		}
		return Mathf.Max(0f, ownContentH - roomH);
	}

	private static bool OwnMore(out bool above, out bool below)
	{
		above = below = false;
		if (page == 1 && fxOpen >= 0)
		{
			above = detailScroll > 0.5f;
			below = detailScroll < detailMax - 0.5f;
			return true;
		}
		if ((page == 0 && armTrack != null && armTrack.gameObject.activeSelf) || (page == 1 && armFx != null && armFx.gameObject.activeSelf))
		{
			above = ownScroll > 0.5f;
			below = ownContentH - ownScroll > ownRoomH + 0.5f;
			return true;
		}
		return false;
	}

	/// <summary>A slide up (+1: on to what is under) or down (-1) on our own pages; false: not one of them.</summary>
	private static bool OwnScroll(int dir)
	{
		if (page == 1 && fxOpen >= 0)
		{
			float was = detailScroll;
			float step = Mathf.Max(detailLine, Mathf.Floor((ownRoomH - detailLine) / Mathf.Max(1f, detailLine)) * detailLine);
			detailScroll = Mathf.Clamp(detailScroll + dir * step, 0f, detailMax);
			Plugin.L.LogInfo("Watch: slid " + (dir > 0 ? "up" : "down") + " in the effect's description: " + (detailScroll == was ? "at its " + (dir > 0 ? "end" : "top") : "moved to " + detailScroll.ToString("F0") + " of " + detailMax.ToString("F0") + " px"));
			return true;
		}
		if (!((page == 0 && armTrack != null && armTrack.gameObject.activeSelf) || (page == 1 && armFx != null && armFx.gameObject.activeSelf)))
		{
			return false;
		}
		float from = ownScroll, max = MaxOwnScroll(ownRoomH), to = from;
		if (dir > 0)
		{
			// on to the first row not wholly in view
			foreach (Vector2 s in ownStops)
			{
				if (s.x > from + 0.5f && s.x + s.y > from + ownRoomH + 0.5f)
				{
					to = s.x;
					break;
				}
			}
			to = Mathf.Min(to, max);
		}
		else
		{
			// back a screenful: the first row from which the rows down to the one at the top fit
			to = 0f;
			foreach (Vector2 s in ownStops)
			{
				if (s.x >= from - ownRoomH - 0.5f && s.x < from - 0.5f)
				{
					to = s.x;
					break;
				}
			}
			if (from <= 0.5f)
			{
				to = 0f;
			}
		}
		ownScroll = to;
		Plugin.L.LogInfo("Watch: slid " + (dir > 0 ? "up" : "down") + " on the " + (page == 0 ? "tracker" : "effects") + " page: " + (Mathf.Approximately(to, from) ? "at its " + (dir > 0 ? "end" : "top") : "moved to " + to.ToString("F0") + " of " + max.ToString("F0") + " px"));
		return true;
	}

	// ---- a tap on the effects page: a row's description opens, a tap again closes it ----

	private static bool OwnTap(Vector2 at)
	{
		if (!armApplied || page != 1 || armFx == null || !armFx.gameObject.activeSelf || spot == null || clipRoom == null)
		{
			return false;
		}
		if (fxOpen >= 0)
		{
			Plugin.L.LogInfo("Watch: a tap closed the description of \"" + fxData[Mathf.Min(fxOpen, fxData.Count - 1)].Name + "\"");
			fxOpen = -1;
			fxDetail.gameObject.SetActive(false);
			return true;
		}
		// the fingertip in the pages' space: they lie on the screen, under the bar
		float s = VRRig.S;
		Vector3 local = pagesRoot.InverseTransformPoint(spot.position + spot.right * (at.x * s) + spot.up * (at.y * s));
		Vector3 inRoom = clipRoom.InverseTransformPoint(pagesRoot.TransformPoint(local));
		float y = clipRoom.rect.height * 0.5f - inRoom.y + ownScroll;
		for (int i = 0; i < ownStops.Count && i < fxData.Count; i++)
		{
			Vector2 st = ownStops[i];
			if (y >= st.x - 4f && y < st.x + st.y + 4f && st.x + st.y > ownScroll && st.x < ownScroll + ownRoomH)
			{
				fxOpen = i;
				detailFor = -2;
				Plugin.L.LogInfo("Watch: a tap on the effects page at " + y.ToString("F0") + " px down: opened \"" + fxData[i].Name + "\"");
				return true;
			}
		}
		Plugin.L.LogInfo("Watch: a tap on the effects page at " + y.ToString("F0") + " px down: on no row");
		return true;
	}

	/// <summary>A sideways slide while a description is open closes it (the page doesn't turn).</summary>
	private static bool OwnSideways()
	{
		if (page == 1 && fxOpen >= 0)
		{
			Plugin.L.LogInfo("Watch: a sideways slide closed the description of \"" + fxData[Mathf.Min(fxOpen, fxData.Count - 1)].Name + "\"");
			fxOpen = -1;
			if (fxDetail != null)
			{
				fxDetail.gameObject.SetActive(false);
			}
			return true;
		}
		return false;
	}

	// ---- the test rig ----

	/// <summary>The test rig: a stand-in tracked quest of n steps (long: a long name and long steps); n &lt; 0: off.</summary>
	internal static string TestQuest(int n, bool longText)
	{
		if (n < 0)
		{
			TestTrack = null;
			ownKey = "";
			return "stand-in quest off";
		}
		var d = new TrackData { Kind = "quest", Title = longText ? "A stand-in quest with a long name that wraps over two lines and is then cut short with three dots at its end" : "Stand-in quest" };
		for (int i = 0; i < n; i++)
		{
			d.Rows.Add(new TrackRow
			{
				Text = longText ? "Stand-in step " + (i + 1) + ": gather what the villager asked for and bring it back to them" : "Stand-in step " + (i + 1),
				Count = i % 2 == 0 ? (i + 1) + " / 5" : "",
				Done = i == 0,
			});
		}
		TestTrack = d;
		ownKey = "";
		ownScroll = 0f;
		return "stand-in quest: " + n + " steps" + (longText ? ", long texts" : "");
	}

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

	/// <summary>The test rig: what our pages draw now, line by line, with what is cut (for the report's transcription).</summary>
	internal static string TestOwnText()
	{
		var sb = new StringBuilder();
		RectTransform root = page == 1 && fxOpen >= 0 ? fxDetail : page == 0 ? armTrack : page == 1 ? armFx : page == 2 ? walletHolder : null;
		if (root == null || !root.gameObject.activeInHierarchy)
		{
			return "page " + page + ": not one of the own pages";
		}
		Rect room = clipRoom.rect;
		foreach (TMP_Text t in root.GetComponentsInChildren<TMP_Text>(false))
		{
			if (t == null || string.IsNullOrEmpty(t.text))
			{
				continue;
			}
			t.ForceMeshUpdate();
			Rect r = t.rectTransform.rect;
			Vector3 a = clipRoom.InverseTransformPoint(t.rectTransform.TransformPoint(r.min)), b = clipRoom.InverseTransformPoint(t.rectTransform.TransformPoint(r.max));
			bool inside = a.x >= room.xMin - 1f && b.x <= room.xMax + 1f && a.y >= room.yMin - 1f && b.y <= room.yMax + 1f;
			bool outside = b.y < room.yMin || a.y > room.yMax;
			string shown = t.GetParsedText();
			sb.Append(sb.Length > 0 ? " | " : "").Append(t.name).Append(": \"").Append(shown.Replace("\n", " ")).Append('"')
				.Append(t.isTextTruncated ? " (cut short with ...)" : "").Append(outside ? " [out of view: slide]" : inside ? "" : " [partly out of view]");
		}
		return sb.ToString();
	}
}
