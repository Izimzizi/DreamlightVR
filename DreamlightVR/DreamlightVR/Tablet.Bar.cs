using System;
using System.Collections.Generic;
using System.Text;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// The tablet's action bar ([UI] TabletBar, watch37): on the chin under the screen, outside the game's picture, a
// finger-sized button for each action of the open menu that sits on a controller button, so the menu is worked by
// finger alone.
//
// - Back (the B button, one level back, as the controller's B) and Home (the menu closed, the home page) at the left.
// - One button per hint the game shows in the open menu (its Shortcut components under the menu), labelled with the
//   hint's own text and our picture of its button, following the hints as they change (read four times a second).
//   A tap fires it the way a tap on the hint itself does (FingerTouch.TapShortcut: its Triggered events and
//   SendCommands, the path proven on the footer hints since watch14). A hint whose action is a hold (its event type
//   one of the "for time" or repeating kinds) instead holds its button on our controller (GameControls) while the
//   finger rests, so the game sees the same press as from the controller, with its own hold time and progress.
// - The map: its zoom comes only from a stick (MapMenu.Update reads axis 147 itself and zooms by it, no hint): Zoom +
//   and - hold that action's control on our controller pushed while the finger rests. With no control for it in our
//   layout it is left off and logged.
// Tabs: tapped on the game's own tab row (a click, as before); no extra arrows (no hint or code proves which
// button turns them in each menu). Each change of the bar and each button fired is logged ("Tablet bar:").
internal static partial class Tablet
{
	private sealed class BarButton
	{
		public RectTransform T;
		public Image Back;
		public string Name;
		public Shortcut Hint;
		// held on our controller while the finger rests: a button (El value) or an axis (index, value)
		public int El = -1;
		public int Axis = -1;
		public float AxisValue;
		public bool Hold;
	}

	private const float BarH = 140f;
	private static readonly List<BarButton> bar = new List<BarButton>();
	private static RectTransform barRoot;
	private static BarButton backButton;
	private static float barAt;
	private static string barKey = "";
	private static BarButton barDown;

	/// <summary>GameControls: the button (El value, or -1) and the axis (index, or -1) the tablet's bar holds now.</summary>
	public static int BarEl { get; private set; } = -1;
	public static int BarAxis { get; private set; } = -1;
	public static float BarAxisValue { get; private set; }

	private static float ChinY => -(Height + Bezel + Chin) * 0.5f + Chin * 0.5f;

	private static void MakeBar()
	{
		barRoot = Rect("Bar", root, new Vector2(0f, ChinY), new Vector2(Width, BarH));
		backButton = Pill(barRoot, "Back", new Vector2(-Width * 0.5f + 90f, 0f), 170f);
		backButton.El = (int)Layouts.El.B;
		backButton.Hold = true;
		homeButton.anchoredPosition = new Vector2(-Width * 0.5f + 260f, ChinY);
	}

	private static BarButton Pill(RectTransform parent, string text, Vector2 at, float w, Layouts.El pic = Layouts.El.None)
	{
		BarButton b = new BarButton { Name = text };
		b.T = Rect("Button_" + text, parent, at, new Vector2(w, BarH));
		b.Back = Slab("Pill", b.T, Vector2.zero, new Vector2(w, BarH), UiLook.Navy2);
		Slab("Line", b.T, Vector2.zero, new Vector2(w + 6f, BarH + 6f), UiLook.Faded(UiLook.GoldLine, 0.6f)).transform.SetAsFirstSibling();
		float textX = 0f, textW = w - 30f;
		if (pic != Layouts.El.None)
		{
			RectTransform g = Rect("Picture", b.T, new Vector2(-w * 0.5f + 55f, 0f), new Vector2(70f, 70f));
			VrGlyphs.Picture(g, pic, null);
			textX = 40f;
			textW = w - 120f;
		}
		TextMeshProUGUI t = Rect("Label", b.T, new Vector2(textX, 0f), new Vector2(textW, BarH - 20f)).gameObject.AddComponent<TextMeshProUGUI>();
		t.text = text;
		t.color = UiLook.Ink;
		t.fontStyle = FontStyles.Bold;
		t.alignment = TextAlignmentOptions.Center;
		t.enableAutoSizing = true;
		t.fontSizeMin = 22f;
		t.fontSizeMax = 44f;
		t.raycastTarget = false;
		return b;
	}

