using System;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Screens of their own for the watch's pages (watch49): nothing drawn on the body, so no sleeve, armour or glove hides
// them. The watch stays as it is; while one of these is up the pages are on it instead of over the watch (one set of
// pages, the same code the armband used: the energy bar along the screen's top, the tracker scaled whole, one effect
// at a time, the wallet in cells; a slide across turns the page, one per touch, up or down steps through effects).
//
// - The palm display ([UI] PalmDisplay): hold the off hand open, palm up (its normal within [UI] PalmAngle degrees of
//   up, toward your eyes, the grip not held) for [UI] PalmDelay s: a small Dreamlight orb (gold in a cyan glow) forms
//   over the palm and the display rises out of it to [UI] PalmHeight cm above the palm, [UI] PalmSize cm wide, facing
//   your eyes. Turning the palm away, lowering it or closing the hand sinks it back into the orb, which fades. The main
//   hand's index finger touches it, as the watch.
// - The phone (the game's own phone tool, held name acc_phone; [UI] PhoneScreen): while it is out its screen shows the
//   pages, on the side of the phone that faces you, sized from the phone's drawn mesh (its renderer's box: the thinnest
//   side is its face; [UI] PhoneScreenFill % of the face). The other hand's index finger touches it. A camera icon in
//   its lower left corner presses the use-tool button once (ToolSwing.PressUse: the same press as the button, which
//   makes the game's Phone.UseTool open its camera); the button still works as before.
// The phone wins over the palm display, the palm display over the pages over the watch.
internal static partial class Watch
{
	// the screen the pages are on now (its forward points into the screen, its up is the screen's top), its half
	// size in world units; null: the pages are over the watch (or on the armband)
	private static Transform screenSpot;
	private static float screenHalfW, screenHalfH;
	private static string screenHost = "";

	private static bool PagesOnScreen => armApplied || screenSpot != null;
	private static Transform ScreenT => screenSpot != null ? screenSpot : spot;
	private static float ScreenW => screenSpot != null ? 2f * screenHalfW : 2f * faceHalfW * spot.lossyScale.x;
	private static float ScreenH => screenSpot != null ? 2f * screenHalfH : 2f * faceHalfH * spot.lossyScale.x;
	private static Hand TouchHand => screenHost == "the phone" ? phoneFinger : Hand.Main;

	private static Transform hostT, hostQuad;
	private static Mesh hostMesh;
	private static Material hostMat;
	private static Texture2D hostTex;
	private static string hostDrawn = "";

	// ---- the palm display ----
	private static bool palmUp;
	private static float palmSince = -1f, palmLowSince = -1f, palmRise;
	private static Transform orb;
	private static Transform orbIn, orbOut;
	private static string palmWhy = "";

	// ---- the phone ----
	private static Renderer phoneR;
	private static Hand phoneFinger = Hand.Off;
	private static RawImage cameraIcon;
	private static Texture2D cameraTex;

	/// <summary>Tick, after the watch is placed: which screen the pages are on this frame.</summary>
	private static void ScreensTick()
	{
		PlaceScreens();
	}

	/// <summary>AfterPose: the screens again, in the same step as the body (they don't trail it).</summary>
	private static void ScreensAfterPose()
	{
		if (Shown)
		{
			PlaceScreens();
		}
	}

	private static void PlaceScreens()
	{
		VRRig rig = VRRig.I;
		if (rig == null || rig.Head == null)
		{
			SetHost(null, "");
			return;
		}
		if (PhoneScreen(rig))
		{
			Orb(false, Vector3.zero);
			return;
		}
		if (PalmScreen(rig))
		{
			return;
		}
		SetHost(null, "");
	}

	private static void SetHost(Transform t, string host)
	{
		if (host != screenHost)
		{
			Plugin.L.LogInfo("Watch: the pages " + (host.Length > 0 ? "on " + host : "back over the watch"));
			screenHost = host;
			scroll = 0f;
			fxIndex = 0;
			hostDrawn = "";
		}
		screenSpot = t;
		if (hostQuad != null && !hostQuad.WasCollected)
		{
			hostQuad.gameObject.SetActive(t != null);
		}
		if (cameraIcon != null && !cameraIcon.WasCollected)
		{
			cameraIcon.gameObject.SetActive(t != null && host == "the phone");
		}
	}

