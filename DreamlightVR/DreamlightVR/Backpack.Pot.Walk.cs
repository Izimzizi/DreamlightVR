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
// from the stick.
//
// The legs: PlayerNavigation.Update gives the character's animator its speed (and the footsteps theirs), but while that
// override counts it takes the speed as 0, unless the game itself walks the character somewhere (PlayerAvatar's
// numberOfGoTo, as during the walk round to the stove): then it takes the agent's real speed. So that count is one
// higher while the stick walks you here.
// The game's cook request has no place in it, and the interaction's end moves only the stove's cook.
internal static partial class Backpack
{
	private static bool walkBroken, walkOn, walkSaid, walkLegs, potWasNear;
	private static float walkStuck, walkFrom, potFarSince = -1f, potFarAt;
	private static Vector3 walkLast;
	private static IntPtr legsOf;

	/// <summary>At the pot you walk and turn as in play (Backpack.Pot.Walk.cs).</summary>
	public static bool PotWalks => PotActive && potStood && Plugin.PotWalk.Value && !walkBroken && !Cooking && !SettingsMenu.Open;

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
				Legs(ply, false);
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
				// (before the stop: with the count up it wouldn't turn the walking off)
				Legs(ply, stick != Vector2.zero);
				ControlSchemesUtil.MoveWithAxes(stick, ply, Game.GameCam, Time.deltaTime, config);
			}
			Vector3 at = ply.transform.position;
			if (stick != Vector2.zero)
			{
				Vector3 way = ply.Agent.velocity;
				way.y = 0f;
				if (way.sqrMagnitude > 0.04f)
				{
					// (the legs walk forwards: the character turns the way it goes, the upper body stays with you)
					ply.ForceAvatarRotation(Quaternion.RotateTowards(ply.transform.rotation, Quaternion.LookRotation(way, Vector3.up), 600f * Time.deltaTime));
				}
				if (!walkOn)
				{
					walkStuck = 0f;
					walkFrom = Time.unscaledTime;
				}
				walkStuck += (at - walkLast).sqrMagnitude < 1e-8f ? Time.unscaledDeltaTime : -walkStuck;
				if (!walkSaid && walkOn && walkStuck == 0f && way.sqrMagnitude > 0.25f && Time.unscaledTime - walkFrom > 0.6f)
				{
					walkSaid = true;
					Plugin.L.LogInfo("Cooking: walking at the pot works, stick " + stick.ToString("F2") + ", speed " + ply.Agent.velocity.magnitude.ToString("F2") + " m/s; the legs play " + LegsPlay(ply) + ", animator held by " + ply.Navigation._overrideAnimatorRequest);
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
			try
			{
				Legs(Game.LocalPlayer, false);
			}
			catch
			{
			}
			Plugin.L.LogWarning("Cooking: walking at the pot failed, you stand still there from now on: " + ex);
		}
	}

	private static void Legs(PlayerAvatar ply, bool on)
	{
		if (walkLegs == on)
		{
			return;
		}
		if (ply == null || ply.WasCollected || !on && ply.Pointer != legsOf)
		{
			// (another character since: its count was never touched)
			walkLegs = false;
			return;
		}
		walkLegs = on;
		legsOf = ply.Pointer;
		ply.numberOfGoTo += on ? 1 : -1;
	}

	private static string LegsPlay(PlayerAvatar ply)
	{
		string all = "";
		Animator a = ply.SyncAnimator?.Animator;
		if (a != null)
		{
			foreach (AnimatorClipInfo c in a.GetCurrentAnimatorClipInfo(0))
			{
				all += (all.Length > 0 ? " + " : "") + c.clip?.name;
			}
		}
		return all.Length > 0 ? all : "nothing";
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
		if (!potWasNear || !potStood || Cooking || !VRRig.I.TrackingValid)
		{
			return;
		}
		if (potFarSince < 0f)
		{
			potFarSince = now;
			potFarAt = now + 0.3f;
		}
		// (the character itself is that far: no slip of the headset's tracking, which the wait is for. Running, that wait
		// was another metre)
		if (potFarAt - potFarSince < 0.5f && Game.LocalPlayer != null && !Game.LocalPlayer.WasCollected
			&& Flat(Game.LocalPlayer.transform.position - PotCentre) > (most - 0.2f) * VRRig.S)
		{
			potFarAt = now;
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
		NoteStands(true);
		pot.OnExitClickHandler();
	}

	private static void WalkReset()
	{
		potWasNear = false;
		potFarSince = -1f;
		StandReset();
	}
}
