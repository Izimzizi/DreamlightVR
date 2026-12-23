using System;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// The settings menu's panel: a uGUI canvas of its own in the world (watch40; it was on the VR screen camera, drawn on
// the game's flat screen with its HUD), built once, and the text drawn into it. It is 1920 x 1080 units like the
// screen it was on, its box the middle 0.8 x 0.92, so the box is [UI] PanelWidth x 0.8 wide as before.
internal static partial class SettingsMenu
{
	private const int RowsShown = 15;

	private static GameObject panel;

	private static Image[] tabBacks;

	private static Text[] tabLabels;

	private static Text titleText, positionText, labelColumn, valueColumn, helpText, controlsText;

	private static Font font;

	private static bool PanelReady => panel != null && labelColumn != null;

	private static void SetPanelVisible(bool on)
	{
		if (panel != null)
		{
			panel.SetActive(on);
		}
	}

	// Its place: in front of you as it opens (and after a recentre), at the panel's distance and height, 10 cm nearer
	// than a game menu's panel there, kept in the rig's holder space so it stays put in your room. Nothing of the VR
	// screen (the game's HUD, a game menu) is moved, shown or hidden by it.
	private static Vector3 placeAt;
	private static Quaternion placeRot;
	private static bool placed, recentreHooked;

	private static void PlacePanel()
	{
		VRRig rig = VRRig.I;
		if (panel == null || rig == null || rig.Holder == null || rig.Head == null)
		{
			return;
		}
		if (!recentreHooked)
		{
			recentreHooked = true;
			VRRig.Recentred += () => placed = false;
		}
		Transform holder = rig.Holder;
		if (!placed)
		{
			Vector3 head = holder.InverseTransformPoint(rig.Head.position);
			Vector3 fwd = holder.InverseTransformDirection(rig.Head.forward);
			fwd.y = 0f;
			fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
			placeAt = head + fwd * Mathf.Max(0.25f, Plugin.PanelDistance.Value - 0.1f) + Vector3.up * Plugin.PanelHeight.Value;
			placeRot = Quaternion.LookRotation(placeAt - head, Vector3.up);
			placed = true;
		}
		float k = Plugin.PanelWidth.Value * VRRig.S / 1920f;
		panel.transform.SetPositionAndRotation(holder.TransformPoint(placeAt), holder.rotation * placeRot);
		panel.transform.localScale = new Vector3(k, k, k);
	}

	// ---- Drawing ----

	private static readonly Color TabIdle = new Color(1f, 1f, 1f, 0.06f);

	private static readonly Color TabPicked = new Color(0.3f, 0.7f, 0.95f, 0.85f);

	private static readonly Color TabOpen = new Color(0.2f, 0.45f, 0.6f, 0.55f);

	private static readonly Color TabLabelIdle = new Color(0.78f, 0.8f, 0.85f);

	// The page column: from under the title to over the footer, a row for the ▲ / ▼ cues at each end (the box is
	// 0.92 of the 1080-pixel screen: 994 px, 730 of them for the sections; watch38's 15 sections of 66 px ran 220 px
	// past it, over the footer). Each section as tall as fits, at most 66 px (58 + 8), at least 2 cm on the panel
	// (1920 px are [UI] PanelWidth wide); past that the column scrolls with the picked section, ▲ / ▼ showing more.
	private const float ColumnTop = -124f, ColumnBottomPx = 140f, TabMax = 66f, TabGapShare = 0.12f;

	private static Text moreUp, moreDown;

