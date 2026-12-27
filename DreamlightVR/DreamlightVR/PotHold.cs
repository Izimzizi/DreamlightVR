using System;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// The held spoon and the pot, as plain numbers (Backpack.Pot.Cook.cs feeds it): real metres from the middle of the soup's surface.
/// In the soup it belongs to the pot: its bowl keeps one depth and goes where the hand would take it, inside the wall and a
/// little behind (thick soup), and its handle runs through the fist. A clear pull up takes it out. Out of the soup it is the
/// hand's, and the pot is solid for it: it gets in only over the rim.
/// </summary>
internal sealed class SpoonHold
{
	public enum Step { Out, Over, Soup }

	// how deep the bowl's hollow is while it stirs; half the bowl's and the handle's width; where the fist can be on the handle
	public const float Deep = 0.035f;
	private const float BowlHalf = 0.026f, RodHalf = 0.008f, GripLow = 0.45f, GripHigh = 0.95f;
	// it comes out when the fist is this much higher than it was stirring, or half of it and quick (metres, metres a second)
	private const float Lift = 0.09f, LiftSoon = 0.055f, LiftSpeed = 0.3f, LiftSlow = 4f, LiftOut = 0.03f, TakeAt = 0.02f;
	// the drawn fist may stay behind the real one this far
	private const float Reach = 0.15f;
	private static readonly float[] marks = { 0f, 0.08f, 0.16f, 0.25f, 0.35f, 0.45f, 0.55f, 0.65f, 0.75f, 0.85f, 0.95f };

	// the pot: inside at the soup and at the rim, outside, the rim over the soup, the floor and the outer bottom under it
	public float Wide = 0.186f, RimWide = 0.197f, OutWide = 0.209f, RimHigh = 0.138f, Floor = -0.27f, Bottom = -0.3f;
	/// <summary>The middle of the handle that far up (0: the tip, 1: the end), and the bowl's hollow, in the spoon's space.</summary>
	public Func<float, Vector3> Line;
	public Vector3 BowlSpot;

	public Step Now { get; private set; }
	public Vector3 Tip { get; private set; }
	public Quaternion Turn { get; private set; }
	public Vector3 Bowl => Tip + Turn * BowlSpot;
	/// <summary>How far the drawn fist is from the real one.</summary>
	public Vector3 Behind { get; private set; }
	/// <summary>How fast the bowl goes through the soup (metres a second).</summary>
	public float Speed { get; private set; }
	/// <summary>For this frame: it went into the soup, it came out; how hard it knocked on the wall (metres a second, 0: not); it is at the wall.</summary>
	public bool Took { get; private set; }
	public bool Gave { get; private set; }
	public float Knock { get; private set; }
	public bool Touches { get; private set; }

	private Vector3 bowl, fistWas, offTip, offBehind, behindWas, shift, tipWas;
	private Quaternion offTurn = Quaternion.identity;
	private float blendAt, blendFor, hop, high, rising, gripUp, farFor, outFor, wallV;
	private bool ready, armed, bySide, fresh;

	/// <summary>Taken: tip and turn as the spoon is drawn now, gripped that far up its handle; it may be in the pot already.</summary>
	public void Take(Vector3 tip, Quaternion turn, float up)
	{
		Tip = tip;
		Turn = turn;
		gripUp = up;
		Vector3 b = Bowl;
		Now = Flat(b) < Wide && b.y < RimHigh ? Step.Over : Step.Out;
		ready = false;
		armed = true;
		bySide = false;
		shift = Behind = behindWas = Vector3.zero;
		Blend(0.1f, 0f);
		Speed = Knock = wallV = 0f;
		Took = Gave = Touches = false;
	}

