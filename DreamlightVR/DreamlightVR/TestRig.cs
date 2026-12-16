using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The test rig ([Test] Enabled, off by default): runs a script that stands in for the person in the headset, so a
// build can be checked on this PC with SteamVR's null headset (tools\test-rig). While a script runs, its head and
// hand poses replace tracking (VRRig, after the poses are read) and its buttons replace the controllers' (XR); it
// saves what each eye sees as pictures and writes "Test:" lines (PASS / FAIL where a thing can be measured).
//
// The script ([Test] Script, a text file; one command a line, # a comment; times in seconds, lengths in metres):
//   wait S                          waitfor world|title [TIMEOUT]       presstill world BUTTON EVERY TIMEOUT
//   head X Y Z YAW PITCH            (in the room: from the play area's middle, y up from the floor)
//   hand L|R X Y Z PITCH YAW ROLL   (from the head, in its yaw: x right, y up, z ahead; turned in that frame)
//   hands off                       (both hands back to tracking: off in the null headset)
//   press A|B|X|Y|LT|RT|LG|RG|LS|RS S     hold LT|RT|LG|RG on|off     stick L|R X Y S
//   set SECTION KEY VALUE           (a setting, as in the config file)
//   capture NAME                    (both eyes, to [Test] Output\<run>\NAME_L.png / _R.png)
//   check armband|screen|tablet     settings                (opens / closes the VR settings)
//   log TEXT                        quit                    (the game quits: the end of a run)
internal static class TestRig
{
	public static bool Running { get; private set; }

	private static readonly List<string> lines = new List<string>();
	private static int at;
	private static float waitUntil = -1f, waitTimeout;
	private static string waitFor;
	// presstill: a button pressed every few seconds until the wait is over (the title screen's "press a button" and
	// "Continue")
	private static string tillButton;
	private static float tillEvery, tillNext;
	private static string runDir;
	private static bool started;

	// the script's poses (room space for the head; the head's yaw frame for the hands)
	private static bool headSet;
	private static Vector3 headPos = new Vector3(0f, 1.6f, 0f);
	private static Quaternion headRot = Quaternion.identity;
	private static readonly bool[] handSet = new bool[2];
	private static readonly Vector3[] handPos = new Vector3[2];
	private static readonly Quaternion[] handRot = new Quaternion[2];

	// the script's buttons: held until a time (or on)
	private static readonly Dictionary<string, float> heldUntil = new Dictionary<string, float>();
	private static readonly Vector2[] stick = new Vector2[2];
	private static readonly float[] stickUntil = new float[2];

	public static void Tick()
	{
		if (!Plugin.TestEnabled.Value)
		{
			Running = false;
			return;
		}
		if (!started)
		{
			started = true;
			Load();
		}
		if (!Running)
		{
			return;
		}
		float now = Time.unscaledTime;
		if (waitFor != null)
		{
			bool ok = waitFor == "world" ? InWorld : waitFor == "title" ? Game.LocalPlayer == null : true;
			if (!ok && tillButton != null && now >= tillNext)
			{
				tillNext = now + tillEvery;
				heldUntil[tillButton] = now + 0.15f;
			}
			if (ok || now >= waitTimeout)
			{
				tillButton = null;
				Line((ok ? "PASS" : "FAIL") + " waitfor " + waitFor + (ok ? "" : " (timed out)") + " at " + now.ToString("F1") + " s");
				waitFor = null;
			}
			return;
		}
		if (now < waitUntil)
		{
			return;
		}
		// a few commands a frame, up to the next wait
		for (int n = 0; n < 20 && Running && at < lines.Count && waitFor == null && Time.unscaledTime >= waitUntil; n++)
		{
			string cmd = lines[at++];
			try
			{
				Run(cmd);
			}
			catch (Exception ex)
			{
				Line("FAIL command '" + cmd + "': " + ex.Message);
			}
		}
		if (at >= lines.Count && Running && waitFor == null && Time.unscaledTime >= waitUntil)
		{
			Line("script done");
			Running = false;
		}
	}

	private static bool InWorld => Game.LocalPlayer != null && !Game.LocalPlayer.WasCollected && Game.CameraOn && !Game.InMenu && FullBody.HandsOn;

