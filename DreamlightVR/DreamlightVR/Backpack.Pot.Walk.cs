using System;
using Mdl.Avatar;
using Mdl.Navigation.ControlSchemes;
using UnityEngine;

namespace DreamlightVR;

// Walking while you cook with your hands ([UI] PotWalk), and the cook that ends when you go too far from the pot.
//
// What holds you at a stove, by the game's code: InteractWithStallAction.ExecuteAction takes PlayerNavigation's
// OverrideAllScope and OverrideControlMaps. While that override counts, PlayerNavigation.Update skips the control scheme,
// so nobody calls ControlSchemesUtil.MoveWithAxes, which is what walks (it turns the walking agent on, sets its speed,
// and off again when the stick is let go). Nothing else holds the character. So at the pot that same call is made here,
// from the stick. The game's cook request has no place in it, and the interaction's end moves only the stove's cook.
internal static partial class Backpack
{
	private static bool walkBroken, walkOn, walkSaid, potWasNear;
	private static float walkStuck, potFarSince = -1f, potFarAt;
	private static Vector3 walkLast;

	/// <summary>At the pot you walk and turn as in play (Backpack.Pot.Walk.cs).</summary>
	public static bool PotWalks => PotActive && Plugin.PotWalk.Value && !walkBroken && !Cooking && !SettingsMenu.Open;

	private static void WalkTick()
	{
		bool may = PotWalks && Game.FirstPerson && VRRig.I != null && VRRig.I.TrackingValid && Game.LocalPlayer != null && !Game.LocalPlayer.WasCollected;
		if (!may && !walkOn)
		{
			return;
		}
		try
		{
			PlayerAvatar ply = Game.LocalPlayer;
			var config = ply?.Navigation?.PlayerConfig;
			if (config == null || Game.GameCam == null || Game.GameCam.WasCollected)
			{
				walkOn = false;
				return;
			}
			Vector2 stick = may ? GameControls.TowardsView(Controls.Stick(Hand.Off)) : Vector2.zero;
			if (stick.sqrMagnitude < 0.15f * 0.15f)
			{
				stick = Vector2.zero;
			}
			// (once more with nothing after the stick is let go: that stops the character)
			if (stick != Vector2.zero || walkOn)
			{
				ControlSchemesUtil.MoveWithAxes(stick, ply, Game.GameCam, Time.deltaTime, config);
			}
			Vector3 at = ply.transform.position;
			if (stick != Vector2.zero)
			{
				if (!walkOn)
				{
					walkStuck = 0f;
				}
				walkStuck += (at - walkLast).sqrMagnitude < 1e-8f ? Time.unscaledDeltaTime : -walkStuck;
				if (!walkSaid && walkOn && walkStuck == 0f)
				{
					walkSaid = true;
					Plugin.L.LogInfo("Cooking: walking at the pot works, stick " + stick.ToString("F2") + ", speed " + ply.Agent.velocity.magnitude.ToString("F2") + " m/s");
				}
				if (walkStuck > 1f)
				{
					walkStuck = -5f;
					Plugin.L.LogInfo("Cooking: the character doesn't walk (a wall, or something holds it): walking on " + ply.MovementEnabled + ", agent " + ply.Agent.enabled + ", on the ground " + ply.Agent.isOnNavMesh + ", at " + at.ToString("F2"));
				}
			}
			walkLast = at;
			walkOn = stick != Vector2.zero;
		}
		catch (Exception ex)
		{
			walkBroken = true;
			walkOn = false;
			Plugin.L.LogWarning("Cooking: walking at the pot failed, you stand still there from now on: " + ex);
		}
	}

	// too far from the pot (your head, on the ground): the game's menu is left as with the back button
	private static void FarTick()
	{
		Vector3 off = VRRig.I.Head.position - PotCentre;
		off.y = 0f;
		float far = off.magnitude / VRRig.S, most = Mathf.Clamp(Plugin.PotLeaveAt.Value, 1.2f, 4f), now = Time.unscaledTime;
		if (far < most)
		{
			potWasNear = true;
			potFarSince = -1f;
			return;
		}
		if (!potWasNear || Cooking || !VRRig.I.TrackingValid)
		{
			return;
		}
		if (potFarSince < 0f)
		{
			potFarSince = now;
			potFarAt = now + 0.3f;
		}
		if (now < potFarAt)
		{
			return;
		}
		// (again if the menu is still there)
		potFarAt = now + 1.5f;
		Plugin.L.LogInfo("Cooking: ended, " + far.ToString("F2") + " m from the pot (at most " + most.ToString("F1") + "), " + potIn.Count + " in the pot");
		NoLabel(Hand.Main, "Too far from the stove: cooking ended");
		noAway = true;
		pot.OnExitClickHandler();
	}

	private static void WalkReset()
	{
		potWasNear = false;
		potFarSince = -1f;
	}
}
