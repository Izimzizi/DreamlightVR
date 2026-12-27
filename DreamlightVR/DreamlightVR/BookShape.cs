using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

// The cook book's shape: plain geometry, no game in it (so it can be drawn and looked at outside the game).
//
// Its space: lying open and flat, x to the right, y up out of the pages, z to the pages' top, metres; the spine at x = 0.
// A page is a line from the spine to its outer edge, bent only across the book: points at even steps along the paper,
// so nothing stretches when it turns.
internal static class BookShape
{
	public const float W = 0.223f, H = 0.284f, Rim = 0.006f, Board = 0.004f, Corner = 0.012f, Gutter = Board + 0.003f;
	/// <summary>The open book from cover edge to cover edge.</summary>
	public const float Wide = 2f * (W + Rim), High = H + 2f * Rim;
	/// <summary>The paper on both sides together, and the least on one.</summary>
	public const float Paper = 0.022f, Least = 0.005f;
	public const int Steps = 28;

	internal sealed class Shape
	{
		public readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
		public readonly List<Vector2> UV = new List<Vector2>();
		public readonly List<int> T = new List<int>();

		// corners clockwise as seen from the side n points to
		public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
		{
			int i = V.Count;
			V.AddRange(new[] { a, b, c, d });
			N.AddRange(new[] { n, n, n, n });
			UV.AddRange(new[] { ua, ub, uc, ud });
			T.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
		}