	/// <summary>fist: where the hand grips; tip, turn: the spoon as it lies in that hand; thick: how far the soup holds it back (0: not).</summary>
	public void Tick(Vector3 fist, Vector3 tip, Quaternion turn, float thick, float dt)
	{
		Took = Gave = false;
		Knock = 0f;
		if (!ready)
		{
			ready = true;
			fresh = true;
			fistWas = fist;
			high = fist.y;
			rising = 0f;
		}
		if (dt > 0f)
		{
			rising += ((fist.y - fistWas.y) / dt - rising) * (1f - MathF.Exp(-dt / 0.05f));
			fistWas = fist;
		}
		Vector3 free = tip + turn * BowlSpot, atTip = tip, was = Bowl;
		Quaternion atTurn = turn;
		if (Now == Step.Soup)
		{
			// (the height it stirs at: down at once, up slowly)
			high = fist.y < high ? fist.y : high + (fist.y - high) * (1f - MathF.Exp(-dt / LiftSlow));
			float up = fist.y - high;
			Anchored(fist, tip, turn, thick, dt, out atTip, out atTurn, out Vector3 drawn, out bool stretched);
			farFor = (drawn - fist).magnitude > Reach ? farFor + dt : 0f;
			if (up > Lift || up > LiftSoon && (rising > LiftSpeed || free.y > 0.09f) || stretched && up > LiftOut)
			{
				Now = Step.Over;
				Gave = true;
				armed = false;
				outFor = 0f;
				Blend(0.16f, 0f);
			}
			else if (farFor > 0.12f)
			{
				// (the hand has gone off to the side: over the rim after it)
				Now = Step.Out;
				Gave = true;
				Blend(0.25f, 0.1f);
			}
			else
			{
				Behind = drawn - fist;
			}
		}
		else if (Now == Step.Over && armed && free.y < TakeAt && Flat(free) < Wide)
		{
			Now = Step.Soup;
			Took = true;
			bowl = free;
			high = fist.y;
			farFor = 0f;
			Blend(0.14f, 0f);
			Anchored(fist, tip, turn, 0f, dt, out atTip, out atTurn, out Vector3 drawn, out _);
			Behind = drawn - fist;
		}
		if (Now != Step.Soup)
		{
			outFor += dt;
			armed |= free.y > 0.06f || outFor > 0.7f;
			Solid(tip, turn, dt, out Vector3 by);
			// (another way round the pot: softly)
			if (!fresh && blendFor <= 0f && (by - shift).magnitude > 0.03f)
			{
				Blend(0.14f, 0f);
			}
			shift = by;
			atTip = tip + by;
			atTurn = turn;
			Behind = by;
		}
		if (blendFor > 0f)
		{
			if (blendAt == 0f)
			{
				offTip = Tip - atTip;
				offBehind = behindWas - Behind;
				offTurn = Quaternion.Inverse(atTurn) * Turn;
			}
			blendAt += dt;
			float t = MathF.Min(1f, blendAt / blendFor), e = 1f - t * t * (3f - 2f * t);
			atTip += offTip * e + new Vector3(0f, hop * 4f * e * (1f - e), 0f);
			atTurn *= Quaternion.Slerp(Quaternion.identity, offTurn, e);
			if (Now != Step.Out)
			{
				// (nor through the wall on its way)
				bool t0 = false;
				atTip += Round(atTip, atTurn, true, ref t0);
			}
			Behind += offBehind * e;
			if (t >= 1f)
			{
				blendFor = 0f;
			}
		}
		Tip = atTip;
		Turn = atTurn;
		behindWas = Behind;
		fresh = false;
		if (dt > 0f)
		{
			Vector3 v = Bowl - was;
			Speed += (MathF.Sqrt(v.x * v.x + v.z * v.z) / dt - Speed) * (1f - MathF.Exp(-dt / 0.05f));
		}
	}

	private void Blend(float time, float over)
	{
		blendFor = time;
		blendAt = 0f;
		hop = over;
	}

	private static float Flat(Vector3 v) => MathF.Sqrt(v.x * v.x + v.z * v.z);

	private Vector3 Mark(float u) => u < 0.35f ? new Vector3(0f, 0f, 0f) + Line(0.35f) * (u / 0.35f) : Line(u);

	private float WideAt(float y) => y <= 0f ? Wide : Wide + (RimWide - Wide) * MathF.Min(1f, y / RimHigh);

	private void Wall(bool at, float outwards)
	{
		if (at && !Touches && outwards > 0.08f)
		{
			Knock = outwards;
		}
		Touches = at;
	}

	// ---- in the soup

