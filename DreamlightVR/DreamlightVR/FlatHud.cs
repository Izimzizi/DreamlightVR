using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// [UI] FlatHudInPlay Hidden (docs/HUD_TO_VR.md step 11, decided 13 December: "no hud elements floating in front of
// us once we have all the information that is needed displayed somewhere else"; Hidden by default from watch33, key
// FlatHudInPlay2): during play, with no menu, pop-up, conversation or item picker up (ScreenPlace's HUD spot), the
// flat screen isn't drawn.
// The game's HUD keeps running under it, so the watch, the controller hints, the notes and the timer keep their data.
// Menus and pop-ups still come up within reach as before (ScreenPlace picks Panel for them). The screen comes back
// while a part of the game's UI with no VR form shows something the player must see or press: a tutorial
// (UiRoot/TutorialView, TutorialOverlay), a message (UiRoot/Messages), the cutscene skip (UiRoot/CutsceneSkipVisual);
// each is logged, so the gaps show up in testing. Read four times a second.
internal static class FlatHud
{
	private static readonly string[] Needed = { "TutorialView", "TutorialOverlay", "Messages", "CutsceneSkipVisual" };
	private static readonly Dictionary<string, Canvas> canvases = new Dictionary<string, Canvas>();
	private static float readAt, findAt;
	private static string needs;
	private static readonly HashSet<string> logged = new HashSet<string>();

	public static bool Hidden => Plugin.FlatHudInPlay.Value == "Hidden";

	// Something the flat HUD tells has no VR form with these settings, so hiding it would lose it: the watch, its notes
	// and its timer are worn on the drawn arm, which the diorama doesn't have; the prompts float in the world only with
	// their setting on. (By the settings, not by what is drawn just now: that comes and goes with the tracking.)
	private static bool NoVrForm => Game.DioramaView || !Plugin.WorldPrompts.Value || !Plugin.Watch.Value || !Plugin.WatchNotes.Value || !Plugin.WatchTimer.Value;

	/// <summary>ScreenPlace, HUD spot: the flat screen is drawn (Shown, or something on it needs you).</summary>
	public static bool Draw()
	{
		if (!Hidden || NoVrForm)
		{
			return true;
		}
		if (Time.unscaledTime >= readAt)
		{
			readAt = Time.unscaledTime + 0.25f;
			try
			{
				needs = Read();
			}
			catch
			{
				needs = null;
			}
		}
		return needs != null;
	}

	private static string Read()
	{
		if (Time.unscaledTime >= findAt || canvases.Count == 0)
		{
			findAt = Time.unscaledTime + 5f;
			canvases.Clear();
			foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
			{
				if (c != null && c.isRootCanvas && c.transform.parent != null && c.transform.parent.name == "UiRoot" && Array.IndexOf(Needed, c.name) >= 0)
				{
					canvases[c.name] = c;
				}
			}
		}
		foreach (var kv in canvases)
		{
			Canvas c = kv.Value;
			if (c == null || c.WasCollected || !c.isActiveAndEnabled || !Visible(c.transform))
			{
				continue;
			}
			if (logged.Add(kv.Key))
			{
				Plugin.L.LogInfo("Flat HUD: the screen shows during play for UiRoot/" + kv.Key + " (no VR form yet)");
			}
			return kv.Key;
		}
		return null;
	}

	// a graphic drawn under t (its canvas groups' alpha counted)
	private static bool Visible(Transform t)
	{
		foreach (Graphic g in t.GetComponentsInChildren<Graphic>(false))
		{
			if (g == null || !g.enabled || g.color.a <= 0.01f)
			{
				continue;
			}
			float a = 1f;
			for (Transform p = g.transform; p != null && a > 0.01f; p = p.parent)
			{
				CanvasGroup cg = p.GetComponent<CanvasGroup>();
				if (cg != null)
				{
					a *= cg.alpha;
				}
				if (p.Pointer == t.Pointer)
				{
					break;
				}
			}
			if (a > 0.01f)
			{
				return true;
			}
		}
		return false;
	}
}
