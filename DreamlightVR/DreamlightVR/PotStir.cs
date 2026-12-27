using System;
using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// What floats in the pot while the spoon goes round (Circling), as plain numbers (Backpack.Pot.Float.cs feeds it): it drifts to
/// the middle, carried round a little, and goes under there one after the other; stopped early, it comes up and drifts back to
/// where it was. Metres from the soup's middle; angles as a compass has them (x = sin, y = cos).
/// </summary>
internal sealed class PotStir
{
	/// <summary>One thing floating.</summary>
	public class Bit
	{
		public Vector2 P, V;
		public float Yaw, R;
		/// <summary>0: it floats, 1: wholly under.</summary>
		public float Sink;
		/// <summary>As drawn: 0: it shows, 1: the soup is over it.</summary>
		public float Hid;
		// where it was before the stirring
		internal bool Homed;
		internal float HomeX, HomeY, HomeYaw;
		// where the way in, or back, began (turned with the soup), and which one it is to go under
		internal float FromX, FromY, FromYaw, FromSink;
		internal int Laid, Order;
	}

	private const float Tau = 2f * MathF.PI;
	// from this much of a turn on they move; they go round by this part of what the spoon does, at a follow of 1
	private const float Begins = 0.42f * Tau, Carried = 0.15f;
	// the last is under at this part of the way to the cook
	private const float Under = 0.93f;

	private enum Step { Free, Round, Back }

	private Step step;
	private float phi, rate, since, done, lasts, phi0, phi1, rate0;
	private bool rise;
	private int laid, count;

	public bool Round => step == Step.Round;
	public bool Free => step == Step.Free;
	public float Rate => rate;
	/// <summary>True for the one frame in which the stirring has stopped early.</summary>
	public bool Stopped { get; private set; }

	public void Reset()
	{
		step = Step.Free;
		phi = rate = since = done = 0f;
		Stopped = rise = false;
	}

	/// <summary>No cook came of it: they come up again.</summary>
	public void Rise() => rise = step == Step.Round;

	private static float Wrap(float a) => a - Tau * MathF.Round(a / Tau);
	private static float Ease(float t) => t <= 0f ? 0f : t >= 1f ? 1f : t * t * (3f - 2f * t);

