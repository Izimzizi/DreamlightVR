using System;
using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Stirring, as plain numbers (Backpack.Pot.Float.cs feeds it): going round with the spoon, what floats in the pot glides out to
/// a ring at its wall and goes round with it; stopped early, it slows down and glides back to where it was. Poking about, or
/// going round very slowly, is no stirring. Metres from the soup's middle; angles as a compass has them (x = sin, y = cos).
/// </summary>
internal sealed class PotStir
{
	/// <summary>One thing floating.</summary>
	public class Bit
	{
		public Vector2 P, V;
		public float Yaw, R;
		// where it was before the stirring
		internal bool Homed;
		internal float HomeX, HomeY, HomeYaw;
		// in the frame that goes round: from where, to which angle and how far out, its own turn
		internal float FromA, FromR, ToA, ToR, FromX, FromY, FromYaw;
		internal int Laid;
	}

	private const float Tau = 2f * MathF.PI;
	// it is stirring from this much of a turn within about 0.8 s (radians), and no more below that speed for this long
	private const float Begins = 0.7f, Slow = 0.5f, Pause = 0.4f, Out = 0.6f;

	private enum Step { Free, Round, Back }

	private Step step;
	private float run, speed, still, phi, rate, since, time, spoonSlot;
	// the way back: from and to which turn, how fast at first, how long
	private float phi0, phi1, rate0, lasts;
	private int laid, count;

	public bool Round => step == Step.Round;
	public bool Free => step == Step.Free;
	public float Rate => rate;
	/// <summary>True for the one frame in which the stirring has stopped early.</summary>
	public bool Stopped { get; private set; }

	public void Reset()
	{
		step = Step.Free;
		run = speed = still = phi = rate = since = 0f;
		Stopped = false;
	}

	private static float Wrap(float a) => a - Tau * MathF.Round(a / Tau);
	private static float Ease(float t) => t <= 0f ? 0f : t >= 1f ? 1f : t * t * (3f - 2f * t);

	/// <summary>turned: how far the spoon went round since the last frame (radians, 0 out of the soup); at: its angle, NaN when it
	/// isn't in the soup; held: it is in a hand. True: it has placed them all; false: they float freely.</summary>
	public bool Tick(List<Bit> bits, float turned, float at, bool held, float wide, float dt)
	{
		Stopped = false;
		if (dt <= 0f)
		{
			return step != Step.Free;
		}
		time += dt;
		bool dips = held && !float.IsNaN(at);
		run = dips ? run * MathF.Exp(-dt / 0.8f) + turned : 0f;
		speed += ((dips ? Math.Clamp(turned / dt, -12f, 12f) : 0f) - speed) * MathF.Min(1f, dt * 14f);
		if (bits.Count == 0)
		{
			step = Step.Free;
			phi = rate = 0f;
			return false;
		}
		if (step != Step.Round && dips && MathF.Abs(run) > Begins)
		{
			if (step == Step.Free)
			{
				phi = rate = 0f;
				foreach (Bit b in bits)
				{
					b.Homed = false;
				}
			}
			foreach (Bit b in bits)
			{
				if (!b.Homed && step == Step.Free)
				{
					b.Homed = true;
					b.HomeX = b.P.x;
					b.HomeY = b.P.y;
					b.HomeYaw = b.Yaw;
				}
			}
			step = Step.Round;
			still = 0f;
			Lay(bits, at, wide);
		}
		if (step == Step.Free)
		{
			return false;
		}
		if (step == Step.Round)
		{
			still = dips && MathF.Abs(speed) > Slow ? 0f : still + dt;
			if (!held || still > Pause)
			{
				GoBack(bits, wide);
			}
		}
		since += dt;
		if (step == Step.Round)
		{
			bool same = bits.Count == count;
			foreach (Bit b in bits)
			{
				same &= b.Laid == laid;
			}
			if (!same)
			{
				Lay(bits, at, wide);
			}
			rate += (speed - rate) * MathF.Min(1f, dt * 6f);
			phi += rate * dt;
			if (dips)
			{
				// (the spoon stays in its gap between them)
				phi += Math.Clamp(Wrap(at - phi - spoonSlot), -0.6f, 0.6f) * MathF.Min(1f, dt * 2f);
			}
			float g = Ease(since / Out);
			for (int i = 0; i < bits.Count; i++)
			{
				Bit b = bits[i];
				float a = phi + b.FromA + (b.ToA - b.FromA) * g + 0.03f * g * MathF.Sin(time * 2.3f + i * 1.9f);
				float r = b.FromR + (b.ToR - b.FromR) * g - 0.004f * g * (1f + MathF.Sin(time * 3.1f + i * 2.3f));
				Put(b, r * MathF.Sin(a), r * MathF.Cos(a), dt);
				b.Yaw = b.FromYaw + phi * 360f / Tau;
			}
			return true;
		}
		float t = MathF.Min(1f, since / lasts), t2 = t * t, t3 = t2 * t, e = Ease(t);
		float was = phi;
		phi = (2f * t3 - 3f * t2 + 1f) * phi0 + (t3 - 2f * t2 + t) * rate0 * lasts + (3f * t2 - 2f * t3) * phi1;
		rate = (phi - was) / dt;
		float s = MathF.Sin(phi), c = MathF.Cos(phi);
		foreach (Bit b in bits)
		{
			if (b.Laid != laid)
			{
				// (put in just now: it waits where it fell)
				continue;
			}
			float x = b.FromX + (b.HomeX - b.FromX) * e, y = b.FromY + (b.HomeY - b.FromY) * e;
			Put(b, x * c + y * s, y * c - x * s, dt);
			b.Yaw = b.FromYaw + Wrap((b.HomeYaw - b.FromYaw) * Tau / 360f) * 360f / Tau * e + phi * 360f / Tau;
		}
		if (t >= 1f)
		{
			foreach (Bit b in bits)
			{
				b.V = Vector2.zero;
				b.Homed = false;
			}
			step = Step.Free;
			run = phi = rate = 0f;
		}
		return true;
	}

