using System;
using UnityEngine;

namespace DreamlightVR;

// Painting the watch's face and the phone's screen (watch56). Up to watch55 every change of the energy bar (its
// fill, a fade, a tween) drew both textures again whole, pixel by pixel through Unity's math and colour calls (each a
// call into the game's native code): 100 to 130 ms for the watch face and 205 to 233 ms for the phone's screen in
// the watch55 log ("Watch: slow frame"), the stutter seen while sprinting. Now the pixels are worked out in our own
// code with plain floats; the parts that don't move (the frame, the face, the quest mark) are kept as a base and only
// the bar's rectangle (this draw's and the last's) is painted again and uploaded; the buffers are kept, so a redraw
// leaves next to nothing for the memory clean-ups. The same pixels as before.
internal static partial class Watch
{
	private struct Rgba
	{
		public float R, G, B, A;

		public Rgba(float r, float g, float b, float a)
		{
			R = r;
			G = g;
			B = b;
			A = a;
		}

		public static Rgba Of(Color c) => new Rgba(c.r, c.g, c.b, c.a);
	}

	/// <summary>One texture's kept pixels: its base (what doesn't move; A = how much of the pixel is inside the
	/// screen's outline) and what was last uploaded.</summary>
	private sealed class Painter
	{
		public Rgba[] Base;
		public Color32[] Out;
		public string Key = "";
		public int W, H;
		public int X0, Y0, X1, Y1;
		public bool HavePrev;
		public double LastMs;
	}

	private static float Clamp01F(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

	private static Rgba Over(Rgba under, Rgba c, float a) => a <= 0f ? under
		: new Rgba(under.R + (c.R - under.R) * a, under.G + (c.G - under.G) * a, under.B + (c.B - under.B) * a, 1f);

	private static byte Byte(float v) => (byte)(Clamp01F(v) * 255f + 0.5f);

	/// <summary>
	/// Paints tex (w x h, made again by the caller when its size changes: fresh = true) from the painter's base, made
	/// again with basePx whenever baseKey changes, and the bar's parts (partsPx, over the base's colour) inside the
	/// pixel rectangle x0..x1, y0..y1 (exclusive ends; empty when there are no parts). Only the union of that rectangle
	/// and the last one is worked out and uploaded, unless the base is new.
	/// </summary>
	private static void Paint(Painter pt, Texture2D tex, bool fresh, int w, int h, string baseKey, Func<int, int, Rgba> basePx, Func<int, int, Rgba, Rgba> partsPx,
		int x0, int y0, int x1, int y1)
	{
		var clock = System.Diagnostics.Stopwatch.StartNew();
		x0 = Math.Max(0, x0);
		y0 = Math.Max(0, y0);
		x1 = Math.Min(w, x1);
		y1 = Math.Min(h, y1);
		bool any = x1 > x0 && y1 > y0;
		bool full = fresh || pt.Base == null || pt.W != w || pt.H != h || pt.Key != baseKey;
		if (full)
		{
			pt.W = w;
			pt.H = h;
			pt.Key = baseKey;
			if (pt.Base == null || pt.Base.Length != w * h)
			{
				pt.Base = new Rgba[w * h];
				pt.Out = new Color32[w * h];
			}
			for (int yy = 0; yy < h; yy++)
			{
				for (int xx = 0; xx < w; xx++)
				{
					pt.Base[yy * w + xx] = basePx(xx, yy);
				}
			}
		}
		// the rectangle to work out: all of it on a new base, else this bar's and the last one's
		int rx0 = 0, ry0 = 0, rx1 = w, ry1 = h;
		if (!full)
		{
			if (!any && !pt.HavePrev)
			{
				pt.LastMs = clock.Elapsed.TotalMilliseconds;
				return;
			}
			rx0 = any ? x0 : int.MaxValue;
			ry0 = any ? y0 : int.MaxValue;
			rx1 = any ? x1 : int.MinValue;
			ry1 = any ? y1 : int.MinValue;
			if (pt.HavePrev)
			{
				rx0 = Math.Min(rx0, pt.X0);
				ry0 = Math.Min(ry0, pt.Y0);
				rx1 = Math.Max(rx1, pt.X1);
				ry1 = Math.Max(ry1, pt.Y1);
			}
		}
		for (int yy = ry0; yy < ry1; yy++)
		{
			for (int xx = rx0; xx < rx1; xx++)
			{
				int i = yy * w + xx;
				Rgba b = pt.Base[i];
				Rgba c = b;
				if (b.A > 0f && any && xx >= x0 && xx < x1 && yy >= y0 && yy < y1)
				{
					c = partsPx(xx, yy, b);
				}
				pt.Out[i] = new Color32 { r = Byte(c.R), g = Byte(c.G), b = Byte(c.B), a = Byte(b.A) };
			}
		}
		pt.HavePrev = any;
		pt.X0 = x0;
		pt.Y0 = y0;
		pt.X1 = x1;
		pt.Y1 = y1;
		if (full)
		{
			tex.SetPixels32(pt.Out);
		}
		else
		{
			int bw = rx1 - rx0, bh = ry1 - ry0;
			var block = new Color32[bw * bh];
			for (int yy = 0; yy < bh; yy++)
			{
				Array.Copy(pt.Out, (ry0 + yy) * w + rx0, block, yy * bw, bw);
			}
			tex.SetPixels32(rx0, ry0, bw, bh, block);
		}
		tex.Apply(true, false);
		pt.LastMs = clock.Elapsed.TotalMilliseconds;
	}

	/// <summary>The pixel rectangle (exclusive ends, 2 px of margin) round the points (x, y) in a texture's
	/// width units (x from the middle, y down from the top, its pad round it), px pixels to a unit.</summary>
	private static void PixelBox(float xa, float xb, float ya, float yb, float px, int h, out int x0, out int y0, out int x1, out int y1)
	{
		float lx = Math.Min(xa, xb), hx = Math.Max(xa, xb), ly = Math.Min(ya, yb), hy = Math.Max(ya, yb);
		// xx + 0.5 - TexPad = (x + 0.5) * px; yy + 0.5 = h - TexPad - y * px
		x0 = (int)Math.Floor((lx + 0.5f) * px + TexPad - 0.5f) - 2;
		x1 = (int)Math.Ceiling((hx + 0.5f) * px + TexPad - 0.5f) + 3;
		y0 = (int)Math.Floor(h - TexPad - hy * px - 0.5f) - 2;
		y1 = (int)Math.Ceiling(h - TexPad - ly * px - 0.5f) + 3;
	}

	private static string ColourKey(Color c) => ((int)(c.r * 255f)) + "." + ((int)(c.g * 255f)) + "." + ((int)(c.b * 255f)) + "." + ((int)(c.a * 255f));
}