	private void Anchored(Vector3 fist, Vector3 tip, Quaternion turn, float thick, float dt, out Vector3 atTip, out Quaternion atTurn, out Vector3 drawn, out bool stretched)
	{
		Vector3 to = tip + turn * BowlSpot;
		float most = Wide - BowlHalf, r = Flat(to), vr = r;
		if (r > most)
		{
			to *= most / r;
		}
		if (dt > 0f)
		{
			float behind = thick * (0.03f + 0.04f * MathF.Min(1.5f, Speed)), k = behind < 1e-3f ? 1f : 1f - MathF.Exp(-dt / behind);
			bowl += (to - bowl) * k;
			wallV += ((vr - lastR) / dt - wallV) * (1f - MathF.Exp(-dt / 0.03f));
			lastR = vr;
			Wall(r > most, wallV);
		}
		Vector3 b = new Vector3(bowl.x, -Deep, bowl.z), f = fist;
		// the fist's place on the handle: it slides along as the hand goes up and down
		float longest = (Line(GripHigh) - BowlSpot).magnitude, d = (f - b).magnitude;
		stretched = d > longest;
		if (stretched)
		{
			// (softly up after it)
			float side = MathF.Sqrt(MathF.Max(0f, longest * longest - (f.x - b.x) * (f.x - b.x) - (f.z - b.z) * (f.z - b.z)));
			b.y = MathF.Min(MathF.Max(b.y, f.y - side), 0.02f);
			stretched = (f - b).magnitude > longest + 0.005f;
			d = longest;
		}
		float lo = GripLow, hi = GripHigh;
		for (int i = 0; i < 12; i++)
		{
			float mid = (lo + hi) * 0.5f;
			if ((Line(mid) - BowlSpot).magnitude < d)
			{
				lo = mid;
			}
			else
			{
				hi = mid;
			}
		}
		gripUp = (lo + hi) * 0.5f;
		Vector3 along = Line(gripUp) - BowlSpot;
		atTip = tip;
		atTurn = turn;
		for (int i = 0; i < 6; i++)
		{
			Vector3 dir = (f - b).normalized;
			if (dir.y < 0.5f)
			{
				// (a hand down at the soup doesn't lay it flat)
				float flat = MathF.Max(1e-4f, Flat(dir));
				dir = new Vector3(dir.x / flat * 0.866f, 0.5f, dir.z / flat * 0.866f);
			}
			atTurn = Quaternion.FromToRotation(turn * along, dir) * turn;
			atTip = b - atTurn * BowlSpot;
			// the handle leans on the rim at most, the tip stays off the wall
			float over = 0f;
			Vector3 at = default;
			Vector3 last = atTip;
			foreach (float u in marks)
			{
				Vector3 p = atTip + atTurn * Mark(u);
				if (u >= 0.35f && p.y > 0f)
				{
					if (p.y > RimHigh)
					{
						p = last + (p - last) * ((RimHigh - last.y) / MathF.Max(1e-4f, p.y - last.y));
					}
					float x = Flat(p) - (WideAt(p.y) - RodHalf);
					if (x > over)
					{
						over = x;
						at = p;
					}
					if (p.y >= RimHigh - 1e-4f)
					{
						break;
					}
				}
				last = p;
			}
			float low = Flat(atTip) - (Wide - 0.012f);
			if (over <= 5e-4f && low <= 5e-4f)
			{
				break;
			}
			if (over > 0f)
			{
				float share = over / MathF.Max(0.05f, at.y - b.y) * (f.y - b.y) * 1.1f, q = MathF.Max(1e-4f, Flat(at));
				f -= new Vector3(at.x / q * share, 0f, at.z / q * share);
			}
			if (low > 0f)
			{
				float q = MathF.Max(1e-4f, Flat(atTip));
				b -= new Vector3(atTip.x / q * low, 0f, atTip.z / q * low);
			}
		}
		drawn = atTip + atTurn * Line(gripUp);
	}

	private float lastR;

	// ---- out of the soup: how far the pot pushes it aside

