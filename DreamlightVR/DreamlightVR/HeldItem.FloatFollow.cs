using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// A floating tool follows you slowly. It floats from your head's level frame as it was at the pick (floatHead), so
/// after turning round or stepping away in your room it would hang beside or behind you. Once you have been turned
/// FloatFollowAngle away from it for a moment (a glance is not enough), or FollowFar from where you picked it, that
/// frame glides to where your head is now. It holds still while a hand is near it: what you reach for doesn't move
/// away. Turning and walking with the stick take it along as they take you (the frame is in the rig root's space).
/// </summary>
internal static partial class HeldItem
{
	// how far you have moved from the frame (real metres)
	private const float FollowFar = 0.35f;
	// away this long before it sets off, and this long until it is at full speed (seconds)
	private const float FollowWait = 0.5f;
	private const float FollowStart = 0.5f;
	// a hand this near the tool holds it still (real metres)
	private const float FollowHand = 0.3f;

	// away from the frame since then (unscaled time; below 0: not), and its speed now (0 = still, 1 = full)
	private static float followSince = -1f;
	private static float followSpeed;
	private static bool following;

	// the float spot of a tool without a place of its own, from the frame
	private static void FloatSpot()
	{
		floatP = floatHead.Point(new Vector3(0f, -FloatBelow, FloatAhead));
		floatR = floatHead.R;
	}

	private static bool FloatAway(Pose now) =>
		Quaternion.Angle(floatHead.R, now.R) > Plugin.FloatFollowAngle.Value || (floatHead.P - now.P).magnitude > FollowFar * VRRig.S;

	/// <summary>A held tool is let go: it floats back to its place, before you as you stand now if you have turned or
	/// moved away meanwhile.</summary>
	private static void FloatFromHere(VRRig rig)
	{
		Pose now = new Pose(rig.Root).Inverse() * HeadLevel(rig);
		if (FloatAway(now))
		{
			floatHead = now;
			FloatSpot();
		}
		FollowStop();
	}

	private static void FollowStop()
	{
		following = false;
		followSince = -1f;
		followSpeed = 0f;
	}

	/// <summary>GrabTick, floating (not while its place is edited): the frame after your head.</summary>
	private static void FloatFollow(VRRig rig)
	{
		if (!rig.TrackingValid || !pickSettled || FollowHeld(rig.LeftHand) || FollowHeld(rig.RightHand))
		{
			FollowStop();
			return;
		}
		Pose now = new Pose(rig.Root).Inverse() * HeadLevel(rig);
		if (!following)
		{
			if (!FloatAway(now))
			{
				followSince = -1f;
				return;
			}
			if (followSince < 0f)
			{
				followSince = Time.unscaledTime;
			}
			following = Time.unscaledTime - followSince > FollowWait;
			return;
		}
		float dt = Time.unscaledDeltaTime;
		followSpeed = Mathf.MoveTowards(followSpeed, 1f, dt / FollowStart);
		float k = 1f - Mathf.Exp(-dt * followSpeed / Mathf.Max(0.05f, Plugin.FloatFollowTime.Value));
		floatHead = new Pose(Vector3.Lerp(floatHead.P, now.P, k), Quaternion.Slerp(floatHead.R, now.R, k));
		FloatSpot();
		if (Quaternion.Angle(floatHead.R, now.R) < 2f && (floatHead.P - now.P).magnitude < 0.02f * VRRig.S)
		{
			FollowStop();
		}
	}

	private static bool FollowHeld(Transform hand) => hand != null && ToolDistance(hand.position) < FollowHand * VRRig.S;
}
