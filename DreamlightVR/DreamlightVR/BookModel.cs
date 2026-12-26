using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The cook book as a thing in the world: cover, paper, pages with print on them, leaves that turn, index tabs, opening and
// closing. Its shape is BookShape.cs, its print BookPress.cs; what stands on which page, and when to turn, is
// Backpack.Pot.Book.cs's. A page is a key of the caller's ("list 0 2"), printed when it is first seen.
internal sealed class BookModel
{
	internal sealed class Sheet
	{
		public string Page;
		public bool Right, Dirty = true, Waits, Printed;
		public float Used, RetryAt;
		public string Print, Pressed;
		public RenderTexture Paper;
		public Material Lit, Glow;
		public List<BookLayout.Touch> Touches = new List<BookLayout.Touch>();
	}

	// one side of paper: the lit page, and a faint own light over it for the night
	private sealed class Face
	{
		public GameObject G;
		public Mesh Lit, Glow;
		public MeshRenderer LitR, GlowR;
		public Sheet On;
	}

	internal sealed class Leaf
	{
		public float T, Want;
		// 1: to the left, 0: to the right; the way it was started
		public int To;
		public bool Forward;
		// 0 falls by itself, 1 follows a finger, 2 a grip
		public int Held;
		public Sheet Front, Back;
		public object FrontFace, BackFace;
		public Action Landed, Undone;
	}

	private const int SheetsMost = 14;
	private const string Kept = "kept";
	private const float Print = 0.0002f, GlowUp = 0.0006f, LeafUp = 0.0015f, Takes = 0.5f;

	public readonly Transform Root, Tilt;
	public readonly List<Leaf> Leaves = new List<Leaf>();
	public Vector2[] RestRight, RestLeft;
	public float TabsY;
	/// <summary>Draws a page: what is on it.</summary>
	public Func<string, bool, string, BookLayout> Layout;
	public BookPress.Pictures Pictures;

	private readonly Transform hinge, turning;
	private readonly Mesh blockR, blockL, tabs, spine;
	private readonly Face pageR, pageL;
	private readonly GameObject tabsG, spineG;
	private readonly List<Object> mine = new List<Object>();
	private readonly List<Sheet> sheets = new List<Sheet>();
	private readonly List<Face> spare = new List<Face>();
	private readonly Material paper, glowBase, tabsMat;
	private RenderTexture tabsPaper;
	private readonly BookShape.Shape shape = new BookShape.Shape();
	private int tabCount;
	private float at, atWant, atMade = -1f, open, openWant, openMade = -1f, glow = -1f;

	public bool Lit { get; }

	private static bool Gone(Object o) => o is null || o.WasCollected || o == null;

	public BookModel()
	{
		Lit = Tablet.LitShader() != null;
		Root = new GameObject("VR_CookBook").transform;
		Root.gameObject.SetActive(false);
		Tilt = Child("Tilt", Root);
		hinge = Child("Hinge", Tilt);
		turning = Child("Leaves", Tilt);
		Material navy = Mine(Tablet.PlainLit(BookLayout.Ink, "VR_BookCover")), gold = Mine(Tablet.PlainLit(BookLayout.GoldHi, "VR_BookGold")), red = Mine(Tablet.PlainLit(new Color(0.72f, 0.2f, 0.27f), "VR_BookRibbon")), edge = Mine(Tablet.PlainLit(Color.white, "VR_BookEdge"));
		paper = Mine(Tablet.PlainLit(Color.white, "VR_BookPaper"));
		tabsMat = Mine(new Material(paper));
		Texture2D lines = Mine(new Texture2D(1, 128, TextureFormat.RGBA32, true));
		for (int i = 0; i < 128; i++)
		{
			// (the edges of many leaves)
			float d = new[] { 0f, 0.05f, 0.12f, 0.04f }[i % 4] + (i % 13 == 0 ? 0.05f : 0f);
			lines.SetPixel(0, i, new Color(0.96f - d, 0.91f - d, 0.75f - d, 1f));
		}
		lines.Apply();
		Texture(edge, lines);
		Shader ui = Shader.Find("UI/Default");
		if (ui == null)
		{
			throw new NotSupportedException("no plain shader");
		}
		glowBase = Mine(new Material(ui));
		glowBase.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
		glowBase.SetFloat("_ColorMask", 14f);

		foreach (bool right in new[] { true, false })
		{
			Transform on = right ? Tilt : hinge;
			Still("Cover", on, navy, s => BookShape.Cover(right, s));
			Still("Gold", on, gold, s => BookShape.Gold(right, s));
		}
		Still("Ribbon", Tilt, red, BookShape.Ribbon);
		blockR = Moving("Paper", Tilt, edge, out _);
		blockL = Moving("Paper", hinge, edge, out _);
		tabs = Moving("Tabs", Tilt, tabsMat, out tabsG);
		spine = Moving("Spine", Tilt, navy, out spineG);
		pageR = NewFace("Page", Tilt);
		pageL = NewFace("Page", hinge);
		Bend();
	}

