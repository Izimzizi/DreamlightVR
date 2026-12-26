using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Prints a BookLayout into a texture, once each time it changes (not every frame), with smaller copies of it so that it
// stays calm from afar. Drawn by a command buffer with the plain UI shader and the game's font, no camera.
internal static class BookPress
{
	/// <summary>A picture by its address: false while it is still loading; no texture: there is none.</summary>
	public delegate bool Pictures(string address, out Texture tex, out Rect uv);

	private static Material plain, solid;
	private static Mesh unit;
	private static MaterialPropertyBlock block;
	private static bool known, turned, saidFont;
	private static readonly Dictionary<string, Texture> shapes = new Dictionary<string, Texture>();
	private static readonly Dictionary<(float, float, float), Mesh> boxes = new Dictionary<(float, float, float), Mesh>();
	private static readonly Dictionary<(string, float, bool, float), Vector2> sizes = new Dictionary<(string, float, bool, float), Vector2>();
	private static readonly List<TextMeshPro> texts = new List<TextMeshPro>();
	private static Transform holder;

	private static bool Gone(Object o) => o is null || o.WasCollected || o == null;

	public static RenderTexture NewPaper(int w, int h)
	{
		var t = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "VR_Paper", hideFlags = HideFlags.DontSave, useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear, anisoLevel = 8, wrapMode = TextureWrapMode.Clamp };
		t.Create();
		return t;
	}

	private static TextMeshPro TextAt(int i)
	{
		if (Gone(holder))
		{
			texts.Clear();
			holder = new GameObject("VR_BookType").transform;
			Object.DontDestroyOnLoad(holder.gameObject);
		}
		while (texts.Count <= i)
		{
			TextMeshPro t = UiLook.Text(holder, "", 10f, Vector2.one, Vector3.zero);
			t.richText = false;
			t.enableWordWrapping = true;
			t.GetComponent<MeshRenderer>().enabled = false;
			texts.Add(t);
		}
		return texts[i];
	}

	/// <summary>BookLayout.Measure with the game's font.</summary>
	public static Vector2 Measure(string s, float size, bool bold, float width)
	{
		var key = (s, size, bold, width);
		if (sizes.TryGetValue(key, out Vector2 v))
		{
			return v;
		}
		if (sizes.Count > 6000)
		{
			sizes.Clear();
		}
		TextMeshPro t = TextAt(0);
		t.fontSize = size * 10f;
		t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
		return sizes[key] = t.GetPreferredValues(s, width, 100000f);
	}

	private static void Prepare()
	{
		if (block != null && !Gone(plain) && !Gone(solid) && !Gone(unit) && known)
		{
			return;
		}
		Shader ui = Shader.Find("UI/Default");
		if (ui == null)
		{
			throw new NotSupportedException("no plain shader");
		}
		block = new MaterialPropertyBlock();
		plain = Util.Keep(new Material(ui) { color = Color.white });
		plain.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
		// (writes only how solid the picture is: the lit shader may read that)
		solid = Util.Keep(new Material(ui) { color = Color.white });
		solid.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
		solid.SetFloat("_ColorMask", (float)ColorWriteMask.Alpha);
		unit = Util.Keep(MeshOf(new[] { 0f, 1f }, new[] { 0f, 1f }, new[] { 0f, 1f }, new[] { 0f, 1f }));
		if (known)
		{
			return;
		}
		// which way up the graphics card has it: a mark in the upper half, read back
		RenderTexture rt = RenderTexture.GetTemporary(16, 16, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear), was = RenderTexture.active;
		Texture2D t = new Texture2D(16, 16, TextureFormat.RGBA32, false, true);
		CommandBuffer cmd = new CommandBuffer { name = "DreamlightVR print" };
		try
		{
			cmd.SetRenderTarget(new RenderTargetIdentifier(rt));
			cmd.ClearRenderTarget(false, true, new Color(0f, 0f, 0f, 0f));
			cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(0f, 1f, 0f, 1f, -1f, 1f));
			cmd.DrawMesh(unit, Matrix4x4.TRS(new Vector3(0f, 0.5f, 0f), Quaternion.identity, new Vector3(1f, 0.5f, 1f)), plain, 0, 0);
			Graphics.ExecuteCommandBuffer(cmd);
			RenderTexture.active = rt;
			t.ReadPixels(new Rect(0, 0, 16, 16), 0, 0, false);
			bool low = t.GetPixel(8, 3).a > 0.5f, high = t.GetPixel(8, 12).a > 0.5f;
			if (low == high)
			{
				throw new NotSupportedException("the test print can't be read (" + low + ")");
			}
			turned = low;
			known = true;
			Plugin.L.LogInfo("Cook book: it prints" + (turned ? ", turned over" : ""));
		}
		finally
		{
			RenderTexture.active = was;
			cmd.Release();
			RenderTexture.ReleaseTemporary(rt);
			Object.Destroy(t);
		}
	}

	// a grid of lines x, y with the texture's u, v at them
	private static Mesh MeshOf(float[] x, float[] y, float[] u, float[] v)
	{
		var p = new List<Vector3>();
		var uv = new List<Vector2>();
		var white = new List<Color>();
		var t = new List<int>();
		for (int j = 0; j < y.Length; j++)
		{
			for (int i = 0; i < x.Length; i++)
			{
				p.Add(new Vector3(x[i], y[j], 0f));
				uv.Add(new Vector2(u[i], v[j]));
				white.Add(Color.white);
				if (i > 0 && j > 0)
				{
					int d = j * x.Length + i, c = d - 1, b = d - x.Length, a = b - 1;
					t.AddRange(new[] { a, c, d, a, d, b });
				}
			}
		}
		Mesh m = new Mesh { name = "VR_Print" };
		m.vertices = p.ToArray();
		m.uv = uv.ToArray();
		m.colors = white.ToArray();
		m.triangles = t.ToArray();
		return m;
	}

	// a rounded box of that size, its lower left corner at 0
	private static Mesh BoxMesh(float w, float h, float round)
	{
		var key = (Mathf.Round(w), Mathf.Round(h), Mathf.Round(round));
		if (boxes.TryGetValue(key, out Mesh m) && !Gone(m))
		{
			return m;
		}
		// (Shapes.RoundRect: 256 px, its corners 40 round, kept within 44)
		float c = Mathf.Min(round * 1.1f, Mathf.Min(w, h) * 0.5f);
		const float k = 44f / 256f;
		return boxes[key] = Util.Keep(MeshOf(new[] { 0f, c, w - c, w }, new[] { 0f, c, h - c, h }, new[] { 0f, k, 1f - k, 1f }, new[] { 0f, k, 1f - k, 1f }));
	}

	private static float Line(Vector2 p, Vector2 a, Vector2 b)
	{
		Vector2 d = b - a;
		return (p - a - d * Mathf.Clamp01(Vector2.Dot(p - a, d) / d.sqrMagnitude)).magnitude;
	}

	private static Texture ShapeOf(string name)
	{
		if (shapes.TryGetValue(name, out Texture t) && !Gone(t))
		{
			return t;
		}
		const float n = 256f;
		Sprite s = name switch
		{
			"disc" => Shapes.Make(256, (u, v) => (0.496f - new Vector2(u - 0.5f, v - 0.5f).magnitude) * n),
			"ring" => Shapes.Make(256, (u, v) => (0.033f - Mathf.Abs(new Vector2(u - 0.5f, v - 0.5f).magnitude - 0.46f)) * n),
			"dash" => Shapes.Make(256, (u, v) => Mathf.Min((0.022f - Mathf.Abs(new Vector2(u - 0.5f, v - 0.5f).magnitude - 0.47f)) * n, Mathf.Sin(Mathf.Atan2(v - 0.5f, u - 0.5f) * 14f) * 8f + 2f)),
			"star" => Shapes.Make(256, (u, v) =>
			{
				Vector2 p = new Vector2(u - 0.5f, v - 0.47f);
				float a = Mathf.Repeat(Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg + 36f, 72f) - 36f, r = p.magnitude;
				// (one half of one point: from its tip to the notch)
				Vector2 q = new Vector2(Mathf.Abs(Mathf.Sin(a * Mathf.Deg2Rad)), Mathf.Cos(a * Mathf.Deg2Rad)) * r, tip = new Vector2(0f, 0.5f), notch = new Vector2(Mathf.Sin(Mathf.PI / 5f), Mathf.Cos(Mathf.PI / 5f)) * 0.235f, d = (notch - tip).normalized;
				return (d.y * (q.x - tip.x) - d.x * (q.y - tip.y)) * n;
			}),
			"tick" => Shapes.Make(256, (u, v) => (0.085f - Mathf.Min(Line(new Vector2(u, v), new Vector2(0.12f, 0.48f), new Vector2(0.4f, 0.2f)), Line(new Vector2(u, v), new Vector2(0.4f, 0.2f), new Vector2(0.88f, 0.8f)))) * n),
			"arrow" => Shapes.Make(256, (u, v) => Mathf.Min(u - 0.2f, (0.9f - u) * 0.54f - Mathf.Abs(v - 0.5f) * 0.84f) * n),
			"shade" => Shapes.Make(256, (u, v) => Mathf.Pow(1f - u, 2.2f)),
			_ => throw new ArgumentException(name)
		};
		return shapes[name] = Util.Keep(s.texture);
	}

	/// <summary>Prints it. False: some pictures weren't there yet (left out).</summary>
	public static bool Print(BookLayout l, float w, float h, RenderTexture rt, Pictures pictures)
	{
		Prepare();
		bool all = true;
		CommandBuffer cmd = new CommandBuffer { name = "DreamlightVR print" };
		RenderTexture was = RenderTexture.active;
		try
		{
			cmd.SetRenderTarget(new RenderTargetIdentifier(rt));
			cmd.ClearRenderTarget(false, true, Color.white);
			cmd.SetViewProjectionMatrices(Matrix4x4.identity, turned ? Matrix4x4.Ortho(0f, w, h, 0f, -1f, 1f) : Matrix4x4.Ortho(0f, w, 0f, h, -1f, 1f));
			// (the font's shader sizes its edges by it; every camera sets its own again)
			cmd.SetGlobalVector("_ScreenParams", new Vector4(rt.width, rt.height, 1f + 1f / rt.width, 1f + 1f / rt.height));
			int n = 0;
			foreach (BookLayout.Op o in l.Ops)
			{
				Matrix4x4 at = Matrix4x4.TRS(new Vector3(o.X, h - o.Y - o.H, 0f), Quaternion.identity, new Vector3(o.W, o.H, 1f));
				switch (o.K)
				{
					case BookLayout.Kind.Box:
						if (o.Round > 0.5f)
						{
							Piece(cmd, BoxMesh(o.W, o.H, o.Round), Matrix4x4.TRS(new Vector3(o.X, h - o.Y - o.H, 0f), Quaternion.identity, Vector3.one), Shapes.RoundRect.texture, new Rect(0f, 0f, 1f, 1f), o.C);
						}
						else
						{
							Piece(cmd, unit, at, Texture2D.whiteTexture, new Rect(0f, 0f, 1f, 1f), o.C);
						}
						break;
					case BookLayout.Kind.Shape:
						Piece(cmd, unit, at, ShapeOf(o.S), o.Flip ? new Rect(1f, 0f, -1f, 1f) : new Rect(0f, 0f, 1f, 1f), o.C);
						break;
					case BookLayout.Kind.Picture:
						if (!pictures(o.S, out Texture tex, out Rect uv))
						{
							all = false;
						}
						else if (!Gone(tex))
						{
							Piece(cmd, unit, at, tex, uv, o.C);
						}
						break;
					default:
						Letters(cmd, TextAt(++n), o, h);
						break;
				}
			}
			cmd.DrawMesh(unit, Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(w, h, 1f)), solid, 0, 0);
			Graphics.ExecuteCommandBuffer(cmd);
			rt.GenerateMips();
		}
		finally
		{
			RenderTexture.active = was;
			cmd.Release();
		}
		return all;
	}

	private static void Piece(CommandBuffer cmd, Mesh m, Matrix4x4 at, Texture tex, Rect uv, Color c)
	{
		block.Clear();
		block.SetTexture("_MainTex", tex);
		block.SetVector("_MainTex_ST", new Vector4(uv.width, uv.height, uv.x, uv.y));
		block.SetColor("_Color", c);
		cmd.DrawMesh(m, at, plain, 0, 0, block);
	}

	private static void Letters(CommandBuffer cmd, TextMeshPro t, BookLayout.Op o, float h)
	{
		t.rectTransform.sizeDelta = new Vector2(o.W + 1f, o.H + 2f);
		t.fontSize = o.Size * 10f;
		t.fontStyle = o.Bold ? FontStyles.Bold : FontStyles.Normal;
		t.alignment = o.Align < 0 ? TextAlignmentOptions.Left : o.Align > 0 ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
		Material font = t.fontSharedMaterial;
		bool face = font != null && font.HasProperty("_FaceColor");
		if (!saidFont)
		{
			saidFont = true;
			Plugin.L.LogInfo("Cook book: its type is " + (font != null ? font.shader.name : "without a material") + (face ? "" : ", coloured by its letters"));
		}
		t.color = face ? Color.white : o.C;
		t.text = o.S;
		t.ForceMeshUpdate(true, true);
		// (its colour through the shader, which takes it as the pictures' is taken)
		block.Clear();
		if (face)
		{
			block.SetColor("_FaceColor", o.C);
		}
		Matrix4x4 at = Matrix4x4.TRS(new Vector3(o.X + o.W * 0.5f, h - o.Y - o.H * 0.5f, 0f), Quaternion.identity, Vector3.one);
		if (t.mesh != null && t.mesh.vertexCount > 0)
		{
			cmd.DrawMesh(t.mesh, at, t.fontSharedMaterial, 0, 0, block);
		}
		// (letters from another font, and the bold ones where the game has a font of its own for them)
		foreach (TMP_SubMesh s in t.GetComponentsInChildren<TMP_SubMesh>(true))
		{
			if (s != null && s.mesh != null && s.mesh.vertexCount > 0 && s.sharedMaterial != null)
			{
				cmd.DrawMesh(s.mesh, at, s.sharedMaterial, 0, 0, block);
			}
		}
	}

	/// <summary>The type is put away (what is printed stays).</summary>
	public static void Rest()
	{
		if (!Gone(holder))
		{
			Object.Destroy(holder.gameObject);
		}
		holder = null;
		texts.Clear();
		sizes.Clear();
	}
}