	// the off hand open, palm up toward the eyes: the display over it
	private static bool PalmScreen(VRRig rig)
	{
		Transform off = rig.OffHand, head = rig.Head;
		if (!Plugin.PalmDisplay.Value || off == null || SettingsMenu.Open)
		{
			palmUp = false;
			palmSince = -1f;
			palmRise = 0f;
			Orb(false, Vector3.zero);
			return false;
		}
		float now = Time.unscaledTime;
		// the back of the off hand (where a watch sits) is -x of the left hand's grip pose (Gestures.Wrist): its palm +x
		Vector3 palm = off.right;
		Vector3 toHead = (head.position - off.position).normalized;
		float upAngle = Vector3.Angle(palm, Vector3.up);
		float grip = Controls.Grip(Hand.Off);
		float facing = Vector3.Dot(palm, toHead);
		float limit = Mathf.Clamp(Plugin.PalmAngle.Value, 10f, 80f);
		bool want = upAngle <= limit && grip < 0.35f && facing > -0.3f;
		bool drop = upAngle > limit + 12f || grip > 0.5f || facing < -0.45f;
		string why = upAngle > limit ? "palm " + upAngle.ToString("F0") + " degrees from up (" + limit.ToString("F0") + " allowed)" : grip >= 0.35f ? "hand closed (grip " + grip.ToString("F2") + ")"
			: facing <= -0.3f ? "palm turned away from your eyes" : "palm up";
		if (!palmUp)
		{
			palmSince = want ? (palmSince < 0f ? now : palmSince) : -1f;
			if (palmSince >= 0f && now - palmSince >= Mathf.Clamp(Plugin.PalmDelay.Value, 0f, 2f))
			{
				palmUp = true;
				palmLowSince = -1f;
				Plugin.L.LogInfo("Palm display: open (palm " + upAngle.ToString("F0") + " degrees from up, grip " + grip.ToString("F2") + ", facing your eyes " + facing.ToString("F2") + ")");
			}
		}
		else
		{
			palmLowSince = drop ? (palmLowSince < 0f ? now : palmLowSince) : -1f;
			if (palmLowSince >= 0f && now - palmLowSince >= 0.12f)
			{
				palmUp = false;
				palmSince = -1f;
				Plugin.L.LogInfo("Palm display: closed (" + why + ")");
			}
		}
		if (why != palmWhy && !palmUp && want != (palmWhy == "palm up"))
		{
			Plugin.Verbose("Palm display: " + why);
		}
		palmWhy = why;
		palmRise = Mathf.MoveTowards(palmRise, palmUp ? 1f : 0f, Time.unscaledDeltaTime / 0.2f);
		float s = VRRig.S;
		Vector3 baseP = off.position + palm * (0.03f * s);
		Vector3 orbP = baseP + Vector3.up * (0.04f * s);
		if (palmRise <= 0f)
		{
			Orb(false, orbP);
			return false;
		}
		Orb(true, orbP);
		float e = palmRise * palmRise * (3f - 2f * palmRise);
		Vector3 top = baseP + Vector3.up * (Mathf.Clamp(Plugin.PalmHeight.Value, 4f, 25f) * 0.01f * s);
		Vector3 c = Vector3.Lerp(orbP, top, e);
		float w = Mathf.Clamp(Plugin.PalmSize.Value, 4f, 20f) * 0.01f * s * Mathf.Lerp(0.2f, 1f, e);
		Transform t = HostT();
		Vector3 look = c - head.position;
		t.SetPositionAndRotation(c, Quaternion.LookRotation(look.sqrMagnitude > 1e-8f ? look : head.forward, Vector3.up));
		screenHalfW = w * 0.5f;
		screenHalfH = w * 0.34f;
		SetHost(t, "the palm display");
		HostQuad();
		return true;
	}

