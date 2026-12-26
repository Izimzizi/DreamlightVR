using System;
using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// One big soft cloud for something to float on, as plain numbers (Backpack.Pot.Clouds.cs draws it): a fixed set of soft puffs
/// that are there as long as the cloud is and drift by slow sums of sines, so nothing in it ever appears, vanishes or jumps.
/// Its space is the thing's: metres, x to the right, y up from the underside of the thing, z away from you.
/// </summary>
internal sealed class CloudShape
{
	public struct Puff
	{
		// where it rests, and where that is going to be (it glides there)
		public float X, Y, Z, ToX, ToY, ToZ;
		public float Size, Shade, Alpha, P1, P2, P3, W1, W2, Lean;
		public int Tile;
		public bool Flip;
	}

	/// <summary>What it is made for.</summary>
	public struct Plan
	{
		// the thing's outline (real metres), how far up its sides the cloud goes, its lean (radians, up away from you), how much
		// lower the cloud is in front
		public float Wide, Deep, Lift, Lean, Front;
		// 0 to 2: how far out and how thick
		public float Much;
		// how much larger its parts are than the least (1), and so how few
		public float Part;
		public int Seed;
		// the pot's axis
		public bool HasPot;
		public float PotX, PotZ;
		// a box standing on the underside, open above: half as wide and deep, how high, its boards (height 0: none). None of the
		// cloud shows inside it. Else the thing is flat, and none of the cloud comes up through its underside's plane
		public Vector3 Box;
		public float Board;

		public bool Near(Plan o)
		{
			return Seed == o.Seed && HasPot == o.HasPot
				&& Close(Wide, o.Wide, 0.004f) && Close(Deep, o.Deep, 0.004f) && Close(Lift, o.Lift, 0.004f) && Close(Lean, o.Lean, 0.01f) && Close(Much, o.Much, 0.001f) && Close(Part, o.Part, 0.001f)
				&& Close(PotX, o.PotX, 0.03f) && Close(PotZ, o.PotZ, 0.03f);
		}

		private static bool Close(float a, float b, float by) => MathF.Abs(a - b) <= by;
	}

	public const int Tile = 256, Side = 2 * Tile;
	private const float Tau = 2f * MathF.PI, Grown = 1.32f, Apart = 0.04f, Seen = 0.93f;

	public readonly Puff[] Puffs;
	// back to front, and how far each is
	public readonly int[] Order;
	private readonly float[] far;
	private bool sorted;

	private static float Mix(float a, float b, float t) => a + (b - a) * t;
	private static float Sat(float x) => x < 0f ? 0f : x > 1f ? 1f : x;
	public static float Smooth(float a, float b, float x)
	{
		x = Sat((x - a) / (b - a));
		return x * x * (3f - 2f * x);
	}

	private sealed class Rng
	{
		private uint s;
		public Rng(int seed) => s = (uint)seed;
		public float Next()
		{
			unchecked
			{
				s += 0x6D2B79F5u;
				uint t = (s ^ (s >> 15)) * (s | 1u);
				t ^= t + (t ^ (t >> 7)) * (t | 61u);
				return (t ^ (t >> 14)) / 4294967296f;
			}
		}
	}

	// ---- the puffs

