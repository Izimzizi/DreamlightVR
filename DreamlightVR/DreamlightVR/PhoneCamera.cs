using System;
using System.Collections.Generic;
using System.Diagnostics;
using Definitions.Activities;
using HarmonyLib;
using Mdl.Avatar;
using Mdl.Ui;
using Mdl.Ui.Photo;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

/// <summary>
/// The camera in the held phone ([UI] PhoneCamera): the camera icon on its screen opens it. You stay in your own
/// view and can walk; the phone's screen is the viewfinder, drawn by a lens camera of ours at the phone's back
/// camera (or its front one, the selfie lens, which also draws your head: FullBody.SelfieHead), only while it is
/// open, at most [UI] PhoneCameraFps pictures a second. Upright in the hand it takes a tall picture, turned on its
/// side a wide one, always saved upright. Buttons on its screen for the other hand's finger: the shutter, the lens,
/// the bigger view (a hologram over the phone, [UI] PhoneHologram) and close; the holding hand's trigger shoots too.
///
/// A picture goes the game's own way, as watch51's record of its code and of a picture taken in VR showed:
///  - The game's picture is a centred crop of the game window at the end of the frame (PhotoView.TakePicture,
///    PhotoUtil.TakeSquareScreenCapture, ScreenCapture.CaptureScreenshotIntoRenderTexture), its size the photo
///    frame's (PhotoView.bgFormat: wide 1920 x 1080, tall 820 x 1026 at a 1920 x 1080 window) times the menu
///    canvas's scale, read off its transform; and what counts for photo tasks (PhotoView.ExtractItemsFromScreenshot,
///    sent as PictureTaken) is what the player camera (PhotoView._camera) sees through that frame at that moment.
///  - In VR the menu canvas draws on the VR screen's camera, so that scale was 0.001: the pictures were 2 x 1 pixels
///    and the frame the photo tasks looked through was 2 x 1 pixels wide. The window held the left eye (FrameSubmit
///    copies it there first at the end of the frame), and the player camera looked where the game's photo camera
///    pointed, not where your head did.
/// So at the shutter the lens draws the picture at the window's size; then the game's camera is opened out of
/// sight (its phone tool equipped and used, as its button does: Phone.UseToolAsync opens the photo menu), set to
/// the selfie or free mode and the tall or wide frame, and its own capture pressed (PhotoMenu.ActionCapture). For
/// that one call to TakePicture the player camera stands at the lens with its field of view and the menu canvas
/// has the scale the game's own canvas scaler gives the window (in place of 0.001); for its screen grab the
/// window holds the lens's picture (only the desktop window: nothing shows in the headset). Then the game's own
/// save (PhotoMenu.ActionSave: Pictures/Disney Dreamlight Valley) and close; the tool you had goes back.
/// </summary>
internal static class PhoneCamera
{
	// ---------- state ----------

	private static bool open, front, landscape, holo;
	private static Camera lens;
	private static RenderTexture vfRT, shotRT;
	private static float nextFrameAt, showUntil, flashAt = -10f, openedAt;
	private static int shotFrame = -1;
	private static bool shotWanted;

	// the shot handed to the game
	private enum Route { Idle, Equip, Opening, Mode, Format, Capture, Taking, Save, Closing }
	private static Route route;
	private static float routeAt, stepAt, shotAt;
	private static int tries;
	private static bool shotFront, shotLandscape, takeSeen, grabbed, routeFailed;
	private static Vector3 shotPos;
	private static Quaternion shotRot;
	private static float shotFov;
	private static Toolbox.ToolType prevTool;
	private static string routeNote = "";

	/// <summary>The camera is open (its viewfinder on the phone).</summary>
	internal static bool Active => open;

	/// <summary>A picture is being handed to the game: its photo menu is open out of sight. Game, ScreenPlace and
	/// ChestPhone treat it as no menu.</summary>
	internal static bool Busy => route != Route.Idle;

	/// <summary>GameControls: the holding hand's trigger is the shutter while the camera is open.</summary>
	internal static bool OwnsTrigger(Hand h) => open && ChestPhone.HeldBy(h);

	// ---------- the layer only the lens draws (the selfie head) ----------

	private static int layer = -1;

	/// <summary>A free (unnamed) layer below the VR screen's, for the selfie head; 0 when none is free.</summary>
	internal static int Layer
	{
		get
		{
			if (layer < 0)
			{
				layer = 0;
				for (int i = 30; i >= 8; i--)
				{
					if (i != UiPass.Layer && string.IsNullOrEmpty(LayerMask.LayerToName(i)))
					{
						layer = i;
						break;
					}
				}
				Plugin.L.LogInfo("Phone camera: the selfie head's layer " + layer + (layer == 0 ? " (no free layer: no selfie head)" : ""));
			}
			return layer;
		}
	}

	/// <summary>VRRig: layers the eyes never draw.</summary>
	internal static int HiddenFromEyes => layer > 0 ? 1 << layer : 0;

	// ---------- the game's photo frame ----------

	// the frame's size in the menu canvas's units for each format (wide, tall), as watch51 recorded them at a
	// 1920 x 1080 window; replaced by what the game's photo view holds whenever it runs
	private static Vector2 frameWide = new Vector2(1920f, 1080f), frameTall = new Vector2(820f, 1026f);

	// what the photo view offers here (GetAvailablePhotoModeTypes)
	private static readonly List<PhotoModeType> offered = new List<PhotoModeType>();
	private static PhotoView view;
	private static int viewFrame = -1;
	private static bool selfieRecorded;
	private static PhotoModeType modePressedIn;
	private static float modePressedAt;

	// ---------- open / close ----------