	// the phone out: its screen on the side that faces you
	private static bool PhoneScreen(VRRig rig)
	{
		Renderer r = Plugin.PhoneScreen.Value ? HeldItem.PhoneRenderer() : null;
		if (r == null)
		{
			phoneR = null;
			return false;
		}
		SkinnedMeshRenderer sk = r.TryCast<SkinnedMeshRenderer>();
		Transform space = sk != null && sk.rootBone != null ? sk.rootBone : r.transform;
		Bounds lb = r.localBounds;
		Vector3 ls = space.lossyScale;
		Vector3 size = Vector3.Scale(lb.size, new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z)));
		int thin = size.x <= size.y && size.x <= size.z ? 0 : size.y <= size.z ? 1 : 2;
		int a1 = (thin + 1) % 3, a2 = (thin + 2) % 3;
		Vector3 centre = space.TransformPoint(lb.center);
		Vector3 n = space.TransformDirection(Axis(thin)).normalized;
		Vector3 head = rig.Head.position;
		if (Vector3.Dot(n, head - centre) < 0f)
		{
			n = -n;
		}
		Vector3 d1 = space.TransformDirection(Axis(a1)).normalized, d2 = space.TransformDirection(Axis(a2)).normalized;
		// the screen's top: the side of the face more toward world up
		bool firstUp = Mathf.Abs(Vector3.Dot(d1, Vector3.up)) >= Mathf.Abs(Vector3.Dot(d2, Vector3.up));
		Vector3 up = firstUp ? d1 : d2;
		up = Vector3.Dot(up, Vector3.up) < 0f ? -up : up;
		float hSize = firstUp ? Get(size, a1) : Get(size, a2), wSize = firstUp ? Get(size, a2) : Get(size, a1);
		float fill = Mathf.Clamp(Plugin.PhoneScreenFill.Value, 40f, 100f) / 100f;
		Transform t = HostT();
		Vector3 face = centre + n * (Get(size, thin) * 0.5f + 0.002f * VRRig.S);
		up = Vector3.ProjectOnPlane(up, n).normalized;
		t.SetPositionAndRotation(face, Quaternion.LookRotation(-n, up));
		screenHalfW = wSize * fill * 0.5f;
		screenHalfH = hSize * fill * 0.5f;
		// the finger: the hand further from the phone (the other holds it)
		Transform main = rig.MainHand, off = rig.OffHand;
		phoneFinger = main != null && off != null && (main.position - face).sqrMagnitude < (off.position - face).sqrMagnitude ? Hand.Off : Hand.Main;
		if (r != phoneR)
		{
			phoneR = r;
			float cm = 100f / VRRig.S;
			Plugin.L.LogInfo("Phone screen: from the phone's drawn mesh " + r.name + " (" + (sk != null ? "skinned" : "mesh") + "): its box " + (size.x * cm).ToString("F1") + " x " + (size.y * cm).ToString("F1") + " x "
				+ (size.z * cm).ToString("F1") + " cm, the face across its " + "xyz"[thin] + " side; the screen " + (screenHalfW * 2f * cm).ToString("F1") + " x " + (screenHalfH * 2f * cm).ToString("F1")
				+ " cm on the side facing you; touched with the " + (phoneFinger == Hand.Main ? "main" : "off") + " hand; camera icon " + (CameraTexture() != null ? "drawn" : "missing"));
		}
		SetHost(t, "the phone");
		HostQuad();
		CameraIcon();
		return true;
	}

	private static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

	private static float Get(Vector3 v, int i) => i == 0 ? v.x : i == 1 ? v.y : v.z;

	private static Transform HostT()
	{
		if (hostT == null || hostT.WasCollected)
		{
			hostT = new GameObject("VR_PagesScreen").transform;
			Object.DontDestroyOnLoad(hostT.gameObject);
		}
		return hostT;
	}

	// the screen's face behind the pages: navy in a lavender rim, the energy bar along its top (as the armband's)
	private static void HostQuad()
	{
		if (hostQuad == null || hostQuad.WasCollected)
		{
			GameObject g = new GameObject("VR_PagesScreenFace");
			hostQuad = g.transform;
			hostMesh = new Mesh { name = "VR_PagesScreenQuad" };
			hostMesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
			hostMesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
			// white vertex colours: the fallback sprite shader multiplies by them (a mesh without any is invisible)
			hostMesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
			hostMesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
			hostMesh.RecalculateBounds();
			g.AddComponent<MeshFilter>().sharedMesh = hostMesh;
			hostMat = Util.MakeUnlitMaterial(Color.white, 2999);
			g.AddComponent<MeshRenderer>().sharedMaterial = hostMat;
			g.layer = 5;
			hostDrawn = "";
		}
		if (hostQuad.parent == null || hostQuad.parent.Pointer != hostT.Pointer)
		{
			hostQuad.SetParent(hostT, false);
		}
		// the texture's pad round the screen (DrawScreen)
		int tw = 256, th = Mathf.Clamp(Mathf.RoundToInt(tw * screenHalfH / Mathf.Max(1e-6f, screenHalfW) / 8f) * 8, 64, 1024);
		float padW = (tw + 2f * TexPad) / tw, padH = (th + 2f * TexPad) / th;
		hostQuad.localPosition = Vector3.zero;
		hostQuad.localRotation = Quaternion.identity;
		hostQuad.localScale = new Vector3(2f * screenHalfW * padW, 2f * screenHalfH * padH, 1f);
		hostQuad.gameObject.SetActive(true);
		hostTexW = tw;
		hostTexH = th;
	}

	private static int hostTexW = 256, hostTexH = 176;

	/// <summary>Face: the screen's texture drawn again when the bar or the screen's shape changes.</summary>
	private static void ScreenFace(string state)
	{
		if (screenSpot == null || hostMat == null)
		{
			return;
		}
		string key = state + "/" + hostTexW + "x" + hostTexH;
		if (key == hostDrawn && hostTex != null && !hostTex.WasCollected)
		{
			return;
		}
		hostDrawn = key;
		DrawScreen(ref hostTex, hostTexW, hostTexH, "VR_PagesScreenTex");
		if (hostMat.mainTexture != hostTex)
		{
			hostMat.mainTexture = hostTex;
		}
	}

	// the Dreamlight orb over the palm: a gold core in a soft cyan glow, breathing a little
	private static void Orb(bool on, Vector3 at)
	{
		if (!on)
		{
			if (orb != null && !orb.WasCollected && orb.gameObject.activeSelf)
			{
				orb.gameObject.SetActive(false);
			}
			return;
		}
		if (orb == null || orb.WasCollected)
		{
			orb = new GameObject("VR_PalmOrb").transform;
			Object.DontDestroyOnLoad(orb.gameObject);
			Mesh sphere = SphereMesh();
			orbIn = OrbPart(sphere, new Color(1f, 0.882f, 0.6f, 0.95f), 3001);
			orbOut = OrbPart(sphere, new Color(0.212f, 0.78f, 0.996f, 0.22f), 3002);
		}
		orb.gameObject.SetActive(true);
		orb.position = at;
		float s = VRRig.S, pulse = 1f + 0.06f * Mathf.Sin(Time.unscaledTime * 4f);
		float grow = Mathf.Clamp01(palmRise * 3f);
		orbIn.localScale = Vector3.one * (0.022f * s * pulse * grow);
		orbOut.localScale = Vector3.one * (0.036f * s * (2f - pulse) * grow);
	}

	private static Transform OrbPart(Mesh sphere, Color c, int queue)
	{
		GameObject g = new GameObject("VR_PalmOrbPart");
		g.transform.SetParent(orb, false);
		g.AddComponent<MeshFilter>().sharedMesh = sphere;
		g.AddComponent<MeshRenderer>().sharedMaterial = Util.MakeUnlitMaterial(c, queue);
		g.layer = 5;
		return g.transform;
	}

	// a unit sphere of our own (the primitive's copied), with white vertex colours for the fallback shader
	private static Mesh SphereMesh()
	{
		GameObject p = GameObject.CreatePrimitive(PrimitiveType.Sphere);
		Mesh m = Object.Instantiate(p.GetComponent<MeshFilter>().sharedMesh);
		Object.Destroy(p);
		m.name = "VR_PalmOrbSphere";
		var cols = new Color[m.vertexCount];
		for (int i = 0; i < cols.Length; i++)
		{
			cols[i] = Color.white;
		}
		m.colors = cols;
		return m;
	}

	// ---- the camera icon on the phone ----

	private static Texture2D CameraTexture()
	{
		if (cameraTex != null && !cameraTex.WasCollected)
		{
			return cameraTex;
		}
		// a camera drawn in gold: a rounded body, a bump on top, a lens ring
		const int W = 64, H = 48;
		cameraTex = new Texture2D(W, H, TextureFormat.RGBA32, false) { name = "VR_CameraIcon", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
		var pix = new Color[W * H];
		Color gold = UiLook.Gold, none = new Color(gold.r, gold.g, gold.b, 0f);
		for (int y = 0; y < H; y++)
		{
			for (int x = 0; x < W; x++)
			{
				float px = x + 0.5f - W * 0.5f, py = y + 0.5f - H * 0.45f;
				float body = Cover(RoundRect(px / W, py / W, 0.46f, 0.3f, 0.08f), W);
				float bump = Cover(RoundRect((px + 10f) / W, (py - 17f) / W, 0.12f, 0.08f, 0.03f), W);
				float r = Mathf.Sqrt(px * px + py * py);
				float lens = Mathf.Clamp01(r - 6f) * Mathf.Clamp01(11.5f - r);
				float hole = Mathf.Clamp01(13.5f - r) * (1f - lens);
				float a = Mathf.Clamp01(Mathf.Max(body, bump) - hole);
				pix[y * W + x] = a > 0f ? new Color(gold.r, gold.g, gold.b, a) : none;
			}
		}
		cameraTex.SetPixels(pix);
		cameraTex.Apply(false, false);
		return cameraTex;
	}

	private const float CameraIconW = 64f, CameraIconH = 48f;

	private static Vector2 CameraIconAt => new Vector2(-ArmPageWidth * 0.5f + 46f, -pageH * 0.5f + 32f);

	private static void CameraIcon()
	{
		if (pagesRoot == null || pagesRoot.WasCollected)
		{
			return;
		}
		if (cameraIcon == null || cameraIcon.WasCollected)
		{
			GameObject g = new GameObject("CameraIcon");
			g.transform.SetParent(pagesRoot, false);
			cameraIcon = g.AddComponent<RawImage>();
			cameraIcon.texture = CameraTexture();
			cameraIcon.raycastTarget = false;
			cameraIcon.rectTransform.sizeDelta = new Vector2(CameraIconW, CameraIconH);
		}
		cameraIcon.rectTransform.anchoredPosition = CameraIconAt;
		cameraIcon.transform.SetAsLastSibling();
		cameraIcon.gameObject.SetActive(true);
	}

	/// <summary>Tap: a tap on the phone's camera icon presses the use-tool button once (the game's camera).</summary>
	private static bool CameraTap()
	{
		if (screenHost != "the phone" || screenSpot == null)
		{
			return false;
		}
		// the touch's start in the pages' pixels (the pages stand under the bar, their middle half a bar lower)
		float s = VRRig.S, k = ScreenW / ArmPageWidth, bar = ArmBarBand * ScreenW;
		Vector2 px = new Vector2(touchFrom.x * s / k, (touchFrom.y * s + bar * 0.5f) / k);
		Vector2 d = px - CameraIconAt;
		if (Mathf.Abs(d.x) > CameraIconW * 0.5f + 18f || Mathf.Abs(d.y) > CameraIconH * 0.5f + 18f)
		{
			return false;
		}
		ToolSwing.PressUse();
		Controls.Haptic(phoneFinger, 0.3f, 0.05f);
		Plugin.L.LogInfo("Phone camera: the camera icon tapped at (" + px.x.ToString("F0") + ", " + px.y.ToString("F0") + ") px: pressed use-tool once (ToolSwing.PressUse, as the button; the game's Phone.UseTool opens the camera)");
		return true;
	}

	/// <summary>Hide: the screens' own parts away with the watch.</summary>
	private static void ScreensHide()
	{
		screenSpot = null;
		screenHost = "";
		palmUp = false;
		palmRise = 0f;
		foreach (Transform t in new[] { hostQuad, orb })
		{
			if (t != null && !t.WasCollected)
			{
				t.gameObject.SetActive(false);
			}
		}
	}
}
