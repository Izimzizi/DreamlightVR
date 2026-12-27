using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The watch's pages on the chest phone's screen (watch50; the phone itself is ChestPhone.cs). One set of pages: on the
// phone's screen while the phone is in a hand, or while it hangs at the chest and the pages aren't opened over the
// watch (a tap on the watch opens them there, as before; lowering the wrist puts them back on the phone). Laid out for
// an upright phone screen: a status row along the top (the HUD's energy bar as the flat HUD lays it out, the missed
// notes, the clock), the page under it (the game's own tracker whole, the game's effect entries stacked whole, the
// wallet, the pick-up list), the page dots and the camera icon in the bottom row. Touched with the other hand's index
// finger while it is in a hand: a slide across turns the page (one per touch), up or down scrolls, a tap on the
// camera icon opens the game's camera. (watch49's palm display and the pages on the phone tool are gone.)
internal static partial class Watch
{
	// the screen the pages are on now (its forward into the glass, its up the screen's top), its half size (world);
	// null: the pages are over the watch
	private static Transform screenSpot;
	private static float screenHalfW, screenHalfH;
	private static string screenHost = "";

	private static bool PagesOnScreen => screenSpot != null;
	private static Transform ScreenT => screenSpot != null ? screenSpot : spot;
	private static float ScreenW => screenSpot != null ? 2f * screenHalfW : 2f * faceHalfW * spot.lossyScale.x;
	private static float ScreenH => screenSpot != null ? 2f * screenHalfH : 2f * faceHalfH * spot.lossyScale.x;
	private static bool OnPhone => screenSpot != null && screenHost == "the phone";

	/// <summary>The touch this frame is on the phone's screen (it is in a hand and has the pages), not the watch.</summary>
	private static bool TouchOnPhone => OnPhone && ChestPhone.Held;

	private static Hand TouchHand => TouchOnPhone ? ChestPhone.FingerHand : Hand.Main;

	private static Transform hostQuad;
	private static Mesh hostMesh;
	private static Material hostMat;
	private static Texture2D hostTex;
	private static string hostDrawn = "";

	private static RawImage cameraIcon;
	private static Texture2D cameraTex;
	private static TextMeshProUGUI phoneClock, phoneBadge;

	/// <summary>Tick, after the watch is placed: which screen the pages are on this frame.</summary>
	private static void ScreensTick()
	{
		PlaceScreens();
	}

	/// <summary>AfterPose: again, after the phone is placed in this frame (the pages never trail it).</summary>
	private static void ScreensAfterPose()
	{
		if (Shown)
		{
			PlaceScreens();
		}
	}

	private static void PlaceScreens()
	{
		Transform t = ChestPhone.Screen(out float hw, out float hh);
		// in a hand it always has them; at the chest unless they're opened over the watch, or the pick-up list shows there
		// (it comes up as you raise the wrist: on the phone at your chest you didn't see it)
		if (t != null && (ChestPhone.Held || !open && !listUp))
		{
			screenHalfW = hw;
			screenHalfH = hh;
			SetHost(t, "the phone");
			HostQuad();
			return;
		}
		SetHost(null, "");
	}