	private void Solid(Vector3 tip, Quaternion turn, float dt, out Vector3 by)
	{
		by = default;
		Vector3 t0 = tip + turn * Mark(0f), t1 = tip + turn * Mark(0.25f);
		if (Now == Step.Out)
		{
			// in over the rim: from above, over the opening
			if (Tip.y > RimHigh - 0.04f && t0.y < RimHigh + 0.01f && Flat(t0) < RimWide - 0.012f && t1.y > t0.y - 0.02f)
			{
				Now = Step.Over;
			}
		}
		else if (MathF.Min(t0.y, t1.y) > RimHigh + 0.01f)
		{
			Now = Step.Out;
		}
		bool touches = false;
		Vector3 push = Round(tip, turn, Now == Step.Over, ref touches);
		if (Now == Step.Over && push.magnitude > Reach)
		{
			// (the hand is outside, the spoon still in: over the rim after it)
			bool t = false;
			Vector3 other = Round(tip, turn, false, ref t);
			if (other.magnitude < Reach * 0.6f)
			{
				Now = Step.Out;
				push = other;
				Blend(0.25f, 0.1f);
			}
		}
		by = push;
		if (dt > 0f)
		{
			Vector3 v = (tip - tipWas) * (1f / dt);
			tipWas = tip;
			Wall(touches, fresh ? 0f : v.magnitude);
		}
	}

	private Vector3 Round(Vector3 tip, Quaternion turn, bool within, ref bool touches)
	{
		Vector3 by = default;
		for (int i = 0; i < 30; i++)
		{
			if (within && i >= 10)
			{
				// (it lies too flat to fit in there: up)
				by.y += 0.012f;
			}
			float worst = 4e-4f;
			Vector3 push = default, last = default;
			for (int k = 0; k < marks.Length; k++)
			{
				Vector3 p = tip + turn * Mark(marks[k]) + by;
				float half = marks[k] < 0.3f ? BowlHalf : RodHalf;
				if (within)
				{
					Vector3 x = p;
					if (k > 0 && (p.y > RimHigh) != (last.y > RimHigh))
					{
						x = last + (p - last) * ((RimHigh - last.y) / (p.y - last.y));
					}
					if (x.y <= RimHigh + 1e-4f)
					{
						float r = Flat(x), over = r - (WideAt(x.y) - (marks[k] < 0.05f ? 0.012f : half));
						if (over > worst)
						{
							worst = over;
							push = new Vector3(-x.x / r * over, 0f, -x.z / r * over);
						}
						if (Floor + half - x.y > worst)
						{
							worst = Floor + half - x.y;
							push = new Vector3(0f, worst, 0f);
						}
					}
				}
				else
				{
					float r = Flat(p), side = OutWide + half - r, up = RimHigh + half - p.y;
					if (side > 0f && up > 0f && p.y > Bottom)
					{
						bool aside = side < up + (bySide ? 0.03f : -0.03f);
						float x = aside ? side : up;
						if (x > worst)
						{
							worst = x;
							r = MathF.Max(1e-4f, r);
							push = aside ? new Vector3(p.x / r * x, 0f, p.z / r * x) : new Vector3(0f, x, 0f);
						}
					}
				}
				last = p;
			}
			if (push.magnitude < 1e-5f)
			{
				break;
			}
			touches = true;
			if (!within)
			{
				bySide = push.y < 1e-6f;
			}
			by += push;
		}
		return by;
	}
}

/// <summary>The spoon thrown away and on its way back into the pot, as plain numbers: real metres from the soup's middle.</summary>
internal sealed class SpoonFly
{
	private const float Away = 1f, Far = 3f;
	private Vector3 from, speed, spin, turnFrom, way1, way2;
	private Quaternion fromTurn;
	private float time, homeAt = -1f, home;

	public bool On { get; private set; }
	public bool Returns => homeAt >= 0f;
	public Vector3 Tip { get; private set; }
	public Quaternion Turn { get; private set; }

	public void Stop() => On = false;

	private static float Ease(float t) => t <= 0f ? 0f : t >= 1f ? 1f : t * t * (3f - 2f * t);

	/// <summary>v: metres a second; spin: degrees a second round each axis; middle: the spoon's own middle, in its space.</summary>
	public void Throw(Vector3 tip, Quaternion turn, Vector3 v, Vector3 spin, Vector3 middle)
	{
		On = true;
		time = 0f;
		homeAt = -1f;
		Tip = tip;
		Turn = fromTurn = turn;
		turnFrom = middle;
		from = tip + turn * middle;
		speed = v;
		this.spin = spin;
	}