	private static void LayoutTabs()
	{
		float avail = 1080f * 0.92f + ColumnTop - ColumnBottomPx;
		float least = 0.02f * 1920f / Mathf.Max(0.2f, Plugin.PanelWidth.Value);
		int n = tabBacks.Length;
		float step = Mathf.Min(TabMax, Mathf.Max(least, avail / n));
		int fits = Mathf.Max(1, Mathf.FloorToInt(avail / step));
		int first = n <= fits ? 0 : Mathf.Clamp(page - fits / 2, 0, n - fits);
		float h = step * (1f - TabGapShare);
		for (int i = 0; i < n; i++)
		{
			bool on = i >= first && i < first + fits;
			tabBacks[i].gameObject.SetActive(on);
			if (!on)
			{
				continue;
			}
			float top = ColumnTop - (i - first) * step;
			RectTransform rt = tabBacks[i].rectTransform;
			rt.offsetMin = new Vector2(rt.offsetMin.x, top - h);
			rt.offsetMax = new Vector2(rt.offsetMax.x, top);
			tabLabels[i].fontSize = Mathf.Clamp(Mathf.RoundToInt(h * 0.55f), 20, 30);
		}
		moreUp.text = first > 0 ? "▲ more" : "";
		moreDown.text = first + fits < n ? "▼ more" : "";
		if (n != loggedTabs)
		{
			loggedTabs = n;
			Plugin.L.LogInfo("VR settings: " + n + " sections in a " + avail.ToString("F0") + " px column, " + step.ToString("F0") + " px each (at least "
				+ least.ToString("F0") + " px = 2 cm), " + (n <= fits ? "all shown" : fits + " shown, scrolling"));
		}
	}

	private static int loggedTabs = -1;

	private static void Draw()
	{
		LayoutTabs();
		for (int i = 0; i < tabBacks.Length; i++)
		{
			bool shown = i == page;
			tabBacks[i].color = !shown ? TabIdle : onPage ? TabOpen : TabPicked;
			tabLabels[i].color = shown ? Color.white : TabLabelIdle;
			tabLabels[i].fontStyle = shown ? FontStyle.Bold : FontStyle.Normal;
		}
		Page p = pages[page];
		titleText.text = p.Title + (p.Testing ? "  <size=26><color=#bbbbbb>(being tested)</color></size>" : "");

		// Scroll so the picked row sits in the middle where the page allows.
		int count = p.Rows.Count;
		int first = onPage ? Mathf.Clamp(row - RowsShown / 2, 0, Mathf.Max(0, count - RowsShown)) : 0;
		int last = Mathf.Min(count, first + RowsShown);
		StringBuilder left = new StringBuilder();
		StringBuilder right = new StringBuilder();
		for (int i = first; i < last; i++)
		{
			if (i > first)
			{
				left.Append('\n');
				right.Append('\n');
			}
			DrawRow(p.Rows[i], onPage && i == row, left, right);
		}
		labelColumn.text = left.ToString();
		valueColumn.text = right.ToString();

		string scroll = (first > 0 ? "▲ more   " : "") + (last < count ? "▼ more" : "");
		int pickable = 0, pickedNo = 0;
		for (int i = 0; i < count; i++)
		{
			if (p.Rows[i].Heading == null)
			{
				pickable++;
				if (i == row)
				{
					pickedNo = pickable;
				}
			}
		}
		positionText.text = onPage && pickable > 0 ? scroll + "    " + pickedNo + " / " + pickable : scroll;
		string help = onPage ? Current?.Help : null;
		helpText.text = string.IsNullOrEmpty(help) ? "" : Plain(help);
		string flip = FrameControls.FrameActive ? "Bumpers" : "Grips";
		controlsText.text = onPage
			? "Up/down: choose   Left/right: change   A / trigger: toggle / run   B: back to sections   " + flip + ": switch section"
			: "Up/down: choose section   Right / A: open it   B: close   " + flip + ": switch section";
	}

	private static void DrawRow(Row r, bool picked, StringBuilder left, StringBuilder right)
	{
		if (r.Heading != null)
		{
			left.Append("<color=#f0b848><b>").Append(Plain(r.Heading)).Append("</b></color>");
			return;
		}
		string value = r.Shows != null ? Plain(r.Shows()) : "";
		if (picked)
		{
			left.Append("<color=#7fe0ff><b>► ").Append(Plain(r.Label)).Append("</b></color>");
			if (value.Length > 0)
			{
				right.Append("<color=#7fe0ff><b>◄  ").Append(value).Append("  ►</b></color>");
			}
			return;
		}
		left.Append("    ").Append(Plain(r.Label));
		if (value.Length > 0)
		{
			string colour = value == "ON" ? "#9be88a" : value == "off" ? "#9a9a9a" : "#ffffff";
			right.Append("<color=").Append(colour).Append('>').Append(value).Append("</color>");
		}
	}

