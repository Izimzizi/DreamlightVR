using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// The tablet's body ([UI] TabletModel, watch38): a solid model built here, round the screen and the finger-button strip
// (the canvas lies on its front), held where the hand closes on it.
//
// - Slate: a rounded slab 1 cm thick, navy, a thin gold line round its front, a 4 cm thumb rest on the left with an
//   oval dimple, the screen set 0.5 mm into the front; on the back an inset line and a gold four-point star.
// - Storybook: a closed hardcover book 2.4 cm thick: navy covers 3 mm thick standing 3 mm proud of a light page block,
//   a round slate-blue spine on the left with three gold bands, gold corner caps, a light page round the screen on
//   the front, a gold border and star on the back.
// Sizes: the "tablet size" setting sets the width and height (the canvas), the thickness and the frames are real
// centimetres. Drawn with the game's own lit shader for clothing (PBR/PBR Clothing, what the watch on your wrist is
// drawn with), so it takes the world's light: its colour is its main texture times _Tint, metallic and smoothness
// from its maps texture's x and z (read from the shader's disassembly, .decomp/shaders/pbr_clothing). Our colours are
// a small swatch texture the mesh's UVs point into; one swatch row of maps (gold a little metallic).
//
// Held by its edge (the slate's left edge, the book's spine), at the middle of its height: the edge lies along the
// hand's grip line (thumb side), the body runs the way the knuckles point, the front faces the palm's way (the thumb
// on it, the fingers on the back), placed on the hand's grip frame the way the hand is on its controller
// (HeldItem.GripPoseOn). The fingers close until their pads meet the back, the thumb until it meets the front
// (Fingers, FingerGrip), from the model's real thickness.
internal static partial class Tablet
{
	private enum Swatch { Navy, NavyLight, Gold, Page, Spine }

	private static readonly Color32[] SwatchColour =
	{
		new Color32(0x2A, 0x34, 0x4F, 255), new Color32(0x3A, 0x46, 0x6A, 255), new Color32(0xF8, 0xC0, 0x60, 255),
		new Color32(0xF6, 0xF7, 0xFD, 255), new Color32(0x5F, 0x62, 0x9F, 255)
	};

	// maps texture per swatch: x metallic, z smoothness
	private static readonly Color32[] SwatchMaps =
	{
		new Color32(0, 0, 90, 255), new Color32(0, 0, 70, 255), new Color32(150, 0, 170, 255), new Color32(0, 0, 30, 255), new Color32(0, 0, 60, 255)
	};

	private static Transform model;
	private static MeshFilter modelFilter;
	private static Material modelMat;
	private static string modelKey = "";
	private static bool modelLogged;

	// the built model, in its own space (the canvas's place and turn, metres): its outline, faces and grip
	private static float bodyL, bodyR, bodyB, bodyT, faceZ, backZ;
	private static Vector2 recessMin, recessMax;
	private static bool book;

	private static float S => VRRig.S;

	private static bool BookNow => Plugin.TabletModel.Value == "Storybook";

	// ---- placing ----

	// the grip point on the model: its edge, at the grip height, half way through
	private static Vector3 GripLocal => new Vector3(bodyL, (bodyB + bodyT) * 0.5f + (bodyT - bodyB) * Mathf.Clamp(Plugin.TabletGripHeight.Value, -0.45f, 0.45f), (faceZ + backZ) * 0.5f);

	// where that point sits from the hand's grip point, in the hand's grip frame (x the palm's way, z the knuckles'):
	// the slate's 1 cm slab with flat fingers lies a little behind the middle of the fist with its edge in the palm;
	// the book's spine (2.4 cm round) sits in the fist like a handle
	private static Vector3 GripFromHand => (book ? new Vector3(0f, 0f, -1.2f) : new Vector3(-1.6f, 0f, -0.8f)) * 0.01f
		+ new Vector3(Plugin.TabletGripPalm.Value, 0f, Plugin.TabletGripAlong.Value) * 0.01f;

	private static void Place(VRRig rig, Transform hand)
	{
		float k = Scale();
		root.localScale = new Vector3(k, k, k);
		BuildModel();
		HeldItem.GripPoseOn(true, out Vector3 g, out Quaternion w);
		// the tablet in the hand's frame: its right along the knuckles, its up along the grip line, its front the
		// palm's way; then turned round its edge and tipped back (both round the grip point)
		Quaternion rot = w * Quaternion.LookRotation(Vector3.left, Vector3.up)
			* Quaternion.AngleAxis(Plugin.TabletGripTurn.Value, Vector3.up) * Quaternion.AngleAxis(Plugin.TabletTilt2.Value, Vector3.right);
		Vector3 at = g + w * GripFromHand * S;
		root.SetPositionAndRotation(at - rot * GripLocal, rot);
		PlaceModel();
	}

