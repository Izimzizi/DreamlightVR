using System;
using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

// What is printed on the cook book's pages and on the pot's card: where each picture and text goes. Plain data in, a list
// of things to draw and of places to touch out, no game in it (BookPress.cs draws it; outside the game it is drawn for a look).
// Units: a page is 746 x 950, the card 560 x 560, from the upper left corner. Colours: docs/DESIGN_LANGUAGE.md.
internal sealed class BookLayout
{
	public const float PageW = 746f, PageH = 950f, CardSize = 560f, TabW = 164f, TabH = 92f;

	public static readonly Color Paper = Hex(0xFCF2C6), Ink = Hex(0x2A354F), Ink2 = Hex(0x3B486D), Star = Hex(0xE8C878), OffWhite = Hex(0xF2F3FF), GoldLo = Hex(0xFFE199), GoldHi = Hex(0xF8C060),
		Locked = Hex(0x8090C8), Lavender = Hex(0xE8EAFA), Periwinkle = Hex(0x97B4FF), Notify = Hex(0xFE7544);

	private static Color Hex(int c) => new Color((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, 1f);

	public enum Kind { Box, Shape, Picture, Text }

	public sealed class Op
	{
		public Kind K;
		// a shape's name, a picture's address or a text
		public string S;
		public float X, Y, W, H, Round, Size;
		public bool Bold, Flip;
		// -1 left, 0 middle, 1 right
		public int Align;
		public Color C;
	}

	public sealed class Touch
	{
		public Rect At;
		public string Do;
		public int N;
	}

	public sealed class Food
	{
		public string Name, Icon, Note;
		public bool In, None, Wrong;
	}

	public sealed class Entry
	{
		public string Name, Icon;
		public int Stars;
		public List<Food> Foods = new List<Food>();
	}

	/// <summary>How large a text comes out: text, size, bold, wrapped at that width.</summary>
	public delegate Vector2 Measure(string s, float size, bool bold, float width);

	public readonly List<Op> Ops = new List<Op>();
	public readonly List<Touch> Touches = new List<Touch>();
	private readonly Measure measure;
	private readonly string pressed;

	/// <summary>pressed: the place under a finger ("open 2"), drawn gold; "~open 2": a finger is close over it.</summary>
	public BookLayout(Measure m, string pressed = null)
	{
		measure = m;
		this.pressed = pressed;
	}

	/// <summary>Everything drawn, in words: the same words, the same print.</summary>
	public string Key()
	{
		var b = new System.Text.StringBuilder();
		foreach (Op o in Ops)
		{
			b.Append((int)o.K).Append(o.S).Append('|').Append(o.X.ToString("F0")).Append(',').Append(o.Y.ToString("F0")).Append(',').Append(o.W.ToString("F0")).Append(',').Append(o.Size.ToString("F1")).Append(',')
				.Append((o.C.r * 3f + o.C.g * 5f + o.C.b * 7f + o.C.a * 11f).ToString("F2")).Append(';');
		}
		return b.ToString();
	}

	/// <summary>The place at that point of a page, or the nearest within spare; the one on top where two lie over each other.</summary>
	public static Touch Nearest(List<Touch> on, float x, float y, float spare)
	{
		Touch best = null;
		float least = spare;
		foreach (Touch t in on)
		{
			float dx = MathF.Max(0f, MathF.Max(t.At.x - x, x - t.At.x - t.At.width)), dy = MathF.Max(0f, MathF.Max(t.At.y - y, y - t.At.y - t.At.height)), d = MathF.Sqrt(dx * dx + dy * dy);
			if (d <= least)
			{
				least = d;
				best = t;
			}
		}
		return best;
	}

	// ---- pieces

	private Op Add(Kind k, string s, float x, float y, float w, float h, Color c)
	{
		var o = new Op { K = k, S = s, X = x, Y = y, W = w, H = h, C = c };
		Ops.Add(o);
		return o;
	}

	private void Box(float x, float y, float w, float h, float round, Color c) => Add(Kind.Box, "", x, y, w, h, c).Round = round;

	private void Shape(string name, float cx, float cy, float size, Color c) => Add(Kind.Shape, name, cx - size * 0.5f, cy - size * 0.5f, size, size, c);

	private void Picture(string address, float x, float y, float size, bool faint = false)
	{
		if (!string.IsNullOrEmpty(address))
		{
			Add(Kind.Picture, address, x, y, size, size, new Color(1f, 1f, 1f, faint ? 0.3f : 1f));
		}
	}

	private void Framed(string address, float x, float y, float size)
	{
		float line = Mathf.Max(3f, size * 0.02f), round = size * 0.09f;
		Box(x, y, size, size, round, Star);
		Box(x + line, y + line, size - 2f * line, size - 2f * line, round - line * 0.5f, OffWhite);
		Picture(address, x + size * 0.05f, y + size * 0.05f, size * 0.9f);
	}

	private void Line(float x, float y, float w) => Box(x, y, w, 3f, 1.5f, Star);

	// a text in a box w wide and at most h high, never cut: it wraps, then gets smaller; its height comes back
	private float Text(string s, float x, float y, float w, float h, float size, bool bold, int align, Color c, bool middle = false)
	{
		if (string.IsNullOrEmpty(s))
		{
			return 0f;
		}
		float word = 0f;
		Vector2 m;
		while (true)
		{
			m = measure(s, size, bold, w);
			word = 0f;
			foreach (string part in s.Split(' '))
			{
				word = Mathf.Max(word, measure(part, size, bold, 100000f).x);
			}
			if (m.y <= h + 0.5f && word <= w || size < 9f)
			{
				break;
			}
			size *= 0.94f;
		}
		Op o = Add(Kind.Text, s, x, middle ? y + (h - m.y) * 0.5f : y, w, m.y, c);
		o.Size = size;
		o.Bold = bold;
		o.Align = align;
		return m.y;
	}

	private void Stars(int n, float x, float y, float size)
	{
		for (int i = 0; i < n; i++)
		{
			float cx = x + size * (0.5f + i * 1.08f);
			Shape("star", cx, y + size * 0.5f, size, Ink2);
			Shape("star", cx, y + size * 0.5f, size * 0.8f, GoldHi);
		}
	}

	private static float StarsWide(int n, float size) => n * size * 1.08f;

	// gold: a button, always
	private void Pill(string text, float x, float y, float w, float h, float size, bool gold, string act)
	{
		bool on = pressed == act, over = pressed == "~" + act;
		Box(x, y + 4f, w, h, h * 0.5f, new Color(Ink.r, Ink.g, Ink.b, 0.35f));
		// (pressed, it goes down onto its shadow)
		y += on ? 4f : 0f;
		Box(x, y, w, h, h * 0.5f, over ? GoldHi : gold ? Ink2 : Locked);
		float edge = over ? 6f : 3f;
		Box(x + edge, y + edge, w - 2f * edge, h - 2f * edge, h * 0.5f - edge, on ? OffWhite : over ? GoldLo : gold ? GoldHi : Lavender);
		Text(text, x + h * 0.35f, y, w - h * 0.7f, h, size, true, 0, Ink, true);
		Touches.Add(new Touch { At = new Rect(x - 6f, y - 6f, w + 12f, h + 12f), Do = act });
	}

	private void Ground(bool right)
	{
		Box(-20f, -20f, PageW + 40f, PageH + 40f, 0f, Paper);
		// (darker into the spine)
		Op o = Add(Kind.Shape, "shade", right ? 0f : PageW - 150f, 0f, 150f, PageH, new Color(0.35f, 0.25f, 0.1f, 0.42f));
		o.Flip = !right;
	}

	// the way on or back in the lower outer corner
	private void Turn(bool right)
	{
		float x = right ? PageW - 66f : 66f, y = PageH - 46f;
		string act = right ? "next" : "back";
		if (pressed == act || pressed == "~" + act)
		{
			Shape("disc", x, y, 76f, pressed == act ? GoldHi : GoldLo);
		}
		Op o = Add(Kind.Shape, "arrow", x - 17f, y - 17f, 34f, 34f, Ink2);
		o.Flip = !right;
		Touches.Add(new Touch { At = new Rect(right ? PageW - 130f : 0f, PageH - 92f, 130f, 92f), Do = act });
	}

	// ---- a page of a chapter

	public void ListPage(bool right, string chapter, List<Entry> entries, int perPage, int first, int number, bool turn, string empty)
	{
		Ground(right);
		Text(chapter, 56f, 46f, 634f, 34f, 27f, true, 0, Ink2);
		Line(56f, 88f, 634f);
		const float top = 98f, bottom = 884f;
		float h = (bottom - top) / Mathf.Max(1, perPage), f = Mathf.Min(1.6f, h / 262f);
		for (int i = 0; i < entries.Count; i++)
		{
			Entry e = entries[i];
			float y = top + i * h, pic = 180f * f, x = 56f + pic + 26f, w = 690f - x;
			string act = "open " + (first + i);
			if (pressed == act)
			{
				Box(40f, y + 5f, 666f, h - 10f, 20f, GoldHi);
				Box(47f, y + 12f, 652f, h - 24f, 14f, GoldLo);
			}
			else if (pressed == "~" + act)
			{
				Box(40f, y + 5f, 666f, h - 10f, 20f, GoldLo);
				Box(47f, y + 12f, 652f, h - 24f, 14f, Paper);
			}
			else if (i > 0)
			{
				Line(56f, y, 634f);
			}
			Framed(e.Icon, 56f, y + (h - pic) * 0.5f, pic);
			float star = 32f * f, food = Mathf.Min(58f * f, (w - 4f * 10f) / 5f), room = h - 24f - star - food - 20f * f;
			float name = Mathf.Min(room, Fitted(e.Name, 39f * f, w, room));
			float yy = y + (h - name - star - food - 20f * f) * 0.5f;
			yy += Text(e.Name, x, yy, w, room, 39f * f, true, -1, Ink) + 6f * f;
			Stars(e.Stars, x, yy, star);
			yy += star + 14f * f;
			for (int k = 0; k < e.Foods.Count; k++)
			{
				Picture(e.Foods[k].Icon, x + k * (food + 10f), yy, food, e.Foods[k].None);
			}
			Touches.Add(new Touch { At = new Rect(40f, y + 4f, 666f, h - 8f), Do = act, N = first + i });
		}
		if (entries.Count == 0 && empty != null)
		{
			Text(empty, 106f, 330f, 534f, 200f, 36f, false, 0, Ink2, true);
		}
		if (number > 0)
		{
			Text(number.ToString(), 273f, PageH - 58f, 200f, 32f, 26f, false, 0, Ink2);
		}
		if (turn)
		{
			Turn(right);
		}
	}

	// how high a text comes out in that box
	private float Fitted(string s, float size, float w, float h)
	{
		int n = Ops.Count;
		float y = Text(s, 0f, 0f, w, h, size, true, -1, Ink);
		Ops.RemoveRange(n, Ops.Count - n);
		return y;
	}

	// ---- a recipe's double page

	public void RecipeLeft(Entry e, int energy, string energyIcon, int price, string coinIcon)
	{
		Ground(false);
		Framed(e.Icon, 163f, 56f, 420f);
		float y = 500f + Text(e.Name, 56f, 500f, 634f, 148f, 62f, true, 0, Ink) + 12f;
		Stars(e.Stars, 373f - StarsWide(e.Stars, 50f) * 0.5f, y, 50f);
		y += 70f;
		// energy and price side by side
		var row = new List<(string Icon, string Text)>();
		if (energy > 0)
		{
			row.Add((energyIcon, energyIcon != null ? "+" + energy.ToString("N0") : "Energy +" + energy.ToString("N0")));
		}
		if (price > 0)
		{
			row.Add((coinIcon, coinIcon != null ? price.ToString("N0") : "Sells for " + price.ToString("N0")));
		}
		float all = -40f;
		foreach (var r in row)
		{
			all += (r.Icon != null ? 56f : 0f) + measure(r.Text, 36f, true, 1000f).x + 44f;
		}
		float x = 373f - all * 0.5f;
		foreach (var r in row)
		{
			if (r.Icon != null)
			{
				Picture(r.Icon, x, y, 48f);
				x += 56f;
			}
			float w = measure(r.Text, 36f, true, 1000f).x + 4f;
			Text(r.Text, x, y, w, 48f, 36f, true, -1, Ink, true);
			x += w + 40f;
		}
		Pill("Back to the list", 56f, 846f, 268f, 60f, 28f, false, "list");
	}

	/// <summary>fill: the gold pill's words; stir: all of it is in; say: anything else there is to say.</summary>
	public void RecipeRight(Entry e, string fill, bool stir, string spoonIcon, string say, bool turn)
	{
		Ground(true);
		Text("Ingredients", 56f, 44f, 634f, 50f, 40f, true, 0, Ink);
		Line(56f, 102f, 634f);
		for (int i = 0; i < e.Foods.Count && i < 5; i++)
		{
			Food d = e.Foods[i];
			float y = 112f + i * 118f, mid = y + 59f;
			if (d.In)
			{
				Shape("disc", 84f, mid, 54f, Ink2);
				Shape("disc", 84f, mid, 48f, GoldHi);
				Shape("tick", 84f, mid, 34f, Ink);
			}
			else
			{
				Shape("ring", 84f, mid, 52f, Locked);
			}
			Picture(d.Icon, 130f, mid - 42f, 84f, d.None);
			float note = 30f, name = Mathf.Min(66f, Fitted(d.Name, 33f, 452f, 66f)), top = mid - (name + note) * 0.5f;
			Text(d.Name, 238f, top, 452f, 66f, 33f, true, -1, Ink);
			Text(d.Note, 238f, top + name, 452f, note, 25f, false, -1, Ink2);
		}
		Line(56f, 712f, 634f);
		if (fill != null)
		{
			Pill(fill, 133f, 752f, 480f, 88f, 36f, true, "fill");
		}
		else if (stir)
		{
			Picture(spoonIcon, 116f, 742f, 104f);
			Text("Stir the pot to cook", 236f, 738f, 420f, 112f, 38f, true, -1, Ink, true);
		}
		else if (say != null)
		{
			Text(say, 76f, 728f, 594f, 130f, 34f, true, 0, Ink, true);
		}
		if (turn)
		{
			Turn(true);
		}
	}

	/// <summary>A leaf between: paper only.</summary>
	public void Blank(bool right) => Ground(right);

	// ---- the index tabs, one under the other

	public void Tabs(List<string> names, int open)
	{
		for (int i = 0; i < names.Count; i++)
		{
			float y = i * TabH;
			string act = "tab " + i;
			Box(-20f, y, TabW + 40f, TabH, 0f, i == open || pressed == act ? GoldHi : pressed == "~" + act ? GoldLo : Periwinkle);
			// (an edge line, so neighbours don't run together)
			Box(-20f, y + TabH - 3f, TabW + 40f, 3f, 0f, Ink2);
			Text(names[i], 18f, y, TabW - 26f, TabH - 4f, 29f, true, 0, Ink, true);
		}
	}

	// ---- the card by the pot

	private void Card()
	{
		Box(-10f, -10f, CardSize + 20f, CardSize + 20f, 0f, Ink2);
		Box(4f, 4f, CardSize - 8f, CardSize - 8f, 26f, Paper);
		Box(16f, 16f, CardSize - 32f, CardSize - 32f, 18f, Star);
		Box(19f, 19f, CardSize - 38f, CardSize - 38f, 15f, Paper);
	}

	public void CardEmpty()
	{
		Card();
		Text("The pot is empty", 50f, 170f, 460f, 70f, 50f, true, 0, Ink);
		Line(200f, 254f, 160f);
		Text("Add ingredients or open a recipe", 70f, 280f, 420f, 110f, 34f, false, 0, Ink2);
	}

	public void CardWords(string title, string under)
	{
		Card();
		Text(title, 50f, 150f, 460f, 130f, 48f, true, 0, Ink, true);
		Text(under, 60f, 300f, 440f, 120f, 34f, false, 0, Ink2);
	}

	public void CardRecipe(string name, int left, List<Food> spots, string now)
	{
		Card();
		float y = 56f + Text(name, 46f, 56f, 468f, 130f, 50f, true, 0, Ink) + 8f;
		Text(left == 0 ? "Something doesn't belong" : left + " still to add", 46f, y, 468f, 44f, 34f, false, 0, Ink2);
		int n = spots.Count, cols = Mathf.Min(5, Mathf.Max(1, n));
		float size = 84f, gap = 8f, y0 = 300f;
		for (int i = 0; i < n; i++)
		{
			int inRow = Mathf.Min(cols, n - i / cols * cols);
			float cx = CardSize * 0.5f + (i % cols - (inRow - 1) * 0.5f) * (size + gap), cy = y0 + i / cols * (size + gap);
			Food d = spots[i];
			if (d.In || d.Wrong)
			{
				Shape("disc", cx, cy, size, d.Wrong ? Notify : GoldHi);
				Shape("disc", cx, cy, size - 10f, OffWhite);
			}
			else
			{
				Shape("dash", cx, cy, size, Locked);
			}
			Picture(d.Icon, cx - size * 0.36f, cy - size * 0.36f, size * 0.72f, !d.In && !d.Wrong);
		}
		if (now != null)
		{
			Text(now, 46f, 446f, 468f, 72f, 29f, false, 0, Ink2, true);
		}
	}

	/// <summary>coal: null, or "uses 1 of 240".</summary>
	public void CardMeal(string name, string icon, int stars, string spoonIcon, string stir, string coalIcon, string coal, bool noCoal)
	{
		Card();
		float y = 40f;
		if (icon != null)
		{
			Framed(icon, 190f, y, 180f);
		}
		else
		{
			Shape("disc", 280f, y + 90f, 160f, Star);
			Shape("disc", 280f, y + 90f, 152f, OffWhite);
			Text("?", 200f, y, 160f, 180f, 110f, true, 0, Ink2, true);
		}
		y += 190f + Text(name, 46f, y + 190f, 468f, 104f, 44f, true, 0, Ink) + 4f;
		Stars(stars, 280f - StarsWide(stars, 36f) * 0.5f, y, 36f);
		float rows = coal != null ? 400f : 430f;
		Mid(spoonIcon, stir, rows, 58f, 36f, true, Ink);
		if (coal != null)
		{
			Mid(coalIcon, coal, 466f, 46f, 30f, noCoal, noCoal ? Notify : Ink2);
		}
	}

	// a picture and a text beside it, together in the middle
	private void Mid(string icon, string text, float y, float h, float size, bool bold, Color c)
	{
		float w = measure(text, size, bold, 1000f).x + 4f, pic = icon != null ? h + 10f : 0f, x = CardSize * 0.5f - (w + pic) * 0.5f;
		Picture(icon, x, y, h);
		Text(text, x + pic, y, w, h, size, bold, -1, c, true);
	}

	/// <summary>The meal just made; fresh: cooked for the first time.</summary>
	public void CardDone(string name, string icon, bool there, bool again, bool fresh, int stars)
	{
		Card();
		float y;
		if (!fresh)
		{
			Framed(icon, 200f, 36f, 160f);
			y = 210f + Text(name, 46f, 210f, 468f, 104f, 44f, true, 0, Ink) + 4f;
		}
		else
		{
			Text("New recipe", 46f, 30f, 468f, 44f, 36f, true, 0, Ink2);
			Framed(icon, 205f, 82f, 150f);
			y = 240f + Text(name, 46f, 240f, 468f, 92f, 40f, true, 0, Ink) + 2f;
		}
		Stars(stars, 280f - StarsWide(stars, 34f) * 0.5f, y, 34f);
		y += stars > 0 ? 38f : 0f;
		Text(there ? "Take your meal" : "is in your bag", 46f, y, 468f, 44f, 34f, false, 0, Ink2);
		if (again)
		{
			Pill("Cook again", 120f, 418f, 320f, 82f, 38f, true, "again");
		}
	}
}