	internal static void Open()
	{
		if (open)
		{
			return;
		}
		if (!ChestPhone.Held || !Game.FirstPerson || Game.InMenu || Busy)
		{
			Plugin.L.LogInfo("Phone camera: not opened (" + (!ChestPhone.Held ? "the phone isn't in a hand" : !Game.FirstPerson ? "not in your own view" : Game.InMenu ? "a menu is open" : "the last picture is still on its way") + ")");
			return;
		}
		try
		{
			if (!Make())
			{
				return;
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Phone camera: could not open: " + ex);
			Drop();
			return;
		}
		open = true;
		front = false;
		holo = Plugin.PhoneHologram.Value;
		openedAt = Time.unscaledTime;
		nextFrameAt = 0f;
		showUntil = 0f;
		costN = 0;
		costTicks = 0;
		costAt = Time.unscaledTime + 10f;
		Show(true);
		Controls.Haptic(ChestPhone.Holder, 0.25f, 0.04f);
		Plugin.L.LogInfo("Phone camera: open, the back lens; viewfinder " + vfRT.width + " x " + vfRT.height + " at " + Fps().ToString("F0") + " a second at most, field of view " + Plugin.PhoneCameraFov.Value.ToString("F0")
			+ ", the window " + Screen.width + " x " + Screen.height + ", the menu canvas's own scale for it " + FlatScale(out string how).ToString("F3") + " (" + how + "), the hologram " + (holo ? "on" : "off"));
	}

	internal static void Close(string why)
	{
		if (!open)
		{
			return;
		}
		open = false;
		Plugin.L.LogInfo("Phone camera: closed (" + why + ")" + (Busy ? ", the picture on its way is still handed to the game" : ""));
		Show(false);
		if (lens != null && !lens.WasCollected)
		{
			lens.enabled = false;
		}
		FullBody.SelfieHead(false, Layer);
		selfieRecorded = false;
		if (!Busy)
		{
			ReleaseTextures();
		}
	}

	private static float Fps() => Mathf.Clamp(Plugin.PhoneCameraFps.Value, 5f, 30f);

	// ---------- every frame (ChestPhone.Tick, Update) ----------

	internal static void Tick()
	{
		try
		{
			if (open)
			{
				string why = !Plugin.PhoneCamera.Value ? "switched off" : !ChestPhone.Held ? "the phone was let go" : Game.CutsceneOn ? "a cutscene" : !Game.InWorld || MenuTheater.Active ? "loading or the title"
					: Game.InMenu && !Busy ? "a menu opened" : !Game.FirstPerson && !Busy ? "not in your own view" : null;
				if (why != null)
				{
					Close(why);
				}
				else if (Controls.Pressed(ChestPhone.Holder, Btn.Trigger))
				{
					Shutter("the trigger of the hand holding it");
				}
			}
			if (Busy)
			{
				Step();
			}
			if (open && Time.unscaledTime >= costAt)
			{
				costAt = Time.unscaledTime + 10f;
				Plugin.L.LogInfo("Phone camera: the lens drew " + costN + " pictures in 10 s, " + (costN > 0 ? (costTicks * 1000.0 / Stopwatch.Frequency / costN).ToString("F2") : "-") + " ms each on the CPU (its render, begin to end)");
				costN = 0;
				costTicks = 0;
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Phone camera: " + ex);
			if (Busy)
			{
				Abort("an error");
			}
			Close("an error");
		}
	}

	// ---------- the screen's buttons (Watch: a tap on the phone while the camera is open) ----------

	private enum Btn2 { None, Shutter, Flip, Holo, Close }

	// in the screen's frame (x right, y up, the phone upright), shares of its half width / height
	private static Vector2 ButtonAt(Btn2 b, float hw, float hh)
	{
		switch (b)
		{
		case Btn2.Shutter: return new Vector2(0f, -0.80f * hh);
		case Btn2.Flip: return new Vector2(0.62f * hw, -0.80f * hh);
		case Btn2.Holo: return new Vector2(-0.62f * hw, -0.80f * hh);
		default: return new Vector2(0.68f * hw, 0.86f * hh);
		}
	}

	private static float ButtonR(Btn2 b, float hw) => b == Btn2.Shutter ? 0.19f * hw : b == Btn2.Close ? 0.12f * hw : 0.14f * hw;

	/// <summary>Watch: a tap on the held phone's screen while the camera is open, at that point of the screen (world
	/// metres from its middle, x right, y its top).</summary>
	internal static void Tap(Vector2 at)
	{
		if (ChestPhone.Screen(out float hw, out float hh) == null)
		{
			return;
		}
		Btn2 hit = Btn2.None;
		float best = float.MaxValue;
		foreach (Btn2 b in new[] { Btn2.Shutter, Btn2.Flip, Btn2.Holo, Btn2.Close })
		{
			float d = (at - ButtonAt(b, hw, hh)).magnitude;
			if (d <= ButtonR(b, hw) + 0.08f * hw && d < best)
			{
				best = d;
				hit = b;
			}
		}
		Plugin.L.LogInfo("Phone camera: a tap at (" + (at.x / hw).ToString("F2") + ", " + (at.y / hh).ToString("F2") + ") of the screen's half size: " + (hit == Btn2.None ? "no button" : "the " + hit + " button"));
		Controls.Haptic(ChestPhone.FingerHand, 0.3f, 0.04f);
		switch (hit)
		{
		case Btn2.Shutter:
			Shutter("the shutter button");
			break;
		case Btn2.Flip:
			front = !front;
			Plugin.L.LogInfo("Phone camera: the " + (front ? "front (selfie)" : "back") + " lens");
			break;
		case Btn2.Holo:
			holo = !holo;
			Plugin.PhoneHologram.Value = holo;
			Plugin.L.LogInfo("Phone camera: the hologram " + (holo ? "on" : "off"));
			break;
		case Btn2.Close:
			Close("its close button");
			break;
		}
	}

	private static void Shutter(string how)
	{
		if (Busy)
		{
			Plugin.L.LogInfo("Phone camera: " + how + " pressed, the last picture is still being handed to the game (" + route + ")");
			Controls.Haptic(ChestPhone.Holder, 0.1f, 0.02f);
			return;
		}
		shotWanted = true;
		Plugin.L.LogInfo("Phone camera: " + how + ": a picture, the " + (front ? "front" : "back") + " lens, " + (landscape ? "wide" : "tall"));
	}

	// ---------- the lens, the viewfinder, the hologram (ChestPhone.AfterPose, VRRig.BeforeRender) ----------

	internal static void AfterPose()
	{
		try
		{
			if (Busy)
			{
				HideGameParts(true);
			}
			if (!open)
			{
				if (lens != null && !lens.WasCollected && lens.enabled)
				{
					lens.enabled = false;
				}
				return;
			}
			Place();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Phone camera: placing: " + ex.Message);
			Close("an error");
		}
	}

	private static void Place()
	{
		if (lens == null || lens.WasCollected || vfRT == null || vfRT.WasCollected || rootGo == null || rootGo.WasCollected)
		{
			Close("its lens or screen was lost (a scene change?)");
			return;
		}
		Transform spot = ChestPhone.Screen(out float hw, out float hh);
		if (spot == null || !ChestPhone.Lens(front, out Vector3 pos, out Vector3 dir, out Vector3 top, out Vector3 side))
		{
			lens.enabled = false;
			return;
		}
		float s = VRRig.S;
		// tall or wide: whichever of the phone's long and short sides is nearer upright (a little hysteresis)
		float upT = Vector3.Dot(top, Vector3.up), upS = Vector3.Dot(side, Vector3.up);
		bool wide = landscape ? Mathf.Abs(upS) * 1.15f > Mathf.Abs(upT) : Mathf.Abs(upS) > Mathf.Abs(upT) * 1.15f;
		if (wide != landscape && Mathf.Max(Mathf.Abs(upS), Mathf.Abs(upT)) > 0.2f)
		{
			landscape = wide;
			Plugin.L.LogInfo("Phone camera: turned " + (landscape ? "on its side: a wide picture" : "upright: a tall picture"));
		}
		Vector3 up = landscape ? (upS >= 0f ? side : -side) : (upT >= 0f ? top : -top);
		lens.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(dir, up));
		lens.fieldOfView = Mathf.Clamp(Plugin.PhoneCameraFov.Value, 30f, 90f);
		lens.nearClipPlane = (front ? 0.02f : 0.03f) * s;
		Camera eye = VRRig.I?.Eyes?[0];
		lens.farClipPlane = eye != null ? eye.farClipPlane : 1000f;
		lens.cullingMask = (FlatCamera.SceneMask() & ~(1 << 5) & ~(UiPass.Layer != 0 ? 1 << UiPass.Layer : 0)) | HiddenFromEyes;
		FullBody.SelfieHead(true, Layer);
		// a recorder (watch56): the head's look, the game's and the copy's, once each time the selfie lens opens
		if (!selfieRecorded)
		{
			selfieRecorded = true;
			FullBody.SelfieRecord();
		}
		// the picture now (at the shutter: the whole window's size, for the game), else the viewfinder's
		if (shotWanted)
		{
			shotWanted = false;
			EnsureShotRT();
			lens.targetTexture = shotRT;
			lens.enabled = true;
			shotFrame = Time.frameCount;
			shotPos = lens.transform.position;
			shotRot = lens.transform.rotation;
			shotFov = lens.fieldOfView;
			shotFront = front;
			shotLandscape = landscape;
			flashAt = Time.unscaledTime;
			showUntil = Time.unscaledTime + 1.5f;
			Controls.Haptic(ChestPhone.Holder, 0.45f, 0.05f);
			StartRoute();
		}
		else
		{
			if (Time.frameCount > shotFrame && lens.targetTexture != vfRT)
			{
				lens.targetTexture = vfRT;
			}
			bool due = Time.unscaledTime >= nextFrameAt;
			if (due)
			{
				nextFrameAt = Mathf.Max(nextFrameAt + 1f / Fps(), Time.unscaledTime);
			}
			lens.enabled = due || Time.frameCount == shotFrame;
		}
		PlaceQuads(spot, hw, hh, up);
	}

	private static float scaleAt, scaleNow = 1f;

	// the crop of the window the game will take for a format (its frame times the canvas scale, centred)
	private static Rect Crop(bool wide)
	{
		int w = Mathf.Max(16, Screen.width), h = Mathf.Max(16, Screen.height);
		if (Time.unscaledTime >= scaleAt)
		{
			scaleAt = Time.unscaledTime + 1f;
			scaleNow = FlatScale(out _);
		}
		Vector2 f = (wide ? frameWide : frameTall) * scaleNow;
		float cw = Mathf.Min(w, Mathf.Floor(f.x)), ch = Mathf.Min(h, Mathf.Floor(f.y));
		return new Rect(0.5f - cw / w * 0.5f, 0.5f - ch / h * 0.5f, cw / w, ch / h);
	}

	private static void PlaceQuads(Transform spot, float hw, float hh, Vector3 up)
	{
		Rect c = Crop(landscape);
		float aspect = c.width * Screen.width / Mathf.Max(1f, c.height * Screen.height);
		SetUv(c);
		// on the glass, upright as the picture is (its up along the phone's top or its side)
		Vector3 imgUp = Vector3.Dot(up, spot.up) * spot.up + Vector3.Dot(up, spot.right) * spot.right;
		imgUp = imgUp.sqrMagnitude > 1e-8f ? imgUp.normalized : spot.up;
		bool alongTop = Mathf.Abs(Vector3.Dot(imgUp, spot.up)) > 0.7f;
		float availH = 2f * (alongTop ? hh : hw), availW = 2f * (alongTop ? hw : hh);
		float w = Mathf.Min(availW, availH * aspect) * 0.98f, h = w / aspect;
		Quaternion rot = Quaternion.LookRotation(spot.forward, imgUp);
		float s = VRRig.S;
		Vector3 face = spot.position - spot.forward * (0.0006f * s);
		Texture tex = Time.unscaledTime < showUntil && shotRT != null ? shotRT : vfRT;
		// black over the whole glass round the picture (the pages under it), then the picture
		Quad(backQ, face + spot.forward * (0.0001f * s), Quaternion.LookRotation(spot.forward, spot.up), 2f * hw, 2f * hh);
		Quad(vfQ, face, rot, w, h);
		vfMat.mainTexture = tex;
		float fl = 1f - Mathf.Clamp01((Time.unscaledTime - flashAt) / 0.15f);
		flashQ.gameObject.SetActive(fl > 0f);
		if (fl > 0f)
		{
			Quad(flashQ, face - spot.forward * (0.0002f * s), rot, 2f * hw, 2f * hh);
			flashMat.color = new Color(1f, 1f, 1f, fl);
		}
		// the buttons, fixed on the phone, turned upright with the picture
		Vector3 bf = face - spot.forward * (0.0003f * s);
		foreach (Btn2 b in new[] { Btn2.Shutter, Btn2.Flip, Btn2.Holo, Btn2.Close })
		{
			Vector2 at = ButtonAt(b, hw, hh);
			float r = ButtonR(b, hw);
			Quad(buttonQ[(int)b], bf + spot.right * at.x + spot.up * at.y, rot, 2f * r, 2f * r);
		}
		// the hologram: over the phone, facing you, the same picture larger, a thin gold edge, a soft light below it
		holoQ.gameObject.SetActive(holo);
		edgeQ.gameObject.SetActive(holo);
		beamQ.gameObject.SetActive(holo);
		if (holo)
		{
			float k = Mathf.Clamp(Plugin.PhoneHologramSize.Value, 1.5f, 4f);
			float W = w * k, H = h * k;
			float ext = Mathf.Abs(Vector3.Dot(spot.up, Vector3.up)) * hh + Mathf.Abs(Vector3.Dot(spot.right, Vector3.up)) * hw;
			Vector3 baseAt = spot.position + Vector3.up * ext;
			Vector3 mid = baseAt + Vector3.up * (0.04f * s + H * 0.5f);
			Camera eye = VRRig.I?.Eyes?[0];
			Vector3 look = eye != null ? mid - eye.transform.position : spot.forward;
			look.y = Mathf.Clamp(look.y, -0.5f * look.magnitude, 0.5f * look.magnitude);
			Quaternion hr = Quaternion.LookRotation(look.normalized, Vector3.up);
			Quad(holoQ, mid, hr, W, H);
			holoMat.mainTexture = tex;
			float e = 0.004f * s;
			Quad(edgeQ, mid + hr * Vector3.forward * (0.0005f * s), hr, W + 2f * e, H + 2f * e);
			Vector3 bottom = mid - Vector3.up * (H * 0.5f + e);
			Quad(beamQ, (baseAt + bottom) * 0.5f, hr, W * 0.8f, Mathf.Max(0.001f, (bottom - baseAt).magnitude));
		}
	}

	private static void Quad(Transform t, Vector3 pos, Quaternion rot, float w, float h)
	{
		t.SetPositionAndRotation(pos, rot);
		t.localScale = new Vector3(w, h, 1f);
	}

	private static Rect uvNow;

	private static void SetUv(Rect c)
	{
		if (c == uvNow)
		{
			return;
		}
		uvNow = c;
		imgMesh.uv = new[] { new Vector2(c.xMin, c.yMin), new Vector2(c.xMax, c.yMin), new Vector2(c.xMax, c.yMax), new Vector2(c.xMin, c.yMax) };
	}

	// ---------- objects ----------

	private static GameObject rootGo;
	private static Transform vfQ, backQ, flashQ, holoQ, edgeQ, beamQ;
	private static readonly Transform[] buttonQ = new Transform[5];
	private static Material vfMat, flashMat, holoMat;
	private static Mesh imgMesh, plainMesh;

	private static bool Make()
	{
		int w = Mathf.Max(16, Screen.width), h = Mathf.Max(16, Screen.height);
		int vw = Mathf.Min(960, w), vh = Mathf.Max(16, Mathf.RoundToInt(vw * (float)h / w));
		if (vfRT == null || vfRT.WasCollected || vfRT.width != vw || vfRT.height != vh)
		{
			ReleaseTextures();
			vfRT = new RenderTexture(vw, vh, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "VR_PhoneViewfinder" };
			vfRT.Create();
		}
		if (lens == null || lens.WasCollected)
		{
			GameObject g = new GameObject("VR_PhoneLens");
			KeepOnReset.Keep(g);
			lens = g.AddComponent<Camera>();
			lens.enabled = false;
			lens.stereoTargetEye = StereoTargetEyeMask.None;
			lens.allowMSAA = false;
			lens.depth = -50f;
			UniversalAdditionalCameraData ud = Util.UData(lens);
			ud.renderType = CameraRenderType.Base;
			ud.allowXRRendering = false;
		}
		// the game camera's look, as the eyes have it (no anti-aliasing: it draws only now and then)
		Camera game = Game.GameCam;
		if (game != null && !game.WasCollected)
		{
			lens.clearFlags = game.clearFlags == CameraClearFlags.Depth || game.clearFlags == CameraClearFlags.Nothing ? CameraClearFlags.Skybox : game.clearFlags;
			lens.backgroundColor = game.backgroundColor;
			lens.allowHDR = game.allowHDR;
			Camera eye = VRRig.I?.Eyes?[0];
			bool post = eye != null && Util.UData(eye).renderPostProcessing;
			EyeCameras.CopyUrpTo(Util.UData(game), Util.UData(lens), post);
			Util.UData(lens).antialiasing = AntialiasingMode.None;
		}
		lens.targetTexture = vfRT;
		if (rootGo == null || rootGo.WasCollected)
		{
			rootGo = new GameObject("VR_PhoneCameraScreen");
			KeepOnReset.Keep(rootGo);
			imgMesh = NewQuadMesh("VR_PhoneImageQuad");
			plainMesh = NewQuadMesh("VR_PhonePlainQuad");
			uvNow = default;
			vfMat = Util.MakeUnlitMaterial(Color.white, 3100);
			flashMat = Util.MakeUnlitMaterial(Color.white, 3110);
			holoMat = Util.MakeUnlitMaterial(new Color(1f, 1f, 1f, 0.92f), 3100);
			Material edge = Util.MakeUnlitMaterial(UiLook.Gold, 3099);
			Material beam = Util.MakeUnlitMaterial(new Color(UiLook.Gold.r, UiLook.Gold.g, UiLook.Gold.b, 1f), 3098);
			beam.mainTexture = BeamTexture();
			if (vfMat == null || flashMat == null || holoMat == null || edge == null)
			{
				Plugin.L.LogWarning("Phone camera: no plain shader for its screen");
				return false;
			}
			vfQ = QuadObject("VR_PhoneViewfinder", imgMesh, vfMat);
			backQ = QuadObject("VR_PhoneViewfinderBack", plainMesh, Util.MakeUnlitMaterial(Color.black, 3099));
			flashQ = QuadObject("VR_PhoneFlash", plainMesh, flashMat);
			holoQ = QuadObject("VR_PhoneHologram", imgMesh, holoMat);
			edgeQ = QuadObject("VR_PhoneHologramEdge", plainMesh, edge);
			beamQ = QuadObject("VR_PhoneHologramLight", plainMesh, beam);
			foreach (Btn2 b in new[] { Btn2.Shutter, Btn2.Flip, Btn2.Holo, Btn2.Close })
			{
				Material m = Util.MakeUnlitMaterial(Color.white, 3105);
				m.mainTexture = ButtonTexture(b);
				buttonQ[(int)b] = QuadObject("VR_PhoneButton" + b, plainMesh, m);
			}
		}
		return true;
	}

	private static Mesh NewQuadMesh(string name)
	{
		Mesh m = new Mesh { name = name };
		m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
		m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
		// white vertex colours: the sprite shader multiplies by them
		m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
		m.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
		m.RecalculateBounds();
		return m;
	}

	private static Transform QuadObject(string name, Mesh mesh, Material mat)
	{
		GameObject g = new GameObject(name);
		g.transform.SetParent(rootGo.transform, false);
		g.AddComponent<MeshFilter>().sharedMesh = mesh;
		g.AddComponent<MeshRenderer>().sharedMaterial = mat;
		// the UI layer: drawn for your eyes, never by the lens
		g.layer = 5;
		return g.transform;
	}

	private static void Show(bool on)
	{
		if (rootGo != null && !rootGo.WasCollected)
		{
			rootGo.SetActive(on);
		}
	}

	private static void EnsureShotRT()
	{
		int w = Mathf.Max(16, Screen.width), h = Mathf.Max(16, Screen.height);
		if (shotRT == null || shotRT.WasCollected || shotRT.width != w || shotRT.height != h)
		{
			if (shotRT != null && !shotRT.WasCollected)
			{
				shotRT.Release();
				Object.Destroy(shotRT);
			}
			shotRT = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "VR_PhonePicture" };
			shotRT.Create();
		}
	}

