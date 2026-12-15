using System;
using System.Collections.Generic;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// The HUD's button hints beside the controllers ([UI] ControllerHints; docs/HUD_TO_VR.md step 9).
//
// The game's HudMenu shows a hint (a ShortcutIndicator: the button's picture and a short text) while its action can
// be done: dismount, dive, rise, sprint, salvage, and the controls in its mount and boat panels (_mountContent,
// _boatContent). The game decides when each is up; here each one that is up is shown as a row floating beside the
// controller that has its button in our layout (VrGlyphs.ControlOf: the Frame or Quest / Index column), with our
// button picture and the game's own text and font, and the flat one is drawn at no size meanwhile, so nothing shows
// twice. Rows fade in and out as the flat hint appears and goes, stack upwards on the outer side of the controller
// (clear of the hand, the watch on the left wrist and a held item), face you, and are drawn in the world (world
// depth). A hint with no VR button (a swing, a finger press) or for the emote wheel (not in VR) stays as it is.
// The left hand's buttons: X, Y, the left stick, trigger and bumper, the d-pad and View (and Menu on Quest / Index,
// a held Y); the right hand's: A, B, the right stick, trigger and bumper, and Menu on the Frame.
internal static class ControllerHints
{
	private sealed class Hint
	{
		public ShortcutIndicator S;
		public string Name;
		// a text of the HUD's own for it (sprint, salvage), else the hint's
		public TMP_Text ExtraText;
		public Layouts.El El = Layouts.El.None;
		public RectTransform Row;
		public CanvasGroup Group;
		public RectTransform Pic;
		public TextMeshProUGUI Text;
		public Image Back;
		public string Shown;
		public Layouts.El Drawn = Layouts.El.None;
		public float Alpha;
		public bool Left;
		public bool Hidden;
		public Vector3 FlatScale;
	}

	// row size in canvas units (1 unit = 1 mm at size 1)
	private const float RowH = 26f, PicSize = 22f, Pad = 4f, FontSize = 13f;

	private static Canvas canvas;
	private static HudMenu seen;
	private static readonly List<Hint> hints = new List<Hint>();
	private static float elAt;
	private static bool hooked;
	private static int warns;

	private static bool On => VRRig.Ready && Plugin.ControllerHints.Value;

	public static void Tick()
	{
		if (VRRig.I != null && !hooked)
		{
			hooked = true;
			VRRig.PoseUpdated += Place;
		}
		try
		{
			HudMenu hud = Watch.Hud;
			if (hud == null)
			{
				Clear();
				return;
			}
			if (seen == null || seen.WasCollected || seen.Pointer != hud.Pointer)
			{
				Collect(hud);
			}
			bool on = On;
			// the control for each, again now and then (the game's input context and our layout change)
			bool els = Time.unscaledTime >= elAt;
			if (els)
			{
				elAt = Time.unscaledTime + 0.5f;
			}
			foreach (Hint h in hints)
			{
				if (h.S == null || h.S.WasCollected)
				{
					continue;
				}
				if (els)
				{
					h.El = on ? VrGlyphs.ControlOf(h.S) : Layouts.El.None;
				}
				bool mine = on && h.El != Layouts.El.None;
				Flat(h, mine);
			}
		}
		catch (Exception ex)
		{
			if (warns++ < 5)
			{
				Plugin.L.LogWarning("Controller hints: " + ex.Message);
			}
		}
	}

	// the hints of this HUD: the named ones and those in the mount and boat panels
	private static void Collect(HudMenu hud)
	{
		Clear();
		seen = hud;
		var named = new List<(string, ShortcutIndicator, TMP_Text)>
		{
			("dismount", hud._dismountShortcut, null),
			("dive", hud._diveShortcut, null),
			("rise", hud._riseShortcut, null),
			("sprint", hud._sprintShortcut, TextOf(hud._sprintShortcutText)),
			("salvage", hud._salvageShortcut, TextOf(hud._salvageShortcutText)),
			("use tool", hud._useToolShortcut, null),
		};
		var have = new HashSet<IntPtr>();
		foreach ((string n, ShortcutIndicator s, TMP_Text t) in named)
		{
			if (s != null && have.Add(s.Pointer))
			{
				hints.Add(new Hint { S = s, Name = n, ExtraText = t });
			}
		}
		foreach ((string n, RectTransform panel) in new[] { ("mount", hud._mountContent), ("boat", hud._boatContent) })
		{
			if (panel == null)
			{
				continue;
			}
			foreach (ShortcutIndicator s in panel.GetComponentsInChildren<ShortcutIndicator>(true))
			{
				if (s != null && have.Add(s.Pointer))
				{
					hints.Add(new Hint { S = s, Name = n + " " + s.name });
				}
			}
		}
		// (not shown here: the emote wheel's, no emotes in VR; any other hint on the HUD is listed for later)
		if (hud._useEmoteShortcut != null)
		{
			have.Add(hud._useEmoteShortcut.Pointer);
		}
		var others = new List<string>();
		foreach (ShortcutIndicator s in hud.GetComponentsInChildren<ShortcutIndicator>(true))
		{
			if (s != null && !have.Contains(s.Pointer))
			{
				others.Add(Util.Path(s.transform).Replace(Util.Path(hud.transform) + "/", ""));
			}
		}
		Plugin.L.LogInfo("Controller hints: " + hints.Count + " of the HUD's hints by the controllers (" + string.Join(", ", hints.ConvertAll(h => h.Name))
			+ "); its other hints stay on the screen: " + (others.Count == 0 ? "none" : string.Join(", ", others)));
	}