	private T Mine<T>(T o) where T : Object
	{
		mine.Add(o);
		return o;
	}

	private static Transform Child(string name, Transform parent)
	{
		Transform t = new GameObject(name).transform;
		t.SetParent(parent, false);
		return t;
	}

	private static void Texture(Material m, Texture t)
	{
		m.mainTexture = t;
		if (m.HasProperty("_MainTex"))
		{
			m.SetTexture("_MainTex", t);
		}
	}

	private Mesh Moving(string name, Transform parent, Material mat, out GameObject g)
	{
		g = Child(name, parent).gameObject;
		Mesh m = Mine(new Mesh { name = "VR_Book" + name });
		m.MarkDynamic();
		g.AddComponent<MeshFilter>().sharedMesh = m;
		g.AddComponent<MeshRenderer>().sharedMaterial = mat;
		return m;
	}

	private void Still(string name, Transform parent, Material mat, Action<BookShape.Shape> make)
	{
		Mesh m = Moving(name, parent, mat, out _);
		Fill(m, make);
	}

	private void Fill(Mesh m, Action<BookShape.Shape> make)
	{
		shape.V.Clear();
		shape.N.Clear();
		shape.UV.Clear();
		shape.T.Clear();
		make(shape);
		m.Clear();
		m.vertices = shape.V.ToArray();
		m.normals = shape.N.ToArray();
		m.uv = shape.UV.ToArray();
		var white = new Color[shape.V.Count];
		Array.Fill(white, Color.white);
		m.colors = white;
		m.triangles = shape.T.ToArray();
		m.RecalculateTangents();
		m.RecalculateBounds();
	}

	private Face NewFace(string name, Transform parent)
	{
		var f = new Face();
		f.Lit = Moving(name, parent, paper, out f.G);
		f.LitR = f.G.GetComponent<MeshRenderer>();
		f.Glow = Moving("Light", f.G.transform, glowBase, out GameObject g);
		f.GlowR = g.GetComponent<MeshRenderer>();
		f.GlowR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		return f;
	}

	private void Shape(Face f, Vector2[] p, bool right)
	{
		Fill(f.Lit, s => BookShape.Sheet(p, right, Print, s));
		Fill(f.Glow, s => BookShape.Sheet(p, right, Print + GlowUp, s));
	}

	private static void Put(Face f, Sheet s)
	{
		if (f.On != s)
		{
			f.On = s;
			f.LitR.sharedMaterial = s.Lit;
			f.GlowR.sharedMaterial = s.Glow;
		}
	}

	// ---- the pages' print

