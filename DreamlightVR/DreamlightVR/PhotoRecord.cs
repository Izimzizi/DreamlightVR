using System;
using System.Reflection;
using HarmonyLib;
using Mdl.Ui.Photo;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// RECORDER (watch51, removed once its data is in): what the game's camera does while it is open in VR, for the
/// camera from the phone. It only writes to the log and two picture files and changes nothing.
///  - The game's picture is a crop of the window as it stands at the end of the frame (PhotoUtil.TakeSquareScreenCapture,
///    ScreenCapture.CaptureScreenshotIntoRenderTexture), and the window shows our left eye (FrameSubmit.Mirror), also
///    at the end of the frame: which runs first is not in the code. Logged at each grab.
///  - The frame's size (PhotoView.bgFormat, its sizeDelta times the canvas scale) for each format, the window's and the
///    eye's sizes, the game camera's pose and field of view against your head, each mode.
///  - The menu's steps after a picture (ActionCapture, ProceedToRetake, ActionSave...) and PhotoView's flags.
///  - The picture the game took, as it holds it (PhotoView.picture), written to dreamlightvr_photo_check_N.png, and
///    our left eye at that grab to dreamlightvr_photo_eye_N.png, so the two can be compared.
/// </summary>
internal static class PhotoRecord
{
	private static PhotoView view;
	private static int lastMode = -1, lastFormat = -1, pics;
	private static bool lastTaking, lastTaken;
	private static float poseAt;
	private static int grabFrame = -1;

	public static void ApplyPatches(Harmony h)
	{
		string done = "";
		void Post(Type t, string name, string post, Type[] args = null)
		{
			try
			{
				h.Patch(args != null ? AccessTools.Method(t, name, args) : AccessTools.Method(t, name), postfix: new HarmonyMethod(typeof(PhotoRecord), post));
				done += " " + name;
			}
			catch (Exception ex)
			{
				Plugin.L.LogInfo("Photo record: " + name + " not patched: " + ex.Message);
			}
		}
		Post(typeof(PhotoView), "UpdateState", nameof(UpdateStatePost));
		Post(typeof(PhotoView), "GetAvailablePhotoModeTypes", nameof(ModesPost));
		foreach (string m in new[] { "ActionCapture", "ActionSave", "ActionSaveToGallery", "ActionCameraMode", "ActionImageFormat", "ProceedToRetake", "ForceCloseMenu" })
		{
			Post(typeof(PhotoMenu), m, nameof(MenuPost));
		}
		Post(typeof(PhotoMenu), "HideUIForPhoto", nameof(HidePost), new[] { typeof(bool) });
		Post(typeof(PhotoMenu), "Close", nameof(MenuPost), new[] { typeof(bool) });
		try
		{
			h.Patch(AccessTools.Method(typeof(PhotoView), "TakePicture"), prefix: new HarmonyMethod(typeof(PhotoRecord), nameof(TakePre)));
			done += " TakePicture";
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Photo record: TakePicture not patched: " + ex.Message);
		}
		try
		{
			h.Patch(AccessTools.Method(typeof(ScreenCapture), "CaptureScreenshotIntoRenderTexture", new[] { typeof(RenderTexture) }), prefix: new HarmonyMethod(typeof(PhotoRecord), nameof(GrabPre)));
			done += " ScreenCapture.CaptureScreenshotIntoRenderTexture";
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Photo record: the screen grab not patched: " + ex.Message);
		}
		Plugin.L.LogInfo("Photo record: patched" + done);
	}

	private static string V(Vector3 v) => "(" + v.x.ToString("F2") + ", " + v.y.ToString("F2") + ", " + v.z.ToString("F2") + ")";

	private static string Frame(PhotoView v)
	{
		try
		{
			RectTransform r = v.bgFormat != null ? v.bgFormat.rectTransform : null;
			Canvas c = v.bgFormat != null ? v.bgFormat.canvas : null;
			float k = c != null ? c.rootCanvas.transform.localScale.x : -1f;
			return r == null ? "no frame" : "frame " + r.sizeDelta.x.ToString("F0") + " x " + r.sizeDelta.y.ToString("F0") + " x canvas scale " + k.ToString("F3")
				+ " (root canvas " + (c != null ? c.rootCanvas.name + ", " + c.rootCanvas.renderMode : "none") + ")";
		}
		catch (Exception ex)
		{
			return "frame: " + ex.Message;
		}
	}

	private static string Sizes()
	{
		RenderTexture eye = VRRig.I?.Eyes != null ? VRRig.I.Eyes.Output(0) : null;
		return "window " + Screen.width + " x " + Screen.height + ", left eye " + (eye != null ? eye.width + " x " + eye.height : "none");
	}