	// at the hip, the way the hand reaching down takes it: its grip edge at the grab spot, the body hanging down,
	// the front toward you (the back with its star outward)
	private static void HipPose(Vector3 hip, Quaternion yaw, out Vector3 pos, out Quaternion rot)
	{
		rot = Quaternion.LookRotation(yaw * Vector3.left, yaw * Vector3.forward);
		pos = hip - rot * GripLocal;
	}

	private static void PlaceModel()
	{
		if (model != null && !model.WasCollected)
		{
			model.SetPositionAndRotation(root.position, root.rotation);
		}
	}

	private static void ShowModel(bool on)
	{
		if (model != null && !model.WasCollected && model.gameObject.activeSelf != on)
		{
			model.gameObject.SetActive(on);
		}
		if (on)
		{
			RetryLit();
			Report();
		}
	}

	// once per model and material, a second after it shows: what is drawn, where, with what, and what the eyes draw
	private static string reported = "";
	private static float shownAt = -1f;

	private static void Report()
	{
		string key = modelKey + (modelLit ? " lit" : " flat");
		if (key == reported)
		{
			return;
		}
		if (shownAt < 0f)
		{
			shownAt = Time.unscaledTime;
			return;
		}
		if (Time.unscaledTime - shownAt < 1f)
		{
			return;
		}
		reported = key;
		shownAt = -1f;
		try
		{
			MeshRenderer r = model.GetComponent<MeshRenderer>();
			Mesh mesh = modelFilter.sharedMesh;
			Material mat = r.sharedMaterial;
			var sb = new System.Text.StringBuilder("Tablet: model drawn? active " + model.gameObject.activeInHierarchy + ", layer " + model.gameObject.layer
				+ ", at " + model.position.ToString("F2") + ", bounds " + r.bounds.center.ToString("F2") + " size " + r.bounds.size.ToString("F3")
				+ ", renderer " + (r.enabled ? "on" : "off") + ", material " + (mat != null ? mat.name + " (" + (mat.shader != null ? mat.shader.name : "no shader") + ", queue " + mat.renderQueue + ")" : "none")
				+ ", " + (mesh != null ? mesh.vertexCount + " vertices, " + mesh.triangles.Length / 3 + " triangles" : "no mesh") + ", scale " + model.lossyScale.ToString("F2") + "; eyes:");
			VRRig rig = VRRig.I;
			for (int e = 0; rig?.Eyes != null && e < 2; e++)
			{
				Camera c = rig.Eyes[e];
				if (c != null)
				{
					sb.Append(' ').Append(c.name).Append(" mask 0x").Append(c.cullingMask.ToString("X8")).Append(((c.cullingMask >> model.gameObject.layer) & 1) != 0 ? " (draws its layer)" : " (NOT its layer)");
				}
			}
			Plugin.L.LogInfo(sb.ToString());
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Tablet: model report: " + ex.Message);
		}
	}

	/// <summary>
	/// Fingers: the held tablet's front and back faces for the hand on that bone (each a point and its outward way):
	/// the thumb closes to the front, the fingers to the back. False: the tablet isn't in that hand.
	/// </summary>
	internal static bool FingerGrip(Transform bone, out Vector3 frontAt, out Vector3 frontOut, out Vector3 backAt, out Vector3 backOut, out bool isBook)
	{
		frontAt = frontOut = backAt = backOut = Vector3.zero;
		isBook = book;
		if (state != State.Held || model == null || model.WasCollected || !model.gameObject.activeSelf || bone == null || !HeldItem.OnLeftController(bone))
		{
			return false;
		}
		Vector3 g = GripLocal;
		frontAt = model.TransformPoint(new Vector3(g.x, g.y, faceZ));
		backAt = model.TransformPoint(new Vector3(g.x, g.y, backZ));
		frontOut = -model.forward;
		backOut = model.forward;
		return true;
	}

	// the body is solid for the finger from in front, outside the screen's part (the screen has its own touch)
	private static bool bodyAbove;

