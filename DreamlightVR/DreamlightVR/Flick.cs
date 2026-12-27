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

	/// <summary>Where it would land. p: from where, x, y, z off the goal's opening; v: its speed; wide: how far the opening reaches
	/// from its middle; help: 0 to 1, how far it may be bent to go in. False: it misses. miss: by how much; v, time: its flight.</summary>
	public static bool Aim(Vector3 p, ref Vector3 v, float wide, float help, out float miss, out float time)
	{
		miss = time = 0f;
		for (float more = 0f; more <= help * 1.5f + 1e-3f; more += 0.1f)
		{
			float vy = v.y + more, under = vy * vy + 2f * Gravity * p.y;
			if (under < 0f)
			{
				continue;
			}
			float t = (vy + MathF.Sqrt(under)) / Gravity;
			if (t < 0.05f)
			{
				continue;
			}
			float x = p.x + v.x * t, z = p.z + v.z * t, off = MathF.Sqrt(x * x + z * z), into = wide * 0.7f;
			if (off > wide + help * (0.25f + 0.4f * t * MathF.Sqrt(v.x * v.x + v.z * v.z)))
			{
				continue;
			}
			if (off > into)
			{
				// (to the near side of the opening)
				v.x -= x * (1f - into / off) / t;
				v.z -= z * (1f - into / off) / t;
			}
			v.y = vy;
			miss = MathF.Max(0f, off - into) + more * 0.2f;
			time = t;
			return true;
		}
		return false;
	}
}