	private static void Put(Bit b, float x, float y, float dt)
	{
		b.V = new Vector2((x - b.P.x) / dt, (y - b.P.y) / dt);
		b.P = new Vector2(x, y);
	}

	// each its place on the ring, in the order in which they are round the middle, the spoon in a gap of its own
	private void Lay(List<Bit> bits, float at, float wide)
	{
		laid++;
		count = bits.Count;
		since = 0f;
		bool spoon = !float.IsNaN(at);
		int n = bits.Count + (spoon ? 1 : 0);
		var angle = new float[n];
		var half = new float[n];
		var order = new int[n];
		float all = 0f;
		for (int i = 0; i < n; i++)
		{
			order[i] = i;
			if (i == bits.Count)
			{
				angle[i] = Wrap(at - phi);
				half[i] = 0.02f / wide;
			}
			else
			{
				Bit b = bits[i];
				b.Laid = laid;
				b.FromR = MathF.Sqrt(b.P.x * b.P.x + b.P.y * b.P.y);
				b.FromA = Wrap((b.FromR > 1e-4f ? MathF.Atan2(b.P.x, b.P.y) : i) - phi);
				b.FromYaw = b.Yaw - phi * 360f / Tau;
				b.ToR = MathF.Max(wide * 0.3f, wide - b.R);
				angle[i] = b.FromA;
				half[i] = MathF.Asin(MathF.Min(0.95f, (b.R + 0.004f) / b.ToR));
			}
			all += 2f * half[i];
		}
		Array.Sort(angle, order);
		float squeeze = MathF.Min(1f, Tau / all), room = MathF.Max(0f, Tau - all) / n, next = 0f, sx = 0f, sy = 0f;
		var to = new float[n];
		for (int k = 0; k < n; k++)
		{
			float h = half[order[k]] * squeeze;
			to[k] = next + h;
			next += 2f * h + room;
			sx += MathF.Sin(angle[k] - to[k]);
			sy += MathF.Cos(angle[k] - to[k]);
		}
		float turn = MathF.Atan2(sx, sy);
		for (int k = 0; k < n; k++)
		{
			float a = angle[k] + Wrap(to[k] + turn - angle[k]);
			if (order[k] == bits.Count)
			{
				spoonSlot = a;
			}
			else
			{
				bits[order[k]].ToA = a;
			}
		}
	}