	private static void BodySolid()
	{
		if (model == null || model.WasCollected || !model.gameObject.activeSelf || !TouchStop.Tip(Hand.Main, out Vector3 tip))
		{
			bodyAbove = false;
			return;
		}
		Vector3 l = model.InverseTransformPoint(tip);
		bool onBody = l.x > bodyL && l.x < bodyR && l.y > bodyB && l.y < bodyT;
		bool onScreen = l.x > recessMin.x && l.x < recessMax.x && l.y > recessMin.y && l.y < recessMax.y;
		float front = (faceZ - l.z) / S;
		if (!onBody || onScreen)
		{
			bodyAbove = false;
			return;
		}
		if (front > 0f)
		{
			bodyAbove = front < 0.12f;
			if (bodyAbove)
			{
				TouchStop.Near(Hand.Main);
			}
			return;
		}
		if (bodyAbove && front > -TouchStop.MaxDepth)
		{
			TouchStop.Want(Hand.Main, -model.forward * (-front) * S);
		}
		else
		{
			bodyAbove = false;
		}
	}

	// ---- building ----

	private static void BuildModel()
	{
		bool b = BookNow;
		float k = Scale();
		string key = (b ? "book " : "slate ") + k.ToString("F6");
		if (key == modelKey && model != null && !model.WasCollected)
		{
			return;
		}
		modelKey = key;
		book = b;
		if (model == null || model.WasCollected)
		{
			GameObject go = new GameObject("VR_TabletModel");
			KeepOnReset.Keep(go);
			Transform hb = HeldItem.BoneOn(true);
			go.layer = hb != null && !hb.WasCollected ? hb.gameObject.layer : 0;
			modelFilter = go.AddComponent<MeshFilter>();
			MeshRenderer r = go.AddComponent<MeshRenderer>();
			r.shadowCastingMode = ShadowCastingMode.Off;
			r.receiveShadows = true;
			r.sharedMaterial = BodyMaterial();
			model = go.transform;
			go.SetActive(false);
		}
		// the canvas's parts in metres (canvas units x k), from its middle
		float ch = (Height + Bezel + Chin) * 0.5f * k;
		float sx = Width * 0.5f * k;
		float sy0 = ((Chin - Bezel) * 0.5f - Height * 0.5f) * k, sy1 = ((Chin - Bezel) * 0.5f + Height * 0.5f) * k;
		float cm = 0.01f * S, mm = 0.001f * S;
		MeshBuild m = new MeshBuild();
		if (!b)
		{
			// the slab round the screen and the strip under it: 4 cm left (the thumb rest), 1 cm top and right, the strip
			// the bottom
			recessMin = new Vector2(-sx - 1.5f * mm, -ch + 8f * k);
			recessMax = new Vector2(sx + 1.5f * mm, sy1 + 1.5f * mm);
			bodyL = -sx - 4f * cm;
			bodyR = sx + 1f * cm;
			bodyT = sy1 + 1f * cm;
			bodyB = -ch - 0.5f * cm;
			faceZ = -0.5f * mm;
			backZ = faceZ + 1f * cm;
			Slate(m, cm, mm);
		}
		else
		{
			// a light page 1 cm round the screen (the strip on it), the cover's edge 6 mm round that, the spine left
			recessMin = new Vector2(-sx - 1f * cm, -ch);
			recessMax = new Vector2(sx + 1f * cm, sy1 + 1f * cm);
			bodyL = recessMin.x - 0.6f * cm - 3f * cm;
			bodyR = recessMax.x + 0.6f * cm;
			bodyT = recessMax.y + 0.6f * cm;
			bodyB = recessMin.y - 0.6f * cm;
			faceZ = -0.5f * mm;
			backZ = faceZ + 2.4f * cm;
			Book(m, cm, mm);
		}
		Mesh old = modelFilter.sharedMesh;
		modelFilter.sharedMesh = m.Make(b ? "VR_TabletStorybook" : "VR_TabletSlate");
		if (old != null && !old.WasCollected)
		{
			Object.Destroy(old);
		}
		Plugin.L.LogInfo("Tablet: model " + (b ? "Storybook" : "Slate") + ", " + ((bodyR - bodyL) / S * 100f).ToString("F1") + " x " + ((bodyT - bodyB) / S * 100f).ToString("F1")
			+ " x " + ((backZ - faceZ) / S * 100f).ToString("F1") + " cm, " + m.Count + " vertices, held at its " + (b ? "spine" : "left edge"));
	}