	private static void ReleaseTextures()
	{
		if (lens != null && !lens.WasCollected)
		{
			lens.targetTexture = null;
		}
		foreach (RenderTexture rt in new[] { vfRT, shotRT })
		{
			if (rt != null && !rt.WasCollected)
			{
				rt.Release();
				Object.Destroy(rt);
			}
		}
		vfRT = shotRT = null;
	}

	private static void Drop()
	{
		open = false;
		Show(false);
		ReleaseTextures();
	}

	// ---------- drawn pictures for the buttons and the light ----------

	private static Texture2D ButtonTexture(Btn2 b)
	{
		const int N = 96;
		Texture2D t = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "VR_PhoneButton" + b, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
		Color[] px = new Color[N * N];
		Color gold = UiLook.Gold, face = UiLook.Face;
		for (int y = 0; y < N; y++)
		{
			for (int x = 0; x < N; x++)
			{
				float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
				float aa = 2f / N;
				float disc = Mathf.Clamp01((1f - r) / aa);
				Color c;
				float a;
				if (b == Btn2.Shutter)
				{
					// a white disc in a gold ring
					float ring = Mathf.Clamp01((1f - r) / aa) * Mathf.Clamp01((r - 0.82f) / aa);
					float inner = Mathf.Clamp01((0.72f - r) / aa);
					c = Color.Lerp(Color.white, gold, ring);
					a = Mathf.Max(ring, inner);
				}
				else
				{
					// a gold sign on a dark disc
					float sign = Sign(b, u, v, aa);
					c = Color.Lerp(face, gold, sign);
					a = disc * Mathf.Lerp(0.75f, 1f, sign);
				}
				px[y * N + x] = new Color(c.r, c.g, c.b, a);
			}
		}
		t.SetPixels(px);
		t.Apply(false, false);
		return t;
	}