	private static void SetHost(Transform t, string host)
	{
		if (host != screenHost)
		{
			Plugin.L.LogInfo("Watch: the pages " + (host.Length > 0 ? "on " + host : "over the watch"));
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
		if (t == null)
		{
			foreach (Component c in new Component[] { cameraIcon, phoneClock, phoneBadge })
			{
				if (c != null && !c.WasCollected && c.gameObject.activeSelf)
				{
					c.gameObject.SetActive(false);
				}
			}
		}
	}

	// the screen's face behind the pages: navy in a lavender rim, round cornered as the phone's glass, the energy bar
	// along its top; opaque (the phone's painted screen doesn't show through)
	private static void HostQuad()
	{
		if (hostQuad == null || hostQuad.WasCollected)
		{
			GameObject g = new GameObject("VR_PagesScreenFace");
			KeepOnReset.Keep(g);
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
		// the texture's pad round the screen (DrawScreen)
		int tw = 320, th = Mathf.Clamp(Mathf.RoundToInt(tw * screenHalfH / Mathf.Max(1e-6f, screenHalfW) / 8f) * 8, 64, 1024);
		float padW = (tw + 2f * TexPad) / tw, padH = (th + 2f * TexPad) / th;
		// placed on the screen's spot each time (not parented: the phone's model is scaled)
		hostQuad.SetPositionAndRotation(screenSpot.position, screenSpot.rotation);
		hostQuad.localScale = new Vector3(2f * screenHalfW * padW, 2f * screenHalfH * padH, 1f);
		if (!hostQuad.gameObject.activeSelf)
		{
			hostQuad.gameObject.SetActive(true);
		}
		hostTexW = tw;
		hostTexH = th;
	}

	private static int hostTexW = 320, hostTexH = 584;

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
		// the phone's corners, and the bar short of the right end (the missed notes and the clock are there)
		// (watch51: 5 mm clear of the glass's edges, the screen being 8.4 cm wide: the energy icon 0.10 in, the bar
		// ending short of the missed-notes badge)
		screenCorner = ChestPhone.CornerShare;
		screenBarEnd = 0.04f;
		screenIconX = -0.40f;
		screenIconY = PhoneIconY;
		try
		{
			DrawScreen(ref hostTex, hostTexW, hostTexH, "VR_PagesScreenTex");
		}
		finally
		{
			screenCorner = 0.05f;
			screenBarEnd = 0.46f;
			screenIconX = -0.44f;
			screenIconY = 0.075f;
		}
		if (hostMat.mainTexture != hostTex)
		{
			hostMat.mainTexture = hostTex;
		}
	}

	// ---- the phone's own rows: status along the top, dots and camera at the bottom ----

	// the bottom row's height (pages px)
	// the bottom row (dots, camera icon) and the status row's middle (a share of the width down from the top): every
	// piece 5 mm (30 px, 1 px = 0.164 mm) clear of the glass's edges (watch50 showed them touching it)
	private const float PhoneBottomRow = 108f, PhoneIconY = 0.095f, PhoneMargin = 30f;

	private static float BarPx => ScreenBarBand * ScreenPageWidth;

	/// <summary>ScreenPageLayout on the phone: the clock and the missed notes in the status row (over the pages' top, where
	/// the bar is drawn), the dots and the camera icon in the bottom row.</summary>
	private static void PhoneRows()
	{
		float rowY = pageH * 0.5f + BarPx - PhoneIconY * ScreenPageWidth;
		if (phoneClock == null || phoneClock.WasCollected)
		{
			phoneClock = Label(pagesRoot, "Clock", Vector2.zero, 30f, UiLook.Frame);
			phoneClock.rectTransform.sizeDelta = new Vector2(110f, 44f);
			phoneClock.alignment = TextAlignmentOptions.Right;
			phoneBadge = Label(pagesRoot, "MissedNotes", Vector2.zero, 28f, UiLook.Gold);
			phoneBadge.rectTransform.sizeDelta = new Vector2(70f, 44f);
			phoneBadge.alignment = TextAlignmentOptions.Center;
		}
		phoneClock.text = DateTime.Now.ToString("HH:mm");
		phoneClock.rectTransform.anchoredPosition = new Vector2(ScreenPageWidth * 0.5f - PhoneMargin - 55f, rowY);
		phoneClock.gameObject.SetActive(true);
		int missed = noteView != null && noteView.Now == null ? notes.Count : 0;
		phoneBadge.text = missed > 9 ? "9+" : missed.ToString();
		phoneBadge.rectTransform.anchoredPosition = new Vector2(ScreenPageWidth * 0.5f - PhoneMargin - 150f, rowY);
		phoneBadge.gameObject.SetActive(missed > 0);
		float dots = -pageH * 0.5f + PhoneBottomRow * 0.5f;
		dot0.rectTransform.anchoredPosition = new Vector2(-32f, dots);
		dot1.rectTransform.anchoredPosition = new Vector2(0f, dots);
		dot2.rectTransform.anchoredPosition = new Vector2(32f, dots);
		CameraIcon();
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

	// in the bottom row's left
	private static Vector2 CameraIconAt => new Vector2(-ScreenPageWidth * 0.5f + PhoneMargin + CameraIconW * 0.5f, -pageH * 0.5f + PhoneMargin + CameraIconH * 0.5f);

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
		cameraIcon.gameObject.SetActive(OnPhone);
	}

	/// <summary>Tap: a tap on the phone's camera icon opens the game's camera (ChestPhone.CameraIcon).</summary>
	private static bool CameraTap()
	{
		if (!TouchOnPhone)
		{
			return false;
		}
		// the touch's start in the pages' pixels (the pages stand under the status row, their middle half a row lower)
		float s = VRRig.S, k = ScreenW / ScreenPageWidth, bar = ScreenBarBand * ScreenW;
		Vector2 px = new Vector2(touchFrom.x * s / k, (touchFrom.y * s + bar * 0.5f) / k);
		Vector2 d = px - CameraIconAt;
		bool hit = Mathf.Abs(d.x) <= CameraIconW * 0.5f + 18f && Mathf.Abs(d.y) <= CameraIconH * 0.5f + 18f;
		Plugin.L.LogInfo("Phone camera: a tap at (" + px.x.ToString("F0") + ", " + px.y.ToString("F0") + ") px, the icon at (" + CameraIconAt.x.ToString("F0") + ", " + CameraIconAt.y.ToString("F0")
			+ "): " + (hit ? "on it" : "not on it"));
		if (!hit)
		{
			return false;
		}
		Controls.Haptic(TouchHand, 0.3f, 0.05f);
		ChestPhone.CameraIcon();
		return true;
	}

	/// <summary>Hide: the screen's own parts away with the pages.</summary>
	private static void ScreensHide()
	{
		screenSpot = null;
		screenHost = "";
		if (hostQuad != null && !hostQuad.WasCollected)
		{
			hostQuad.gameObject.SetActive(false);
		}
	}
}