	private static void Slate(MeshBuild m, float cm, float mm)
	{
		float r = 1.2f * cm, bev = 1.5f * mm;
		Rect body = new Rect(bodyL, bodyB, bodyR - bodyL, bodyT - bodyB);
		Rect rec = new Rect(recessMin, recessMax - recessMin);
		float zr = 0.3f * mm;
		Loop recess = Loop.Round(rec, 2f * mm, 0f);
		// the front frame, its rounded edges, the sides, the back
		m.Ring(Loop.Round(body, r, bev), recess, faceZ, Vector3.back, Swatch.Navy);
		m.Edge(body, r, bev, faceZ, backZ, Swatch.Navy);
		m.Cap(Loop.Round(body, r, bev), backZ, Vector3.forward, Swatch.Navy);
		// the screen set into the front
		m.Wall(recess, faceZ, zr, true, Swatch.Navy);
		m.Cap(recess, zr, Vector3.back, Swatch.Navy);
		// the gold line round the front, a few mm in
		m.Ring(Loop.Round(body, r, 3f * mm), Loop.Round(body, r, 4.5f * mm), faceZ - 0.15f * mm, Vector3.back, Swatch.Gold);
		// the thumb rest's dimple, shaded as a shallow bowl
		m.Dimple(new Vector2(bodyL + 2f * cm, (bodyB + bodyT) * 0.5f), new Vector2(1.1f * cm, 2.2f * cm), faceZ - 0.1f * mm, Swatch.NavyLight);
		// the back: an inset line and a gold star
		m.Ring(Loop.Round(body, r, 15f * mm), Loop.Round(body, r, 17f * mm), backZ + 0.15f * mm, Vector3.forward, Swatch.NavyLight);
		m.Star(new Vector2((bodyL + bodyR) * 0.5f, (bodyB + bodyT) * 0.5f), 2f * cm, backZ + 0.2f * mm, Vector3.forward, Swatch.Gold);
	}

	private static void Book(MeshBuild m, float cm, float mm)
	{
		float t = backZ - faceZ, rs = t * 0.5f, cover = 3f * mm, proud = 3f * mm, spine = 3f * cm, corner = 0.5f * cm;
		float zr = 0.3f * mm;
		float cl = bodyL + rs;
		Rect covers = new Rect(cl, bodyB, bodyR - cl, bodyT - bodyB);
		Loop coverLoop = Loop.Round(covers, corner, 0f, rightOnly: true);
		Rect pageR = new Rect(recessMin, recessMax - recessMin);
		Loop page = Loop.Round(pageR, 2f * mm, 0f);
		// front cover: its face with the page set in, its edges, its inside
		m.Ring(coverLoop, page, faceZ, Vector3.back, Swatch.Navy);
		m.Wall(coverLoop, faceZ, faceZ + cover, false, Swatch.Navy);
		m.Cap(coverLoop, faceZ + cover, Vector3.forward, Swatch.Navy);
		m.Wall(page, faceZ, zr, true, Swatch.Navy);
		m.Cap(page, zr, Vector3.back, Swatch.Page);
		// back cover
		m.Wall(coverLoop, backZ - cover, backZ, false, Swatch.Navy);
		m.Cap(coverLoop, backZ - cover, Vector3.back, Swatch.Navy);
		m.Cap(coverLoop, backZ, Vector3.forward, Swatch.Navy);
		// the page block between, 3 mm in from the covers' edges
		m.Box(new Vector3(cl, bodyB + proud, faceZ + cover), new Vector3(bodyR - proud, bodyT - proud, backZ - cover), Swatch.Page);
		// the spine: half round over the whole thickness, its flat part on both covers, three gold bands
		Vector2 axis = new Vector2(cl, faceZ + rs);
		m.HalfRound(axis, rs, bodyB, bodyT, Swatch.Spine);
		m.Quad2(new Vector2(cl, bodyB), new Vector2(bodyL + spine, bodyT), faceZ - 0.15f * mm, Vector3.back, Swatch.Spine);
		m.Quad2(new Vector2(cl, bodyB), new Vector2(bodyL + spine, bodyT), backZ + 0.15f * mm, Vector3.forward, Swatch.Spine);
		float h = bodyT - bodyB;
		foreach (float at in new[] { bodyB + h * 0.12f, bodyB + h * 0.5f, bodyT - h * 0.12f })
		{
			float y0 = at - 2f * mm, y1 = at + 2f * mm;
			m.HalfRound(axis, rs + 0.25f * mm, y0, y1, Swatch.Gold, caps: false);
			m.Quad2(new Vector2(cl, y0), new Vector2(bodyL + spine, y1), faceZ - 0.25f * mm, Vector3.back, Swatch.Gold);
			m.Quad2(new Vector2(cl, y0), new Vector2(bodyL + spine, y1), backZ + 0.25f * mm, Vector3.forward, Swatch.Gold);
		}
		// gold corner caps on the outer corners, front and back
		float leg = 3f * cm, cut = corner * 0.293f;
		foreach (float z in new[] { faceZ - 0.2f * mm, backZ + 0.2f * mm })
		{
			Vector3 n = z < 0f ? Vector3.back : Vector3.forward;
			m.Tri(new Vector3(bodyR - cut, bodyT - cut, z), new Vector3(bodyR - leg, bodyT, z), new Vector3(bodyR, bodyT - leg, z), n, Swatch.Gold);
			m.Tri(new Vector3(bodyR - cut, bodyB + cut, z), new Vector3(bodyR - leg, bodyB, z), new Vector3(bodyR, bodyB + leg, z), n, Swatch.Gold);
		}
		// the back: a gold border 1.5 cm in and a gold star
		Rect backR = new Rect(bodyL + spine, bodyB, bodyR - bodyL - spine, bodyT - bodyB);
		m.Ring(Loop.Round(backR, corner, 15f * mm), Loop.Round(backR, corner, 17f * mm), backZ + 0.15f * mm, Vector3.forward, Swatch.Gold);
		m.Star(new Vector2((bodyL + spine + bodyR) * 0.5f, (bodyB + bodyT) * 0.5f), 2.25f * cm, backZ + 0.2f * mm, Vector3.forward, Swatch.Gold);
	}