	// the bar shown with a menu on the tablet (its hints read again four times a second), hidden on the home page
	private static void ActionBar(bool menu)
	{
		bool on = menu && Plugin.TabletBar.Value;
		if (barRoot == null || barRoot.WasCollected)
		{
			return;
		}
		backButton.T.gameObject.SetActive(on);
		if (!on)
		{
			Clear();
			ReleaseBar();
			return;
		}
		if (Time.unscaledTime < barAt)
		{
			return;
		}
		barAt = Time.unscaledTime + 0.25f;
		try
		{
			Fill();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Tablet bar: " + ex.Message);
			barAt = Time.unscaledTime + 5f;
		}
	}

	private static void Clear()
	{
		foreach (BarButton b in bar)
		{
			if (b.T != null && !b.T.WasCollected)
			{
				UnityEngine.Object.Destroy(b.T.gameObject);
			}
		}
		bar.Clear();
		barKey = "";
	}

	private struct Want
	{
		public string Name;
		public Shortcut Hint;
		public Layouts.El Pic;
		public int El, Axis;
		public float AxisValue;
		public bool Hold;
	}

	private static void Fill()
	{
		Menu top = ScreenPlace.TopMenuRef;
		List<Want> want = new List<Want>();
		StringBuilder key = new StringBuilder(ScreenPlace.MainMenuName);
		StringBuilder left = new StringBuilder();
		if (top != null)
		{
			foreach (Shortcut sc in top.GetComponentsInChildren<Shortcut>(false))
			{
				if (sc == null || !sc.isActiveAndEnabled)
				{
					continue;
				}
				TMP_Text tx = sc.GetComponentInChildren<TMP_Text>(false);
				string label = tx != null && !string.IsNullOrWhiteSpace(tx.text) ? tx.text.Trim().Replace('\n', ' ') : null;
				var ia = sc._inputActions;
				int id = ia != null && ia.Length > 0 ? ia[0].Action : -1;
				Layouts.El el = id >= 0 ? GameControls.ControlFor(id) : Layouts.El.None;
				string kind = ia != null && ia.Length > 0 ? ia[0].ActionEventType.ToString() : "";
				bool hold = kind.Contains("Time") || kind.Contains("Repeat");
				label ??= id >= 0 ? GameControls.ActionName(id) : null;
				if (label == null)
				{
					left.Append(" [").Append(sc.name).Append(": no label, no action]");
					continue;
				}
				if (hold && !IsPad(el))
				{
					left.Append(" [").Append(label).Append(": a hold on ").Append(el).Append(", no button of ours to hold]");
					continue;
				}
				want.Add(new Want { Name = label, Hint = sc, Pic = el, El = hold ? (int)el : -1, Axis = -1, Hold = hold });
				key.Append('|').Append(label).Append(el).Append(hold ? "h" : "");
			}
		}
		if (ScreenPlace.MainMenuName == "MapMenu")
		{
			// MapMenu.Update zooms by Player.GetAxis(147) (MapMenu.ZoomInOut; the game's code, watch43's test: no action
			// among 144 to 149 had "Zoom" in its name, so the map had no zoom buttons)
			foreach (int id in new[] { 147 })
			{
				string n = "Zoom";
				Layouts.El el = GameControls.ControlFor(id);
				if ((int)el >= 0 && (int)el <= 3)
				{
					want.Add(new Want { Name = n + " +", Pic = el, El = -1, Axis = (int)el, AxisValue = 1f, Hold = true });
					want.Add(new Want { Name = n + " -", Pic = el, El = -1, Axis = (int)el, AxisValue = -1f, Hold = true });
				}
				else if (IsPad(el))
				{
					want.Add(new Want { Name = n, Pic = el, El = (int)el, Axis = -1, Hold = true });
				}
				else
				{
					left.Append(" [").Append(n).Append(" (").Append(id).Append("): no control in our layout]");
					continue;
				}
				key.Append("|z").Append(id).Append(el);
			}
		}
		string k = key.ToString();
		if (k == barKey)
		{
			return;
		}
		Clear();
		barKey = k;
		// from the right of Home to the bar's right end, each button as wide as its share (at most 420)
		float x0 = -Width * 0.5f + 360f, x1 = Width * 0.5f - 10f;
		float w = want.Count > 0 ? Mathf.Min(420f, (x1 - x0) / want.Count) : 0f;
		StringBuilder shown = new StringBuilder();
		for (int i = 0; i < want.Count; i++)
		{
			Want a = want[i];
			BarButton b = Pill(barRoot, a.Name, new Vector2(x0 + w * (i + 0.5f), 0f), w - 16f, a.Pic is Layouts.El.None or Layouts.El.Same ? Layouts.El.None : a.Pic);
			b.Hint = a.Hint;
			b.El = a.El;
			b.Axis = a.Axis;
			b.AxisValue = a.AxisValue;
			b.Hold = a.Hold;
			bar.Add(b);
			shown.Append(" [").Append(a.Name).Append(a.Hold ? (a.Axis >= 0 ? ": holds axis " + a.Axis + (a.AxisValue > 0 ? " +" : " -") : ": holds " + (Layouts.El)a.El) : ": fires its hint").Append(']');
		}
		Plugin.L.LogInfo("Tablet bar: " + ScreenPlace.MainMenuName + ":" + (shown.Length > 0 ? shown.ToString() : " no hints") + (left.Length > 0 ? "; left off:" + left : ""));
	}

