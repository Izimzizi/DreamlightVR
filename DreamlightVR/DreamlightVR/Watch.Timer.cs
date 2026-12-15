using System;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// A timer projected from the watch ([UI] WatchTimer, WatchTimerSize; docs/HUD_TO_VR.md step 6, decided 13 December:
// "projected from the watch like a hologram that stays on until the timer runs out, even if not looked at").
//
// The only timer the game's HUD shows over play is the obstacle course's (HudMenu._obstacleCourseHud,
// ObstacleCourseHud: the 3-2-1-GO countdown, the time gauge, the collected count; fed by its view model from the
// minigame's events, its Update counting the time while the timer runs, and gone 7 s after the finish). Guardian
// trials have no timer on the HUD (only notifications: the watch's notes). The game's own piece is taken onto a
// small canvas of ours above the watch, as the quest tracker is taken onto the watch, so its look, sounds and
// animations stay the game's; off the HUD, the flat one is gone meanwhile. While it shows something, the canvas
// floats a few centimetres above the watch face, upright and facing you, whatever the wrist does, slightly
// see-through, with a faint light cone from the face up to it (the game's ArtWindow blue); nothing on it takes a
// finger, so taps and slides on the watch work under it. When it goes, the wrist buzzes. A test (VR settings) runs
// the same piece through a 30 s course of the game's own HUD calls (OnShowCountdown, then Finish), no game state.
internal static partial class Watch
{
	private static Canvas timerCanvas;
	private static RectTransform timerRoot, timerHolder;
	private static CanvasGroup timerGroup;
	private static Transform cone;
	private static Mesh coneMesh;
	private static bool timerShown;
	private static float timerWidth = 500f;
	private static float testEndAt = -1f, testGoneAt = -1f;

	/// <summary>VR settings: a 30 s obstacle course timer on the game's own HUD piece (no game state touched).</summary>
	public static void TestTimer()
	{
		ObstacleCourseHud oc = hud != null && !hud.WasCollected ? hud._obstacleCourseHud : null;
		if (oc == null)
		{
			Plugin.L.LogInfo("Watch: no test timer: the game's HUD isn't loaded (be in the world)");
			return;
		}
		try
		{
			oc.OnShowCountdown(10, 30f);
			// the game's countdown takes 3 s before the time runs
			testEndAt = Time.unscaledTime + 33f;
			Plugin.L.LogInfo("Watch: a test timer (30 s) on the game's obstacle course HUD");
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Watch: the test timer didn't start: " + ex.Message);
		}
	}

	private static void TimerTick()
	{
		ObstacleCourseHud oc = hud != null && !hud.WasCollected ? hud._obstacleCourseHud : null;
		if (testEndAt > 0f && Time.unscaledTime >= testEndAt && oc != null)
		{
			testEndAt = -1f;
			try
			{
				oc.Finish(true);
			}
			catch (Exception ex)
			{
				Plugin.L.LogInfo("Watch: the test timer didn't finish: " + ex.Message);
			}
		}
		if (!Plugin.WatchTimer.Value || oc == null)
		{
			GiveBack("timer");
			TimerShow(false);
			return;
		}
		if (timerCanvas == null || timerCanvas.WasCollected)
		{
			timerCanvas = MakeCanvas("VR_WatchTimer", 600f, out timerRoot);
			timerGroup = timerCanvas.gameObject.AddComponent<CanvasGroup>();
			timerGroup.interactable = false;
			timerGroup.blocksRaycasts = false;
			timerHolder = Child("Timer", timerRoot, Vector2.zero, new Vector2(600f, 600f));
			pieces.Remove("timer");
		}
		RectTransform rt = oc.GetComponent<RectTransform>();
		if (rt != null && rt.rect.width > 10f && !(pieces.TryGetValue("timer", out Piece p0) && p0.T != null && p0.T.Pointer == rt.Pointer))
		{
			timerWidth = rt.rect.width;
		}
		Take("timer", oc, timerHolder, false);
		bool shows = TimerVisible(oc);
		if (shows != timerShown)
		{
			Plugin.L.LogInfo("Watch: the obstacle course timer " + (shows ? "projected over the watch" : "gone") + " (" + timerWidth.ToString("F0") + " px wide)");
			if (!shows)
			{
				// its end: a buzz at the wrist
				Controls.Haptic(Hand.Off, 0.5f, 0.15f);
			}
		}
		TimerShow(shows);
		if (shows)
		{
			PlaceTimer();
		}
	}

	private static void TimerShow(bool on)
	{
		timerShown = on;
		if (timerCanvas != null && !timerCanvas.WasCollected && timerCanvas.enabled != on)
		{
			timerCanvas.enabled = on;
		}
		if (cone != null && !cone.WasCollected && cone.gameObject.activeSelf != on)
		{
			cone.gameObject.SetActive(on);
		}
	}