	// the game's lit clothing shader with our swatches (the watch's material's shader if it can't be found by name);
	// the plain sprite shader (unlit) only if neither is there
	private static bool modelLit;
	private static float litTryAt;
	private static Texture2D mainSwatches;

	// The lit shader isn't loaded when the tablet is first made on entering the world (watch38: the body was made
	// 200 lines of log before the watch's clothing loaded, and stayed on the fallback): tried again every 2 s until
	// it is found, by name, on the watch's material, or among the loaded shaders.
	private static void RetryLit()
	{
		if (modelLit || Time.unscaledTime < litTryAt || model == null || model.WasCollected)
		{
			return;
		}
		litTryAt = Time.unscaledTime + 2f;
		if (LitShader() == null)
		{
			return;
		}
		modelMat = null;
		model.GetComponent<MeshRenderer>().sharedMaterial = BodyMaterial();
	}

	private static Shader LitShader()
	{
		Shader sh = Shader.Find("PBR/PBR Clothing");
		Material src = Watch.ModelMaterial;
		if (sh == null && src != null && src.shader != null && src.shader.name == "PBR/PBR Clothing")
		{
			sh = src.shader;
		}
		if (sh == null)
		{
			foreach (Shader s in Resources.FindObjectsOfTypeAll<Shader>())
			{
				if (s != null && s.name == "PBR/PBR Clothing")
				{
					sh = s;
					break;
				}
			}
		}
		return sh;
	}

	private static Material BodyMaterial()
	{
		if (modelMat != null && !modelMat.WasCollected)
		{
			return modelMat;
		}
		mainSwatches ??= Swatches(SwatchColour, false);
		Texture2D main = mainSwatches;
		Shader sh = LitShader();
		modelLit = sh != null;
		modelLogged = false;
		string how;
		if (sh != null)
		{
			modelMat = new Material(sh) { name = "VR_TabletBody" };
			modelMat.SetTexture("_MainTex", main);
			modelMat.SetTexture("_MapsTex", Swatches(SwatchMaps, true));
			Texture2D flat = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
			// the shader reads a normal map's x from red x alpha and y from green: flat = (0.5, 0.5)
			flat.SetPixel(0, 0, new Color(1f, 0.5f, 1f, 0.5f));
			flat.Apply();
			modelMat.SetTexture("_BumpMap", flat);
			modelMat.SetTexture("_DecalTex", Texture2D.blackTexture);
			modelMat.SetTexture("_DecalMaps", Texture2D.blackTexture);
			modelMat.SetColor("_Tint", Color.white);
			how = "the game's lit clothing shader (" + sh.name + ")";
		}
		else
		{
			modelMat = Util.MakeUnlitMaterial(Color.white, 2000);
			if (modelMat != null)
			{
				modelMat.mainTexture = main;
			}
			how = "the plain sprite shader (unlit): the game's lit clothing shader isn't loaded";
		}
		if (!modelLogged)
		{
			modelLogged = true;
			Plugin.L.LogInfo("Tablet: its body drawn with " + how);
		}
		return modelMat;
	}

	private const int SwatchPx = 4;

	private static Texture2D Swatches(Color32[] colours, bool linear)
	{
		Texture2D t = new Texture2D(colours.Length * SwatchPx, SwatchPx, TextureFormat.RGBA32, false, linear);
		t.filterMode = FilterMode.Point;
		t.wrapMode = TextureWrapMode.Clamp;
		Color32[] px = new Color32[colours.Length * SwatchPx * SwatchPx];
		for (int y = 0; y < SwatchPx; y++)
		{
			for (int x = 0; x < colours.Length * SwatchPx; x++)
			{
				px[y * colours.Length * SwatchPx + x] = colours[x / SwatchPx];
			}
		}
		t.SetPixels32(px);
		t.Apply(false, true);
		Object.DontDestroyOnLoad(t);
		return t;
	}