	private void GoBack(List<Bit> bits, float wide)
	{
		step = Step.Back;
		Stopped = true;
		since = 0f;
		run = 0f;
		laid++;
		float s = MathF.Sin(phi), c = MathF.Cos(phi);
		foreach (Bit b in bits)
		{
			b.Laid = laid;
			b.FromX = b.P.x * c - b.P.y * s;
			b.FromY = b.P.y * c + b.P.x * s;
			b.FromYaw = b.Yaw - phi * 360f / Tau;
			if (!b.Homed)
			{
				FreePlace(b, bits, wide);
			}
		}
		// they roll on the way they went, up to the turn on which each is at its place again
		phi0 = phi;
		rate0 = rate;
		float on = rate * 0.45f;
		phi1 = Tau * MathF.Round((phi + on) / Tau);
		if (MathF.Abs(rate) > 1f && (phi1 - phi) * MathF.Sign(rate) < 0.35f * MathF.Abs(on))
		{
			phi1 += Tau * MathF.Sign(rate);
		}
		lasts = Math.Clamp(2f * MathF.Abs(phi1 - phi) / MathF.Max(1f, MathF.Abs(rate)), 1f, 1.3f);
	}

	// for one that came in meanwhile: where it is farthest from the others' places
	private static void FreePlace(Bit b, List<Bit> bits, float wide)
	{
		float best = float.MinValue, r = MathF.Max(0f, wide - b.R);
		for (int i = 0; i < 37; i++)
		{
			float a = i * Tau / 18f, q = i == 36 ? 0f : i < 18 ? r : r * 0.6f, x = q * MathF.Sin(a), y = q * MathF.Cos(a), gap = float.MaxValue;
			foreach (Bit o in bits)
			{
				if (o != b && o.Homed)
				{
					gap = MathF.Min(gap, MathF.Sqrt((o.HomeX - x) * (o.HomeX - x) + (o.HomeY - y) * (o.HomeY - y)) - o.R);
				}
			}
			if (gap > best)
			{
				best = gap;
				b.HomeX = x;
				b.HomeY = y;
			}
		}
		b.HomeYaw = b.FromYaw;
		b.Homed = true;
	}
}

/// <summary>When the spoon has scooped something up, and when that leaves it, as plain numbers (Backpack.Pot.Scoop.cs).</summary>
internal sealed class ScoopRule
{
	public enum Event { None, Catch, Dipped, Left, Tipped }

	// the least it must lie level to scoop (1: flat; 0.42: its handle leans 25 degrees), and the part of its most level so far
	// at which it tips: 50 degrees from flat
	private const float Level = 0.42f, Tips = 0.64f;
	private float underAt = float.MinValue, best;

	public bool Loaded { get; private set; }
	/// <summary>It has left the pot with it.</summary>
	public bool Away { get; private set; }

	public void Got(float level)
	{
		Loaded = true;
		Away = false;
		best = level;
	}

	public void Empty()
	{
		Loaded = Away = false;
		underAt = float.MinValue;
	}

	/// <summary>over: the bowl is over the soup; high: over its surface (metres); level: how far its hollow faces up (1: straight).</summary>
	public Event Tick(bool over, float high, float level, bool stirs, float now)
	{
		if (!Loaded)
		{
			if (!over || stirs)
			{
				underAt = float.MinValue;
				return Event.None;
			}
			if (high < -0.005f)
			{
				underAt = now;
				return Event.None;
			}
			return now - underAt < 0.4f && level > Level ? Event.Catch : Event.None;
		}
		best = MathF.Max(best, level);
		if (over && high < -0.01f)
		{
			return Event.Dipped;
		}
		if (level < Tips * best)
		{
			return Event.Tipped;
		}
		if (!Away && (!over || high > 0.1f))
		{
			Away = true;
			return Event.Left;
		}
		return Event.None;
	}
}