	// a few centimetres over the watch face, upright, facing you; the cone from the face up to its bottom
	private static void PlaceTimer()
	{
		if (spot == null || spot.WasCollected)
		{
			return;
		}
		float s = VRRig.S;
		float width = 0.12f * Mathf.Clamp(Plugin.WatchTimerSize.Value, 0.3f, 3f) * s;
		float k = width / Mathf.Max(100f, timerWidth);
		Vector3 eye = VRRig.I.Head.position;
		Vector3 face = spot.position;
		float half = width * 0.5f * Mathf.Max(0.3f, timerRoot.sizeDelta.y / Mathf.Max(1f, timerRoot.sizeDelta.x));
		Vector3 at = face + Vector3.up * (0.06f * s + half);
		Vector3 to = at - eye;
		to.y = 0f;
		Quaternion turn = Quaternion.LookRotation(to.sqrMagnitude > 1e-6f ? to : Vector3.forward, Vector3.up);
		timerRoot.SetPositionAndRotation(at, turn);
		timerRoot.localScale = new Vector3(k, k, k);
		timerRoot.sizeDelta = new Vector2(timerWidth, timerWidth * 0.6f);
		timerHolder.sizeDelta = timerRoot.sizeDelta;
		// slightly see-through
		timerGroup.alpha = 0.92f;
		Cone(face, at - Vector3.up * half, width, turn);
	}

	// the light cone: a soft fan from the face (narrow) to the panel's bottom edge (its width), brighter at the face
	private static void Cone(Vector3 from, Vector3 to, float width, Quaternion turn)
	{
		if (cone == null || cone.WasCollected)
		{
			GameObject g = new GameObject("VR_WatchTimerCone");
			KeepOnReset.Keep(g);
			cone = g.transform;
			coneMesh = new Mesh();
			g.AddComponent<MeshFilter>().sharedMesh = coneMesh;
			MeshRenderer r = g.AddComponent<MeshRenderer>();
			Material m = new Material(Canvas.GetDefaultCanvasMaterial());
			m.renderQueue = 3100;
			r.sharedMaterial = m;
			r.shadowCastingMode = ShadowCastingMode.Off;
			r.receiveShadows = false;
		}
		cone.SetPositionAndRotation(from, turn);
		cone.localScale = Vector3.one;
		Vector3 up = Quaternion.Inverse(turn) * (to - from);
		float w0 = width * 0.05f, w1 = width * 0.5f;
		coneMesh.vertices = new[] { new Vector3(-w0, 0f, 0f), new Vector3(w0, 0f, 0f), up + new Vector3(-w1, 0f, 0f), up + new Vector3(w1, 0f, 0f) };
		Color c0 = UiLook.Faded(UiLook.ArtWindow, 0.22f), c1 = UiLook.Faded(UiLook.ArtWindow, 0.04f);
		coneMesh.colors = new[] { c0, c0, c1, c1 };
		// both faces
		coneMesh.triangles = new[] { 0, 2, 1, 1, 2, 3, 0, 1, 2, 1, 3, 2 };
		coneMesh.RecalculateBounds();
	}

	// something of it to see: running, or a part drawn (its canvas groups' alpha counted: idle, it is there but clear)
	private static bool TimerVisible(ObstacleCourseHud oc)
	{
		if (!oc.isActiveAndEnabled)
		{
			return false;
		}
		try
		{
			if (oc._timerRunning)
			{
				return true;
			}
		}
		catch
		{
		}
		foreach (UnityEngine.UI.Graphic g in oc.GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
		{
			if (g == null || !g.enabled || g.color.a <= 0.01f)
			{
				continue;
			}
			float a = 1f;
			for (Transform t = g.transform; t != null && a > 0.01f; t = t.parent)
			{
				CanvasGroup cg = t.GetComponent<CanvasGroup>();
				if (cg != null)
				{
					a *= cg.alpha;
				}
				if (t.Pointer == oc.transform.Pointer)
				{
					break;
				}
			}
			if (a > 0.01f)
			{
				return true;
			}
		}
		return false;
	}

	// one piece back to where the game had it
	private static void GiveBack(string key)
	{
		if (!pieces.TryGetValue(key, out Piece p))
		{
			return;
		}
		pieces.Remove(key);
		try
		{
			if (p.T != null && !p.T.WasCollected && p.WasParent != null && !p.WasParent.WasCollected)
			{
				p.T.SetParent(p.WasParent, false);
				p.T.anchorMin = p.WasAnchorMin;
				p.T.anchorMax = p.WasAnchorMax;
				p.T.pivot = p.WasPivot;
				p.T.anchoredPosition = p.WasPos;
				p.T.sizeDelta = p.WasSize;
				p.T.localScale = Vector3.one;
			}
		}
		catch
		{
		}
	}
}