	// ---- the mesh pieces ----

	// a closed outline at z, each point with its outward way in the plane
	private sealed class Loop
	{
		public readonly List<Vector2> P = new List<Vector2>();
		public readonly List<Vector2> N = new List<Vector2>();

		public const int CornerSteps = 8;

		// a rounded rectangle, inset by d (corners radius r - d), counter-clockwise from the lower right corner; the
		// same number of points whatever its size, so two of them pair point by point; rightOnly: square left corners
		public static Loop Round(Rect rect, float r, float d, bool rightOnly = false)
		{
			Loop l = new Loop();
			float x0 = rect.xMin + d, x1 = rect.xMax - d, y0 = rect.yMin + d, y1 = rect.yMax - d;
			float rr = Mathf.Max(r - d, 0.0002f);
			rr = Mathf.Min(rr, (x1 - x0) * 0.5f, (y1 - y0) * 0.5f);
			Vector2[] centres =
			{
				new Vector2(x1 - rr, y0 + rr), new Vector2(x1 - rr, y1 - rr), new Vector2(x0 + rr, y1 - rr), new Vector2(x0 + rr, y0 + rr)
			};
			for (int c = 0; c < 4; c++)
			{
				bool square = rightOnly && c >= 2;
				for (int s = 0; s <= CornerSteps; s++)
				{
					float a = (c * 90f - 90f + 90f * s / CornerSteps) * Mathf.Deg2Rad;
					Vector2 n = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
					if (square)
					{
						Vector2 corner = c == 2 ? new Vector2(x0, y1) : new Vector2(x0, y0);
						l.P.Add(corner);
						l.N.Add(c == 2 ? (s < CornerSteps / 2 ? Vector2.up : Vector2.left) : (s < CornerSteps / 2 ? Vector2.left : Vector2.down));
						continue;
					}
					l.P.Add(centres[c] + n * rr);
					l.N.Add(n);
				}
			}
			return l;
		}
	}

	private sealed class MeshBuild
	{
		private readonly List<Vector3> v = new List<Vector3>();
		private readonly List<Vector3> n = new List<Vector3>();
		private readonly List<Vector2> uv = new List<Vector2>();
		private readonly List<int> tris = new List<int>();

		public int Count => v.Count;

		private static Vector2 Uv(Swatch s) => new Vector2(((int)s + 0.5f) / SwatchColour.Length, 0.5f);

		private int Vert(Vector3 p, Vector3 normal, Swatch s)
		{
			v.Add(p);
			n.Add(normal.normalized);
			uv.Add(Uv(s));
			return v.Count - 1;
		}

