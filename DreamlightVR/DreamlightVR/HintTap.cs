using System;
using Mdl.Ui;
using UnityEngine;

namespace DreamlightVR;

// The game's button hints (its Shortcut components: "Track Duty", "Reset Filters"...) worked by a finger: on the hint
// itself (FingerTouch), after a tap on a duty (FingerSurvey) and on the tablet's bar (Tablet.Bar).
//
// A hint takes no clicks, only its Rewired actions. Shortcut.OnAction, once an action fires: nothing while the hint is
// off (_enabled) or its menu blocks hints (MenuNavigation.IsShortcutBlocked: not focused, closing, a fade, a text being
// typed; unless the hint is made for that), else its Triggered, its TriggeredEvent and its commands (SendCommands).
// Fire does the same under the same conditions. A hint that wants a hold (HoldShortcut: "Reset room"; or an action
// event "for time") is never fired: the finger resting on it holds its button on our controller, and the game counts
// the time and shows the progress itself.
internal static class HintTap
{
	private static int holdEl = -1, holdFrame = -10;

	/// <summary>GameControls: the button a finger resting on a hold hint holds now (an El value, or -1).</summary>
	public static int HoldEl => Time.frameCount - holdFrame <= 2 ? holdEl : -1;

	/// <summary>Each frame while the finger rests on a hold hint (it lets go by not being called).</summary>
	public static void Hold(Layouts.El el)
	{
		holdEl = (int)el;
		holdFrame = Time.frameCount;
	}

	/// <summary>The hint wants its button held.</summary>
	public static bool IsHold(Shortcut sc)
	{
		if (sc.TryCast<HoldShortcut>() != null)
		{
			return true;
		}
		var ia = sc._inputActions;
		string kind = ia != null && ia.Length > 0 ? ia[0].ActionEventType.ToString() : "";
		return kind.Contains("Time") || kind.Contains("Repeat");
	}

	/// <summary>The button of our controller for the hint's (first) action.</summary>
	public static Layouts.El Button(Shortcut sc)
	{
		var ia = sc._inputActions;
		return ia != null && ia.Length > 0 ? GameControls.ControlFor(ia[0].Action) : Layouts.El.None;
	}

	/// <summary>A real button (not a stick, not one of the mod's own ways to act).</summary>
	public static bool IsPad(Layouts.El el) => (int)el >= 5 && (int)el <= 20;

	/// <summary>The game would take the hint's button now (why not: for the log).</summary>
	public static bool Allowed(Shortcut sc, out string why)
	{
		why = "";
		if (sc == null || sc.WasCollected || !sc.isActiveAndEnabled)
		{
			why = "it is gone";
			return false;
		}
		UiRoot root = BaseUiRoot.Instance?.TryCast<UiRoot>();
		if (root != null && root.ShouldBlockShortcuts)
		{
			why = "the game blocks its hints now";
			return false;
		}
		var on = sc._enabled;
		if (on != null && !on.Value)
		{
			why = "it is off";
			return false;
		}
		if (!sc._forceAllowedWhenShortcutsAreBlocked)
		{
			MenuNavigation nav = sc.GetComponentInParent<Menu>()?.MenuNavigation;
			if (nav != null && nav.IsShortcutBlocked())
			{
				why = "its menu takes no buttons now";
				return false;
			}
		}
		return true;
	}

	/// <summary>What the hint's button does, if the game would take it now.</summary>
	public static bool Fire(Shortcut sc, out string how)
	{
		if (!Allowed(sc, out how))
		{
			return false;
		}
		how = "done";
		sc.TriggeredEvent?.Invoke();
		sc.Triggered?.Invoke();
		sc.SendCommands();
		return true;
	}
}
