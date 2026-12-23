using System;
using System.Collections.Generic;
using System.Text;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DreamlightVR;

// Record only (watch36), toward a tablet worked by finger alone: while a game menu is up, one "Finger survey:" line
// each time the menu, the kind of the selected item or the game's button hints change: the menu, the selected item
// (its object and the game's own component on it), and each active hint (the game's Shortcut: its label, its
// actions and the control our layout puts each on). Read four times a second; it changes nothing.
//
// Also the one finger action built from it: a tap on a row of the duties, events or collection menu tracks it, as a
// tap on a quest does ([Hands] TapToTrack). On those menus a tap (a click) selects the row, as the mouse does
// (docs/HUD_TO_VR.md, watch14), and their footer hint "Track..." (a Shortcut with the Track action, the one that works
// on A since watch16) tracks the selected row; so after the click the hint is fired the way a tap on it fires it
// (FingerTouch.TapShortcut: its Triggered events and SendCommands), a frame later, once the click has selected it.
internal static class FingerSurvey
{
	private static float readAt;
	private static bool idsNamed;
	private static string last = "";

	private static readonly HashSet<string> TrackMenus = new HashSet<string> { "DreamlightMenu", "NewEventsMenu", "NewCollectionMenu" };

	private static GameObject pending;
	private static int pendingFrame;

	/// <summary>FingerTouch, after a click: track the clicked row next frame (on the menus that track).</summary>
	public static void Clicked(GameObject clicked)
	{
		pending = clicked;
		pendingFrame = Time.frameCount;
	}

	public static void Tick()
	{
		if (pending != null && Time.frameCount > pendingFrame)
		{
			GameObject g = pending;
			pending = null;
			try
			{
				if (!g.WasCollected)
				{
					TrackAfterClick(g);
				}
			}
			catch (Exception ex)
			{
				Plugin.L.LogWarning("Finger tap to track: " + ex.Message);
			}
		}
		if (Time.unscaledTime < readAt)
		{
			return;
		}
		if (!idsNamed && Rewired.ReInput.isReady)
		{
			// the actions the menus read themselves, outside their hints (from the game's code: DreamlightMenu.OnFocusIn
			// reads button 92, MapMenu reads axes 144 to 149)
			idsNamed = true;
			StringBuilder n = new StringBuilder();
			foreach (int id in new[] { 92, 144, 145, 146, 147, 148, 149 })
			{
				n.Append(n.Length > 0 ? ", " : "").Append(id).Append(' ').Append(GameControls.ActionName(id)).Append(" on ").Append(GameControls.ControlFor(id));
			}
			Plugin.L.LogInfo("Finger survey: actions the menus read outside their hints: " + n);
		}
		readAt = Time.unscaledTime + 0.25f;
		try
		{
			Menu top = ScreenPlace.TopMenuRef;
			if (top == null)
			{
				last = "";
				return;
			}
			string menu = ScreenPlace.TopMenu;
			string sel = Selected(out string kind);
			StringBuilder hints = new StringBuilder();
			foreach (Shortcut sc in UnityEngine.Object.FindObjectsByType<Shortcut>(FindObjectsSortMode.None))
			{
				if (sc == null || !sc.isActiveAndEnabled)
				{
					continue;
				}
				hints.Append(" [").Append(Label(sc)).Append(": ").Append(Actions(sc)).Append(" at ").Append(Where(sc.transform)).Append(']');
			}
			string key = menu + "|" + kind + "|" + hints;
			if (key == last)
			{
				return;
			}
			last = key;
			Plugin.L.LogInfo("Finger survey: menu " + menu + (ScreenPlace.MainMenuName != menu ? " (over " + ScreenPlace.MainMenuName + ")" : "") + ", selected "
				+ (sel.Length > 0 ? sel + " (" + kind + ")" : "nothing") + "; hints:" + (hints.Length > 0 ? hints.ToString() : " none"));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Finger survey: " + ex.Message);
			readAt = Time.unscaledTime + 5f;
		}
	}

	// the selected object and the game's own components on it (not Unity's)
	private static string Selected(out string kind)
	{
		kind = "";
		GameObject g = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
		if (g == null)
		{
			return "";
		}
		StringBuilder k = new StringBuilder();
		foreach (Component c in g.GetComponents<Component>())
		{
			string n = c != null ? c.GetIl2CppType().FullName : "";
			if (n.Length == 0 || n.StartsWith("UnityEngine") || n.StartsWith("TMPro"))
			{
				continue;
			}
			k.Append(k.Length > 0 ? "+" : "").Append(c.GetIl2CppType().Name);
		}
		kind = k.Length > 0 ? k.ToString() : "no game component";
		return g.name;
	}

	private static string Label(Shortcut sc)
	{
		TMP_Text t = sc.GetComponentInChildren<TMP_Text>(false);
		string s = t != null ? t.text : "";
		return string.IsNullOrWhiteSpace(s) ? "(no label)" : s.Trim().Replace('\n', ' ');
	}

	private static string Actions(Shortcut sc)
	{
		StringBuilder a = new StringBuilder();
		var ia = sc._inputActions;
		for (int i = 0; ia != null && i < ia.Length; i++)
		{
			int id = ia[i].Action;
			a.Append(a.Length > 0 ? ", " : "").Append(GameControls.ActionName(id)).Append(" on ").Append(GameControls.ControlFor(id));
		}
		return a.Length > 0 ? a.ToString() : "no actions";
	}

	// the hint's place, short: its menu's name and its own
	private static string Where(Transform t)
	{
		Transform m = t;
		while (m != null && m.GetComponent<Menu>() == null)
		{
			m = m.parent;
		}
		return (m != null ? m.name + "/" : "") + t.name;
	}

	/// <summary>FingerTouch, after a click: on the duties, events or collection menu, a click on a row also fires the
	/// menu's Track hint (true when it did).</summary>
	private static bool TrackAfterClick(GameObject clicked)
	{
		if (!Plugin.TapToTrack.Value || clicked == null || !TrackMenus.Contains(ScreenPlace.MainMenuName))
		{
			return false;
		}
		Menu top = ScreenPlace.TopMenuRef;
		if (top == null || !clicked.transform.IsChildOf(top.transform) || clicked.GetComponentInParent<Shortcut>() != null)
		{
			return false;
		}
		foreach (Shortcut sc in top.GetComponentsInChildren<Shortcut>(false))
		{
			var ia = sc != null && sc.isActiveAndEnabled ? sc._inputActions : null;
			for (int i = 0; ia != null && i < ia.Length; i++)
			{
				if (GameControls.ActionName(ia[i].Action) == "Track")
				{
					UiRoot root = BaseUiRoot.Instance?.TryCast<UiRoot>();
					if (root != null && root.ShouldBlockShortcuts)
					{
						Plugin.L.LogInfo("Finger tap to track: " + clicked.name + ": the game blocks its hints now, nothing tracked");
						return false;
					}
					Plugin.L.LogInfo("Finger tap to track: " + clicked.name + " in " + ScreenPlace.MainMenuName + ", the hint \"" + Label(sc) + "\" fired");
					sc.TriggeredEvent?.Invoke();
					sc.Triggered?.Invoke();
					sc.SendCommands();
					return true;
				}
			}
		}
		Plugin.L.LogInfo("Finger tap to track: " + clicked.name + " in " + ScreenPlace.MainMenuName + ": no Track hint shown, nothing tracked");
		return false;
	}
}