	// Text is shown with rich text on: angle brackets in it would be read as tags.
	private static string Plain(string s)
	{
		return s.Replace('<', '‹').Replace('>', '›');
	}

	// ---- Building the panel ----

	private static readonly Color Line = new Color(1f, 1f, 1f, 0.25f);

	/// <summary>Builds the panel the first time (needs the VR screen camera). False = not possible yet.</summary>
	private static bool MakePanel()
	{
		if (panel != null)
		{
			return true;
		}
		if (VRRig.I == null || VRRig.I.Holder == null)
		{
			return false;
		}
		panel = new GameObject("DreamlightVR_SettingsMenu");
		KeepOnReset.Keep(panel);
		// the UI layer: drawn by the eyes' UI pass (UiPass), in front of the world it is in front of
		panel.layer = 5;
		Canvas c = panel.AddComponent<Canvas>();
		c.renderMode = RenderMode.WorldSpace;
		c.sortingOrder = 32000;
		panel.GetComponent<RectTransform>().sizeDelta = new Vector2(1920f, 1080f);
		VrScreen.Own(c);
		Font f = UIFont();
		Vector2 topL = new Vector2(0f, 1f), topR = Vector2.one, botL = Vector2.zero, botR = new Vector2(1f, 0f);

		// opaque, the quest backdrop's deep blue in a thin gold line (the design language)
		Box("Frame", panel.transform, new Vector2(0.1f, 0.04f), new Vector2(0.9f, 0.96f), new Vector2(-4f, -4f), new Vector2(4f, 4f), UiLook.GoldLine);
		Transform back = Box("Background", panel.transform, new Vector2(0.1f, 0.04f), new Vector2(0.9f, 0.96f), Vector2.zero, Vector2.zero,
			UiLook.QuestBackdrop).transform;
		Label("Title", back, topL, topR, new Vector2(36f, -78f), new Vector2(-36f, -14f), 40, TextAnchor.MiddleLeft, f).text =
			"<b>DreamlightVR  -  settings</b>";
		Box("TitleLine", back, topL, topR, new Vector2(24f, -84f), new Vector2(-24f, -82f), Line);

		// The column of page tabs.
		const float columnW = 300f, bodyTop = -104f, tabH = 58f, tabGap = 8f;
		tabBacks = new Image[pages.Count];
		tabLabels = new Text[pages.Count];
		for (int i = 0; i < pages.Count; i++)
		{
			float top = bodyTop - i * (tabH + tabGap);
			tabBacks[i] = Box("Tab" + i, back, topL, topL, new Vector2(24f, top - tabH), new Vector2(24f + columnW, top), TabIdle);
			tabLabels[i] = Label("Label", tabBacks[i].transform, botL, topR, new Vector2(20f, 0f), new Vector2(-10f, 0f), 30, TextAnchor.MiddleLeft, f);
			tabLabels[i].text = pages[i].Title;
		}
		moreUp = Label("MoreUp", back, topL, topL, new Vector2(24f, ColumnTop + 2f), new Vector2(24f + columnW, ColumnTop + 20f), 18, TextAnchor.MiddleCenter, f);
		moreDown = Label("MoreDown", back, botL, botL, new Vector2(24f, ColumnBottomPx - 22f), new Vector2(24f + columnW, ColumnBottomPx - 2f), 18, TextAnchor.MiddleCenter, f);
		moreUp.color = moreDown.color = new Color(0.94f, 0.72f, 0.28f);
		Box("Divider", back, botL, topL, new Vector2(columnW + 44f, 120f), new Vector2(columnW + 47f, -100f), Line);

		// The page: title and position on top, then the labels left and the values right.
		float x = columnW + 70f;
		titleText = Label("PageTitle", back, topL, topR, new Vector2(x, bodyTop - 56f), new Vector2(-36f, bodyTop), 36, TextAnchor.MiddleLeft, f);
		titleText.color = new Color(0.94f, 0.72f, 0.28f);
		titleText.fontStyle = FontStyle.Bold;
		positionText = Label("PageCount", back, topL, topR, new Vector2(x, bodyTop - 56f), new Vector2(-36f, bodyTop), 24, TextAnchor.MiddleRight, f);
		positionText.color = new Color(0.7f, 0.7f, 0.7f);
		labelColumn = Label("Labels", back, botL, topR, new Vector2(x, 130f), new Vector2(-36f, bodyTop - 70f), 30, TextAnchor.UpperLeft, f);
		valueColumn = Label("Values", back, botL, topR, new Vector2(x, 130f), new Vector2(-36f, bodyTop - 70f), 30, TextAnchor.UpperRight, f);

		// Footer: the picked row's help, then the controls.
		Box("FooterLine", back, botL, botR, new Vector2(24f, 110f), new Vector2(-24f, 112f), Line);
		helpText = Label("Help", back, botL, botR, new Vector2(36f, 52f), new Vector2(-36f, 106f), 26, TextAnchor.MiddleLeft, f);
		helpText.color = new Color(0.85f, 0.9f, 1f);
		helpText.horizontalOverflow = HorizontalWrapMode.Wrap;
		controlsText = Label("Hint", back, botL, botR, new Vector2(36f, 10f), new Vector2(-36f, 48f), 22, TextAnchor.MiddleLeft, f);
		controlsText.color = new Color(0.73f, 0.73f, 0.73f);

		panel.SetActive(false);
		Plugin.L.LogInfo("VR settings menu built (font: " + (f != null ? f.name : "none") + ")");
		return true;
	}

