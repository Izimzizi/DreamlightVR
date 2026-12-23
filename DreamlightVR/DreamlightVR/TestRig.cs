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
//   tap T     rest T S     slide T1 T2 S     (the right index tip; T: tablet:NAME, tablet:screen:X,Y, arm:X,Y cm)
//   garment ID|0|off  (on the mod's body copy only)     rebuild  (the arm display measured and built again)
//   expect menu NAME|none     expect home     expect armpage N     state
//   armpage N  (slides until the armband shows page N, else FAIL)     menu NAME|none  (else FAIL and the run stops)
//   standin TEXT...|off  (the tracker page's text)     standin effects N [long]|off  (N stand-in entries the game lays out)
//   standin duty N [long]|off  (N stand-in rows in the duty tracker's lists)     armtext  (what the armband's page draws, line by line)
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

	/// <summary>Test mode only: a stand-in text for the tracker page (nothing is tracked in the save).</summary>
	internal static string StandIn;

	private static int gotoPage = -1, gotoTries;

	/// <summary>A test script is running.</summary>
	internal static bool On => started;

	// the script's poses (room space for the head; the head's yaw frame for the hands)
	private static bool headSet;
	private static Vector3 headPos = new Vector3(0f, 1.6f, 0f);
	private static Quaternion headRot = Quaternion.identity;
	private static readonly bool[] handSet = new bool[2];
	private static readonly Vector3[] handPos = new Vector3[2];
	private static readonly Quaternion[] handRot = new Quaternion[2];

	// The scripted fingertip: the right index tip brought to a target and moved along a path (from above it onto it,
	// pressed in, held, slid, lifted) at a finger's speed. Each frame the right hand is moved by how far the drawn tip
	// still is from where it should be (the hand's pose and the finger's bend are the mod's own).
	private sealed class Stroke
	{
		public Vector3 From, To, Normal;
		public float Press, Hold, Slide;
		public float Start;
		public string What;
	}

	private static Stroke stroke;
	private static Vector3 tipFix;
	private static int strokeFrames;
	private static readonly Vector3[] moveFrom = new Vector3[2], moveTo = new Vector3[2];
	private static readonly Quaternion[] moveFromRot = new Quaternion[2], moveToRot = new Quaternion[2];
	private static readonly float[] moveStart = new float[2], moveTime = new float[2];
	private static Vector3 lastPos;
	private static Quaternion lastRot = Quaternion.identity;
	private const float Above = 0.03f, Speed = 0.15f, Depth = 0.008f;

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
		string g = FullBody.TestGarmentTick();
		if (g != null)
		{
			Line(g);
		}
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
		// armpage N: slides until the armband shows that page, each slide checked (the script never assumes its page)
		if (gotoPage >= 0)
		{
			if (Watch.TestPage == gotoPage)
			{
				Line("PASS armpage " + gotoPage + " after " + gotoTries + " slides");
				gotoPage = -1;
			}
			else if (gotoTries >= 4)
			{
				Line("FAIL armpage " + gotoPage + ": still page " + Watch.TestPage + " after 4 slides");
				gotoPage = -1;
			}
			else
			{
				gotoTries++;
				StartStroke("arm:3,-1", "arm:-3,-1", 0.05f, 1.2f, "slide toward page " + gotoPage + " (now " + Watch.TestPage + ")");
				waitUntil += 0.6f;
				return;
			}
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
		case "handmove":
		{
			// handmove L|R X Y Z RX RY RZ SECONDS: from where it is, at a steady speed
			int m = a[1].ToUpperInvariant() == "L" ? 0 : 1;
			moveFrom[m] = handPos[m];
			moveFromRot[m] = handRot[m];
			moveTo[m] = new Vector3(F(a[2]), F(a[3]), F(a[4]));
			moveToRot[m] = Quaternion.Euler(F(a[5]), F(a[6]), F(a[7]));
			moveStart[m] = now;
			moveTime[m] = Mathf.Max(0.05f, F(a[8]));
			handSet[m] = true;
			break;
		}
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
		case "tap":
		case "rest":
			// tap TARGET / rest TARGET SECONDS
			StartStroke(a[1], a[1], c == "rest" ? F(a[2]) : 0.08f, 0f, cmd);
			break;
		case "slide":
			// slide TARGET_A TARGET_B SECONDS
			StartStroke(a[1], a[2], 0.05f, F(a[3]), cmd);
			break;
		case "expect":
			Expect(a);
			break;
		case "state":
			Line("state: " + Tablet.TestState + "; " + Watch.TestState + "; menu " + (ScreenPlace.TopMenu == "" ? "none" : ScreenPlace.TopMenu) + ", the VR screen at " + ScreenPlace.Current);
			break;
		case "armtext":
			Line("armband text: " + Watch.TestPageText());
			break;
		case "pages":
			// pages: how far the armband's pages were from its screen before they were put on it after the body's
			// pose (the step they were drawn from before watch43), and after, since the last "pages"
			Line(Watch.TestPagesLag());
			break;
		case "oldplace":
			Watch.TestOldPlace = a[1] == "on";
			Line("pages placed " + (Watch.TestOldPlace ? "in the game's update (as up to watch42)" : "after the body's pose"));
			break;
		case "armpage":
			gotoPage = int.Parse(a[1]);
			gotoTries = 0;
			break;
		case "menu":
		{
			string open = ScreenPlace.TopMenu == "" ? "none" : ScreenPlace.TopMenu;
			if (!string.Equals(open, a[1], StringComparison.OrdinalIgnoreCase))
			{
				Line("FAIL menu " + a[1] + ": " + open + " is open; the run stops here");
				at = lines.Count - 1;
			}
			break;
		}
		case "standin":
			// standin TEXT...|off: in test mode only, a long text on the tracker page where "Nothing tracked" stands
			if (a[1] == "effects")
			{
				// standin effects N|off: the effects page with N rows (copies of the game's), test mode only
				Line(Watch.TestEffects(a[2] == "off" ? -1 : int.Parse(a[2]), a.Length > 3 && a[3] == "long"));
				break;
			}
			if (a[1] == "duty")
			{
				// standin duty N [long]|off: the tracked duty's rows replaced by N stand-in rows in the lists the game's
				// duty tracker builds its rows from (its UI only; the save isn't touched), test mode only
				Line(Watch.TestDuty(a[2] == "off" ? -1 : int.Parse(a[2]), a.Length > 3 && a[3] == "long"));
				break;
			}
			StandIn = a[1] == "off" ? null : string.Join(" ", a, 1, a.Length - 1);
			Line("stand-in tracker text " + (StandIn == null ? "off" : "on (" + StandIn.Length + " characters)"));
			break;
		case "garment":
			// garment ID|0|off: drawn on the mod's body copy only (the save's outfit isn't touched)
			Line(FullBody.TestGarment(a[1]));
			break;
		case "rebuild":
			// the armband built again (its lift measured again, e.g. over a garment)
			Watch.TestRebuild();
			Line("arm display built again");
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

	// a target: tablet:NAME (or tablet:screen:x,y), arm:x,y (cm on the arm display's face)
	private static bool Target(string t, out Vector3 at, out Vector3 normal, out string why)
	{
		at = normal = Vector3.zero;
		why = "";
		int k = t.IndexOf(':');
		string kind = k < 0 ? t : t.Substring(0, k).ToLowerInvariant(), rest = k < 0 ? "" : t.Substring(k + 1);
		if (kind == "tablet")
		{
			bool ok = Tablet.TestTarget(rest, out at, out normal, out string names);
			why = ok ? "" : "no " + rest + " on the tablet (there: " + names + ")";
			return ok;
		}
		if (kind == "arm")
		{
			string[] xy = rest.Split(',');
			bool ok = Watch.TestFace(F(xy[0]), F(xy[1]), out at, out normal);
			why = ok ? "" : "the arm display isn't shown";
			return ok;
		}
		why = "unknown target " + t;
		return false;
	}

	private static void StartStroke(string a, string b, float hold, float slide, string what)
	{
		if (!Target(a, out Vector3 pa, out Vector3 na, out string why) || !Target(b, out Vector3 pb, out _, out why))
		{
			Line("FAIL " + what + ": " + why);
			return;
		}
		stroke = new Stroke { From = pa, To = pb, Normal = na.normalized, Hold = hold, Slide = slide, Start = Time.unscaledTime, What = what };
		// the script waits for the stroke: down, held, slid, up
		waitUntil = Time.unscaledTime + StrokeTime(stroke) + 0.2f;
		Line(what + ": from " + (pa - VRRig.I.Head.position).magnitude.ToString("F2") + " m from the head");
	}

	private static float StrokeTime(Stroke s) => 2f * (Above + Depth) / Speed + s.Hold + s.Slide + 0.7f;

	// where the tip should be now on the stroke (world)
	private static bool StrokeAt(out Vector3 want)
	{
		want = Vector3.zero;
		Stroke s = stroke;
		if (s == null)
		{
			return false;
		}
		float t = Time.unscaledTime - s.Start;
		float down = (Above + Depth) / Speed;
		float s0 = 0.7f, s1 = s0 + down, s2 = s1 + s.Hold * 0.5f, s3 = s2 + s.Slide, s4 = s3 + s.Hold * 0.5f, s5 = s4 + down;
		float S = VRRig.S;
		Vector3 path;
		float off;
		if (t < s0)
		{
			path = s.From;
			off = Above;
		}
		else if (t < s1)
		{
			path = s.From;
			off = Mathf.Lerp(Above, -Depth, (t - s0) / down);
		}
		else if (t < s2)
		{
			path = s.From;
			off = -Depth;
		}
		else if (t < s3)
		{
			path = Vector3.Lerp(s.From, s.To, (t - s2) / Mathf.Max(1e-3f, s.Slide));
			off = -Depth;
		}
		else if (t < s4)
		{
			path = s.To;
			off = -Depth;
		}
		else if (t < s5)
		{
			path = s.To;
			off = Mathf.Lerp(-Depth, Above, (t - s4) / down);
		}
		else
		{
			stroke = null;
			return false;
		}
		want = path + s.Normal * (off * S);
		return true;
	}

	private static void Expect(string[] a)
	{
		string what = a[1].ToLowerInvariant();
		string want = a.Length > 2 ? string.Join(" ", a, 2, a.Length - 2) : "";
		string got;
		bool ok;
		switch (what)
		{
		case "menu":
			got = ScreenPlace.TopMenu == "" ? "none" : ScreenPlace.TopMenu;
			ok = string.Equals(got, want, StringComparison.OrdinalIgnoreCase);
			break;
		case "home":
			got = Tablet.TestHome ? "home page" : "not the home page";
			ok = Tablet.TestHome;
			break;
		case "armpage":
			got = Watch.TestPage.ToString();
			ok = got == want;
			break;
		default:
			Line("FAIL unknown expect " + what);
			return;
		}
		Line((ok ? "PASS" : "FAIL") + " expect " + what + " " + want + ": " + got);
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
			if (moveTime[h] > 0f)
			{
				float f = Mathf.Clamp01((Time.unscaledTime - moveStart[h]) / moveTime[h]);
				handPos[h] = Vector3.Lerp(moveFrom[h], moveTo[h], f);
				handRot[h] = Quaternion.Slerp(moveFromRot[h], moveToRot[h], f);
				if (f >= 1f)
				{
					moveTime[h] = 0f;
				}
			}
			if (handSet[h])
			{
				(h == 0 ? rig.LeftHand : rig.RightHand).SetLocalPositionAndRotation(rig.Head.localPosition + yaw * handPos[h], yaw * handRot[h]);
			}
		}
		// the fingertip on its stroke: the right hand pointing at the point from the right shoulder (as a hand reaches
		// out to press), moved each frame by how far the drawn tip (the right arm's, without the hold-back the solid
		// surfaces put on it; drawn from last frame's hand) still is from where it should be
		if (StrokeAt(out Vector3 want))
		{
			Transform hand = rig.RightHand;
			Transform holder = hand.parent;
			Vector3 wantL = holder.InverseTransformPoint(want);
			Vector3 shoulder = rig.Head.localPosition + yaw * new Vector3(0.18f, -0.25f, 0f);
			Vector3 reach = wantL - shoulder;
			hand.localRotation = Quaternion.LookRotation(reach.sqrMagnitude > 1e-4f ? reach : yaw * Vector3.forward, yaw * Vector3.up);
			if (strokeFrames > 0)
			{
				// the right arm's own (the nearest to the hand was at times the left's, sliding on the left forearm:
				// the tip jumped and the finger lifted mid-slide, then touched again: two page turns in one slide)
				FullBody.IndexTipOf(false, out Vector3 tip);
				tip -= TouchStop.HeldBack(Hand.Main);
				Vector3 miss = wantL - holder.InverseTransformPoint(tip);
				tipFix = Vector3.ClampMagnitude(tipFix + miss * 0.4f, 0.3f);
				if ((strokeFrames % 20) == 1)
				{
					Line("  finger: the drawn tip " + (miss * 100f).ToString("F1") + " cm from where it should be; the hand moved " + (tipFix * 100f).ToString("F1") + " cm for it");
				}
			}
			strokeFrames++;
			hand.localPosition = wantL - hand.localRotation * new Vector3(0f, 0f, 0.1f) + tipFix;
			lastPos = hand.localPosition;
			lastRot = hand.localRotation;
		}
		else
		{
			tipFix = Vector3.zero;
			strokeFrames = 0;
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
		string crop = CropArmband(rig, name);
		Line("captured " + name + " (both eyes" + crop + "); the VR screen at " + ScreenPlace.Current + ", menu " + Game.InMenu + ", VR settings " + SettingsMenu.Open);
	}

	// the armband's screen cut out of the left eye's picture at its full size (NAME_arm.png), so its text can be read
	// as it is drawn: its corners projected through the left eye's camera, with a margin round them
	private static string CropArmband(VRRig rig, string name)
	{
		if (!Watch.TestScreenCorners(out Vector3[] corners))
		{
			return "";
		}
		Camera cam = rig.Eyes[0];
		RenderTexture src = rig.Eyes.Output(0) ?? rig.Eyes.Drawn(0);
		if (cam == null || src == null)
		{
			return "";
		}
		float x0 = 1f, x1 = 0f, y0 = 1f, y1 = 0f;
		foreach (Vector3 c in corners)
		{
			Vector3 v = cam.WorldToViewportPoint(c);
			if (v.z <= 0f)
			{
				return ", the armband behind the eye";
			}
			x0 = Mathf.Min(x0, v.x);
			x1 = Mathf.Max(x1, v.x);
			y0 = Mathf.Min(y0, v.y);
			y1 = Mathf.Max(y1, v.y);
		}
		float mx = (x1 - x0) * 0.12f, my = (y1 - y0) * 0.12f;
		x0 = Mathf.Clamp01(x0 - mx);
		x1 = Mathf.Clamp01(x1 + mx);
		y0 = Mathf.Clamp01(y0 - my);
		y1 = Mathf.Clamp01(y1 + my);
		int w = src.width, h = src.height;
		int px = Mathf.FloorToInt(x0 * w), py = Mathf.FloorToInt(y0 * h), pw = Mathf.CeilToInt((x1 - x0) * w), ph = Mathf.CeilToInt((y1 - y0) * h);
		if (pw < 8 || ph < 8)
		{
			return ", the armband out of the left eye's view";
		}
		RenderTexture tmp = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
		Graphics.Blit(src, tmp, new Vector2(1f, -1f), new Vector2(0f, 1f));
		RenderTexture was = RenderTexture.active;
		RenderTexture.active = tmp;
		Texture2D pic = new Texture2D(pw, ph, TextureFormat.RGBA32, false);
		pic.ReadPixels(new Rect(px, py, pw, ph), 0, 0);
		pic.Apply();
		RenderTexture.active = was;
		RenderTexture.ReleaseTemporary(tmp);
		File.WriteAllBytes(Path.Combine(runDir, name + "_arm.png"), ImageConversion.EncodeToPNG(pic));
		Object.Destroy(pic);
		return ", the armband cut out at " + pw + " x " + ph + " px of the eye's " + w + " x " + h;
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
