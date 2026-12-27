using System;
using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// What floats in the pot while the spoon goes round (Circling), as plain numbers (Backpack.Pot.Float.cs feeds it): it drifts out to
/// a ring at the wall and slowly begins to go round; stopped early, it drifts back to where it was. Metres from the soup's middle; angles as a compass has them (x = sin, y = cos).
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
	// from this much of a turn on they move; round at most this fast (radians a second), at a follow of 1; at the wall no sooner
	// than this (seconds)
	private const float Begins = 0.42f * Tau, Fastest = 1.2f * Tau, Soonest = 0.4f;

	private enum Step { Free, Round, Back }

	private Step step;
	private float phi, rate, since, time, grown;
	/// <summary>How fast they go round already as it begins (radians a second).</summary>
	public float Swirl;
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
		phi = rate = since = 0f;
		Stopped = false;
	}

	private static float Wrap(float a) => a - Tau * MathF.Round(a / Tau);
	private static float Ease(float t) => t <= 0f ? 0f : t >= 1f ? 1f : t * t * (3f - 2f * t);

	/// <summary>c: the spoon's going round; held: it is in a hand; follow: how fast they go after it (1: as fast as it, at most
	/// 1.2 turns a second); full: the turns after which they are at the wall. True: it has placed them all; false: they float freely.</summary>
	public bool Tick(List<Bit> bits, Circling c, bool held, float wide, float follow, float full, float dt)
	{
		Stopped = false;
		if (dt <= 0f)
		{
			return step != Step.Free;
		}
		time += dt;
		if (bits.Count == 0)
		{
			step = Step.Free;
			phi = rate = 0f;
			return false;
		}
		if (step != Step.Round && held && !c.Still && MathF.Abs(c.Turned) >= Begins)
		{
			if (step == Step.Free)
			{
				phi = 0f;
				rate = Swirl;
				foreach (Bit b in bits)
				{
					b.Homed = true;
					b.HomeX = b.P.x;
					b.HomeY = b.P.y;
					b.HomeYaw = b.Yaw;
				}
			}
			step = Step.Round;
			Lay(bits, wide);
		}
		if (step == Step.Free)
		{
			return false;
		}
		if (step == Step.Round && (!held || c.Still))
		{
			GoBack(bits, wide);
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
				Lay(bits, wide);
			}
			// (as far as the spoon has gone, not by the clock)
			grown = MathF.Min(1f, grown + MathF.Min(MathF.Abs(c.Speed) * dt / MathF.Max(0.5f, full * Tau - Begins), dt / Soonest));
			float g = Ease(grown), most = Fastest * follow;
			rate += (Math.Clamp(c.Speed * MathF.Min(1f, follow), -most, most) - rate) * (1f - MathF.Exp(-dt / 0.15f));
			phi += rate * dt;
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
		float sin = MathF.Sin(phi), cos = MathF.Cos(phi);
		foreach (Bit b in bits)
		{
			if (b.Laid != laid)
			{
				// (put in just now: it waits where it fell)
				continue;
			}
			float x = b.FromX + (b.HomeX - b.FromX) * e, y = b.FromY + (b.HomeY - b.FromY) * e;
			Put(b, x * cos + y * sin, y * cos - x * sin, dt);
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
			phi = rate = 0f;
		}
		return true;
	}

	private static void Put(Bit b, float x, float y, float dt)
	{
		b.V = new Vector2((x - b.P.x) / dt, (y - b.P.y) / dt);
		b.P = new Vector2(x, y);
	}

	// each its place on the ring, in the order in which they are round the middle
	private void Lay(List<Bit> bits, float wide)
	{
		laid++;
		count = bits.Count;
		since = grown = 0f;
		int n = bits.Count;
		var angle = new float[n];
		var half = new float[n];
		var order = new int[n];
		float all = 0f;
		for (int i = 0; i < n; i++)
		{
			order[i] = i;
			Bit b = bits[i];
			b.Laid = laid;
			b.FromR = MathF.Sqrt(b.P.x * b.P.x + b.P.y * b.P.y);
			b.FromA = Wrap((b.FromR > 1e-4f ? MathF.Atan2(b.P.x, b.P.y) : i) - phi);
			b.FromYaw = b.Yaw - phi * 360f / Tau;
			b.ToR = MathF.Max(wide * 0.3f, wide - b.R);
			angle[i] = b.FromA;
			half[i] = MathF.Asin(MathF.Min(0.95f, (b.R + 0.004f) / b.ToR));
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
			bits[order[k]].ToA = angle[k] + Wrap(to[k] + turn - angle[k]);
		}
	}

	private void GoBack(List<Bit> bits, float wide)
	{
		step = Step.Back;
		Stopped = true;
		since = 0f;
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
		if (MathF.Abs(rate) > 0.8f && (phi1 - phi) * MathF.Sign(rate) < 0.35f * MathF.Abs(on))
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

/// <summary>
/// Is the spoon going round, and how far has it? Taken from the way its bowl goes, round the middle of that way itself, so a
/// circle counts wherever in the pot it is and however small. To and fro, poking and arcs back and forth never add up.
/// </summary>
internal sealed class Circling
{
	// slower than this (radians a second) for this long it has stopped; turned back by this much it begins anew
	private const float Slow = 0.35f, Pause = 0.4f, Back = 1.05f;
	private bool on;
	private float smoothX, smoothY, age, midX, midY, x0, y0, large, arc, way, far, quiet = 1f;

	/// <summary>How far round, one way (radians, clockwise from above over 0), since it began.</summary>
	public float Turned { get; private set; }
	/// <summary>How fast now (radians a second).</summary>
	public float Speed { get; private set; }
	/// <summary>1: a circle, 0: a line.</summary>
	public float Roundness => way > 1e-9f ? MathF.Abs(arc) / way : 0f;
	public bool Still => quiet > Pause;

	/// <summary>The count from 0; it may go on.</summary>
	public void Again() => Turned = far = 0f;

	public void Reset()
	{
		on = false;
		Speed = arc = way = 0f;
		quiet = 1f;
		Again();
	}

	/// <summary>dips: the bowl is in the soup, at x, y (metres).</summary>
	public void Tick(bool dips, float x, float y, float dt)
	{
		if (dt <= 0f)
		{
			return;
		}
		float q = 0f;
		if (!dips)
		{
			on = false;
		}
		else if (!on)
		{
			on = true;
			smoothX = x;
			smoothY = y;
			// (at first it is taken to go round the pot's middle)
			midX = midY = 0f;
			age = 0.3f;
			x0 = x;
			y0 = y;
			large = x * x + y * y;
			arc = way = 0f;
		}
		else
		{
			// (the hand's shaking makes a long way of a slow circle)
			float k = 1f - MathF.Exp(-dt / 0.05f);
			x = smoothX += (x - smoothX) * k;
			y = smoothY += (y - smoothY) * k;
			age += dt;
			k = MathF.Max(1f - MathF.Exp(-dt), dt / age);
			midX += (x - midX) * k;
			midY += (y - midY) * k;
			float x1 = x - midX, y1 = y - midY, turn = y0 * x1 - x0 * y1, dx = x1 - x0, dy = y1 - y0;
			float e = 1f - MathF.Exp(-dt / 0.35f);
			large += (x1 * x1 + y1 * y1 - large) * e;
			arc += (turn - arc) * e;
			way += (MathF.Sqrt((x1 * x1 + y1 * y1) * (dx * dx + dy * dy)) - way) * e;
			float round = CloudShape.Smooth(0.62f, 0.8f, Roundness) * CloudShape.Smooth(0.008f, 0.014f, MathF.Sqrt(large));
			q = Math.Clamp(turn / MathF.Max(large, 1e-4f) * round, -0.5f, 0.5f);
			x0 = x1;
			y0 = y1;
		}
		Speed += (q / dt - Speed) * (1f - MathF.Exp(-dt * 14f));
		quiet = MathF.Abs(Speed) > Slow ? 0f : quiet + dt;
		Turned += q;
		if (Turned * far < 0f || MathF.Abs(Turned) > MathF.Abs(far))
		{
			far = Turned;
		}
		if (Still || MathF.Abs(far - Turned) > Back)
		{
			Again();
		}
	}
}

/// <summary>When the spoon has scooped something up, and when that leaves it, as plain numbers (Backpack.Pot.Scoop.cs).</summary>
internal sealed class ScoopRule
{
	public enum Event { None, Catch, Missed, Dipped, Left, Tipped }

	// it scoops when its hollow faces up at least this much (1: straight up; 0.3: the handle leans 17 degrees), and loses it
	// when that is less than Falls for a quarter of a second
	public const float Level = 0.3f;
	private const float Falls = 0.12f;
	private float underAt = float.MinValue, tipped;

	public bool Loaded { get; private set; }
	/// <summary>It has left the pot with it.</summary>
	public bool Away { get; private set; }

	public void Got()
	{
		Loaded = true;
		Away = false;
		tipped = 0f;
	}

	public void Empty()
	{
		Loaded = Away = false;
		underAt = float.MinValue;
	}

	/// <summary>over: the bowl is over the soup; high: over its surface (metres); level: how far its hollow faces up (1: straight);
	/// up, side: how fast it goes (metres a second). Only a real lift takes something: up and out of the soup, not sideways.
	/// Catch comes again each frame until Got.</summary>
	public Event Tick(bool over, float high, float level, float up, float side, bool stirs, float now, float dt)
	{
		if (!Loaded)
		{
			if (stirs)
			{
				underAt = float.MinValue;
				return Event.None;
			}
			if (over && high < -0.005f)
			{
				underAt = now;
				return Event.None;
			}
			if (underAt == float.MinValue)
			{
				return Event.None;
			}
			if (!over || now - underAt > 0.6f || high > 0.12f)
			{
				underAt = float.MinValue;
				return Event.Missed;
			}
			return high > 0.01f && up > 0.1f && side < 0.6f && side < up * 1.5f && level > Level ? Event.Catch : Event.None;
		}
		if (over && high < -0.025f)
		{
			return Event.Dipped;
		}
		tipped = level < Falls ? tipped + dt : 0f;
		if (tipped > 0.25f)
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