	/// <summary>That page's sheet; it is printed at once when it never was (now), else when there is time.</summary>
	public Sheet Of(string page, bool right, bool now)
	{
		Sheet s = sheets.Find(x => x.Page == page && x.Right == right);
		if (s == null)
		{
			if (sheets.Count >= SheetsMost)
			{
				foreach (Sheet x in sheets)
				{
					if (!Shows(x) && (s == null || x.Used < s.Used))
					{
						s = x;
					}
				}
			}
			if (s == null)
			{
				s = new Sheet { Paper = Mine(BookPress.NewPaper(768, 976)) };
				s.Lit = Mine(new Material(paper));
				s.Glow = Mine(new Material(glowBase));
				Texture(s.Lit, s.Paper);
				Texture(s.Glow, s.Paper);
				s.Glow.color = new Color(1f, 1f, 1f, Mathf.Max(0f, glow));
				sheets.Add(s);
			}
			s.Page = page;
			s.Right = right;
			s.Print = s.Pressed = null;
			s.Dirty = true;
			s.Printed = s.Waits = false;
			s.Touches.Clear();
		}
		s.Used = Time.unscaledTime;
		if (now && !s.Printed)
		{
			Ink(s);
		}
		return s;
	}

	private bool Shows(Sheet s) => pageR.On == s || pageL.On == s || Leaves.Exists(l => l.Front == s || l.Back == s);

	private void Ink(Sheet s)
	{
		s.Dirty = false;
		BookLayout l = Layout(s.Page, s.Right, s.Pressed);
		s.Touches = l.Touches;
		string print = l.Key();
		if (print == s.Print && !s.Waits)
		{
			return;
		}
		s.Print = print;
		s.Waits = !BookPress.Print(l, BookLayout.PageW, BookLayout.PageH, s.Paper, Pictures);
		s.RetryAt = Time.unscaledTime + 0.25f;
		s.Printed = true;
	}

	/// <summary>What is on the pages may have changed.</summary>
	public void Stale()
	{
		foreach (Sheet s in sheets)
		{
			s.Dirty = s.Page != Kept;
		}
	}

	/// <summary>The same pages say something else now (another chapter); what is in sight keeps its print until it is turned away.</summary>
	public void Forget()
	{
		foreach (Sheet s in sheets)
		{
			s.Page = Kept;
			s.Dirty = s.Waits = false;
			s.Touches.Clear();
		}
	}

	public void Press(Sheet s, string what)
	{
		if (s != null && s.Page != Kept && s.Pressed != what)
		{
			s.Pressed = what;
			s.Dirty = true;
			if (Shows(s))
			{
				Ink(s);
			}
		}
	}

	public void Tabs(List<string> names, int openTab, string pressed)
	{
		if (names.Count == 0)
		{
			return;
		}
		if (tabCount != names.Count || Gone(tabsPaper))
		{
			if (!Gone(tabsPaper))
			{
				mine.Remove(tabsPaper);
				tabsPaper.Release();
				Object.Destroy(tabsPaper);
			}
			tabCount = names.Count;
			tabsPaper = Mine(BookPress.NewPaper(256, 144 * tabCount));
			Texture(tabsMat, tabsPaper);
			atMade = -1f;
		}
		var l = new BookLayout(BookPress.Measure, pressed);
		l.Tabs(names, openTab);
		BookPress.Print(l, BookLayout.TabW, BookLayout.TabH * tabCount, tabsPaper, Pictures);
	}

	private float TabStep => Mathf.Min(0.0275f, 0.27f / Mathf.Max(1, tabCount));

	/// <summary>The tab at that height of the page (z), -1 none.</summary>
	public int TabAt(float z)
	{
		int i = Mathf.FloorToInt((BookShape.H * 0.5f - 0.006f - z) / TabStep);
		return i >= 0 && i < tabCount ? i : -1;
	}

	// ---- lying open there

	/// <summary>Both pages at once, nothing turning.</summary>
	public void Lie(string page, float place)
	{
		foreach (Leaf l in Leaves)
		{
			Spare(l);
		}
		Leaves.Clear();
		Put(pageL, Of(page, false, true));
		Put(pageR, Of(page, true, true));
		at = atWant = place;
	}

	public Sheet Lying(bool right) => (right ? pageR : pageL).On;

	/// <summary>How far in the book it is (0 to 1): the paper's thickness on both sides.</summary>
	public void Place(float place) => atWant = Mathf.Clamp01(place);

