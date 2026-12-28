using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// The tablet's body (watch38): a solid model built here, round the screen and the finger-button strip (the canvas
// lies on its front), held where the hand closes on it: a rounded slab 1 cm thick, navy, a thin gold line round its
// front, a 4 cm thumb rest on the left with an oval dimple, the screen set 0.5 mm into the front; on the back an inset
// line and a gold four-point star. (watch38 also had a Storybook model; dropped after the test, the slate kept.)
// Sizes: the "tablet size" setting sets the width and height (the canvas), the thickness and the frames are real
// centimetres. Drawn with the game's own lit shader for clothing (PBR/PBR Clothing, what the watch on your wrist is
// drawn with), so it takes the world's light: its colour is its main texture times _Tint, metallic and smoothness
// from its maps texture's x and z (read from the shader's disassembly, .decomp/shaders/pbr_clothing). Our colours are
// a small swatch texture the mesh's UVs point into; one swatch row of maps (gold a little metallic).
//
// Held by its left edge, at the middle of its height, as a handle is held: the edge in the fist along the hand's grip
// line (thumb side up), the body running the palm's way out of the fist, the knuckles behind it (the fingers on its
// back, the thumb on its front, which faces back along the knuckles' way: toward you with the controller pointing
// ahead), placed on the hand's grip frame the way the hand is on its controller (HeldItem.GripPoseOn). watch38 had the
// front facing the palm's way, which put it 90 degrees off (the test's own fix: turned round the edge 60, the slider's
// most, and tipped 24). The fingers close until their pads meet the back, the thumb until it meets the front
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
	private static float S => VRRig.S;

	// ---- placing ----

	// The pose you tuned in watch40 (TabletTilt3 60, TabletGripHeight -0.2, the others 0), built in: with every grip
	// slider at 0 the tablet sits where it sat for you then; the sliders move it from there.
	private const float BaseTilt = 60f, BaseHeight = -0.2f;

	// the grip point on the model: its edge, at the grip height, half way through
	private static Vector3 GripLocal => GripAt(BaseHeight + Plugin.TabletGripHeight.Value);

	private static Vector3 GripAt(float height) => new Vector3(bodyL, (bodyB + bodyT) * 0.5f + (bodyT - bodyB) * Mathf.Clamp(height, -0.45f, 0.45f), (faceZ + backZ) * 0.5f);

	// where that point sits from the hand's grip point (the middle of the fist), in the hand's grip frame (x the palm's
	// way, z the knuckles'): the slab through the middle of the fist, its edge against the palm (1.5 cm back, a
	// handle's radius)
	private static Vector3 GripFromHand => new Vector3(-1.5f + Plugin.TabletGripPalm2.Value, 0f, Plugin.TabletGripAlong2.Value) * 0.01f;

	private static void Place(VRRig rig, Transform hand)
	{
		float k = Scale();
		root.localScale = new Vector3(k, k, k);
		BuildModel();
		HeldItem.GripPoseOn(true, out Vector3 g, out Quaternion w);
		// the tablet in the hand's frame: its right the palm's way, its up along the grip line, its back the knuckles'
		// way; then turned round its edge and tipped back (both round the grip point)
		Quaternion rot = w * Quaternion.AngleAxis(BaseTilt, Vector3.right) * Quaternion.AngleAxis(Plugin.TabletGripTurn2.Value, Vector3.up) * Quaternion.AngleAxis(Plugin.TabletTilt3.Value, Vector3.right);
		Vector3 at = g + w * GripFromHand * S;
		root.SetPositionAndRotation(at - rot * GripLocal, rot);
		PlaceModel();
		if (!poseChecked)
		{
			// proof that nothing moved: watch40's path with your values (tilt 60, height -0.2) and this path with the
			// sliders at 0, the tablet's middle and turn in the hand's frame
			poseChecked = true;
			Quaternion oldRot = w * Quaternion.AngleAxis(0f, Vector3.up) * Quaternion.AngleAxis(60f, Vector3.right);
			Vector3 oldPos = at - oldRot * GripAt(-0.2f);
			Quaternion newRot = w * Quaternion.AngleAxis(BaseTilt, Vector3.right) * Quaternion.AngleAxis(0f, Vector3.up) * Quaternion.AngleAxis(0f, Vector3.right);
			Vector3 newPos = at - newRot * GripAt(BaseHeight);
			Quaternion iw = Quaternion.Inverse(w);
			Plugin.L.LogInfo("Tablet: in the hand, watch40's path with your values: at " + (iw * (oldPos - g) / S * 100f).ToString("F2") + " cm, turned " + (iw * oldRot).eulerAngles.ToString("F1")
				+ "; the new defaults: at " + (iw * (newPos - g) / S * 100f).ToString("F2") + " cm, turned " + (iw * newRot).eulerAngles.ToString("F1")
				+ " (" + ((oldPos - newPos).magnitude < 1e-5f && Quaternion.Angle(oldRot, newRot) < 0.01f ? "the same" : "DIFFERENT") + ")");
		}
	}

	private static bool poseChecked;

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
	internal static bool FingerGrip(Transform bone, out Vector3 frontAt, out Vector3 frontOut, out Vector3 backAt, out Vector3 backOut)
	{
		frontAt = frontOut = backAt = backOut = Vector3.zero;
		if (state != State.Held || model == null || model.WasCollected || !model.gameObject.activeSelf || bone == null || !HeldItem.OnLeftController(bone))
		{
			return false;
		}
		Vector3 g = GripLocal;
		// The fingers posed are the game's hand bones, not the drawn hand: in first person the drawn body is a clone
		// whose hand is put on the controller, the game's skeleton stays elsewhere (watch40's record: the middle of
		// the fist 56 to 66 cm from the tablet, every curl 0). So the faces are taken into the game bone's space from
		// where its hand is drawn (HeldItem.HandTarget), as a tool's handle is (HeldItem.HandleFor).
		if (!ToBone(bone, out Matrix4x4 m))
		{
			return false;
		}
		frontAt = m.MultiplyPoint3x4(model.TransformPoint(new Vector3(g.x, g.y, faceZ)));
		backAt = m.MultiplyPoint3x4(model.TransformPoint(new Vector3(g.x, g.y, backZ)));
		frontOut = m.MultiplyVector(-model.forward).normalized;
		backOut = m.MultiplyVector(model.forward).normalized;
		return true;
	}

	// from the world where the hand is drawn to the world where the game's bone is: through the bone's space (the
	// drawn hand's target pose, mirrored across its thumb plane when the hand is drawn mirrored)
	internal static bool ToBone(Transform bone, out Matrix4x4 m)
	{
		m = Matrix4x4.identity;
		if (!HeldItem.HandTarget(bone, out Vector3 p, out Quaternion r))
		{
			return false;
		}
		Matrix4x4 toLocal = Matrix4x4.TRS(p, r, Vector3.one).inverse;
		Matrix4x4 fromLocal = Matrix4x4.TRS(bone.position, bone.rotation, Vector3.one);
		Matrix4x4 mirror = Matrix4x4.identity;
		HeldItem.GripFrame gf = HeldItem.Grip(bone);
		if (HeldItem.Mirrored(bone) && gf != null && gf.Ok)
		{
			Vector3 n = gf.T.normalized;
			// I - 2 n n^T
			mirror.m00 = 1f - 2f * n.x * n.x; mirror.m01 = -2f * n.x * n.y; mirror.m02 = -2f * n.x * n.z;
			mirror.m10 = -2f * n.y * n.x; mirror.m11 = 1f - 2f * n.y * n.y; mirror.m12 = -2f * n.y * n.z;
			mirror.m20 = -2f * n.z * n.x; mirror.m21 = -2f * n.z * n.y; mirror.m22 = 1f - 2f * n.z * n.z;
		}
		m = fromLocal * mirror * toLocal;
		return true;
	}

	/// <summary>Fingers' record: a point of the game's bone (world) where it is drawn, in the tablet's axes.</summary>
	internal static string InTabletFromBone(Transform bone, Vector3 world)
	{
		return ToBone(bone, out Matrix4x4 m) ? InTablet(m.inverse.MultiplyPoint3x4(world)) : "-";
	}

	/// <summary>Fingers' record: a world point in the tablet's own axes (cm from the left edge's grip point: x along its
	/// width, y up, z toward its back) and how far it is from the nearer face (+ outside the body).</summary>
	internal static string InTablet(Vector3 world)
	{
		if (model == null || model.WasCollected)
		{
			return "-";
		}
		Vector3 l = model.InverseTransformPoint(world);
		Vector3 g = GripLocal;
		float toFront = (faceZ - l.z) / S, toBack = (l.z - backZ) / S;
		float face = Mathf.Abs(toFront) < Mathf.Abs(toBack) ? toFront : toBack;
		return "(" + ((l.x - g.x) / S * 100f).ToString("F1") + ", " + ((l.y - g.y) / S * 100f).ToString("F1") + ", " + ((l.z - g.z) / S * 100f).ToString("F1") + ") cm, "
			+ (face * 100f).ToString("F1") + " cm " + (Mathf.Abs(toFront) < Mathf.Abs(toBack) ? "from the front" : "from the back");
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
			TouchStop.Near(Hand.Main, 0f, front);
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
		float k = Scale();
		string key = "slate " + k.ToString("F6");
		if (key == modelKey && model != null && !model.WasCollected)
		{
			return;
		}
		modelKey = key;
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

		Mesh old = modelFilter.sharedMesh;
		modelFilter.sharedMesh = m.Make("VR_TabletSlate");
		if (old != null && !old.WasCollected)
		{
			Object.Destroy(old);
		}
		Plugin.L.LogInfo("Tablet: model Slate, " + ((bodyR - bodyL) / S * 100f).ToString("F1") + " x " + ((bodyT - bodyB) / S * 100f).ToString("F1")
			+ " x " + ((backZ - faceZ) / S * 100f).ToString("F1") + " cm, " + m.Count + " vertices, held at its left edge");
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

	// the game's lit clothing shader with our swatches (the watch's material's shader if it can't be found by name);
	// the plain sprite shader (unlit) only if neither is there
	private static bool modelLit;
	private static float litTryAt;
	private static Texture2D mainSwatches;

	// The lit shader isn't loaded when the tablet is first made on entering the world (watch38: the body was made
	// 200 lines of log before the watch's clothing loaded, and stayed on the fallback): tried again every 2 s until
	// it is found, by name, on the watch's material, or among the loaded shaders.
	private static Material modelMatOn;

	private static void RetryLit()
	{
		if (model == null || model.WasCollected)
		{
			return;
		}
		Material want = SharedBody();
		if (!ReferenceEquals(want, modelMatOn))
		{
			modelMatOn = want;
			model.GetComponent<MeshRenderer>().sharedMaterial = want;
		}
	}

	internal static Shader LitShader()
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

	// one-pixel pictures, kept: the same few colours each time the pot's card, the crate and the book are made
	private static readonly Dictionary<(float, float, float, float, bool), Texture2D> onePixels = new Dictionary<(float, float, float, float, bool), Texture2D>();

	private static Texture2D One(Color c, bool linear)
	{
		var key = (c.r, c.g, c.b, c.a, linear);
		if (!onePixels.TryGetValue(key, out Texture2D t) || t == null)
		{
			t = Util.Keep(new Texture2D(1, 1, TextureFormat.RGBA32, false, linear));
			t.SetPixel(0, 0, c);
			t.Apply();
			onePixels[key] = t;
		}
		return t;
	}

	/// <summary>One plain matt colour with the game's lit clothing shader (unlit while that isn't loaded).</summary>
	internal static Material PlainLit(Color colour, string name)
	{
		Shader sh = LitShader();
		if (sh == null)
		{
			return Util.MakeUnlitMaterial(colour, 2000);
		}
		Material m = new Material(sh) { name = name };
		m.SetTexture("_MainTex", One(colour, false));
		m.SetTexture("_MapsTex", One(new Color(0f, 0f, 0.15f, 1f), true));
		m.SetTexture("_BumpMap", One(new Color(1f, 0.5f, 1f, 0.5f), true));
		m.SetTexture("_DecalTex", Texture2D.blackTexture);
		m.SetTexture("_DecalMaps", Texture2D.blackTexture);
		m.SetColor("_Tint", Color.white);
		return m;
	}

	private static Material BodyMaterial()
	{
		if (modelMat != null && !modelMat.WasCollected)
		{
			return modelMat;
		}
		if (mainSwatches == null)
		{
			mainSwatches = Util.Keep(Swatches(SwatchColour, false));
		}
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

		// a band round a line along x (at y 0, z zc) from x0 to x1: its outside at radius r, its inside r - t, its edges
		public void Band(float x0, float x1, float zc, float r, float t, Swatch s)
		{
			const int Steps = 48;
			float ri = r - t;
			for (int k = 0; k < Steps; k++)
			{
				float a0 = 360f * k / Steps * Mathf.Deg2Rad, a1 = 360f * (k + 1) / Steps * Mathf.Deg2Rad;
				// a = 0 toward the slab (-z from the line)
				Vector3 d0 = new Vector3(0f, Mathf.Sin(a0), -Mathf.Cos(a0)), d1 = new Vector3(0f, Mathf.Sin(a1), -Mathf.Cos(a1));
				Vector3 c = new Vector3(0f, 0f, zc);
				Vector3 o0 = c + d0 * r, o1 = c + d1 * r, i0 = c + d0 * ri, i1 = c + d1 * ri;
				Vector3 X0 = new Vector3(x0, 0f, 0f), X1 = new Vector3(x1, 0f, 0f);
				Quad(Vert(o0 + X0, d0, s), Vert(o1 + X0, d1, s), Vert(o1 + X1, d1, s), Vert(o0 + X1, d0, s), d0 + d1);
				Quad(Vert(i0 + X0, -d0, s), Vert(i1 + X0, -d1, s), Vert(i1 + X1, -d1, s), Vert(i0 + X1, -d0, s), -(d0 + d1));
				Quad(Vert(o0 + X0, Vector3.left, s), Vert(o1 + X0, Vector3.left, s), Vert(i1 + X0, Vector3.left, s), Vert(i0 + X0, Vector3.left, s), Vector3.left);
				Quad(Vert(o0 + X1, Vector3.right, s), Vert(o1 + X1, Vector3.right, s), Vert(i1 + X1, Vector3.right, s), Vert(i0 + X1, Vector3.right, s), Vector3.right);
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

	/// <summary>The tablet's body material (the game's lit clothing shader once it is loaded, tried every 2 s until
	/// then).</summary>
	internal static Material SharedBody()
	{
		if (!modelLit && Time.unscaledTime >= litTryAt)
		{
			litTryAt = Time.unscaledTime + 2f;
			if (LitShader() != null)
			{
				modelMat = null;
			}
		}
		return BodyMaterial();
	}
}