	public CloudShape(Plan o)
	{
		var all = new List<Puff>(128);
		var r = new Rng(o.Seed);
		float a = o.Wide * 0.5f, b = o.Deep * 0.5f, much = o.Much, large = MathF.Sqrt(much);
		// (z toward you in here, turned round at the end)
		float part = Math.Clamp(o.Part, 1f, 3f);
		int Fewer(int n, float g) => Math.Max(5, (int)MathF.Round(n / MathF.Pow(g, 1.5f)));
		void Add(float x, float y, float z, float size, float shade, float alpha, int tile = -1)
		{
			var p = new Puff { X = x, Y = y, Z = z, Size = size * large, Shade = shade, Alpha = alpha };
			p.Tile = tile >= 0 ? tile : Math.Min(2, (int)(r.Next() * 3f));
			p.Flip = r.Next() < 0.5f;
			p.P1 = r.Next() * Tau;
			p.P2 = r.Next() * Tau;
			p.P3 = r.Next() * Tau;
			p.W1 = Tau / (9f + r.Next() * 7f);
			p.W2 = Tau / (8f + r.Next() * 6f);
			p.Lean = (r.Next() - 0.5f) * 0.5f;
			all.Add(p);
		}
		// g: how much larger its parts are; they go in and down by what they grew, so the whole keeps its outline
		void Ring(float g, int n, float ea, float eb, float y0, float y1, float s0, float s1, float shade, float alpha, int tile = -1)
		{
			float more = (s0 + s1) * 0.5f * (g - 1f);
			n = Fewer(n, g);
			y1 -= 0.62f * more;
			y0 = MathF.Min(y0 + 0.18f * more, y1);
			for (int i = 0; i < n; i++)
			{
				float t = (i + r.Next() * 0.6f) / n * Tau, c = MathF.Cos(t), s = MathF.Sin(t);
				float k = MathF.Pow(MathF.Pow(MathF.Abs(c), 3f) + MathF.Pow(MathF.Abs(s), 3f), -1f / 3f);
				float y = Mix(y0, y1, r.Next()), inward = 0.62f * more * large;
				Add(c * k * MathF.Max(a * 0.3f, a + ea * much - inward), y < 0f ? y * much : y, s * k * MathF.Max(b * 0.3f, b + eb * much - inward), Mix(s0, s1, r.Next()) * g, shade, alpha, tile);
			}
		}
		float under = MathF.Pow(part, 0.45f), rim = 1f + (part - 1f) * 0.6f;
		for (int i = Fewer(16, part); i > 0; i--)
		{
			float t = r.Next() * Tau, q = MathF.Sqrt(r.Next());
			Add(MathF.Cos(t) * q * a * 0.85f / under, (-0.11f - 0.08f * (1f - q) - r.Next() * 0.03f) * much, MathF.Sin(t) * q * b * 0.85f / under, (0.19f + r.Next() * 0.05f) * under, 0.22f + r.Next() * 0.12f, 1f);
		}
		Ring(part, 16, 0.03f, 0.03f, -0.12f, -0.07f, 0.16f, 0.20f, 0.38f, 1f);
		Ring(part, 24, 0.08f, 0.08f, -0.06f, -0.01f, 0.13f, 0.17f, 0.66f, 1f);
		Ring(rim, 30, 0.085f, 0.085f, o.Lift * 0.2f, o.Lift * 0.6f, 0.085f, 0.125f, 0.97f, 1f);
		Ring(part, 18, 0.16f, 0.14f, -0.09f, 0.01f, 0.08f, 0.12f, 0.82f, 0.75f);
		Ring(part, 16, 0.15f, 0.13f, -0.12f, 0.02f, 0.17f, 0.24f, 0.80f, 0.42f, 3);
		Puffs = all.ToArray();
		for (int i = 0; i < Puffs.Length; i++)
		{
			ref Puff p = ref Puffs[i];
			p.Y -= p.Z * MathF.Tan(MathF.Min(o.Lean, 1.05f)) * 0.9f;
			if (o.Box.y > 0f)
			{
				// (else it would stand up through the bottom of the box)
				float x = MathF.Max(0f, MathF.Abs(p.X) - a), z = MathF.Max(0f, MathF.Abs(p.Z) - b), need = 0.8f * p.Size - 1.1f * MathF.Sqrt(x * x + z * z);
				if (need > 0f)
				{
					p.Y = MathF.Min(p.Y, o.Lift * 0.62f - need);
				}
			}
			if (p.Z > b * 0.3f)
			{
				p.Y -= o.Front * Smooth(b * 0.3f, b, p.Z);
			}
			p.Z = -p.Z;
			for (int k = 0; k < 4; k++)
			{
				PotFree(ref p, o);
				Below(ref p, o);
			}
			p.ToX = p.X;
			p.ToY = p.Y;
			p.ToZ = p.Z;
		}
		Order = new int[Puffs.Length];
		far = new float[Puffs.Length];
		for (int i = 0; i < Order.Length; i++)
		{
			Order[i] = i;
		}
	}