	/// <summary>Another leaf may start that way now.</summary>
	public bool MayTurn(bool forward)
	{
		if (Leaves.Count == 0)
		{
			return true;
		}
		Leaf last = Leaves[Leaves.Count - 1];
		return Leaves.Count < 3 && last.Held == 0 && last.Forward == forward && last.To == (forward ? 1 : 0) && (forward ? last.T > 0.14f : last.T < 0.86f);
	}

	/// <summary>A leaf to that page (its two sides are the open one's and the new one's).</summary>
	public Leaf Turn(string page, bool forward, int held)
	{
		var l = new Leaf { Forward = forward, To = forward ? 1 : 0, T = forward ? 0f : 1f, Held = held };
		l.Want = l.T;
		if (forward)
		{
			l.Front = pageR.On;
			l.Back = Of(page, false, true);
			Leaves.Add(l);
			Put(pageR, Of(page, true, true));
		}
		else
		{
			l.Back = pageL.On;
			l.Front = Of(page, true, true);
			Leaves.Add(l);
			Put(pageL, Of(page, false, true));
		}
		Face f = Take(), b = Take();
		l.FrontFace = f;
		l.BackFace = b;
		Put(f, l.Front);
		Put(b, l.Back);
		Draw(l);
		return l;
	}

	private Face Take()
	{
		if (spare.Count == 0)
		{
			return NewFace("Leaf", turning);
		}
		Face f = spare[spare.Count - 1];
		spare.RemoveAt(spare.Count - 1);
		f.G.SetActive(true);
		return f;
	}

	private void Spare(Leaf l)
	{
		foreach (object o in new[] { l.FrontFace, l.BackFace })
		{
			var f = (Face)o;
			f.G.SetActive(false);
			spare.Add(f);
		}
	}

	/// <summary>Let go: over it goes, or back.</summary>
	public void LetGo(Leaf l, bool over)
	{
		l.Held = 0;
		l.To = over == l.Forward ? 1 : 0;
	}

	private void Draw(Leaf l)
	{
		Vector2[] p = BookShape.Turn(l.T, BookShape.Level(true, at), BookShape.Level(false, at), Leaves.Count > 1 ? 0.5f : 0.8f);
		for (int i = 0; i < p.Length; i++)
		{
			p[i].y += LeafUp;
		}
		Shape((Face)l.FrontFace, p, true);
		Shape((Face)l.BackFace, p, false);
	}

