using System;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// A flick of the spoon, as plain numbers: its bowl whips round the hand, fast, and then stops or turns off. Carrying it quickly
/// is none: there the bowl goes with the hand. Real metres and seconds.
/// </summary>
internal sealed class Flick
{
	// the bowl at least this fast round the hand, and in all
	public const float Whip = 1.6f, Fast = 1.6f;
	private const float Gravity = 9.81f;
	private Vector3 best;
	private float most, left;

	public void Reset() => most = left = 0f;

	/// <summary>v: the bowl's speed; whip: how fast it goes round the hand; along: how fast towards where its
	/// hollow opens (the other way it only draws back). True: it throws, with that speed.</summary>
	public bool Tick(Vector3 v, float whip, float along, float dt, out Vector3 thrown)
	{
		float now = MathF.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
		left -= dt;
		if (left <= 0f)
		{
			most = 0f;
		}
		if (whip > Whip && now > Fast && along > 0.3f * now && now > most)
		{
			most = now;
			best = v;
			left = 0.15f;
		}
		thrown = best;
		if (most > 0f && v.x * best.x + v.y * best.y + v.z * best.z < 0.6f * most * most)
		{
			Reset();
			return true;
		}
		return false;
	}

	/// <summary>
	/// Where a throw should go. p: from where, off the middle of the goal's opening; v: its speed; wide: how far the opening reaches;
	/// help: 0 to 1, up to 70 degrees beside it is still meant for it. True: go, time: the flight that ends in it, as steep as it was
	/// thrown and only as strong as it takes. off: how many degrees it points beside the goal (0: it goes in as it is).
	/// </summary>
	public static bool Aim(Vector3 p, Vector3 v, float wide, float help, out Vector3 go, out float time, out float off)
	{
		go = v;
		off = 180f;
		float under = v.y * v.y + 2f * Gravity * p.y, flat = MathF.Sqrt(v.x * v.x + v.z * v.z), far = MathF.Sqrt(p.x * p.x + p.z * p.z);
		time = under > 0f ? (v.y + MathF.Sqrt(under)) / Gravity : 0f;
		float x = p.x + v.x * time, z = p.z + v.z * time;
		bool lands = time > 0.03f && x * x + z * z < wide * wide * 0.8f;
		if (flat > 1e-3f && far > 1e-3f)
		{
			off = MathF.Acos(Math.Clamp(-(p.x * v.x + p.z * v.z) / (flat * far), -1f, 1f)) * 180f / MathF.PI;
		}
		if (lands)
		{
			off = 0f;
			return true;
		}
		// (nearly straight up, or from over the opening itself: it has no direction to go by)
		if (help <= 0f || far < wide || flat < 0.3f * MathF.Sqrt(flat * flat + v.y * v.y) || off > help * 70f)
		{
			return false;
		}
		// it turns only as far as it takes to come down inside
		float dx = v.x / flat, dz = v.z / flat, beside = p.x * dz - p.z * dx, keep = Math.Clamp(beside, -wide * 0.5f, wide * 0.5f);
		float tx = dz * keep - p.x, tz = -dx * keep - p.z, range = MathF.Sqrt(tx * tx + tz * tz), steep = v.y / flat, falls = range * steep + p.y;
		if (falls < 0.02f)
		{
			return false;
		}
		float speed = range * MathF.Sqrt(Gravity / (2f * falls));
		// (a weak one is helped on only a little)
		if (speed > flat * (1f + help))
		{
			return false;
		}
		time = range / speed;
		go = new Vector3(tx / range * speed, steep * speed, tz / range * speed);
		return true;
	}
}