	// the pot stays free: straight away from it
	private static void PotFree(ref Puff p, in Plan o)
	{
		if (!o.HasPot)
		{
			return;
		}
		float x = p.X - o.PotX, z = p.Z - o.PotZ, d = MathF.Sqrt(x * x + z * z), least = 0.26f + 1.1f * p.Size;
		if (d < least && d > 1e-4f)
		{
			p.X = o.PotX + x / d * least;
			p.Z = o.PotZ + z / d * least;
		}
	}

	// Seen from wherever: a puff is a flat picture turned to the eye, so it is taken as a ball. Wholly under the thing's plane
	// it is never before what lies on it; wholly under the box's rim it is never before the box's opening
	private static void Below(ref Puff p, in Plan o)
	{
		float ball = p.Size * Grown * Seen + 0.008f;
		if (o.Box.y > 0f)
		{
			p.Y = MathF.Min(p.Y, o.Box.y - ball);
			return;
		}
		float s = MathF.Sin(o.Lean), c = MathF.Cos(o.Lean), over = p.Y * c - p.Z * s + ball;
		if (over > 0f)
		{
			p.Y -= over * c;
			p.Z += over * s;
		}
	}

	/// <summary>The same cloud made anew (another size, your eyes elsewhere): its puffs glide to their new places.</summary>
	public void From(CloudShape old)
	{
		if (old == null || old.Puffs.Length != Puffs.Length)
		{
			return;
		}
		for (int i = 0; i < Puffs.Length; i++)
		{
			Puffs[i].X = old.Puffs[i].X;
			Puffs[i].Y = old.Puffs[i].Y;
			Puffs[i].Z = old.Puffs[i].Z;
			Order[i] = old.Order[i];
		}
		sorted = old.sorted;
	}

	// ---- each frame

	/// <summary>The puffs' order for this eye, back to front; two change places only once they are clearly apart, so nothing
	/// flickers while your head sways. True: it changed.</summary>
	public bool Sort(float ex, float ey, float ez)
	{
		for (int i = 0; i < Puffs.Length; i++)
		{
			ref Puff p = ref Puffs[i];
			float x = p.X - ex, y = p.Y - ey, z = p.Z - ez;
			far[i] = MathF.Sqrt(x * x + y * y + z * z);
		}
		float gap = sorted ? Apart : 0f;
		bool moved = !sorted;
		sorted = true;
		for (int i = 1; i < Order.Length; i++)
		{
			int me = Order[i], j = i;
			float d = far[me] - gap;
			while (j > 0 && far[Order[j - 1]] < d)
			{
				Order[j] = Order[j - 1];
				j--;
			}
			moved |= j != i;
			Order[j] = me;
		}
		return moved;
	}

	/// <summary>The puffs' corners (four each, by puff) at a time, turned to the eye's place (never by the head's turn), `grown`
	/// 0 to 1 out of (0, midY, 0). near: each one's fading right before the eye; true when one of those changed.</summary>
	public unsafe bool Corners(float* v, float[] near, float time, float dt, float ex, float ey, float ez, float midY, float grown)
	{
		float glide = 1f - MathF.Exp(-dt * 4f);
		bool faded = false;
		for (int i = 0; i < Puffs.Length; i++, v += 12)
		{
			ref Puff p = ref Puffs[i];
			p.X += (p.ToX - p.X) * glide;
			p.Y += (p.ToY - p.Y) * glide;
			p.Z += (p.ToZ - p.Z) * glide;
			float k = 0.011f + 0.05f * p.Size, slow = time * p.W1, slow2 = time * p.W2;
			float x = (p.X + MathF.Sin(slow + p.P1) * k) * grown;
			float y = midY + (p.Y + MathF.Sin(slow2 + p.P2) * k * 0.7f - midY) * grown;
			float z = (p.Z + MathF.Cos(slow + p.P3) * k) * grown;
			float size = p.Size * Grown * (1f + 0.055f * MathF.Sin(slow2 * 0.8f + p.P3)) * grown;
			float roll = p.Lean + 0.10f * MathF.Sin(slow * 0.7f + p.P2);
			float tx = ex - x, ty = ey - y, tz = ez - z, d = MathF.Max(1e-4f, MathF.Sqrt(tx * tx + ty * ty + tz * tz));
			tx /= d;
			ty /= d;
			tz /= d;
			// right = up x to the eye, up = to the eye x right
			float rl = MathF.Sqrt(tx * tx + tz * tz), rx = rl > 1e-4f ? tz / rl : 1f, rz = rl > 1e-4f ? -tx / rl : 0f;
			float ux = ty * rz, uy = tz * rx - tx * rz, uz = -ty * rx;
			float c = MathF.Cos(roll) * size, s = MathF.Sin(roll) * size;
			float ax = rx * c + ux * s, ay = uy * s, az = rz * c + uz * s;
			float bx = ux * c - rx * s, by = uy * c, bz = uz * c - rz * s;
			v[0] = x - ax - bx; v[1] = y - ay - by; v[2] = z - az - bz;
			v[3] = x + ax - bx; v[4] = y + ay - by; v[5] = z + az - bz;
			v[6] = x + ax + bx; v[7] = y + ay + by; v[8] = z + az + bz;
			v[9] = x - ax + bx; v[10] = y - ay + by; v[11] = z - az + bz;
			float n = Smooth(0.12f, 0.32f, d);
			faded |= n != near[i];
			near[i] = n;
		}
		return faded;
	}