	private static float Sign(Btn2 b, float u, float v, float aa)
	{
		float r = Mathf.Sqrt(u * u + v * v);
		switch (b)
		{
		case Btn2.Close:
		{
			// an X
			float d1 = Mathf.Abs(u - v) * 0.7071f, d2 = Mathf.Abs(u + v) * 0.7071f;
			float inside = Mathf.Clamp01((0.5f - Mathf.Max(Mathf.Abs(u), Mathf.Abs(v))) / aa);
			return inside * Mathf.Clamp01((0.08f - Mathf.Min(d1, d2)) / aa);
		}
		case Btn2.Holo:
		{
			// four corner brackets: a bigger view
			float ax = Mathf.Abs(u), ay = Mathf.Abs(v);
			float edge = Mathf.Max(Mathf.Clamp01((0.07f - Mathf.Abs(ax - 0.45f)) / aa) * Mathf.Clamp01((ay - 0.15f) / aa), Mathf.Clamp01((0.07f - Mathf.Abs(ay - 0.45f)) / aa) * Mathf.Clamp01((ax - 0.15f) / aa));
			return edge * Mathf.Clamp01((0.52f - Mathf.Max(ax, ay)) / aa);
		}
		default:
		{
			// two arrows round a circle: the other lens
			float ring = Mathf.Clamp01((0.07f - Mathf.Abs(r - 0.42f)) / aa);
			float gap = Mathf.Clamp01((Mathf.Abs(v) - 0.12f) / aa);
			float head = 0f;
			foreach (float sx in new[] { 1f, -1f })
			{
				// a small triangle at each gap's end
				float hx = (u - sx * 0.42f) * sx, hy = v * sx;
				if (hy > -0.02f && hy < 0.24f && Mathf.Abs(hx) < 0.18f - hy * 0.7f)
				{
					head = 1f;
				}
			}
			return Mathf.Max(ring * gap, head);
		}
		}
	}