	private static TMP_Text TextOf(TextBase t)
	{
		try
		{
			return t != null ? t.GetComponent<TMP_Text>() ?? t.GetComponentInChildren<TMP_Text>(true) : null;
		}
		catch
		{
			return null;
		}
	}

	// the flat hint drawn at no size while its row is ours, given back after
	private static void Flat(Hint h, bool hide)
	{
		Transform t = h.S.transform;
		if (hide && !h.Hidden)
		{
			h.FlatScale = t.localScale;
			h.Hidden = true;
		}
		if (hide)
		{
			if (t.localScale != Vector3.zero)
			{
				t.localScale = Vector3.zero;
			}
			if (h.ExtraText != null && !h.ExtraText.WasCollected && h.ExtraText.transform.localScale != Vector3.zero)
			{
				h.ExtraText.transform.localScale = Vector3.zero;
			}
		}
		else if (h.Hidden)
		{
			t.localScale = h.FlatScale;
			if (h.ExtraText != null && !h.ExtraText.WasCollected)
			{
				h.ExtraText.transform.localScale = Vector3.one;
			}
			h.Hidden = false;
		}
	}

	private static void Clear()
	{
		foreach (Hint h in hints)
		{
			if (h.S != null && !h.S.WasCollected)
			{
				Flat(h, false);
			}
			if (h.Row != null && !h.Row.WasCollected)
			{
				UnityEngine.Object.Destroy(h.Row.gameObject);
			}
		}
		hints.Clear();
		seen = null;
	}

	private static void Ensure()
	{
		if (canvas != null && !canvas.WasCollected)
		{
			return;
		}
		GameObject go = new GameObject("VR_ControllerHints");
		KeepOnReset.Keep(go);
		go.layer = 5;
		canvas = go.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.WorldSpace;
		canvas.sortingOrder = 110;
		VrScreen.Own(canvas);
		foreach (Hint h in hints)
		{
			h.Row = null;
		}
	}

	// The game's text for a hint: its own, else the HUD's text for it
	private static string Label(Hint h)
	{
		string s = null;
		try
		{
			if (h.ExtraText != null && !h.ExtraText.WasCollected && h.ExtraText.gameObject.activeInHierarchy)
			{
				s = h.ExtraText.text;
			}
			if (string.IsNullOrEmpty(s))
			{
				TMP_Text own = h.S.GetComponentInChildren<TMP_Text>(false);
				s = own != null ? own.text : null;
			}
		}
		catch
		{
		}
		return s ?? "";
	}

	private static void Build(Hint h)
	{
		Ensure();
		GameObject go = new GameObject("VR_Hint");
		go.layer = 5;
		h.Row = go.AddComponent<RectTransform>();
		h.Row.SetParent(canvas.transform, false);
		h.Row.pivot = new Vector2(h.Left ? 1f : 0f, 0f);
		h.Group = go.AddComponent<CanvasGroup>();
		h.Group.interactable = false;
		h.Group.blocksRaycasts = false;
		h.Group.alpha = 0f;
		// the game's hint look: a navy band with light text (docs/DESIGN_LANGUAGE.md: UiLook)
		h.Back = go.AddComponent<Image>();
		h.Back.color = UiLook.Faded(UiLook.Face, 0.85f);
		h.Back.raycastTarget = false;
		GameObject pg = new GameObject("Picture");
		pg.layer = 5;
		h.Pic = pg.AddComponent<RectTransform>();
		h.Pic.SetParent(h.Row, false);
		h.Pic.anchorMin = h.Pic.anchorMax = new Vector2(0f, 0.5f);
		h.Pic.sizeDelta = new Vector2(PicSize, PicSize);
		h.Pic.anchoredPosition = new Vector2(Pad + PicSize * 0.5f, 0f);
		GameObject tg = new GameObject("Text");
		tg.layer = 5;
		RectTransform tr = tg.AddComponent<RectTransform>();
		tr.SetParent(h.Row, false);
		tr.anchorMin = new Vector2(0f, 0f);
		tr.anchorMax = new Vector2(1f, 1f);
		tr.offsetMin = new Vector2(Pad * 2f + PicSize, 0f);
		tr.offsetMax = new Vector2(-Pad * 2f, 0f);
		h.Text = tg.AddComponent<TextMeshProUGUI>();
		TMP_FontAsset f = VrGlyphs.FontOf(h.S);
		if (f != null)
		{
			h.Text.font = f;
		}
		h.Text.fontSize = FontSize;
		h.Text.color = UiLook.Ink;
		h.Text.alignment = TextAlignmentOptions.MidlineLeft;
		h.Text.enableWordWrapping = false;
		h.Text.raycastTarget = false;
		h.Shown = null;
		h.Drawn = Layouts.El.None;
	}