	// ---- what is drawn of them: all but what is inside the box

	/// <summary>Room for this many corners and three times as many triangle corners (Draw).</summary>
	public int Room(in Plan o) => Puffs.Length * (o.Box.y > 0f ? 24 : 4);

	private readonly float[] poly = new float[16 * 5], inner = new float[16 * 5], outer = new float[16 * 5];

	/// <summary>The puffs back to front out of their corners (four each, by puff): places v, picture uv and colour c for up to `room`
	/// corners, tri for three times as many. What is inside the box is cut away along the middle of its boards. Returns how many
	/// corners are used; the rest of tri draws nothing.</summary>
	public unsafe int Draw(float* corners, Color[] tint, float[] near, in Plan o, float* v, float* uv, Color* c, int* tri, int room)
	{
		int used = 0, tris = 0, most = room * 3;
		float bx = o.Box.x - o.Board * 0.5f, bz = o.Box.z - o.Board * 0.5f, by = o.Board * 0.5f;
		void Give(float[] from, int n, Color col)
		{
			if (n < 3 || used + n > room || tris + (n - 2) * 3 > most)
			{
				return;
			}
			for (int k = 0; k < n; k++)
			{
				int at = (used + k) * 3, to = (used + k) * 2;
				v[at] = from[k * 5];
				v[at + 1] = from[k * 5 + 1];
				v[at + 2] = from[k * 5 + 2];
				uv[to] = from[k * 5 + 3];
				uv[to + 1] = from[k * 5 + 4];
				c[used + k] = col;
			}
			for (int k = 2; k < n; k++)
			{
				tri[tris++] = used;
				tri[tris++] = used + k - 1;
				tri[tris++] = used + k;
			}
			used += n;
		}
		foreach (int i in Order)
		{
			Color col = tint[i];
			col.a *= near[i];
			Where(Puffs[i], out float u0, out float u1, out float v0, out float v1);
			float loX = float.MaxValue, loZ = float.MaxValue, hiX = float.MinValue, hiY = float.MinValue, hiZ = float.MinValue;
			for (int k = 0; k < 4; k++)
			{
				float x = corners[i * 12 + k * 3], y = corners[i * 12 + k * 3 + 1], z = corners[i * 12 + k * 3 + 2];
				poly[k * 5] = x;
				poly[k * 5 + 1] = y;
				poly[k * 5 + 2] = z;
				poly[k * 5 + 3] = k == 0 || k == 3 ? u0 : u1;
				poly[k * 5 + 4] = k < 2 ? v0 : v1;
				loX = MathF.Min(loX, x);
				loZ = MathF.Min(loZ, z);
				hiX = MathF.Max(hiX, x);
				hiY = MathF.Max(hiY, y);
				hiZ = MathF.Max(hiZ, z);
			}
			if (o.Box.y <= 0f || loX >= bx || hiX <= -bx || loZ >= bz || hiZ <= -bz || hiY <= by)
			{
				Give(poly, 4, col);
				continue;
			}
			int left = 4;
			for (int side = 0; side < 5 && left >= 3; side++)
			{
				// (how far outside of this side)
				float Off(int k) => side == 0 ? poly[k * 5] - bx : side == 1 ? -poly[k * 5] - bx : side == 2 ? poly[k * 5 + 2] - bz : side == 3 ? -poly[k * 5 + 2] - bz : by - poly[k * 5 + 1];
				int ins = 0, outs = 0;
				for (int k = 0; k < left; k++)
				{
					int next = (k + 1) % left;
					float a = Off(k), b = Off(next);
					Array.Copy(poly, k * 5, a > 0f ? outer : inner, (a > 0f ? outs++ : ins++) * 5, 5);
					if (a > 0f == b > 0f)
					{
						continue;
					}
					float t = a / (a - b);
					for (int q = 0; q < 5; q++)
					{
						inner[ins * 5 + q] = outer[outs * 5 + q] = Mix(poly[k * 5 + q], poly[next * 5 + q], t);
					}
					ins++;
					outs++;
				}
				Give(outer, outs, col);
				Array.Copy(inner, poly, ins * 5);
				left = ins;
			}
		}
		while (tris < most)
		{
			tri[tris++] = 0;
		}
		return used;
	}