	private static Texture2D BeamTexture()
	{
		const int N = 64;
		Texture2D t = new Texture2D(4, N, TextureFormat.RGBA32, false) { name = "VR_PhoneHologramLight", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
		Color[] px = new Color[4 * N];
		Color g = UiLook.Gold;
		for (int y = 0; y < N; y++)
		{
			float a = Mathf.Lerp(0.28f, 0.04f, y / (N - 1f));
			for (int x = 0; x < 4; x++)
			{
				px[y * 4 + x] = new Color(g.r, g.g, g.b, a * (x == 0 || x == 3 ? 0.5f : 1f));
			}
		}
		t.SetPixels(px);
		t.Apply(false, false);
		return t;
	}

	// ---------- the cost (VrScreen's camera begin / end) ----------

	private static long costTicks, costStart;
	private static int costN;
	private static float costAt;

	internal static void CameraBegin(Camera c)
	{
		if (lens != null && c != null && c.Pointer == lens.Pointer)
		{
			costStart = Stopwatch.GetTimestamp();
		}
	}

	internal static void CameraEnd(Camera c)
	{
		if (lens != null && c != null && c.Pointer == lens.Pointer && costStart != 0)
		{
			costTicks += Stopwatch.GetTimestamp() - costStart;
			costN++;
			costStart = 0;
		}
	}

	// ---------- handing the picture to the game ----------

	private static void StartRoute()
	{
		route = Route.Equip;
		routeAt = stepAt = shotAt = Time.unscaledTime;
		tries = 0;
		takeSeen = grabbed = routeFailed = false;
		routeNote = "";
		Toolbox box = Game.LocalPlayer?.Toolbox;
		prevTool = box != null ? box.EquippedToolType : Toolbox.ToolType.None;
	}

	private static PhotoMenu Menu()
	{
		try
		{
			UiRoot ui = BaseUiRoot.Instance?.TryCast<UiRoot>();
			Mdl.Ui.Menu top = ui?._menuStack?.Top;
			return top != null ? top.TryCast<PhotoMenu>() : null;
		}
		catch
		{
			return null;
		}
	}

	private static bool InPhotoMenu
	{
		get
		{
			try
			{
				return BaseUiRoot.Instance != null && BaseUiRoot.Instance.IsInPhotoMenu;
			}
			catch
			{
				return false;
			}
		}
	}

	private static void Next(Route r)
	{
		route = r;
		stepAt = Time.unscaledTime;
		tries = 0;
	}

	private static void Step()
	{
		Toolbox box = Game.LocalPlayer?.Toolbox;
		float t = Time.unscaledTime - stepAt;
		if (box == null)
		{
			Abort("no toolbox");
			return;
		}
		if (Game.CutsceneOn || !Game.InWorld)
		{
			Abort(Game.CutsceneOn ? "a cutscene" : "loading");
			return;
		}
		PhotoMenu menu = InPhotoMenu ? Menu() : null;
		// the game's photo screen: seen updating, or (once open) kept while the game says its photo menu is open; while
		// it takes the picture it stops updating it for a moment (watch55: the route gave up there, "the game's
		// camera closed", with the menu still open)
		PhotoView v = view != null && !view.WasCollected && (viewFrame >= Time.frameCount - 2 || (route > Route.Opening && menu != null)) ? view : null;
		switch (route)
		{
		case Route.Equip:
			if (box.EquippedToolType == Toolbox.ToolType.CameraTool && !box.IsChangingTool && box.EquippedTool != null)
			{
				Plugin.L.LogInfo("Phone camera: the game's phone tool out after " + (Time.unscaledTime - routeAt).ToString("F2") + " s: its use pressed (as its button), the game's camera opens out of sight");
				ToolSwing.PressUse();
				Next(Route.Opening);
			}
			else if (tries == 0 && box.EquippedToolType != Toolbox.ToolType.CameraTool)
			{
				tries = 1;
				if (!box.IsToolTypeEquippable(Toolbox.ToolType.CameraTool))
				{
					Fail("the game won't take its phone tool out now");
					return;
				}
				box.EquippedToolType = Toolbox.ToolType.CameraTool;
			}
			else if (t > 4f)
			{
				Fail("the game's phone tool wasn't out after 4 s");
			}
			break;
		case Route.Opening:
			if (menu != null && v != null)
			{
				Plugin.L.LogInfo("Phone camera: the game's camera open after " + t.ToString("F2") + " s, mode " + v._mode + ", frame " + v.imageFormat + ", modes here: " + Offered());
				Next(Route.Mode);
			}
			else if (t > 5f)
			{
				Fail("the game's camera didn't open within 5 s of the use (menu " + (menu != null) + ", its view " + (v != null) + ")");
			}
			break;
		case Route.Mode:
		{
			if (menu == null || v == null)
			{
				Fail("the game's camera closed");
				return;
			}
			PhotoModeType want = shotFront ? PhotoModeType.Selfie : PhotoModeType.Free;
			// one press at a time: the next only once the game has moved on from the mode it was pressed in (watch55:
			// presses on a clock left it in Avatar)
			if (v._mode != want && offered.Contains(want) && tries < offered.Count + 1)
			{
				if (tries == 0 || v._mode != modePressedIn || t - modePressedAt > 1.5f)
				{
					if (tries > 0 && v._mode == modePressedIn)
					{
						Plugin.L.LogInfo("Phone camera: the camera mode press didn't take after 1.5 s (still " + v._mode + "), pressed again");
					}
					tries++;
					modePressedIn = v._mode;
					modePressedAt = t;
					menu.ActionCameraMode();
				}
				if (t < 6f)
				{
					return;
				}
			}
			Plugin.L.LogInfo("Phone camera: the game's camera mode " + v._mode + " after " + tries + " press(es), " + t.ToString("F2") + " s");
			if (v._mode != want)
			{
				routeNote += " mode " + v._mode + " (wanted " + want + (offered.Contains(want) ? "" : ", not offered here") + ")";
			}
			Next(Route.Format);
			break;
		}
		case Route.Format:
		{
			if (menu == null || v == null)
			{
				Fail("the game's camera closed");
				return;
			}
			PhotoModeImageFormat want = shotLandscape ? PhotoModeImageFormat.Landscape : PhotoModeImageFormat.Portrait;
			if (v.imageFormat != want && tries < 3)
			{
				if (t >= tries * 0.3f)
				{
					tries++;
					menu.ActionImageFormat();
				}
				if (t < 1.5f)
				{
					return;
				}
			}
			if (v.imageFormat != want)
			{
				routeNote += " frame " + v.imageFormat + " (wanted " + want + ")";
			}
			Next(Route.Capture);
			break;
		}
		case Route.Capture:
			if (menu == null || v == null)
			{
				Fail("the game's camera closed");
				return;
			}
			if (!v.isTakingPicture && !v._isInFovAnimation)
			{
				Plugin.L.LogInfo("Phone camera: the game's capture pressed (PhotoMenu.ActionCapture), mode " + v._mode + ", frame " + v.imageFormat);
				menu.ActionCapture();
				Next(Route.Taking);
			}
			else if (t > 3f)
			{
				Fail("the game's camera stayed busy (taking " + v.isTakingPicture + ", zooming " + v._isInFovAnimation + ")");
			}
			break;
		case Route.Taking:
			if (v == null)
			{
				Fail("the game's camera closed");
				return;
			}
			if (takeSeen && !v.isTakingPicture && v.isPictureTaken)
			{
				Texture pic = v.picture != null ? v.picture.texture : null;
				Plugin.L.LogInfo("Phone camera: the game's picture taken, " + (pic != null ? pic.width + " x " + pic.height : "none") + ", the window grabbed with the lens's picture: " + grabbed + "; saved the game's way (PhotoMenu.ActionSave)");
				menu?.ActionSave();
				Next(Route.Save);
			}
			else if (!takeSeen && t > 0.8f && tries == 0)
			{
				tries = 1;
				Plugin.L.LogInfo("Phone camera: the capture didn't start TakePicture, pressed again");
				menu?.ActionCapture();
			}
			else if (t > 4f)
			{
				Fail("no picture from the game after 4 s (TakePicture " + (takeSeen ? "ran" : "never ran") + ", taking " + v.isTakingPicture + ", taken " + v.isPictureTaken + ")");
			}
			break;
		case Route.Save:
			if (t > 0.5f)
			{
				Plugin.L.LogInfo("Phone camera: the game's camera closed (PhotoMenu.ForceCloseMenu)");
				menu?.ForceCloseMenu();
				Next(Route.Closing);
			}
			break;
		case Route.Closing:
			if (!InPhotoMenu)
			{
				Finish("done");
			}
			else if (t > 3f)
			{
				Finish("the game's camera still open after 3 s");
			}
			break;
		}
	}

	private static string Offered()
	{
		string s = "";
		foreach (PhotoModeType m in offered)
		{
			s += (s.Length > 0 ? ", " : "") + m;
		}
		return s.Length > 0 ? s : "-";
	}

	private static void Fail(string why)
	{
		routeFailed = true;
		Abort(why);
	}

	private static void Abort(string why)
	{
		Plugin.L.LogInfo("Phone camera: the picture NOT handed to the game: " + why);
		try
		{
			if (InPhotoMenu)
			{
				Menu()?.ForceCloseMenu();
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Phone camera: closing the game's camera: " + ex.Message);
		}
		Finish("given up");
	}

	private static void Finish(string how)
	{
		RestoreTool();
		HideGameParts(false);
		Plugin.L.LogInfo("Phone camera: the picture's way through the game " + how + " after " + (Time.unscaledTime - routeAt).ToString("F2") + " s" + (routeNote.Length > 0 ? ";" + routeNote : "") + (routeFailed ? " (failed)" : ""));
		route = Route.Idle;
		if (!open)
		{
			ReleaseTextures();
		}
	}

	private static void RestoreTool()
	{
		Toolbox box = Game.LocalPlayer?.Toolbox;
		if (box == null || prevTool == Toolbox.ToolType.CameraTool)
		{
			return;
		}
		try
		{
			box.EquippedToolType = prevTool;
			Plugin.L.LogInfo("Phone camera: the tool you had (" + prevTool + ") back");
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Phone camera: the tool you had (" + prevTool + ") not back: " + ex.Message);
		}
	}

	// the game's phone tool in the hand and its photo menu's canvases, kept from drawing while the picture is handed over
	private static readonly List<Renderer> hiddenR = new List<Renderer>();
	private static readonly List<Canvas> hiddenC = new List<Canvas>();

	private static void HideGameParts(bool hide)
	{
		if (!hide)
		{
			foreach (Renderer r in hiddenR)
			{
				if (r != null && !r.WasCollected)
				{
					r.forceRenderingOff = false;
				}
			}
			foreach (Canvas c in hiddenC)
			{
				if (c != null && !c.WasCollected)
				{
					c.enabled = true;
				}
			}
			hiddenR.Clear();
			hiddenC.Clear();
			return;
		}
		try
		{
			Toolbox box = Game.LocalPlayer?.Toolbox;
			if (box != null && box.toolsByType.ContainsKey(Toolbox.ToolType.CameraTool))
			{
				Tool tool = box.toolsByType[Toolbox.ToolType.CameraTool];
				if (tool != null)
				{
					foreach (Renderer r in tool.GetComponentsInChildren<Renderer>(true))
					{
						if (r != null && !r.forceRenderingOff)
						{
							r.forceRenderingOff = true;
							hiddenR.Add(r);
						}
					}
				}
			}
			PhotoMenu m = InPhotoMenu ? Menu() : null;
			if (m != null)
			{
				foreach (Canvas c in m.GetComponentsInChildren<Canvas>(true))
				{
					if (c.enabled)
					{
						c.enabled = false;
						hiddenC.Add(c);
					}
				}
			}
		}
		catch
		{
		}
	}

	// ---------- the game's canvas scale for the window ----------

	// the scale the menu canvas's own scaler gives the game window (Unity's CanvasScaler rules), what the flat game
	// has on that canvas's transform and the photo code reads
	private static float FlatScale(out string how)
	{
		how = "";
		try
		{
			UiRoot ui = BaseUiRoot.Instance?.TryCast<UiRoot>();
			MenuStack ms = ui?._menuStack;
			Canvas c = ms != null ? ms.GetComponentInParent<Canvas>() : null;
			c = c != null ? c.rootCanvas : null;
			CanvasScaler sc = c != null ? c.GetComponent<CanvasScaler>() : null;
			float w = Mathf.Max(16, Screen.width), h = Mathf.Max(16, Screen.height);
			if (sc == null)
			{
				how = "no canvas scaler: 1";
				return 1f;
			}
			switch (sc.uiScaleMode)
			{
			case CanvasScaler.ScaleMode.ConstantPixelSize:
				how = "constant pixel size";
				return sc.scaleFactor;
			case CanvasScaler.ScaleMode.ScaleWithScreenSize:
			{
				Vector2 r = sc.referenceResolution;
				float sw = w / Mathf.Max(1f, r.x), sh = h / Mathf.Max(1f, r.y);
				how = "scales with the screen, " + r.x.ToString("F0") + " x " + r.y.ToString("F0") + ", " + sc.screenMatchMode + " " + sc.matchWidthOrHeight.ToString("F2");
				switch (sc.screenMatchMode)
				{
				case CanvasScaler.ScreenMatchMode.Expand:
					return Mathf.Min(sw, sh);
				case CanvasScaler.ScreenMatchMode.Shrink:
					return Mathf.Max(sw, sh);
				default:
					return Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(sw, 2f), Mathf.Log(sh, 2f), sc.matchWidthOrHeight));
				}
			}
			default:
				how = sc.uiScaleMode + ": 1";
				return 1f;
			}
		}
		catch (Exception ex)
		{
			how = ex.Message + ": 1";
			return 1f;
		}
	}