	private static void Load()
	{
		string path = Plugin.TestScript.Value;
		if (string.IsNullOrEmpty(path) || !File.Exists(path))
		{
			Plugin.L.LogWarning("Test: no script at '" + path + "'");
			return;
		}
		foreach (string raw in File.ReadAllLines(path))
		{
			string l = raw.Trim();
			if (l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal))
			{
				lines.Add(l);
			}
		}
		runDir = Path.Combine(Plugin.TestOutput.Value, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
		Directory.CreateDirectory(runDir);
		Running = true;
		Line("script " + path + ", " + lines.Count + " commands, pictures to " + runDir);
	}

	private static void Line(string s) => Plugin.L.LogInfo("Test: " + s);

	private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

	private static void Run(string cmd)
	{
		string[] a = cmd.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
		string c = a[0].ToLowerInvariant();
		float now = Time.unscaledTime;
		switch (c)
		{
		case "wait":
			waitUntil = now + F(a[1]);
			break;
		case "waitfor":
			waitFor = a[1].ToLowerInvariant();
			waitTimeout = now + (a.Length > 2 ? F(a[2]) : 120f);
			break;
		case "presstill":
			// presstill world|title BUTTON EVERY TIMEOUT
			waitFor = a[1].ToLowerInvariant();
			tillButton = a[2].ToUpperInvariant();
			tillEvery = F(a[3]);
			tillNext = now + 1f;
			waitTimeout = now + F(a[4]);
			break;
		case "head":
			headSet = true;
			headPos = new Vector3(F(a[1]), F(a[2]), F(a[3]));
			headRot = Quaternion.Euler(F(a[5]), F(a[4]), 0f);
			break;
		case "hand":
			if (a[1].ToLowerInvariant() == "off")
			{
				handSet[0] = handSet[1] = false;
				break;
			}
			int h = a[1].ToUpperInvariant() == "L" ? 0 : 1;
			handSet[h] = true;
			handPos[h] = new Vector3(F(a[2]), F(a[3]), F(a[4]));
			handRot[h] = Quaternion.Euler(F(a[5]), F(a[6]), F(a[7]));
			break;
		case "hands":
			handSet[0] = handSet[1] = false;
			break;
		case "press":
			heldUntil[a[1].ToUpperInvariant()] = now + (a.Length > 2 ? F(a[2]) : 0.15f);
			break;
		case "hold":
			heldUntil[a[1].ToUpperInvariant()] = a[2].ToLowerInvariant() == "on" ? float.MaxValue : -1f;
			break;
		case "stick":
			int sh = a[1].ToUpperInvariant() == "L" ? 0 : 1;
			stick[sh] = new Vector2(F(a[2]), F(a[3]));
			stickUntil[sh] = now + F(a[4]);
			break;
		case "set":
			Set(a[1], a[2], string.Join(" ", a, 3, a.Length - 3));
			break;
		case "capture":
			Capture(a[1]);
			break;
		case "check":
			Check(a[1].ToLowerInvariant());
			break;
		case "settings":
			SettingsMenu.TestShowOrHide();
			Line("VR settings " + (SettingsMenu.Open ? "opened" : "closed") + "; the VR screen at " + ScreenPlace.Current);
			break;
		case "log":
			Line(string.Join(" ", a, 1, a.Length - 1));
			break;
		case "quit":
			Line("quitting the game (end of the run)");
			Running = false;
			Application.Quit();
			break;
		default:
			Line("FAIL unknown command '" + cmd + "'");
			break;
		}
	}

	private static void Set(string section, string key, string value)
	{
		foreach (var kv in Plugin.Instance.Config)
		{
			if (kv.Key.Section == section && kv.Key.Key == key)
			{
				kv.Value.BoxedValue = TomlTypeConverter.ConvertToValue(value, kv.Value.SettingType);
				Line("set [" + section + "] " + key + " = " + value);
				return;
			}
		}
		Line("FAIL set: no [" + section + "] " + key);
	}

	// ---- standing in for the headset ----