	private static bool IsPad(Layouts.El el) => (int)el >= 5 && (int)el <= 20;

	private static BarButton BarAt(Vector2 local)
	{
		if (barRoot == null || !backButton.T.gameObject.activeSelf)
		{
			return null;
		}
		Vector2 p = local - barRoot.anchoredPosition;
		if (Inside(backButton, p))
		{
			return backButton;
		}
		foreach (BarButton b in bar)
		{
			if (Inside(b, p))
			{
				return b;
			}
		}
		return null;
	}

	private static bool Inside(BarButton b, Vector2 p)
	{
		Vector2 d = p - b.T.anchoredPosition;
		Vector2 h = b.T.sizeDelta * 0.5f;
		return Mathf.Abs(d.x) < h.x && Mathf.Abs(d.y) < h.y;
	}

	// the finger met a button: a hold starts holding its control; gold while pressed
	private static void BarPress(BarButton b)
	{
		barDown = b;
		b.Back.color = UiLook.Gold;
		if (b.Hold)
		{
			BarEl = b.El;
			BarAxis = b.Axis;
			BarAxisValue = b.AxisValue;
			Plugin.L.LogInfo("Tablet bar: " + b.Name + " held (" + (b.Axis >= 0 ? "axis " + b.Axis + " " + b.AxisValue.ToString("+0;-0") : ((Layouts.El)b.El).ToString()) + ")");
		}
	}

	// the finger lifted on it: a hint fires; a hold ends
	private static void BarLift(BarButton b)
	{
		ReleaseBar();
		if (b.Hold || b.Hint == null || b.Hint.WasCollected)
		{
			return;
		}
		UiRoot ui = BaseUiRoot.Instance?.TryCast<UiRoot>();
		if (ui != null && ui.ShouldBlockShortcuts)
		{
			Plugin.L.LogInfo("Tablet bar: " + b.Name + ": the game blocks its hints now, nothing done");
			return;
		}
		Plugin.L.LogInfo("Tablet bar: " + b.Name + " fired (its hint " + Util.Path(b.Hint.transform) + ")");
		b.Hint.TriggeredEvent?.Invoke();
		b.Hint.Triggered?.Invoke();
		b.Hint.SendCommands();
	}

	private static void ReleaseBar()
	{
		if (barDown != null && barDown.Back != null && !barDown.Back.WasCollected)
		{
			barDown.Back.color = UiLook.Navy2;
		}
		barDown = null;
		BarEl = -1;
		BarAxis = -1;
		BarAxisValue = 0f;
	}
}