		// a triangle facing its normal (Unity draws the side its vertices go clockwise round)
		private void Face(int a, int b, int c, Vector3 want)
		{
			if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), want) < 0f)
			{
				(b, c) = (c, b);
			}
			tris.Add(a);
			tris.Add(b);
			tris.Add(c);
		}

		public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, Swatch s)
		{
			Face(Vert(a, normal, s), Vert(b, normal, s), Vert(c, normal, s), normal);
		}

		private void Quad(int a, int b, int c, int d, Vector3 want)
		{
			Face(a, b, c, want);
			Face(a, c, d, want);
		}

		public void Quad2(Vector2 min, Vector2 max, float z, Vector3 normal, Swatch s)
		{
			Quad(Vert(new Vector3(min.x, min.y, z), normal, s), Vert(new Vector3(max.x, min.y, z), normal, s),
				Vert(new Vector3(max.x, max.y, z), normal, s), Vert(new Vector3(min.x, max.y, z), normal, s), normal);
		}

		// the flat band between two outlines at z
		public void Ring(Loop outer, Loop inner, float z, Vector3 normal, Swatch s)
		{
			int c = outer.P.Count;
			for (int i = 0; i < c; i++)
			{
				int j = (i + 1) % c;
				if ((outer.P[i] - outer.P[j]).sqrMagnitude < 1e-12f && (inner.P[i] - inner.P[j]).sqrMagnitude < 1e-12f)
				{
					continue;
				}
				Quad(Vert(new Vector3(outer.P[i].x, outer.P[i].y, z), normal, s), Vert(new Vector3(outer.P[j].x, outer.P[j].y, z), normal, s),
					Vert(new Vector3(inner.P[j].x, inner.P[j].y, z), normal, s), Vert(new Vector3(inner.P[i].x, inner.P[i].y, z), normal, s), normal);
			}
		}

		// a flat face filling an outline (a fan from its middle; the outlines here are convex)
		public void Cap(Loop l, float z, Vector3 normal, Swatch s)
		{
			Vector2 mid = Vector2.zero;
			foreach (Vector2 p in l.P)
			{
				mid += p;
			}
			mid /= l.P.Count;
			int m = Vert(new Vector3(mid.x, mid.y, z), normal, s);
			int c = l.P.Count;
			for (int i = 0; i < c; i++)
			{
				int j = (i + 1) % c;
				if ((l.P[i] - l.P[j]).sqrMagnitude < 1e-12f)
				{
					continue;
				}
				Face(m, Vert(new Vector3(l.P[i].x, l.P[i].y, z), normal, s), Vert(new Vector3(l.P[j].x, l.P[j].y, z), normal, s), normal);
			}
		}

		// the side round an outline from z0 to z1, facing out (or in: a hole's walls)
		public void Wall(Loop l, float z0, float z1, bool inward, Swatch s)
		{
			int c = l.P.Count;
			for (int i = 0; i < c; i++)
			{
				int j = (i + 1) % c;
				if ((l.P[i] - l.P[j]).sqrMagnitude < 1e-12f)
				{
					continue;
				}
				Vector3 ni = (Vector3)(inward ? -l.N[i] : l.N[i]), nj = (Vector3)(inward ? -l.N[j] : l.N[j]);
				Vector3 want = ni + nj;
				Quad(Vert(new Vector3(l.P[i].x, l.P[i].y, z0), ni, s), Vert(new Vector3(l.P[j].x, l.P[j].y, z0), nj, s),
					Vert(new Vector3(l.P[j].x, l.P[j].y, z1), nj, s), Vert(new Vector3(l.P[i].x, l.P[i].y, z1), ni, s), want);
			}
		}

		// a slab's rounded edge: a quarter round of radius bev at the front and the back, the straight side between
		public void Edge(Rect body, float r, float bev, float zf, float zb, Swatch s)
		{
			const int Steps = 3;
			var rings = new List<(Loop l, float z, float side, float face)>();
			for (int k = 0; k <= Steps; k++)
			{
				float a = 90f * k / Steps * Mathf.Deg2Rad;
				rings.Add((Loop.Round(body, r, bev * (1f - Mathf.Sin(a))), zf + bev * (1f - Mathf.Cos(a)), Mathf.Sin(a), -Mathf.Cos(a)));
			}
			for (int k = Steps; k >= 0; k--)
			{
				float a = 90f * k / Steps * Mathf.Deg2Rad;
				rings.Add((Loop.Round(body, r, bev * (1f - Mathf.Sin(a))), zb - bev * (1f - Mathf.Cos(a)), Mathf.Sin(a), Mathf.Cos(a)));
			}
			for (int q = 0; q + 1 < rings.Count; q++)
			{
				var A = rings[q];
				var B = rings[q + 1];
				int c = A.l.P.Count;
				for (int i = 0; i < c; i++)
				{
					int j = (i + 1) % c;
					if ((A.l.P[i] - A.l.P[j]).sqrMagnitude < 1e-12f)
					{
						continue;
					}
					Vector3 nAi = (Vector3)(A.l.N[i] * A.side) + new Vector3(0f, 0f, A.face), nAj = (Vector3)(A.l.N[j] * A.side) + new Vector3(0f, 0f, A.face);
					Vector3 nBi = (Vector3)(B.l.N[i] * B.side) + new Vector3(0f, 0f, B.face), nBj = (Vector3)(B.l.N[j] * B.side) + new Vector3(0f, 0f, B.face);
					Quad(Vert(new Vector3(A.l.P[i].x, A.l.P[i].y, A.z), nAi, s), Vert(new Vector3(A.l.P[j].x, A.l.P[j].y, A.z), nAj, s),
						Vert(new Vector3(B.l.P[j].x, B.l.P[j].y, B.z), nBj, s), Vert(new Vector3(B.l.P[i].x, B.l.P[i].y, B.z), nBi, s), nAi + nAj + nBi + nBj);
				}
			}
		}

		// a box's sides and ends (not its front and back: the covers)
		public void Box(Vector3 min, Vector3 max, Swatch s)
		{
			Quad(Vert(new Vector3(max.x, min.y, min.z), Vector3.right, s), Vert(new Vector3(max.x, max.y, min.z), Vector3.right, s),
				Vert(new Vector3(max.x, max.y, max.z), Vector3.right, s), Vert(new Vector3(max.x, min.y, max.z), Vector3.right, s), Vector3.right);
			Quad(Vert(new Vector3(min.x, max.y, min.z), Vector3.up, s), Vert(new Vector3(max.x, max.y, min.z), Vector3.up, s),
				Vert(new Vector3(max.x, max.y, max.z), Vector3.up, s), Vert(new Vector3(min.x, max.y, max.z), Vector3.up, s), Vector3.up);
			Quad(Vert(new Vector3(min.x, min.y, min.z), Vector3.down, s), Vert(new Vector3(max.x, min.y, min.z), Vector3.down, s),
				Vert(new Vector3(max.x, min.y, max.z), Vector3.down, s), Vert(new Vector3(min.x, min.y, max.z), Vector3.down, s), Vector3.down);
		}

		// the left half of a round bar along y (axis at (x, z)), with its half-round ends
		public void HalfRound(Vector2 axis, float r, float y0, float y1, Swatch s, bool caps = true)
		{
			const int Steps = 12;
			int prev0 = -1, prev1 = -1;
			Vector3 prevN = Vector3.zero;
			for (int k = 0; k <= Steps; k++)
			{
				float a = (90f + 180f * k / Steps) * Mathf.Deg2Rad;
				Vector3 nn = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
				Vector3 p0 = new Vector3(axis.x + nn.x * r, y0, axis.y + nn.z * r);
				Vector3 p1 = new Vector3(p0.x, y1, p0.z);
				int i0 = Vert(p0, nn, s), i1 = Vert(p1, nn, s);
				if (prev0 >= 0)
				{
					Quad(prev0, i0, i1, prev1, prevN + nn);
				}
				prev0 = i0;
				prev1 = i1;
				prevN = nn;
			}
			if (!caps)
			{
				return;
			}
			foreach (float y in new[] { y0, y1 })
			{
				Vector3 up = y == y1 ? Vector3.up : Vector3.down;
				int m = Vert(new Vector3(axis.x, y, axis.y), up, s);
				for (int k = 0; k < Steps; k++)
				{
					float a0 = (90f + 180f * k / Steps) * Mathf.Deg2Rad, a1 = (90f + 180f * (k + 1) / Steps) * Mathf.Deg2Rad;
					Face(m, Vert(new Vector3(axis.x + Mathf.Cos(a0) * r, y, axis.y + Mathf.Sin(a0) * r), up, s),
						Vert(new Vector3(axis.x + Mathf.Cos(a1) * r, y, axis.y + Mathf.Sin(a1) * r), up, s), up);
				}
			}
		}

		// an oval facing the front, its normals leaning to its middle like a shallow bowl's
		public void Dimple(Vector2 c, Vector2 radii, float z, Swatch s)
		{
			const int Steps = 24;
			const float Lean = 0.45f;
			int m = Vert(new Vector3(c.x, c.y, z), Vector3.back, s);
			int[] ring = new int[Steps];
			for (int k = 0; k < Steps; k++)
			{
				float a = 360f * k / Steps * Mathf.Deg2Rad;
				Vector2 u = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
				ring[k] = Vert(new Vector3(c.x + u.x * radii.x, c.y + u.y * radii.y, z), new Vector3(-u.x * Lean, -u.y * Lean, -1f), s);
			}
			for (int k = 0; k < Steps; k++)
			{
				Face(m, ring[k], ring[(k + 1) % Steps], Vector3.back);
			}
		}

		// a four-point star (points r from its middle, its waist at a third of that)
		public void Star(Vector2 c, float r, float z, Vector3 normal, Swatch s)
		{
			int m = Vert(new Vector3(c.x, c.y, z), normal, s);
			int[] ring = new int[8];
			for (int k = 0; k < 8; k++)
			{
				float a = (90f + 45f * k) * Mathf.Deg2Rad;
				float d = k % 2 == 0 ? r : r * 0.3f;
				ring[k] = Vert(new Vector3(c.x + Mathf.Cos(a) * d, c.y + Mathf.Sin(a) * d, z), normal, s);
			}
			for (int k = 0; k < 8; k++)
			{
				Face(m, ring[k], ring[(k + 1) % 8], normal);
			}
		}

		public Mesh Make(string name)
		{
			Mesh mesh = new Mesh { name = name };
			mesh.vertices = v.ToArray();
			mesh.normals = n.ToArray();
			mesh.uv = uv.ToArray();
			// white vertex colours: the sprite shader (the fallback) multiplies by them, and a mesh without any was
			// drawn invisible (watch38; the mod's other meshes on that shader all set them)
			Color[] white = new Color[v.Count];
			for (int i = 0; i < white.Length; i++)
			{
				white[i] = Color.white;
			}
			mesh.colors = white;
			mesh.triangles = tris.ToArray();
			mesh.RecalculateTangents();
			mesh.RecalculateBounds();
			return mesh;
		}
	}
}