	/// <summary>A puff's corners in the picture: left, right, bottom, top.</summary>
	public static void Where(in Puff p, out float u0, out float u1, out float v0, out float v1)
	{
		const float half = 0.5f / Side;
		u0 = (p.Tile & 1) * 0.5f + half;
		u1 = u0 + 0.5f - 2f * half;
		v0 = (p.Tile >> 1) * 0.5f + half;
		v1 = v0 + 0.5f - 2f * half;
		if (p.Flip)
		{
			(u0, u1) = (u1, u0);
		}
	}

	private static readonly float[,] Hue = { { 250f, 180f, 248f }, { 203f, 174f, 251f }, { 170f, 178f, 250f } };

	/// <summary>A puff's colour (linear) by where it rests: soft patches of the tool wheel cloud's pink, violet and blue.</summary>
	public static Color Tint(Puff p)
	{
		float x = p.ToX, y = p.ToY, z = -p.ToZ;
		float n = 0.5f + 0.30f * MathF.Sin(x * 7.3f + z * 4.1f + 1.3f) + 0.22f * MathF.Sin(z * 8.7f - x * 3.2f + y * 6f + 0.4f) + (p.P1 / Tau - 0.5f) * 0.28f;
		float h = Sat(n) * 2f;
		int i = h < 1f ? 0 : 1;
		float One(int c, float dark, float light) => Linear(Sat(Mix(Hue[i, c], Hue[i + 1, c], h - i) / 255f * Mix(dark, light, p.Shade)));
		return new Color(One(0, 0.52f, 1.06f), One(1, 0.50f, 1.06f), One(2, 0.70f, 1.03f), p.Alpha);
	}