	private void LeavesTick(float dt)
	{
		for (int i = 0; i < Leaves.Count; i++)
		{
			Leaf l = Leaves[i];
			if (l.Held != 0)
			{
				l.T = Mathf.Lerp(l.T, Mathf.Clamp01(l.Want), 1f - Mathf.Exp(-dt * 25f));
			}
			else
			{
				l.T = Mathf.MoveTowards(l.T, l.To, dt / Takes * (0.45f + 1.1f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(l.T))));
				if (i > 0)
				{
					// (never through the one ahead of it)
					float ahead = Leaves[i - 1].T;
					l.T = l.Forward ? Mathf.Min(l.T, ahead - 0.1f) : Mathf.Max(l.T, ahead + 0.1f);
				}
			}
			Draw(l);
		}
		while (Leaves.Count > 0 && Leaves[0].Held == 0 && Mathf.Abs(Leaves[0].T - Leaves[0].To) < 0.0005f)
		{
			Leaf l = Leaves[0];
			Leaves.RemoveAt(0);
			if (l.To == 1)
			{
				Put(pageL, l.Back);
			}
			else
			{
				Put(pageR, l.Front);
			}
			Spare(l);
			(l.To == (l.Forward ? 1 : 0) ? l.Landed : l.Undone)?.Invoke();
		}
	}

	// ---- the paper and the cover

	private void Bend()
	{
		if (Mathf.Abs(at - atMade) < 0.0015f)
		{
			return;
		}
		atMade = at;
		RestRight = BookShape.Rest(BookShape.Level(true, at));
		RestLeft = BookShape.Rest(BookShape.Level(false, at));
		Vector2[] left = BookShape.Mirror(RestLeft);
		Shape(pageR, RestRight, true);
		Shape(pageL, left, false);
		Fill(blockR, s => BookShape.Block(RestRight, s));
		Fill(blockL, s => BookShape.Block(left, s));
		TabsY = BookShape.Level(true, at) - 0.002f;
		if (tabCount > 0)
		{
			Fill(tabs, s =>
			{
				for (int i = 0; i < tabCount; i++)
				{
					BookShape.Tab(RestRight[BookShape.Steps].x, TabsY, BookShape.H * 0.5f - 0.006f - i * TabStep, TabStep - 0.0007f, i, tabCount, s);
				}
			});
		}
		openMade = -1f;
	}

	public bool IsOpen => open >= 1f;
	public bool IsShut => open <= 0f;

	public void Open(bool on) => openWant = on ? 1f : 0f;

	private void Swing()
	{
		if (Mathf.Abs(open - openMade) < 0.0005f)
		{
			return;
		}
		openMade = open;
		float shut = 180f * (1f - open * open * (3f - 2f * open)), pivot = (BookShape.Level(true, at) + BookShape.Level(false, at)) * 0.5f + 0.001f;
		Quaternion turn = Quaternion.Euler(0f, 0f, -shut);
		hinge.localRotation = turn;
		hinge.localPosition = new Vector3(0f, pivot, 0f) - turn * new Vector3(0f, pivot, 0f);
		spineG.SetActive(shut > 0.5f);
		if (shut > 0.5f)
		{
			// the cover's back, round from one board to the other
			Fill(spine, s =>
			{
				const int n = 12;
				float z = BookShape.High * 0.5f;
				for (int i = 0; i < n; i++)
				{
					float a = shut * i / n * Mathf.Deg2Rad, b = shut * (i + 1) / n * Mathf.Deg2Rad;
					Vector3 oa = new Vector3(-Mathf.Sin(a), -Mathf.Cos(a), 0f), ob = new Vector3(-Mathf.Sin(b), -Mathf.Cos(b), 0f), mid = new Vector3(0f, pivot, 0f), up = new Vector3(0f, 0f, z), n1 = (oa + ob).normalized;
					Vector3 pa = mid + oa * pivot, pb = mid + ob * pivot, ia = mid + oa * (pivot - BookShape.Board), ib = mid + ob * (pivot - BookShape.Board);
					s.Quad(pa + up, pb + up, pb - up, pa - up, n1);
					s.Quad(ia - up, ib - up, ib + up, ia + up, -n1);
					s.Quad(pa - up, pb - up, ib - up, ia - up, new Vector3(0f, 0f, -1f));
					s.Quad(ia + up, ib + up, pb + up, pa + up, new Vector3(0f, 0f, 1f));
				}
			});
		}
	}

	public void Glow(float value)
	{
		value = Mathf.Clamp01(value);
		if (Mathf.Abs(value - glow) < 0.001f)
		{
			return;
		}
		glow = value;
		foreach (Sheet s in sheets)
		{
			s.Glow.color = new Color(1f, 1f, 1f, value);
		}
	}

	/// <summary>Each frame; print: one page may be printed (not once it is on its way out).</summary>
	public void Tick(bool print)
	{
		float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
		open = Mathf.MoveTowards(open, openWant, dt / Takes);
		at = Mathf.Lerp(at, atWant, 1f - Mathf.Exp(-dt * 7f));
		if (Mathf.Abs(at - atWant) < 0.002f)
		{
			at = atWant;
		}
		Bend();
		Swing();
		LeavesTick(dt);
		if (!print)
		{
			return;
		}
		Sheet next = null;
		foreach (Sheet s in sheets)
		{
			s.Dirty |= s.Waits && Time.unscaledTime >= s.RetryAt;
			if (s.Dirty && (next == null || Shows(s) && !Shows(next)))
			{
				next = s;
			}
		}
		if (next != null)
		{
			Ink(next);
		}
	}

	public void Free()
	{
		if (!Gone(Root))
		{
			Object.Destroy(Root.gameObject);
		}
		foreach (Object o in mine)
		{
			if (!Gone(o))
			{
				o.TryCast<RenderTexture>()?.Release();
				Object.Destroy(o);
			}
		}
		mine.Clear();
		sheets.Clear();
	}
}