	private static void UpdateStatePost(PhotoView __instance)
	{
		try
		{
			PhotoView v = __instance;
			if (view == null || view.Pointer != v.Pointer)
			{
				view = v;
				lastMode = lastFormat = -1;
				Plugin.L.LogInfo("Phone camera rec: the game's camera view running (" + Sizes() + ", the view " + Game.View + ", the screen spot " + ScreenPlace.Current + ")");
			}
			int mode = (int)v._mode, format = (int)v.imageFormat;
			if (mode != lastMode || format != lastFormat)
			{
				lastMode = mode;
				lastFormat = format;
				Plugin.L.LogInfo("Phone camera rec: mode " + v._mode + ", format " + v.imageFormat + ", " + Frame(v) + ", " + Sizes());
				poseAt = 0f;
			}
			if (v.isTakingPicture != lastTaking || v.isPictureTaken != lastTaken)
			{
				lastTaking = v.isTakingPicture;
				lastTaken = v.isPictureTaken;
				Plugin.L.LogInfo("Phone camera rec: taking " + lastTaking + ", taken " + lastTaken);
				if (!lastTaking && lastTaken)
				{
					SavePicture(v);
				}
			}
			if (Time.unscaledTime >= poseAt)
			{
				poseAt = Time.unscaledTime + 2f;
				Camera c = v._camera;
				Camera eye = VRRig.I?.Eyes?[0];
				if (c != null)
				{
					string head = eye != null ? ", your left eye at " + V(eye.transform.position) + " looking " + V(eye.transform.forward) + " (" + ((c.transform.position - eye.transform.position).magnitude / VRRig.S).ToString("F2") + " m from the game camera)" : "";
					Plugin.L.LogInfo("Phone camera rec: game camera " + c.name + " at " + V(c.transform.position) + " looking " + V(c.transform.forward) + ", fov " + c.fieldOfView.ToString("F1") + ", pixels "
						+ c.pixelWidth + " x " + c.pixelHeight + ", target " + (c.targetTexture != null ? c.targetTexture.name : "window") + ", enabled " + c.enabled + head);
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Phone camera rec: " + ex.Message);
		}
	}

	private static void ModesPost(Il2CppSystem.Collections.Generic.List<Definitions.Activities.PhotoModeType> __result)
	{
		try
		{
			string s = "";
			for (int i = 0; __result != null && i < __result.Count; i++)
			{
				s += (i > 0 ? ", " : "") + __result[i];
			}
			Plugin.L.LogInfo("Phone camera rec: modes offered here: " + s);
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Phone camera rec: modes: " + ex.Message);
		}
	}

	private static void MenuPost(MethodBase __originalMethod) => Plugin.L.LogInfo("Phone camera rec: PhotoMenu." + __originalMethod.Name + " (taking " + (view != null && view.isTakingPicture) + ", taken " + (view != null && view.isPictureTaken) + ")");

	private static void HidePost(bool hide) => Plugin.L.LogInfo("Phone camera rec: PhotoMenu.HideUIForPhoto(" + hide + ")");

	private static void TakePre(PhotoView __instance, bool onlyRetakePicture)
	{
		try
		{
			Plugin.L.LogInfo("Phone camera rec: TakePicture (retake " + onlyRetakePicture + ") frame " + Time.frameCount + ", mode " + __instance._mode + ", format " + __instance.imageFormat + ", " + Frame(__instance) + ", " + Sizes());
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Phone camera rec: TakePicture: " + ex.Message);
		}
	}

	private static void GrabPre(RenderTexture renderTexture)
	{
		try
		{
			grabFrame = Time.frameCount;
			bool mirrored = FrameSubmit.MirrorFrame == Time.frameCount;
			Plugin.L.LogInfo("Phone camera rec: the game grabs the window, frame " + Time.frameCount + ", into " + (renderTexture != null ? renderTexture.width + " x " + renderTexture.height : "null") + "; our left eye "
				+ (mirrored ? "WAS already copied to the window this frame (the picture is the eye's view)" : "not yet copied this frame (the picture is what the window held before)") + ", mirror to the window " + Plugin.MirrorToDesktop.Value + ", " + Sizes());
			SaveEye();
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Phone camera rec: the grab: " + ex.Message);
		}
	}

	private static void SaveEye()
	{
		RenderTexture eye = VRRig.I?.Eyes?.Output(0);
		if (eye == null || pics >= 4)
		{
			return;
		}
		Write(eye, "dreamlightvr_photo_eye_" + (pics + 1) + ".png");
	}

	private static void SavePicture(PhotoView v)
	{
		try
		{
			Texture t = v.picture != null ? v.picture.texture : null;
			if (t == null || pics >= 4)
			{
				Plugin.L.LogInfo("Phone camera rec: the picture taken: " + (t == null ? "none on the view" : "(4 written already)"));
				return;
			}
			pics++;
			Plugin.L.LogInfo("Phone camera rec: the picture taken is " + t.width + " x " + t.height + " (" + t.name + "), grabbed at frame " + grabFrame);
			Write(t, "dreamlightvr_photo_check_" + pics + ".png");
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Phone camera rec: the picture taken: " + ex.Message);
		}
	}

	private static void Write(Texture t, string file)
	{
		RenderTexture was = RenderTexture.active;
		RenderTexture rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
		try
		{
			Graphics.Blit(t, rt);
			RenderTexture.active = rt;
			Texture2D pic = new Texture2D(t.width, t.height, TextureFormat.RGB24, false);
			pic.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
			pic.Apply();
			string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, file);
			System.IO.File.WriteAllBytes(path, ImageConversion.EncodeToPNG(pic));
			UnityEngine.Object.Destroy(pic);
			Plugin.L.LogInfo("Phone camera rec: written " + path);
		}
		finally
		{
			RenderTexture.active = was;
			RenderTexture.ReleaseTemporary(rt);
		}
	}
}