		public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n) => Quad(a, b, c, d, n, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f));

		public void Box(Vector3 lo, Vector3 hi)
		{
			Quad(new Vector3(lo.x, hi.y, lo.z), new Vector3(lo.x, hi.y, hi.z), new Vector3(hi.x, hi.y, hi.z), new Vector3(hi.x, hi.y, lo.z), new Vector3(0f, 1f, 0f));
			Quad(new Vector3(lo.x, lo.y, hi.z), new Vector3(lo.x, lo.y, lo.z), new Vector3(hi.x, lo.y, lo.z), new Vector3(hi.x, lo.y, hi.z), new Vector3(0f, -1f, 0f));
			Quad(new Vector3(lo.x, lo.y, lo.z), new Vector3(lo.x, hi.y, lo.z), new Vector3(hi.x, hi.y, lo.z), new Vector3(hi.x, lo.y, lo.z), new Vector3(0f, 0f, -1f));
			Quad(new Vector3(hi.x, lo.y, hi.z), new Vector3(hi.x, hi.y, hi.z), new Vector3(lo.x, hi.y, hi.z), new Vector3(lo.x, lo.y, hi.z), new Vector3(0f, 0f, 1f));
			Quad(new Vector3(lo.x, lo.y, hi.z), new Vector3(lo.x, hi.y, hi.z), new Vector3(lo.x, hi.y, lo.z), new Vector3(lo.x, lo.y, lo.z), new Vector3(-1f, 0f, 0f));
			Quad(new Vector3(hi.x, lo.y, lo.z), new Vector3(hi.x, hi.y, lo.z), new Vector3(hi.x, hi.y, hi.z), new Vector3(hi.x, lo.y, hi.z), new Vector3(1f, 0f, 0f));
		}

		// a flat plate with that outline (x, z; clockwise seen from above), from y0 up to y1
		public void Plate(List<Vector2> o, float y0, float y1)
		{
			Vector2 mid = Vector2.zero;
			foreach (Vector2 p in o)
			{
				mid += p * (1f / o.Count);
			}
			for (int side = 0; side < 2; side++)
			{
				float y = side == 0 ? y1 : y0;
				Vector3 n = new Vector3(0f, side == 0 ? 1f : -1f, 0f);
				int c = V.Count;
				V.Add(new Vector3(mid.x, y, mid.y));
				N.Add(n);
				UV.Add(new Vector2(0.5f, 0.5f));
				foreach (Vector2 p in o)
				{
					V.Add(new Vector3(p.x, y, p.y));
					N.Add(n);
					UV.Add(new Vector2(0.5f, 0.5f));
				}
				for (int i = 0; i < o.Count; i++)
				{
					int a = c + 1 + i, b = c + 1 + (i + 1) % o.Count;
					T.AddRange(side == 0 ? new[] { c, a, b } : new[] { c, b, a });
				}
			}
			for (int i = 0; i < o.Count; i++)
			{
				Vector2 a = o[i], b = o[(i + 1) % o.Count], d = b - a;
				if (d.sqrMagnitude < 1e-12f)
				{
					continue;
				}
				// (clockwise: outwards is to the left of the way)
				Vector2 n = new Vector2(-d.y, d.x).normalized;
				Quad(new Vector3(b.x, y0, b.y), new Vector3(b.x, y1, b.y), new Vector3(a.x, y1, a.y), new Vector3(a.x, y0, a.y), new Vector3(n.x, 0f, n.y));
			}
		}
	}

	/// <summary>How high the paper lies at the outer edge: at = 0 the book's start (all on the right), 1 its end.</summary>
	public static float Level(bool right, float at)
	{
		float part = Mathf.Clamp01(right ? 1f - at : at);
		return Board + Least + (Paper - 2f * Least) * part;
	}

	// height over x at rest: up out of the spine, a soft crown, down to the edge
	private static float Rise(float x, float level)
	{
		const float crown = 0.008f;
		return Gutter + (level - Gutter + crown) * (1f - Mathf.Exp(-x / 0.024f)) - crown * Mathf.Pow(x / W, 1.6f);
	}

	/// <summary>A page at rest: Steps + 1 points (distance from the spine, height), even steps along the paper.</summary>
	public static Vector2[] Rest(float level)
	{
		var p = new Vector2[Steps + 1];
		p[0] = new Vector2(0f, Rise(0f, level));
		float step = W / Steps, x = 0f, left = step;
		Vector2 was = p[0];
		for (int i = 1; i <= Steps;)
		{
			x += step / 24f;
			var now = new Vector2(x, Rise(x, level));
			float d = (now - was).magnitude;
			if (d >= left)
			{
				p[i++] = was + (now - was) * (left / d);
				left += step;
			}
			left -= d;
			was = now;
		}
		return p;
	}

	private static float[] Angles(Vector2[] p)
	{
		var a = new float[Steps];
		for (int i = 0; i < Steps; i++)
		{
			a[i] = Mathf.Atan2(p[i + 1].y - p[i].y, p[i + 1].x - p[i].x);
		}
		return a;
	}

	/// <summary>A leaf on its way over: t = 0 lying on the right, 1 on the left; its outer edge goes ahead at first and
	/// hangs back at the end (curl, radians: under 0.5 leaves close to each other never cross).</summary>
	public static Vector2[] Turn(float t, float levelRight, float levelLeft, float curl)
	{
		float[] r = Angles(Rest(levelRight)), l = Angles(Rest(levelLeft));
		var p = new Vector2[Steps + 1];
		p[0] = new Vector2(0f, Gutter);
		float ahead = curl * Mathf.Sin(2f * Mathf.PI * t), step = W / Steps;
		for (int i = 0; i < Steps; i++)
		{
			float a = Mathf.Lerp(r[i], Mathf.PI - l[i], t) + ahead * ((i + 0.5f) / Steps);
			p[i + 1] = p[i] + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * step;
		}
		return p;
	}

	/// <summary>A page's points on the left: mirrored.</summary>
	public static Vector2[] Mirror(Vector2[] p)
	{
		var m = new Vector2[p.Length];
		for (int i = 0; i < p.Length; i++)
		{
			m[i] = new Vector2(-p[i].x, p[i].y);
		}
		return m;
	}

	/// <summary>The paper's surface along those points (from the spine out). rightPage: the side that is read when it lies
	/// on the right (its print starts at the spine); else the one read on the left (its print ends at the spine).</summary>
	public static void Sheet(Vector2[] p, bool rightPage, float lift, Shape s)
	{
		for (int i = 0; i < p.Length; i++)
		{
			Vector2 way = (p[Mathf.Min(i + 1, p.Length - 1)] - p[Mathf.Max(i - 1, 0)]).normalized;
			// (from the spine outwards: the right page's side is to the left of the way, the left page's to the right)
			Vector2 n = rightPage ? new Vector2(-way.y, way.x) : new Vector2(way.y, -way.x);
			float u = (float)i / (p.Length - 1);
			for (int k = 0; k < 2; k++)
			{
				s.V.Add(new Vector3(p[i].x + n.x * lift, p[i].y + n.y * lift, (k - 0.5f) * H));
				s.N.Add(new Vector3(n.x, n.y, 0f));
				s.UV.Add(new Vector2(rightPage ? u : 1f - u, k));
			}
			if (i > 0)
			{
				int a = s.V.Count - 4;
				s.T.AddRange(rightPage ? new[] { a, a + 1, a + 3, a, a + 3, a + 2 } : new[] { a, a + 3, a + 1, a, a + 2, a + 3 });
			}
		}
	}

	/// <summary>The paper under a page: its three open sides, from the board up to the page (v runs across the leaves).</summary>
	public static void Block(Vector2[] p, Shape s)
	{
		bool right = p[p.Length - 1].x > 0f;
		for (int i = 0; i + 1 < p.Length; i++)
		{
			Vector2 a = right ? p[i] : p[i + 1], b = right ? p[i + 1] : p[i];
			Side(s, a, b, -0.5f * H, false);
			Side(s, a, b, 0.5f * H, true);
		}
		Vector2 e = p[p.Length - 1];
		float z = right ? 0.5f * H : -0.5f * H, v = (e.y - Board) / Paper;
		s.Quad(new Vector3(e.x, Board, -z), new Vector3(e.x, e.y, -z), new Vector3(e.x, e.y, z), new Vector3(e.x, Board, z), new Vector3(right ? 1f : -1f, 0f, 0f),
			new Vector2(0f, 0f), new Vector2(0f, v), new Vector2(1f, v), new Vector2(1f, 0f));
	}

	// (a left of b; the front one is seen from -z, the back one from +z)
	private static void Side(Shape s, Vector2 a, Vector2 b, float z, bool back)
	{
		float va = (a.y - Board) / Paper, vb = (b.y - Board) / Paper;
		Vector3 a0 = new Vector3(a.x, Board, z), a1 = new Vector3(a.x, a.y, z), b0 = new Vector3(b.x, Board, z), b1 = new Vector3(b.x, b.y, z);
		if (back)
		{
			s.Quad(b0, b1, a1, a0, new Vector3(0f, 0f, 1f), new Vector2(0f, 0f), new Vector2(0f, vb), new Vector2(1f, va), new Vector2(1f, 0f));
		}
		else
		{
			s.Quad(a0, a1, b1, b0, new Vector3(0f, 0f, -1f), new Vector2(0f, 0f), new Vector2(0f, va), new Vector2(1f, vb), new Vector2(1f, 0f));
		}
	}

	// clockwise seen from above (x right, z up): a rectangle whose corners on the outer side are round
	private static List<Vector2> Outline(bool right, float x0, float x1, float z, float r)
	{
		var o = new List<Vector2>();
		void Arc(float cx, float cz, float from)
		{
			for (int i = 0; i <= 6; i++)
			{
				float a = (from - i * 15f) * Mathf.Deg2Rad;
				o.Add(new Vector2(cx + Mathf.Cos(a) * r, cz + Mathf.Sin(a) * r));
			}
		}
		if (right)
		{
			o.Add(new Vector2(x0, -z));
			o.Add(new Vector2(x0, z));
			Arc(x1 - r, z - r, 90f);
			Arc(x1 - r, -z + r, 0f);
		}
		else
		{
			Arc(-x1 + r, -z + r, 270f);
			Arc(-x1 + r, z - r, 180f);
			o.Add(new Vector2(-x0, z));
			o.Add(new Vector2(-x0, -z));
		}
		return o;
	}

	/// <summary>One board of the cover, with half of the spine.</summary>
	public static void Cover(bool right, Shape s)
	{
		s.Plate(Outline(right, 0f, Wide * 0.5f, High * 0.5f, Corner), 0f, Board);
	}

	/// <summary>The gold on one board: a line along its edge, and caps on the outer corners.</summary>
	public static void Gold(bool right, Shape s)
	{
		const float up = 0.0004f, line = 0.0011f, inset = 0.0016f;
		List<Vector2> a = Outline(right, 0f, Wide * 0.5f - inset, High * 0.5f - inset, Corner - inset), b = Outline(right, 0f, Wide * 0.5f - inset - line, High * 0.5f - inset - line, Corner - inset - line);
		Vector3 n = new Vector3(0f, 1f, 0f);
		for (int i = 0; i < a.Count; i++)
		{
			int k = (i + 1) % a.Count;
			if (Mathf.Abs(a[i].x) < 1e-6f && Mathf.Abs(a[k].x) < 1e-6f)
			{
				// (no line along the spine)
				continue;
			}
			s.Quad(P(a[i], Board + up), P(a[k], Board + up), P(b[k], Board + up), P(b[i], Board + up), n);
			s.Quad(P(b[i], -up), P(b[k], -up), P(a[k], -up), P(a[i], -up), new Vector3(0f, -1f, 0f));
		}
		foreach (float z in new[] { -1f, 1f })
		{
			// a cap: the corner's round edge, cut off across
			float side = right ? 1f : -1f, x1 = Wide * 0.5f + 0.0008f, z1 = High * 0.5f + 0.0008f, r = Corner + 0.0008f, size = 0.03f;
			var o = new List<Vector2> { new Vector2(x1 - size, z1) };
			for (int i = 0; i <= 6; i++)
			{
				float t = (90f - i * 15f) * Mathf.Deg2Rad;
				o.Add(new Vector2(x1 - r + Mathf.Cos(t) * r, z1 - r + Mathf.Sin(t) * r));
			}
			o.Add(new Vector2(x1, z1 - size));
			for (int i = 0; i < o.Count; i++)
			{
				o[i] = new Vector2(o[i].x * side, o[i].y * z);
			}
			if (side * z < 0f)
			{
				o.Reverse();
			}
			s.Plate(o, -0.0008f, Board + 0.0008f);
		}
	}

	private static Vector3 P(Vector2 p, float y) => new Vector3(p.x, y, p.y);

	/// <summary>The ribbon: down the gutter and over the lower edge; seen from both sides.</summary>
	public static void Ribbon(Shape s)
	{
		float half = 0.0032f, z0 = -High * 0.5f;
		var way = new[] { new Vector2(H * 0.5f, Gutter + 0.0012f), new Vector2(-H * 0.5f, Gutter + 0.0012f), new Vector2(z0 - 0.002f, Board + 0.0022f), new Vector2(z0 - 0.006f, 0.001f), new Vector2(z0 - 0.009f, -0.012f), new Vector2(z0 - 0.0085f, -0.03f) };
		for (int i = 0; i + 1 < way.Length; i++)
		{
			Vector2 a = way[i], b = way[i + 1], d = (b - a).normalized;
			// (its upper side: d runs to the front, up is d turned)
			Vector3 n = new Vector3(0f, -d.x, d.y);
			Vector3 a0 = new Vector3(-half, a.y, a.x), a1 = new Vector3(half, a.y, a.x), b0 = new Vector3(-half, b.y, b.x), b1 = new Vector3(half, b.y, b.x);
			s.Quad(b0, a0, a1, b1, n);
			s.Quad(b1, a1, a0, b0, -n);
		}
	}

	public const float TabOut = 0.045f;

	/// <summary>An index tab sticking out of the right page edge: from z down to z - high, at height y; row of rows: its
	/// part of the tabs' print.</summary>
	public static void Tab(float x, float y, float z, float high, int row, int rows, Shape s)
	{
		float v1 = 1f - (float)row / rows, v0 = 1f - (row + 1f) / rows, x1 = x + TabOut, x0 = x - 0.004f, under = y - 0.0008f;
		s.Quad(new Vector3(x0, y, z - high), new Vector3(x0, y, z), new Vector3(x1, y, z), new Vector3(x1, y, z - high), new Vector3(0f, 1f, 0f), new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(1f, v1), new Vector2(1f, v0));
		s.Quad(new Vector3(x1, under, z - high), new Vector3(x1, under, z), new Vector3(x0, under, z), new Vector3(x0, under, z - high), new Vector3(0f, -1f, 0f), new Vector2(1f, v0), new Vector2(1f, v1), new Vector2(0f, v1), new Vector2(0f, v0));
	}

	/// <summary>A small upright plate (the pot's card), from z = 0 (its front, read from -z) to deep.</summary>
	public static void Plaque(float w, float h, float deep, float r, Shape body)
	{
		var o = new List<Vector2>();
		foreach (var c in new[] { (1f, 1f, 90f), (1f, -1f, 0f), (-1f, -1f, 270f), (-1f, 1f, 180f) })
		{
			for (int i = 0; i <= 6; i++)
			{
				float a = (c.Item3 - i * 15f) * Mathf.Deg2Rad;
				o.Add(new Vector2(c.Item1 * (w * 0.5f - r) + Mathf.Cos(a) * r, c.Item2 * (h * 0.5f - r) + Mathf.Sin(a) * r));
			}
		}
		body.Plate(o, 0f, deep);
		// (lying plate to a standing one: up becomes towards the reader)
		for (int i = 0; i < body.V.Count; i++)
		{
			Vector3 v = body.V[i], n = body.N[i];
			body.V[i] = new Vector3(v.x, v.z, deep - v.y);
			body.N[i] = new Vector3(n.x, n.z, -n.y);
		}
	}

	/// <summary>Its print, that far off it: the same on both sides, each to be read from there.</summary>
	public static void PlaqueFaces(float w, float h, float deep, float lift, Shape s)
	{
		float x = w * 0.5f - 0.0025f, y = h * 0.5f - 0.0025f;
		s.Quad(new Vector3(-x, -y, -lift), new Vector3(-x, y, -lift), new Vector3(x, y, -lift), new Vector3(x, -y, -lift), new Vector3(0f, 0f, -1f));
		s.Quad(new Vector3(x, -y, deep + lift), new Vector3(x, y, deep + lift), new Vector3(-x, y, deep + lift), new Vector3(-x, -y, deep + lift), new Vector3(0f, 0f, 1f));
	}

	/// <summary>How far along the paper a point over a page is, and how high the paper is there.</summary>
	public static void Under(Vector2[] rest, float x, out float along, out float height)
	{
		for (int i = 0; i < Steps; i++)
		{
			if (x <= rest[i + 1].x || i == Steps - 1)
			{
				float f = (x - rest[i].x) / Mathf.Max(1e-6f, rest[i + 1].x - rest[i].x);
				along = (i + f) * W / Steps;
				height = Mathf.Lerp(rest[i].y, rest[i + 1].y, Mathf.Clamp01(f));
				return;
			}
		}
		along = 0f;
		height = rest[0].y;
	}
}