	public static float Linear(float s) => s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);

	// ---- the picture: three puffs and a haze, 2 x 2, bottom row first; light and shade only

	private static readonly float[] Light = { 255f, 255f, 255f }, Mid = { 214f, 202f, 240f }, Dark = { 140f, 124f, 198f };

	/// <summary>rgba bytes, straight alpha.</summary>
	public static byte[] Picture()
	{
		var px = new byte[Side * Side * 4];
		PuffPicture(px, 0, 101);
		PuffPicture(px, 1, 108);
		PuffPicture(px, 2, 115);
		for (int j = 0; j < Tile; j++)
		{
			for (int i = 0; i < Tile; i++)
			{
				float u = (i + 0.5f) / Tile * 2f - 1f, v = (j + 0.5f) / Tile * 2f - 1f;
				Put(px, 3, i, j, 1.5f + 0.22f * v, MathF.Pow(1f - Smooth(0f, 1f, MathF.Sqrt(u * u + v * v)), 1.4f));
			}
		}
		return px;
	}

	// light: 0 dark, 1 middle, 2 light
	private static void Put(byte[] px, int tile, int i, int j, float light, float alpha)
	{
		int at = (((tile >> 1) * Tile + j) * Side + (tile & 1) * Tile + i) * 4;
		for (int c = 0; c < 3; c++)
		{
			px[at + c] = (byte)(light < 1f ? Mix(Dark[c], Mid[c], light) : Mix(Mid[c], Light[c], light - 1f));
		}
		px[at + 3] = (byte)(Sat(alpha) * 255f + 0.5f);
	}

	private static void PuffPicture(byte[] px, int tile, int seed)
	{
		var r = new Rng(seed);
		var balls = new List<(float X, float Y, float R)> { (0f, 0f, 0.52f) };
		for (int i = 0; i < 11; i++)
		{
			float a = i / 11f * Tau + r.Next() * 0.5f, d = 0.30f + r.Next() * 0.13f, q = 0.20f + r.Next() * 0.12f;
			balls.Add((MathF.Cos(a) * d, MathF.Sin(a) * d * 0.92f, q));
		}
		for (int i = 0; i < 9; i++)
		{
			float a = r.Next() * Tau, d = r.Next() * 0.3f;
			balls.Add((MathF.Cos(a) * d, MathF.Sin(a) * d, 0.16f + r.Next() * 0.12f));
		}
		var high = new float[Tile * Tile];
		var alpha = new float[Tile * Tile];
		for (int j = 0; j < Tile; j++)
		{
			for (int i = 0; i < Tile; i++)
			{
				float u = (i + 0.5f) / Tile * 2f - 1f, v = (j + 0.5f) / Tile * 2f - 1f, hh = 0f, dens = 0f;
				foreach (var (bx, by, br) in balls)
				{
					float d2 = (u - bx) * (u - bx) + (v - by) * (v - by), k = br * br;
					if (d2 < k)
					{
						float z = MathF.Sqrt(k - d2);
						hh = hh > z ? hh + 0.25f * z * MathF.Exp(-(hh - z) * 9f) : z + 0.25f * hh * MathF.Exp(-(z - hh) * 9f);
					}
					dens += MathF.Exp(-d2 / (k * 0.62f));
				}
				high[j * Tile + i] = hh;
				alpha[j * Tile + i] = Smooth(0.10f, 2.1f, dens) * (1f - Smooth(0.40f, 0.99f, MathF.Sqrt(u * u + v * v)));
			}
		}
		var other = new float[Tile * Tile];
		for (int n = 0; n < 3; n++)
		{
			Blur(high, other, 1, Tile);
			Blur(other, high, Tile, 1);
		}
		float H(int i, int j) => high[Math.Clamp(j, 0, Tile - 1) * Tile + Math.Clamp(i, 0, Tile - 1)];
		for (int j = 0; j < Tile; j++)
		{
			for (int i = 0; i < Tile; i++)
			{
				float gx = (H(i + 1, j) - H(i - 1, j)) * Tile * 0.25f, gy = (H(i, j + 1) - H(i, j - 1)) * Tile * 0.25f, l = 1f / MathF.Sqrt(gx * gx + gy * gy + 1f);
				float v = (j + 0.5f) / Tile * 2f - 1f;
				float light = Sat(0.60f - 0.25f * gy * l + 0.06f * l + 0.04f * gx * l + 0.16f * v);
				Put(px, tile, i, j, Smooth(0f, 0.5f, light) + Smooth(0.5f, 1f, light), alpha[j * Tile + i]);
			}
		}
	}

	// a running average along one direction
	private static void Blur(float[] from, float[] to, int step, int line)
	{
		const int half = 10;
		for (int j = 0; j < Tile; j++)
		{
			float sum = 0f;
			int start = j * line;
			float At(int i) => from[start + Math.Clamp(i, 0, Tile - 1) * step];
			for (int i = -half; i <= half; i++)
			{
				sum += At(i);
			}
			for (int i = 0; i < Tile; i++)
			{
				to[start + i * step] = sum / (2 * half + 1);
				sum += At(i + half + 1) - At(i - half);
			}
		}
	}
}