	/// <summary>c: the spoon's going round; held: it is in a hand; follow: how much they are carried round; middle: the turns after
	/// which they are in the middle; cook: those after which it cooks. True: it has placed them all; false: they float freely.</summary>
	public bool Tick(List<Bit> bits, Circling c, bool held, float wide, float follow, float middle, float cook, float dt)
	{
		Stopped = false;
		if (dt <= 0f)
		{
			return step != Step.Free;
		}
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
				rate = 0f;
				foreach (Bit b in bits)
				{
					b.Homed = true;
					b.HomeX = b.P.x;
					b.HomeY = b.P.y;
					b.HomeYaw = b.Yaw;
				}
			}
			step = Step.Round;
			done = MathF.Abs(c.Turned);
			rise = false;
			Lay(bits);
		}
		if (step == Step.Free)
		{
			return false;
		}
		if (step == Step.Round && (!held || c.Still || rise))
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
				Lay(bits);
			}
			// (as far as the spoon has gone, not by the clock)
			done += (MathF.Abs(c.Turned) - done) * (1f - MathF.Exp(-dt / 0.06f));
			cook = MathF.Max(cook * Tau * Under, Begins + 0.3f * Tau);
			middle = Math.Clamp(middle * Tau, Begins + 0.1f * Tau, Begins + (cook - Begins) * 0.7f);
			float x = Math.Clamp((done - Begins) / (middle - Begins), 0f, 1f), g = 1f - (1f - x) * (1f - x) * (1f - x);
			rate += (Math.Clamp(c.Speed, -1.5f * Tau, 1.5f * Tau) * Carried * follow - rate) * (1f - MathF.Exp(-dt / 0.3f));
			phi += rate * dt;
			// one after the other, each while the next begins
			float first = Begins + (middle - Begins) * 0.75f, each = (cook - first) / (0.6f * (count - 1) + 1f), k = 1f - MathF.Exp(-dt * 9f);
			float sin1 = MathF.Sin(phi), cos1 = MathF.Cos(phi);
			foreach (Bit b in bits)
			{
				float sink = Ease((done - first - 0.6f * each * b.Order) / each);
				b.Sink += (sink - b.Sink) * (1f - MathF.Exp(-dt * 10f));
				float fx = b.FromX * (1f - g), fy = b.FromY * (1f - g);
				b.V = b.P;
				b.P.x += (fx * cos1 + fy * sin1 - b.P.x) * k;
				b.P.y += (fy * cos1 - fx * sin1 - b.P.y) * k;
				b.Yaw += rate * dt * 360f / Tau;
			}
			Part(bits, wide);
			foreach (Bit b in bits)
			{
				float vx = (b.P.x - b.V.x) / dt, vy = (b.P.y - b.V.y) / dt, much = MathF.Sqrt(vx * vx + vy * vy) / 0.45f;
				if (much > 1f)
				{
					// (nothing darts aside)
					b.P.x = b.V.x + vx / much * dt;
					b.P.y = b.V.y + vy / much * dt;
				}
				b.V = new Vector2(vx / MathF.Max(1f, much), vy / MathF.Max(1f, much));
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
			// (up once they are apart)
			b.Sink = b.FromSink * (1f - Ease((t - 0.15f) / 0.85f));
		}
		if (t >= 1f)
		{
			foreach (Bit b in bits)
			{
				b.V = Vector2.zero;
				b.Homed = false;
				b.Sink = 0f;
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

	// beside each other as long as both show, and inside the wall
	private static void Part(List<Bit> bits, float wide)
	{
		for (int n = 0; n < 8; n++)
		{
			for (int i = 0; i < bits.Count; i++)
			{
				Bit a = bits[i];
				for (int k = i + 1; k < bits.Count; k++)
				{
					Bit b = bits[k];
					float room = (a.R + b.R) * (1f - Ease(MathF.Max(a.Hid, b.Hid))), x = a.P.x - b.P.x, y = a.P.y - b.P.y, d = MathF.Sqrt(x * x + y * y);
					if (d >= room)
					{
						continue;
					}
					if (d < 1e-4f)
					{
						x = MathF.Sin(i + 1f);
						y = MathF.Cos(i + 1f);
						d = 1f;
						room = 0.002f + d;
					}
					// (one that goes under makes way for one that shows)
					float by = (room - d) / d, part = Math.Clamp(0.5f + 0.5f * (a.Sink - b.Sink), 0f, 1f);
					a.P.x += x * by * part;
					a.P.y += y * by * part;
					b.P.x -= x * by * (1f - part);
					b.P.y -= y * by * (1f - part);
				}
				float r = MathF.Sqrt(a.P.x * a.P.x + a.P.y * a.P.y), most = MathF.Max(0f, wide - a.R);
				if (r > most)
				{
					a.P.x *= most / r;
					a.P.y *= most / r;
				}
			}
		}
	}

	// from here on to the middle; the nearest to it goes under first
	private void Lay(List<Bit> bits)
	{
		laid++;
		count = bits.Count;
		float s = MathF.Sin(phi), c = MathF.Cos(phi);
		foreach (Bit b in bits)
		{
			b.Laid = laid;
			b.FromX = b.P.x * c - b.P.y * s;
			b.FromY = b.P.y * c + b.P.x * s;
			b.Order = 0;
			foreach (Bit o in bits)
			{
				float d = o.P.x * o.P.x + o.P.y * o.P.y - b.P.x * b.P.x - b.P.y * b.P.y;
				b.Order += o != b && (d < 0f || d == 0f && bits.IndexOf(o) < bits.IndexOf(b)) ? 1 : 0;
			}
		}
	}

	private void GoBack(List<Bit> bits, float wide)
	{
		step = Step.Back;
		Stopped = true;
		rise = false;
		since = 0f;
		laid++;
		float s = MathF.Sin(phi), c = MathF.Cos(phi);
		foreach (Bit b in bits)
		{
			b.Laid = laid;
			b.FromX = b.P.x * c - b.P.y * s;
			b.FromY = b.P.y * c + b.P.x * s;
			b.FromYaw = b.Yaw - phi * 360f / Tau;
			b.FromSink = b.Sink;
			if (!b.Homed)
			{
				FreePlace(b, bits, wide);
			}
		}
		// (the short way round to the turn on which each is at its place again)
		phi0 = phi;
		rate0 = rate;
		phi1 = Tau * MathF.Round(phi / Tau);
		lasts = 1.25f;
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