	// ---------- the game's photo code (patches) ----------

	public static void ApplyPatches(Harmony h)
	{
		string done = "";
		void Patch(Type t, string name, string pre, string post, Type[] args = null)
		{
			try
			{
				var m = args != null ? AccessTools.Method(t, name, args) : AccessTools.Method(t, name);
				h.Patch(m, prefix: pre != null ? new HarmonyMethod(typeof(PhoneCamera), pre) : null, postfix: post != null ? new HarmonyMethod(typeof(PhoneCamera), post) : null);
				done += " " + name;
			}
			catch (Exception ex)
			{
				Plugin.L.LogWarning("Phone camera: " + name + " not patched: " + ex.Message);
			}
		}
		Patch(typeof(PhotoView), "UpdateState", null, nameof(UpdateStatePost));
		Patch(typeof(PhotoView), "GetAvailablePhotoModeTypes", null, nameof(ModesPost));
		Patch(typeof(PhotoView), "TakePicture", nameof(TakePre), nameof(TakePost));
		Patch(typeof(ScreenCapture), "CaptureScreenshotIntoRenderTexture", nameof(GrabPre), null, new[] { typeof(RenderTexture) });
		Plugin.L.LogInfo("Phone camera: patched" + done);
	}

	// A recorder (watch56) for putting the game's poses on the phone: while the game's photo screen is up, each change
	// of its mode, pose, expression or selfie state is logged with the character's animator (its parameters and the
	// state each layer plays) and how far the game's head and right hand moved from where they were before the change
	// (does the pose move the bones the drawn body copies?). Only logs.
	private static string poseSeen = "";
	private static float poseSeenAt;
	private static Vector3 poseHeadWas, poseHandWas;
	private static bool posePending;