	/// <summary>It has hit something, or has to come back now.</summary>
	public void Turnback()
	{
		if (homeAt < 0f)
		{
			homeAt = time;
			from = Tip;
			fromTurn = Turn;
			// (the longer the farther it is)
			home = MathF.Min(1.7f, 0.8f + 0.25f * from.magnitude);
			way1 = from + speed * 0.12f + new Vector3(0f, 0.25f, 0f);
			way1.y = MathF.Max(way1.y, 0.6f);
		}
	}

	/// <summary>rest: where it stands in the pot. aside: what it keeps clear of (the head, the book), with how far. False: it is home.</summary>
	public bool Tick(Vector3 rest, Quaternion restTurn, (Vector3 At, float R)[] aside, float dt)
	{
		time += dt;
		if (homeAt < 0f)
		{
			Vector3 at = from + speed * time + new Vector3(0f, -4.905f * time * time, 0f);
			float w = spin.magnitude;
			Turn = w > 1f ? Quaternion.AngleAxis(w * time, spin * (1f / w)) * fromTurn : fromTurn;
			Tip = at - Turn * turnFrom;
			// (or it comes down on the pot, or to the ground)
			bool down = speed.y - 9.81f * time < 0f && (at.y < 0.45f && at.x * at.x + at.z * at.z < 0.16f || at.y < -0.7f);
			if (time > Away || down || (at - from).magnitude > Far)
			{
				speed += new Vector3(0f, -9.81f * time, 0f);
				Turnback();
			}
			return true;
		}
		float t = MathF.Min(1f, (time - homeAt) / home), e = t * t * (3f - 2f * t), n = 1f - e;
		// (the last way straight down into the opening)
		way2 = rest + new Vector3(0f, 0.7f, 0f);
		Vector3 p = from * (n * n * n * n) + way1 * (4f * n * n * n * e) + way2 * (6f * n * n * e * e) + (rest + new Vector3(0f, 0.45f, 0f)) * (4f * n * e * e * e) + rest * (e * e * e * e);
		Turn = Quaternion.Slerp(fromTurn, restTurn, MathF.Min(1f, t * 1.6f));
		Vector3 half = Turn * turnFrom;
		// (over the pot's rim)
		float beside = MathF.Sqrt(p.x * p.x + p.z * p.z);
		p.y += MathF.Max(0f, 0.2f - p.y) * Ease((beside - 0.1f) / 0.07f) * Ease((0.45f - beside) / 0.15f) * MathF.Min(1f, e * 5f);
		foreach (var (c, r) in aside)
		{
			Vector3 d = p + half - c;
			float gap = d.magnitude;
			if (gap < r)
			{
				d.y = MathF.Max(d.y, 0f) + 0.02f;
				float k = MathF.Min(1f, n * 6f) * MathF.Min(1f, e * 5f);
				p += d.normalized * ((r - gap) * k);
			}
		}
		Tip = p;
		if (t >= 1f)
		{
			On = false;
		}
		return On;
	}
}

/// <summary>How the soup turns: after the bowl, and on for a little while. Radians, clockwise from above.</summary>
internal sealed class SoupTurn
{
	private float x0, z0;
	private bool on;
	public float Rate { get; private set; }
	public float Angle { get; private set; }

	public void Reset()
	{
		Rate = Angle = 0f;
		on = false;
	}

	/// <summary>x, z: the bowl, metres from the middle; much: 1: as fast as it.</summary>
	public void Tick(bool stirs, float x, float z, float much, float dt)
	{
		if (dt <= 0f)
		{
			return;
		}
		float to = 0f;
		if (stirs && on)
		{
			// (near the middle it moves little of it)
			to = Math.Clamp((z0 * x - x0 * z) / MathF.Max(x * x + z * z, 0.0064f) / dt, -12f, 12f) * much;
		}
		on = stirs;
		x0 = x;
		z0 = z;
		Rate += (to - Rate) * (1f - MathF.Exp(-dt / 0.4f));
		if (!stirs && MathF.Abs(Rate) < 0.12f)
		{
			Rate = 0f;
		}
		Angle = (Angle + Rate * dt) % (2f * MathF.PI);
	}
}