	/// <summary>VRRig, after the poses are read: the script's head and hands in their place.</summary>
	public static void Pose(VRRig rig)
	{
		if (!Running)
		{
			return;
		}
		if (headSet)
		{
			float ipd = 0.063f;
			Transform l = rig.Eyes.Left.transform, r = rig.Eyes.Right.transform;
			l.SetLocalPositionAndRotation(headPos + headRot * new Vector3(-ipd * 0.5f, 0f, 0f), headRot);
			r.SetLocalPositionAndRotation(headPos + headRot * new Vector3(ipd * 0.5f, 0f, 0f), headRot);
			rig.Head.SetLocalPositionAndRotation(headPos, headRot);
		}
		Quaternion yaw = Quaternion.Euler(0f, rig.Head.localEulerAngles.y, 0f);
		for (int h = 0; h < 2; h++)
		{
			if (handSet[h])
			{
				(h == 0 ? rig.LeftHand : rig.RightHand).SetLocalPositionAndRotation(rig.Head.localPosition + yaw * handPos[h], yaw * handRot[h]);
			}
		}
	}

	private static bool Held(string b) => heldUntil.TryGetValue(b, out float t) && Time.unscaledTime < t;

	/// <summary>XR: the script's controls replace the controllers' while it runs (null: not running).</summary>
	public static float? Trigger(int hand) => Running ? (Held(hand == 0 ? "LT" : "RT") ? 1f : 0f) : null;

	public static float? Grip(int hand) => Running ? (Held(hand == 0 ? "LG" : "RG") ? 1f : 0f) : null;

	public static bool? Primary(int hand) => Running ? Held(hand == 0 ? "X" : "A") : null;

	public static bool? Secondary(int hand) => Running ? Held(hand == 0 ? "Y" : "B") : null;

	public static bool? StickClick(int hand) => Running ? Held(hand == 0 ? "LS" : "RS") : null;

	public static bool Stick(int hand, out float x, out float y)
	{
		x = y = 0f;
		if (!Running)
		{
			return false;
		}
		if (Time.unscaledTime < stickUntil[hand])
		{
			x = stick[hand].x;
			y = stick[hand].y;
		}
		return true;
	}

	// ---- pictures ----

	private static void Capture(string name)
	{
		VRRig rig = VRRig.I;
		if (rig == null || rig.Eyes == null)
		{
			Line("FAIL capture " + name + ": no eyes");
			return;
		}
		for (int eye = 0; eye < 2; eye++)
		{
			RenderTexture src = rig.Eyes.Output(eye) ?? rig.Eyes.Drawn(eye);
			if (src == null)
			{
				Line("FAIL capture " + name + ": no texture for eye " + eye);
				continue;
			}
			int w = src.width / 2, hgt = src.height / 2;
			RenderTexture tmp = RenderTexture.GetTemporary(w, hgt, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
			// turned upright (the eye textures are stored the other way up: watch41's first pictures)
			Graphics.Blit(src, tmp, new Vector2(1f, -1f), new Vector2(0f, 1f));
			RenderTexture was = RenderTexture.active;
			RenderTexture.active = tmp;
			Texture2D pic = new Texture2D(w, hgt, TextureFormat.RGBA32, false);
			pic.ReadPixels(new Rect(0, 0, w, hgt), 0, 0);
			pic.Apply();
			RenderTexture.active = was;
			RenderTexture.ReleaseTemporary(tmp);
			string path = Path.Combine(runDir, name + (eye == 0 ? "_L" : "_R") + ".png");
			File.WriteAllBytes(path, ImageConversion.EncodeToPNG(pic));
			Object.Destroy(pic);
		}
		Line("captured " + name + " (both eyes); the VR screen at " + ScreenPlace.Current + ", menu " + Game.InMenu + ", VR settings " + SettingsMenu.Open);
	}

	// ---- checks ----

	private static void Check(string what)
	{
		VRRig rig = VRRig.I;
		switch (what)
		{
		case "armband":
			foreach (string s in Watch.TestArmband(rig))
			{
				Line(s);
			}
			break;
		case "screen":
			bool flat = ScreenPlace.Current != ScreenPlace.Spot.Off && (ScreenPlace.Current != ScreenPlace.Spot.Hud || FlatHud.Draw());
			Line((flat ? "FAIL" : "PASS") + " nothing flat floating: the VR screen at " + ScreenPlace.Current + (ScreenPlace.Current == ScreenPlace.Spot.Hud ? " (drawn " + FlatHud.Draw() + ")" : "")
				+ " (menu " + Game.InMenu + ", VR settings " + SettingsMenu.Open + ")");
			break;
		case "tablet":
			foreach (string s in Tablet.TestHeld())
			{
				Line(s);
			}
			break;
		default:
			Line("FAIL unknown check " + what);
			break;
		}
	}
}