	private static void PoseRecord(PhotoView v)
	{
		string now = "mode " + v._mode + ", selfie pose " + v.currentPoseSelfie + ", standing pose " + v.currentPoseStanding + ", expression " + v._currentFacialExpression
			+ ", in selfie " + v._isInSelfieMode + ", changing " + v.changingPose;
		PlayerAvatar av = v._avatar;
		Animator an = av != null ? av.SyncAnimator?.Animator : null;
		Transform headB = an != null ? an.GetBoneTransform(HumanBodyBones.Head) : null;
		Transform handB = an != null ? an.GetBoneTransform(HumanBodyBones.RightHand) : null;
		Transform rootT = av != null ? av.transform : null;
		if (now != poseSeen)
		{
			poseSeen = now;
			poseSeenAt = Time.unscaledTime;
			posePending = true;
			if (headB != null && rootT != null)
			{
				poseHeadWas = rootT.InverseTransformPoint(headB.position);
			}
			if (handB != null && rootT != null)
			{
				poseHandWas = rootT.InverseTransformPoint(handB.position);
			}
			Plugin.L.LogInfo("Phone camera: pose record: " + now);
		}
		// a second after a change: the animator as it plays it
		if (posePending && Time.unscaledTime - poseSeenAt > 1f)
		{
			posePending = false;
			string s = "Phone camera: pose record, 1 s after: ";
			if (an == null)
			{
				Plugin.L.LogInfo(s + "no animator");
				return;
			}
			s += "animator " + an.name + " (enabled " + an.enabled + ", culling " + an.cullingMode + ")";
			foreach (AnimatorControllerParameter p in an.parameters)
			{
				string n = p.name;
				if (n.IndexOf("selfie", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("Photo", StringComparison.OrdinalIgnoreCase) < 0 && n != "Y")
				{
					continue;
				}
				s += "; " + n + " = " + (p.type == AnimatorControllerParameterType.Int ? an.GetInteger(n).ToString()
					: p.type == AnimatorControllerParameterType.Float ? an.GetFloat(n).ToString("F2")
					: p.type == AnimatorControllerParameterType.Bool ? an.GetBool(n).ToString() : "trigger");
			}
			for (int i = 0; i < an.layerCount; i++)
			{
				float w = an.GetLayerWeight(i);
				Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<AnimatorClipInfo> clips = an.GetCurrentAnimatorClipInfo(i);
				string c = clips != null && clips.Length > 0 && clips[0].clip != null ? clips[0].clip.name : "-";
				if (w > 0f || c != "-")
				{
					s += "; layer " + an.GetLayerName(i) + " weight " + w.ToString("F2") + " playing " + c;
				}
			}
			if (headB != null && handB != null && rootT != null)
			{
				s += "; the game's head moved " + ((rootT.InverseTransformPoint(headB.position) - poseHeadWas).magnitude * 100f).ToString("F1")
					+ " cm, its right hand " + ((rootT.InverseTransformPoint(handB.position) - poseHandWas).magnitude * 100f).ToString("F1") + " cm (in the character's own space)";
			}
			Plugin.L.LogInfo(s);
		}
	}

	private static void UpdateStatePost(PhotoView __instance)
	{
		try
		{
			PoseRecord(__instance);
		}
		catch (Exception ex)
		{
			if (poseSeen != "failed")
			{
				poseSeen = "failed";
				Plugin.L.LogInfo("Phone camera: pose record failed: " + ex.Message);
			}
		}
		try
		{
			view = __instance;
			viewFrame = Time.frameCount;
			Image f = __instance.bgFormat;
			if (f != null && !__instance.isTakingPicture)
			{
				Vector2 sd = f.rectTransform.sizeDelta;
				if (__instance.imageFormat == PhotoModeImageFormat.Landscape)
				{
					frameWide = sd;
				}
				else if (__instance.imageFormat == PhotoModeImageFormat.Portrait)
				{
					frameTall = sd;
				}
			}
		}
		catch
		{
		}
	}

	private static void ModesPost(Il2CppSystem.Collections.Generic.List<PhotoModeType> __result)
	{
		try
		{
			offered.Clear();
			for (int i = 0; __result != null && i < __result.Count; i++)
			{
				offered.Add(__result[i]);
			}
		}
		catch
		{
		}
	}

	// TakePicture with our picture on its way: the player camera at the lens, the canvas at its flat scale
	private static bool taking;
	private static Vector3 camPosWas;
	private static Quaternion camRotWas;
	private static float camFovWas;
	private static Vector3 scaleWas;
	private static Transform scaled;
	private static Camera camSet;

	private static bool Ours => route == Route.Taking || route == Route.Capture || route == Route.Save;

	private static void TakePre(PhotoView __instance, bool onlyRetakePicture)
	{
		if (!Ours)
		{
			return;
		}
		try
		{
			takeSeen = true;
			Camera cam = __instance._camera;
			if (cam != null)
			{
				camSet = cam;
				camPosWas = cam.transform.position;
				camRotWas = cam.transform.rotation;
				camFovWas = cam.fieldOfView;
				cam.transform.SetPositionAndRotation(shotPos, shotRot);
				cam.fieldOfView = shotFov;
			}
			UiRoot ui = BaseUiRoot.Instance?.TryCast<UiRoot>();
			MenuStack ms = ui?._menuStack;
			float k = FlatScale(out string how);
			if (ms != null)
			{
				scaled = ms.transform;
				scaleWas = scaled.localScale;
				scaled.localScale = new Vector3(k, k, k);
			}
			taking = true;
			Vector2 sd = __instance.bgFormat != null ? __instance.bgFormat.rectTransform.sizeDelta : Vector2.zero;
			float m11 = cam != null ? cam.projectionMatrix.m11 : 0f, want = 1f / Mathf.Tan(shotFov * 0.5f * Mathf.Deg2Rad);
			Plugin.L.LogInfo("Phone camera: TakePicture" + (onlyRetakePicture ? " (again, for stickers)" : "") + ": the player camera at the lens (field of view " + shotFov.ToString("F0") + ", its projection "
				+ (Mathf.Abs(m11 - want) < 0.01f * want ? "follows it" : "DOES NOT follow it: " + m11.ToString("F3") + " for " + want.ToString("F3")) + "), " + cam?.pixelWidth + " x " + cam?.pixelHeight + " px; the frame "
				+ sd.x.ToString("F0") + " x " + sd.y.ToString("F0") + " x canvas scale " + k.ToString("F3") + " (it had " + scaleWas.x.ToString("F4") + "; " + how + ")");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Phone camera: TakePicture: " + ex.Message);
		}
	}

	private static void TakePost()
	{
		if (!taking)
		{
			return;
		}
		taking = false;
		try
		{
			if (camSet != null && !camSet.WasCollected)
			{
				camSet.transform.SetPositionAndRotation(camPosWas, camRotWas);
				camSet.fieldOfView = camFovWas;
			}
			if (scaled != null && !scaled.WasCollected)
			{
				scaled.localScale = scaleWas;
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Phone camera: after TakePicture: " + ex.Message);
		}
		camSet = null;
		scaled = null;
	}

	// the game grabs the window: the lens's picture there now (after our left eye's copy, which comes first)
	private static void GrabPre()
	{
		if (!Ours || shotRT == null || shotRT.WasCollected)
		{
			return;
		}
		try
		{
			Graphics.Blit(shotRT, (RenderTexture)null);
			grabbed = true;
			Plugin.L.LogInfo("Phone camera: the game grabs the window (" + Screen.width + " x " + Screen.height + "): the lens's picture put there for it");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Phone camera: the window grab: " + ex.Message);
		}
	}
}