	private static bool LeftHanded(Layouts.El el)
	{
		switch (el)
		{
			case Layouts.El.X:
			case Layouts.El.Y:
			case Layouts.El.LeftX:
			case Layouts.El.LeftY:
			case Layouts.El.LeftTrigger:
			case Layouts.El.LeftBumper:
			case Layouts.El.LeftStickClick:
			case Layouts.El.DpadUp:
			case Layouts.El.DpadDown:
			case Layouts.El.DpadLeft:
			case Layouts.El.DpadRight:
			case Layouts.El.View:
				return true;
			case Layouts.El.Menu:
				// Quest / Index: a held Y
				return !Controls.Frame;
			default:
				return false;
		}
	}

	// Just before the frame is drawn: the rows beside their controllers, stacked upwards, facing you.
	private static void Place()
	{
		VRRig rig = VRRig.I;
		if (rig == null || hints.Count == 0)
		{
			return;
		}
		try
		{
			float s = VRRig.S;
			float size = Mathf.Clamp(Plugin.ControllerHintSize.Value, 0.3f, 3f);
			float fade = 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime);
			Vector3 eye = rig.Head.position;
			Quaternion yaw = Quaternion.Euler(0f, rig.Head.eulerAngles.y, 0f);
			int[] stack = new int[2];
			bool menu = Game.InMenu;
			foreach (Hint h in hints)
			{
				bool want = h.Hidden && !menu && h.S != null && !h.S.WasCollected && h.S.isActiveAndEnabled;
				if (!want && (h.Row == null || h.Row.WasCollected || h.Alpha < 0.02f))
				{
					if (h.Row != null && !h.Row.WasCollected && h.Group.alpha != 0f)
					{
						h.Group.alpha = 0f;
					}
					h.Alpha = 0f;
					continue;
				}
				bool left = LeftHanded(h.El);
				if (h.Row == null || h.Row.WasCollected || h.Left != left)
				{
					if (h.Row != null && !h.Row.WasCollected)
					{
						UnityEngine.Object.Destroy(h.Row.gameObject);
					}
					h.Left = left;
					Build(h);
				}
				if (want)
				{
					string label = Label(h);
					if (label != h.Shown)
					{
						h.Shown = label;
						h.Text.text = label;
						float w = string.IsNullOrEmpty(label) ? 0f : h.Text.GetPreferredValues(label).x + Pad * 2f;
						h.Row.sizeDelta = new Vector2(Pad * 2f + PicSize + w, RowH);
					}
					if (h.El != h.Drawn)
					{
						for (int i = h.Pic.childCount - 1; i >= 0; i--)
						{
							UnityEngine.Object.Destroy(h.Pic.GetChild(i).gameObject);
						}
						VrGlyphs.Picture(h.Pic, h.El, h.Text.font);
						h.Drawn = h.El;
						Plugin.Verbose("Controller hints: " + h.Name + " '" + h.Shown + "' on " + h.El + " (" + (left ? "left" : "right") + " controller)");
					}
				}
				h.Alpha = Mathf.Lerp(h.Alpha, want ? 1f : 0f, fade);
				h.Group.alpha = h.Alpha < 0.02f ? 0f : h.Alpha;
				if (h.Alpha < 0.02f)
				{
					continue;
				}
				Transform hand = left ? rig.LeftHand : rig.RightHand;
				int k = stack[left ? 0 : 1]++;
				// beside the controller, on its outer side, a little above it: one row above another
				Vector3 outward = yaw * (left ? Vector3.left : Vector3.right);
				float m = 0.001f * size * s;
				Vector3 at = hand.position + outward * (0.06f * s) + Vector3.up * (0.03f * s + k * (RowH + 4f) * m);
				h.Row.position = at;
				Vector3 to = at - eye;
				if (to.sqrMagnitude > 1e-6f)
				{
					h.Row.rotation = Quaternion.LookRotation(to, Vector3.up);
				}
				h.Row.localScale = new Vector3(m, m, m);
			}
		}
		catch (Exception ex)
		{
			if (warns++ < 10)
			{
				Plugin.L.LogWarning("Controller hints failed: " + ex.Message);
			}
		}
	}
}