	private static GameObject Node(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
	{
		GameObject go = new GameObject(name) { layer = 5 };
		go.transform.SetParent(parent, false);
		RectTransform rt = go.AddComponent<RectTransform>();
		rt.anchorMin = anchorMin;
		rt.anchorMax = anchorMax;
		rt.offsetMin = offsetMin;
		rt.offsetMax = offsetMax;
		return go;
	}

	private static Image Box(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color colour)
	{
		Image img = Node(name, parent, anchorMin, anchorMax, offsetMin, offsetMax).AddComponent<Image>();
		img.color = colour;
		return img;
	}

	private static Text Label(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, int size,
		TextAnchor align, Font f)
	{
		Text t = Node(name, parent, anchorMin, anchorMax, offsetMin, offsetMax).AddComponent<Text>();
		t.font = f;
		t.fontSize = size;
		t.lineSpacing = 1.15f;
		t.supportRichText = true;
		t.color = Color.white;
		t.alignment = align;
		t.horizontalOverflow = HorizontalWrapMode.Overflow;
		t.verticalOverflow = VerticalWrapMode.Overflow;
		return t;
	}

	// ---- Font ----

	// Where a font for uGUI text can come from, best first: Unity's built-in fonts, a font the game's own UI text
	// uses, any font loaded, and last the system's Arial.
	private static readonly Func<Font>[] FontSources =
	{
		() => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"),
		() => Resources.GetBuiltinResource<Font>("Arial.ttf"),
		() =>
		{
			foreach (Text t in UnityEngine.Object.FindObjectsByType<Text>(FindObjectsSortMode.None))
			{
				if (t != null && t.font != null)
				{
					return t.font;
				}
			}
			return null;
		},
		() =>
		{
			var loaded = Resources.FindObjectsOfTypeAll<Font>();
			return loaded != null && loaded.Length > 0 ? loaded[0] : null;
		},
		() => Font.CreateDynamicFontFromOSFont("Arial", 32),
	};

	/// <summary>A font for the mod's uGUI text (found once, found again if Unity unloaded it).</summary>
	public static Font UIFont()
	{
		if (font != null && !font.WasCollected)
		{
			return font;
		}
		font = null;
		foreach (Func<Font> source in FontSources)
		{
			try
			{
				font = source();
			}
			catch (Exception)
			{
				font = null;
			}
			if (font != null)
			{
				break;
			}
		}
		return font;
	}
}
