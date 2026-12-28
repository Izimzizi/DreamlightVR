using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using BepInEx.Configuration;
using UnityEngine;

namespace DreamlightVR;

// The mod's settings (BepInEx/config/dreamlightvr.cfg). Section and key names and the defaults are what players'
// config files already hold: never rename a key or change a default without a migration. Field names are what
// the rest of the mod reads; where one differs from its key, the key is noted next to it.
public partial class Plugin
{
	// [General]
	internal static ConfigEntry<bool> MirrorToDesktop, SnapTurn, SkipIntros, VerboseLogging, Haptics;
	internal static ConfigEntry<float> SnapTurnAngle, SmoothTurnSpeed;
	internal static ConfigEntry<float> WeightPickaxe, WeightShovel, WeightCan, WeightRod, ReelAngle, FloatFollowAngle, FloatFollowTime;
	internal static ConfigEntry<string> FloatPoses;
	internal static ConfigEntry<string> MoveDirection;

	// [Camera]: what the eyes draw and how
	internal static ConfigEntry<string> SmartCull, DisabledRenderFeatures, AntiAliasing, UiAntiAliasing /* UiAntiAliasing2 */, DlssPreset, DlssSigns;
	internal static ConfigEntry<bool> OcclusionCulling, ExtraLights, UnityFrameLimiter;
	internal static ConfigEntry<bool> MatchEyeShadows, MatchEyeEffects, SkyNoise, NoDepthOfField, NoFog;
	internal static ConfigEntry<float> SmartCullSize, CullDistance, MaxShadowCascades, AnchorSmoothing;
	internal static ConfigEntry<float> GrassDistance, DetailDistance;

	// [Diagnostics]
	internal static ConfigEntry<bool> PerfLog, ToolDiag, ToolGripDiag, PickupRecord, Recorders;

	// [Gestures]
	internal static ConfigEntry<bool> GesturesOn /* Enabled */;

	// [View], [Diorama], [Comfort]
	internal static ConfigEntry<string> ViewMode, BodyShown, BodyCalibration, TurnVignette /* [Comfort] Vignette */;
	internal static ConfigEntry<float> YourEyeHeight;
	internal static ConfigEntry<bool> Seated, MatchCharacterSize, BodyFacesHead, RoomScale;
	internal static ConfigEntry<float> DioramaScale /* Scale */, DioramaTableTop /* TableTop */, DioramaTableDistance /* TableDistance */;

	// [OpenXR], [SteamPad], [Audio]
	internal static ConfigEntry<bool> FrameBindings, HearFromHead;
	internal static ConfigEntry<string> SteamPadMode /* Mode */, SteamPadButtons /* ExtraButtons */;

	// [Hands]: hands, tools and what the character holds
	internal static ConfigEntry<bool> FingerTouch, GrabTools, FloatTools, ToolWeight, PhysicalSwing, AimWithTool, PhysicalPour, PhysicalCast, TwoHandedReel;
	internal static ConfigEntry<bool> RodInHand, RewardsInHand, RewardFollowsHand, ItemAnimDetach;
	internal static ConfigEntry<float> LooseToolReach, SwingSpeed, CastSpeed, YankSpeed, ReelCrankDegrees, RewardHeight, RewardScale;
	internal static ConfigEntry<string> ToolsHand, ToolHeadEnds, HandOffsets, RewardRotation, HeldItemOffsets;
	internal static ConfigEntry<string> WeaponPositionOffset /* HeldItemPosition */, WeaponRotationOffset /* HeldItemRotation */;

	// [Aiming], [Input]
	internal static ConfigEntry<bool> AimWithHand, RightStickInGameplay, MenuStickSteps;
	internal static ConfigEntry<string> AimStickWhen, AimRotationOffset;
	internal static ConfigEntry<float> MenuRepeatDelay, MenuRepeatRate, StickDeadzone;

	// [UI]: screens, panels, prompts, the tool ring and the backpack
	internal static ConfigEntry<bool> Backpack, BackpackGainFlight, PickupNote, PresentsInHands;
	internal static ConfigEntry<float> BackpackItemSize, BackpackFloatDistance, BackpackTakeAllHold, BackpackThrowSpeed, BackpackUseHold, BackpackEatHold;
	internal static ConfigEntry<float> BackpackCompanionX, BackpackCompanionY, BackpackCompanionZ, BackpackCompanionTurn, BackpackCompanionTilt, BackpackCardOpacity, BackpackSplitPull, BackpackCloudRadius /* BackpackCloudRadius2 */, BackpackCloudBand /* BackpackCloudBand2 */, BackpackCloudPuff /* BackpackCloudPuff2 */, BackpackCloudCount /* BackpackCloudCount2 */, BackpackCloudSpeed /* BackpackCloudSpeed2 */, BackpackCloudLife, BackpackCloudEvery;
	internal static ConfigEntry<string> BackpackHold, BackpackHoldTurn, BackpackItemsPlace /* BackpackItemsPlace2 */, BackpackItemCard, BackpackCardStyle, BackpackCompanionPlace, BackpackFlyBack, BackpackHoverMotion, BackpackMarkerPlace, NoticeLook, BackpackSlotLook /* BackpackSlotLook2 */, BackpackLayout /* BackpackLayout2 */;
	internal static ConfigEntry<float> BackpackSlotsPerPage /* BackpackSlotsPerPage4 */, BackpackSlotsPerRow /* BackpackSlotsPerRow3 */, BackpackPanelGap;
	internal static ConfigEntry<bool> ControllerHints, WatchTimer, Tablet, HandPickup;
	internal static ConfigEntry<float> PickupNearReach, PickupFarRange, PickupCone, PickupPullTime, PickupStowZone, PickupFlyBack, PickupHoldSide, PickupHoldUp, PickupHoldForward, PickupRing, PickupAmountGrowth;
	internal static ConfigEntry<bool> HandCooking;
	internal static ConfigEntry<float> PotZone, PotStirTurns, PotSpoonSize, PotSpoonLean, PotSpoonTurn, PotStirFollow, PotStirSwirl, PotStirThick, PotSoupTurn, PotFlickHelp, PotScoopWithin, PotSlotsUp, PotItemSize, PotItemDeep, PotCardHigh, PotCardSway, PotCloudAmount, PotCloudParts, PotCloudBright, PotHover, PotMealDelay, PotMealHigh, PotCrateSide, PotCrateForward, PotCrateUp, PotCrateWide, PotCrateThick, PotLeaveAt, PotCrateItem, PotCrateEach, PotCratePush, PotCrateDamp, PotCrateSpeed, PotBookSize, PotBookSide, PotBookForward, PotBookUp, PotBookTilt, PotBookGlow, PotBookPer;
	internal static ConfigEntry<bool> PotCrateRoll, PotCrateFree, PotWalk, PotBook, PotAgain;
	internal static ConfigEntry<string> PotItems, PotCrateLook;
	internal static ConfigEntry<float> TabletWidth, TabletTilt3, TabletGripPalm2, TabletGripAlong2, TabletGripHeight, TabletGripTurn2, WatchSwipeStart, TabletButtonPictures, TabletGrabBelow, TabletGrabLeft, TabletGrabForward, TabletGrabSize;
	internal static ConfigEntry<bool> ShowTabletZone, TabletBar, TabletAtHip;
	internal static ConfigEntry<string> FlatHudInPlay;
	internal static ConfigEntry<float> WatchTimerSize;
	internal static ConfigEntry<float> ControllerHintSize, PromptPictureSize;
	internal static ConfigEntry<bool> ToolRing, WorldPrompts, VRButtonPictures, TouchMenus, MenuTheater, Watch, WatchNotes, WatchPickupList;
	internal static ConfigEntry<string> WatchModel, TestScript, TestOutput;
	internal static ConfigEntry<bool> TestEnabled;
	internal static ConfigEntry<float> PhoneTrackerText, PhoneEffectFit;
	internal static ConfigEntry<float> WatchAlong, WatchOut, WatchRound, WatchRoll, WatchTilt, WatchSpin, WatchTwistFollow;
	internal static ConfigEntry<bool> ChestPhone;
	internal static ConfigEntry<bool> PhoneCamera, PhoneHologram;
	internal static ConfigEntry<float> PhoneCameraFps, PhoneCameraFov, PhoneHologramSize;
	internal static ConfigEntry<float> PhoneHeight, PhoneForward, PhoneSideways, PhoneTilt, PhoneSize, PhoneGripTip, PhoneGripLong, PhoneGripFace, PhoneGripAlong, PhoneGripPalm, PhoneGripUp;
	internal static ConfigEntry<float> WatchSlideTravel, WatchTapTravel3, WatchTapDwell;
	internal static ConfigEntry<bool> PointNearTouch, ShowTouchPoint;
	internal static ConfigEntry<float> TouchHover;
	internal static ConfigEntry<bool> TapToTrack;
	internal static ConfigEntry<bool> MenusInFirstPerson, HudOnScreen;
	internal static ConfigEntry<float> ToolCloudScale /* ToolCloudScale2 */, ToolRingRadius, ToolRingModelSize;
	internal static ConfigEntry<float> WorldPromptSize, WorldPromptHeight, PromptNear, PromptLookAngle;
	internal static ConfigEntry<float> UIDistance /* Distance */, UIWidth /* Width */, UIHeightOffset /* HeightOffset */, UIFollowAngle /* FollowAngle */;
	internal static ConfigEntry<float> PanelDistance, PanelHeight, PanelWidth, BubbleHeight, BubbleScale;
	internal static ConfigEntry<float> TheaterScreenDistance, TheaterScreenWidth;
	internal static ConfigEntry<string> ScreenOnlyPrompts, FingerTip;

	/// <summary>Binds the entries of one section of the config file.</summary>
	private readonly struct Section
	{
		private readonly ConfigFile file;

		private readonly string name;

		internal Section(ConfigFile file, string name)
		{
			this.file = file;
			this.name = name;
		}

		internal ConfigEntry<bool> Flag(string key, bool def, string about) => file.Bind(name, key, def, about);

		internal ConfigEntry<float> Number(string key, float def, string about) => file.Bind(name, key, def, about);

		internal ConfigEntry<string> Text(string key, string def, string about) => file.Bind(name, key, def, about);

		/// <summary>A string entry that only takes one of the given values (the menu cycles through them).</summary>
		internal ConfigEntry<string> Choice(string key, string def, string about, params string[] values) =>
			file.Bind(name, key, def, new ConfigDescription(about, new AcceptableValueList<string>(values)));

		/// <summary>The key's line is in this section of the file (bound or not).</summary>
		internal bool Has(string key) => Raw(key) != null;

		/// <summary>The value written for the key in this section of the file, bound or not (a key no longer bound
		/// is kept there by BepInEx): for taking an old key over. Null if it isn't there.</summary>
		internal string Raw(string key)
		{
			try
			{
				string path = file.ConfigFilePath;
				if (!File.Exists(path))
				{
					return null;
				}
				bool inSection = false;
				foreach (string line in File.ReadAllLines(path))
				{
					string t = line.Trim();
					if (t.StartsWith("["))
					{
						inSection = t == "[" + name + "]";
						continue;
					}
					int eq = t.IndexOf('=');
					if (inSection && eq > 0 && !t.StartsWith("#") && t.Substring(0, eq).Trim() == key)
					{
						return t.Substring(eq + 1).Trim();
					}
				}
			}
			catch (IOException)
			{
			}
			return null;
		}
	}

	private void BindSettings()
	{
		Section general = new Section(Config, "General");
		MirrorToDesktop = general.Flag("MirrorToDesktop", true, "The desktop window shows what the left eye sees.");
		SnapTurn = general.Flag("SnapTurn", false,
			"First person: the right stick turns in steps (off = it turns smoothly). Not while RightStickInGameplay is on.");
		SnapTurnAngle = general.Number("SnapTurnAngle", 30f, "Snap turn: degrees per step.");
		SmoothTurnSpeed = general.Number("SmoothTurnSpeed", 120f, "Smooth turn: degrees per second.");
		MoveDirection = general.Choice("MovementDirection", "Head",
			"First person: what 'forward' on the move stick follows. Head = where you look, OffHand = where the left controller points, Aim = where the right controller points.",
			"Head", "OffHand", "Aim");
		SkipIntros = general.Flag("SkipIntros", false, "Go straight past the startup logos, notices and the intro video to the main menu.");
		VerboseLogging = general.Flag("VerboseLogging", false, "Write extra diagnostic lines to the log.");
		Haptics = general.Flag("Haptics", true, "The controllers vibrate.");

		Section camera = new Section(Config, "Camera");
		SmartCull = camera.Choice("SmartCull", "Auto",
			"Skip drawing small far objects by how large they look from your head; buildings, the ground and trees are always drawn. Off; Fixed = skip what looks smaller than SmartCullSize; Auto = skip only what keeps the headset at its frame rate, never more than Fixed would.",
			"Off", "Fixed", "Auto");
		OcclusionCulling = camera.Flag("OcclusionCulling", true,
			"Each eye skips what is hidden behind other objects, using the game's occlusion data. Turn off only to measure what it saves.");
		SmartCullSize = camera.Number("SmartCullSize", 1f,
			"Smart cull: hide objects more than 25 m away that look smaller than this (degrees); Auto stays at or under it. At 1, a 1 m object goes past roughly 57 m.");
		CullDistance = camera.Number("CullDistance", 0f,
			"The eyes draw nothing beyond this distance (metres) on the layers the game's Ultra Low preset cuts at 75 m. 0 = no limit, like the game's preset.");
		ExtraLights = camera.Flag("ExtraLights", true, "Lights other than the sun, such as lamps. Off = the sun alone lights the world, which is cheaper per eye.");
		MaxShadowCascades = camera.Number("MaxShadowCascades", 0f,
			"Upper limit on sun shadow cascades, each drawn once per eye. 0 = what the game's preset uses (4 on Ultra High, 2 on Medium). The shadow distance stays; far shadows get coarser.");
		UnityFrameLimiter = camera.Flag("UnityFrameLimiter", true,
			"Unity caps the frame rate at the headset's refresh rate. Off = only the VR runtime paces frames; try it if the view judders.");
		DisabledRenderFeatures = camera.Text("DisabledRenderFeatures", "DepthOfField,MotionBlur,AmbientOcclusion",
			"Comma-separated game render effects turned off in the headset: post-processing effects such as DepthOfField, MotionBlur, Bloom, Vignette, Grain, ChromaticAberration, AmbientOcclusion, ColorGrading, plus Fog. The log names the effects the game has.");
		AnchorSmoothing = camera.Number("AnchorSmoothing", 0f, "Evens out jolts in the view position (try 15). 0 = off.");
		AntiAliasing = camera.Choice("AntiAliasing", "MSAA4",
			"How the headset smooths jagged edges. MSAA2 / MSAA4 / MSAA8: hardware multisampling, stable edges and the usual VR choice; more samples cost more GPU. "
			+ "FXAA / SMAA: a cheap edge-blur pass, a little soft; needs the game's post-processing on. "
			+ "TAA: temporal, gathered over several frames; also smooths foliage and fine detail that MSAA misses, may smear slightly in fast motion; needs the game's post-processing on. "
			+ "DLAA: NVIDIA DLSS at native resolution (RTX cards only); temporal like TAA but sharper, smooths foliage too, costs more than TAA. "
			+ "DLSS Quality / Balanced / Performance: each eye rendered at 67 / 58 / 50 % per side and upscaled by DLSS; faster, softer at the lower settings; uses DlssPreset too. "
			+ "Auto: what the game's graphics preset picks (its TAA turns into SMAA). None: no smoothing.",
			"Auto", "None", "FXAA", "SMAA", "MSAA2", "MSAA4", "MSAA8", "TAA", "DLAA", "DLSS Quality", "DLSS Balanced", "DLSS Performance");
		AntiAliasing.SettingChanged += AntiAliasingChanged;
		UiAntiAliasing = camera.Choice("UiAntiAliasing2", "Off",
			"Whether the VR UI (the backpack, the tool wheel, the UI screen, icons in the world, the hand HUD) goes through the world's anti-aliasing. "
			+ "Either way it sits at the same depth: what is in front of it in the world (your hands) covers it. "
			+ "Off: the UI is drawn by itself after the world, so the anti-aliasing doesn't smear or soften it and the game's colour grading (tonemapping, colour curves) doesn't darken it; a little extra GPU and memory. "
			+ "On: the UI is drawn with the world, smoothed and graded with it.",
			"Off", "On");
		DlssPreset = camera.Choice("DlssPreset", "Default",
			"The DLSS model used by DLAA and the DLSS modes. Default: DLSS decides (K, the transformer model). J: like K, slightly less ghosting, slightly more flicker. L / M: the lighter models DLSS picks for its faster modes. "
			+ "F: the old CNN model, sharper but with more shimmer and ghosting; deprecated by NVIDIA, so a newer nvngx_dlss.dll may ignore it.",
			"Default", "F", "J", "K", "L", "M");
		DlssSigns = camera.Text("DlssSigns", "1,1,-1,-1",
			"DLAA test values: factors for the jitter (x, y) and the motion vectors (x, y) given to DLSS. A jitter sign that is wrong makes the picture blur or wobble; a motion sign that is wrong smears it as you turn your head.");
		MatchEyeShadows = camera.Flag("MatchEyeShadows", true,
			"Both eyes see the same shadows: the right eye reuses the left eye's shadow maps every frame (the maps are also sharper and fit more steadily).");
		MatchEyeEffects = camera.Flag("MatchEyeEffects", true,
			"The game's grass, sky, fog and water light patterns match between the eyes: one view decides culling and the grass mask for both, and the sky, fog and caustics shaders account for each eye's off-centre view.");
		GrassDistance = camera.Number("GrassDistance", 1.5f,
			"The game's grass draw distance is multiplied by this; larger moves the edge where grass pops in and out further away.");
		SkyNoise = camera.Flag("SkyNoise", true, "The weather pass adds noise to the sky and fog. Off = a smooth sky and fog, if its patches differ between the eyes.");
		DetailDistance = camera.Number("DetailDistance", 2f,
			"Models keep their detailed version this many times further than the game's own setting (Unity's LOD bias). The eyes choose models separately, so a model, and the grass it clears around roads and placed objects, can switch at a different moment in each eye; further out you won't notice. 1 = the game's distance.");
		NoDepthOfField = camera.Flag("NoDepthOfField", true, "Turn off the game's depth-of-field and motion blur; a blurred background feels wrong in VR.");
		NoFog = camera.Flag("NoFog", true, "Turn off scene fog and distance haze.");

		Section test = new Section(Config, "Test");
		TestEnabled = test.Flag("Enabled", false, "(Testing, tools\\test-rig) Run the test script: it stands in for the headset's poses and the controllers, saves pictures of both eyes and logs checks. Off for play.");
		TestScript = test.Text("Script", "", "(Testing) The test script's file.");
		TestOutput = test.Text("Output", "", "(Testing) The folder the test pictures go to (a folder per run).");
		Section diagnostics = new Section(Config, "Diagnostics");
		PerfLog = diagnostics.Flag("PerfLog", false,
			"Every 10 s, log the frame rate and the time spent in each part of the mod and in the OpenXR frame calls, to find slowdowns.");
		ToolDiag = diagnostics.Flag("ToolDiag", false,
			"Log tool use, fishing steps and the fishing rod's position, and record the controller motion around them to BepInEx\\dreamlightvr_tooldiag.csv (for working on physical tool use).");

		ToolGripDiag = diagnostics.Flag("ToolGripDiag", false,
			"Test: show markers on a grabbed tool (white = its handle lines, red = where a hand holds / rests on it, blue = the hand's computed grip point, yellow = where the game's own hold puts the handle in the hand, green = the middle of the finger bones) and log the grip and finger distances (Grip diag: lines).");
		PickupRecord = diagnostics.Flag("PickupRecord", false,
			"Write purchases at Scrooge's store, cooking at stoves of new kinds and the items that could be a stirring spoon to BepInEx\\dreamlightvr_pickup_record.txt while you play. It only reads and changes nothing in the game. Takes effect after a restart.");

		Recorders = diagnostics.Flag("Recorders", false,
			"Write what the mod's development recorders see while you play: the game's menus and their button hints, how each tool sits in the hand, your body's hands and fingers, a picture of the watch (to the log and to files in BepInEx). It costs a dropped frame when a menu, tool or fist is first used.");

		Section gestures = new Section(Config, "Gestures");
		GesturesOn = gestures.Flag("Enabled", true,
			"Body gestures: grip with a hand reached over your shoulder = inventory; wave a raised hand at a villager = talk to them (like A).");

		Section view = new Section(Config, "View");
		ViewMode = view.Choice("ViewMode", "Diorama",
			"Diorama: the valley is a model on a table in front of you with your character at its centre; the grips move, zoom and turn it. FirstPerson: you are the character, seeing from its head and aiming with your hand. Can be switched in the mod's settings menu.",
			"Diorama", "FirstPerson");
		YourEyeHeight = view.Number("YourEyeHeight", 0f,
			"Your eye height when standing, above the floor (metres), set by 'Measure your height' in the VR settings menu. 0 = not measured yet (1.60 is assumed).");
		Seated = view.Flag("Seated", false, "Seated play: the view is raised to your standing eye height (measured when you turn this on or re-centre).");
		MatchCharacterSize = view.Flag("MatchCharacterSize", true,
			"First person: the world is scaled so your eyes sit at the character's eyes and your real floor at its feet. Off = life size, one real metre per game metre.");
		BodyFacesHead = view.Flag("BodyFacesHead", true,
			"First person: the character keeps facing where your headset faces, also when you walk sideways or back. Off = it turns towards where it walks, as the game does.");
		// replaces [View] FullBody (true / false): taken over once, the first time BodyShown isn't in the file yet
		string oldFullBody = view.Has("BodyShown") ? null : view.Raw("FullBody");
		BodyShown = view.Choice("BodyShown", "HandAndForearm",
			"First person: how much of the character you see (never the head). FullBody = the whole body follows you: its arms reach for your controllers and it leans, bends and crouches with your head. "
			+ "HandsOnly = only its hands, cut at the wrists; HandAndForearm = its hands and forearms up to the elbows. The hands and fingers move the same in all three. Tools stay in the hand chosen by [Hands] ToolsHand.",
			"FullBody", "HandsOnly", "HandAndForearm");
		if (oldFullBody != null)
		{
			BodyShown.Value = oldFullBody.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) ? "FullBody" : "HandAndForearm";
			L.LogInfo("Settings: [View] FullBody = " + oldFullBody.Trim() + " taken over as BodyShown = " + BodyShown.Value);
		}
		BodyCalibration = view.Text("BodyCalibration", "",
			"FullBody: your measurements in real metres (span = fist to fist in a T-pose, drop = shoulders below the eyes, front = eyes ahead of the shoulders), recorded by \"Calibrate body (T-pose)\" in the VR settings menu. The character's arms get your length and its shoulders sit where yours are. Empty = the character's own proportions.");
		RoomScale = view.Flag("RoomScale", true,
			"First person: when you walk about your room, the character walks along with you (on ground it can walk on), so you stay inside its body.");

		Section diorama = new Section(Config, "Diorama");
		DioramaScale = diorama.Number("Scale", 20f,
			"Diorama: game metres per real metre to start with (larger = a smaller model). Zoom while playing with both grips or the right stick.");
		DioramaTableTop = diorama.Number("TableTop", 0.8f, "Diorama: height of the ground under the character above your real floor (metres).");
		DioramaTableDistance = diorama.Number("TableDistance", 0.45f, "Diorama: distance from you to the character (metres).");

		Section comfort = new Section(Config, "Comfort");
		TurnVignette = comfort.Choice("Vignette", "Medium",
			"First person: the edges of the view go dark while the stick turns you. Off, Light, Medium or High (each step a smaller clear centre and darker edges).",
			"Off", "Light", "Medium", "High");

		Section openXR = new Section(Config, "OpenXR");
		FrameBindings = openXR.Flag("FrameBindings", true,
			"Give the OpenXR session the Steam Frame controller layout (d-pad, bumpers, View, Menu, X/Y on the right controller) and the extra button actions, which can also be rebound in SteamVR's binding screen for the game. Takes effect after a restart.");

		Section steamPad = new Section(Config, "SteamPad");
		SteamPadMode = steamPad.Text("Mode", "Auto",
			"Extra buttons read from Steam Input's XInput gamepad (Steam Frame: d-pad, bumpers, View, Menu, X/Y on the right controller). Auto = use them unless the game reads that gamepad itself; Always = always; Off = only the OpenXR buttons.");
		SteamPadButtons = steamPad.Text("ExtraButtons", "DpadUp,DpadDown,DpadLeft,DpadRight,LB,RB,Menu,View,X,Y",
			"The buttons taken from the Steam pad when the runtime does not give the mod the Steam Frame profile. Any of DpadUp, DpadDown, DpadLeft, DpadRight, LB, RB, Menu, View, A, B, X, Y.");

		Section hands = new Section(Config, "Hands");
		LooseToolReach = hands.Number("LooseToolReach", 1.2f,
			"Tools not held on the hand bone (the fishing rod has a bone of its own) follow your hand while the game's animation keeps their grip within this distance of the hand (metres). 0 = off.");
		ToolsHand = hands.Choice("ToolsHand", "Right",
			"Hands: the hand that holds tools. The game puts them in the character's left hand. Left = each character hand on its own controller; Right = the hands trade controllers and are drawn mirrored.",
			"Left", "Right");
		FingerTouch = hands.Flag("FingerTouch", true,
			"The character's fingers copy yours on the controller: the grip curls the middle, ring and little fingers, the index curls when it touches the trigger and further as you pull, the thumb curls when it rests on the stick, the thumb rest or a face button. A hand holding a tool keeps the game's grip.");
		GrabTools = hands.Flag("GrabTools", true,
			"Hands: a tool you choose floats in front of you (FloatTools); grip close to it to take it: the tool stays where it is and your hand closes on its handle there, in either hand alike, while the grip is held (let go: it floats back). The other hand can hold it too at its own point (the tool aims between your hands); with the fishing rod it takes the reel's crank. Off = it appears in the character's hand.");
		FloatTools = hands.Flag("FloatTools", true,
			"GrabTools: a tool you choose floats in front of you until you grip it. Off = it goes straight into the tools hand (ToolsHand) at the game's grip and stays there until the other hand takes it (grip with the other hand while the first lets go).");
		FloatFollowAngle = hands.Number("FloatFollowAngle", 45f,
			"FloatTools: turn this far away from a floating tool (degrees) for half a second and it follows you slowly, until it floats in front of you again; it holds still while a hand is near it. 180 = only when you step away from it.");
		FloatFollowTime = hands.Number("FloatFollowTime", 0.7f, "FloatTools: how slowly a floating tool follows you (seconds, bigger = slower).");
		ToolWeight = hands.Flag("ToolWeight", true,
			"GrabTools: a tool held in one hand has weight: the watering can dangles from its handle, the other tools lag your hand a little and droop a few degrees. In both hands it is held still.");
		// new keys: 1 is now what 3 was under the old WeightPickaxe / ... keys
		WeightPickaxe = hands.Number("PickaxeWeight", 1f, "ToolWeight: how heavy the pickaxe feels (0 = no weight, 1 = normal, up to 3).");
		WeightShovel = hands.Number("ShovelWeight", 1f, "ToolWeight: how heavy the shovel feels (0 = no weight, 1 = normal, up to 3).");
		WeightCan = hands.Number("CanWeight", 1f, "ToolWeight: how heavy the watering can feels and how strongly it swings on its handle (0 = held still, 1 = normal, up to 3).");
		WeightRod = hands.Number("RodWeight", 1f, "ToolWeight: how heavy the fishing rod feels (0 = no weight, 1 = normal, up to 3).");
		ReelAngle = hands.Number("ReelAngle", 45f, "GrabTools: the fishing rod held (or floating) is turned this many degrees round its grip, so the reel sits where you like it (mirrored for the left hand).");
		FloatPoses = hands.Text("FloatPoses", "",
			"FloatTools: where each tool floats, set with \"Set float position\" in the VR settings (name=x,y,z,pitch,yaw,roll;... in metres and degrees, from your head facing level forward). Kept for the right hand (mirrored for a left tools hand). Empty = the built-in places.");
		PhysicalSwing = hands.Flag("PhysicalSwing", true, "First person: a quick downward swing of the pickaxe or shovel uses it, like the use-tool button.");
		SwingSpeed = hands.Number("SwingSpeed", 2.5f, "PhysicalSwing: the speed the tool head needs (metres per second, relative to your head).");
		AimWithTool = hands.Flag("AimWithTool", true,
			"First person: the pickaxe and shovel act at the tool head (where the swing ends, or the ground beneath the head when you press the button); the character turns to that spot and the shovel digs there. Off = in front of the character, as in the game.");
		PhysicalPour = hands.Flag("PhysicalPour", true,
			"First person: tip the watering can spout-down to water where the spout points, like the use-tool button; hold the tilt to go on watering.");
		PhysicalCast = hands.Flag("PhysicalCast", true,
			"First person: hold the fishing rod back (tip behind your head) to push the cast circle out, then throw it forward to cast; jerk it up to hook a fish or reel.");
		CastSpeed = hands.Number("CastSpeed", 2f, "PhysicalCast: the forward speed the rod tip needs to cast (metres per second, relative to your head).");
		YankSpeed = hands.Number("YankSpeed", 2f, "PhysicalCast: the upward speed the rod tip needs to hook or reel (metres per second, relative to your head).");
		TwoHandedReel = hands.Flag("TwoHandedReel", true,
			"GrabTools: with the rod in one hand, gripping near its reel with the other takes the reel instead of the rod; keep the grip and wind it round to reel once a fish bites.");
		ReelCrankDegrees = hands.Number("ReelCrankDegrees", 270f,
			"TwoHandedReel: how far to wind the reel (degrees, either direction) after a bite to answer it; with nothing biting, to pull the line in and cancel.");
		ToolHeadEnds = hands.Text("ToolHeadEnds", "",
			"Which end of each tool is the head (A or B), learned from the game's animation the first time the tool is used. Empty = learn it again.");
		HandOffsets = hands.Text("HandOffsets", "",
			"Hands: the hands find the controllers on their own; this fine-tunes the grip on each one (right=px,py,pz metres, rx,ry,rz degrees;left=...). Set by \"Calibrate left / right hand\" in the VR settings menu. A controller with no entry mirrors the other one. Empty = defaults.");
		RodInHand = hands.Flag("RodInHand", true,
			"The fishing rod stays in your hand through the whole catch (cast, wait, land). Off = it follows the game's fishing animation like other tools (see ItemAnimDetach).");
		WeaponPositionOffset = hands.Text("HeldItemPosition", "0,-0.1,0.02", "Where the character's hand sits on your controller (metres; x right, y up, z forward).");
		WeaponRotationOffset = hands.Text("HeldItemRotation", "-15,150,-15", "How the character's hand is turned on your controller (degrees x,y,z). Adjust in the VR settings menu.");
		RewardsInHand = hands.Flag("RewardsInHand", true,
			"First person: things the character holds up to show (a caught fish, rewards, recipe books, food) float over your free controller, the one without a tool such as the rod.");
		RewardHeight = hands.Number("RewardHeight", 0.15f, "Height of those above the controller (metres).");
		RewardFollowsHand = hands.Flag("RewardFollowHand", true, "The fish or reward turns with your controller, so you can twist your hand to see it from all sides.");
		RewardRotation = hands.Text("RewardRotation", "0,0,0", "An extra turn for the fish or reward in your hand (degrees x,y,z).");
		RewardScale = hands.Number("RewardScale", 0.5f, "Size of a fish or reward shown over the controller (1 = the game's own size).");
		ItemAnimDetach = hands.Flag("ItemAnimDetach", true,
			"While the character uses an item (watering, digging, mining...) it leaves your controller to play the game's animation, then returns to your hand.");
		HeldItemOffsets = hands.Text("HeldItemOffsets",
			"acc_wateringcan=0,0.08,0.04,-30,180,120;acc_gardeningShovel=-0.02,-0.36,-0.1,-90,120,-15;acc_pickaxe=-0.14,-0.08,-0.1,30,-165,15;acc_phone=-0.04,-0.1,0.04,0,165,-60",
			"Placement per held item, set in the VR settings menu while holding it: name=px,py,pz,rx,ry,rz;...");

		Section audio = new Section(Config, "Audio");
		HearFromHead = audio.Flag("HearFromHead", true,
			"The game is heard from your head: sounds stay where they are around you as you turn (in the diorama, as if you stood at the table's centre). Off = heard from the game's own camera.");

		Section aiming = new Section(Config, "Aiming");
		AimWithHand = aiming.Flag("AimWithHand", false, "First person: the character aims where the right controller points, given to the game as its right stick.");
		AimStickWhen = aiming.Choice("AimStickWhen", "Always",
			"First person: when the pointing direction is given to the game. Aiming = while LT (aim) or the right trigger is held; Always = all the time.",
			"Aiming", "Always");
		AimRotationOffset = aiming.Text("AimRotationOffset", "70,0,0", "Euler angles from the controller's raw pose to the pointing direction (x tilts it up or down).");
		RightStickInGameplay = aiming.Flag("RightStickInGameplay", false,
			"First person: the right stick goes to the game as its right stick, in place of hand aiming and turning. The normal view always works this way.");

		Section input = new Section(Config, "Input");
		MenuStickSteps = input.Flag("MenuStickSteps", true, "Menus: the left stick steps one item at a time (slowly repeating while held) instead of racing down lists.");
		MenuRepeatDelay = input.Number("MenuRepeatDelay", 0.45f, "Menus: seconds a held stick waits before repeating.");
		MenuRepeatRate = input.Number("MenuRepeatRate", 0.18f, "Menus: seconds between repeats while the stick is held.");
		StickDeadzone = input.Number("StickDeadzone", 0.15f, "Dead zone of the thumbsticks.");

		Section ui = new Section(Config, "UI");
		Backpack = ui.Flag("Backpack", true,
			"Reach over a shoulder and grip: your backpack comes into that hand, with your items floating above it (instead of the flat inventory).");
		BackpackItemSize = ui.Number("BackpackItemSize", 0.06f, "Size of each item floating above the backpack (metres).");
		BackpackFloatDistance = ui.Number("BackpackFloatDistance", 2f, "A backpack you let go of stays where it is; it goes away when you are this far from it (metres).");
		BackpackItemCard = ui.Choice("BackpackItemCard", "AboveItem", "The card with the name, values and description of the item your hand is at in the bag: AboveItem = over the item, Watch = over your watch's face, Off = none.", "AboveItem", "Watch", "Off");
		Watch = ui.Flag("Watch", true,
			"A watch on your left wrist: your energy and a quest mark on its screen, bright while you look at it; tap it with your right index finger for the quest you track, slide across it for the active effects.");
		WatchNotes = ui.Flag("WatchNotes", true, "Notes from the watch: the game's pop-ups (notifications, currency gained, new items) buzz your wrist and rise from the watch when you look at it (a badge counts the ones waiting) instead of showing on the flat screen. Off: the flat pop-ups are back.");
		Tablet = ui.Flag("Tablet", true, "A tablet at your left hip: grip there with the off hand to take it out, let go and it goes back. Its home screen opens the game's menus (map, quests, duties, collection, events, shop, wardrobe, furniture, mounts, settings), shown on it while you hold it.");
		TabletWidth = ui.Number("TabletWidth", 0.4f, "The tablet's width (metres; its screen has the game window's shape).");
		TabletAtHip = ui.Flag("TabletAtHip", true, "The tablet shows at your left hip while you aren't holding it (grip there to take it).");
		PhoneTrackerText = ui.Number("PhoneTrackerText", 1.5f, "The phone's tracker page: the game's quest or duty tracker is scaled whole onto the screen unless its smallest text would get smaller than this (mm, capitals); then it keeps that size and slides up and down a screen at a time.");
		PhoneEffectFit = ui.Number("PhoneEffectFit", 100f, "The phone's effects page: one of the game's effect entries, scaled whole to this share of the screen (%).");
		WatchSwipeStart = ui.Number("WatchSwipeStart", 3f, "A slide across the watch may start this far beside its face (cm); a tap must be on the face.");
		TabletTilt3 = ui.Number("TabletTilt4", 0f, "The held tablet tipped back, more than your own tuning built in (60 degrees, watch40) in your hand (degrees, round its grip point; + its top away from you).");
		TabletGripPalm2 = ui.Number("TabletGripPalm2", 0f, "Where your hand holds the tablet: its edge moved out of the fist, the way the tablet runs (cm).");
		TabletGripAlong2 = ui.Number("TabletGripAlong2", 0f, "Where your hand holds the tablet: moved the knuckles' way (cm; + toward its back, away from you).");
		TabletGripHeight = ui.Number("TabletGripHeight2", 0.08f, "Where your hand holds the tablet's edge: moved up from your own tuning built in (0.2 of its height below the middle, watch40; share of its height).");
		TabletGripTurn2 = ui.Number("TabletGripTurn2", -20f, "The held tablet turned round the edge in your hand (degrees).");
		TabletButtonPictures = ui.Number("TabletButtonPictures", 1.6f, "Our controller button pictures in a menu on the tablet, this much bigger.");
		TabletGrabBelow = ui.Number("TabletGrabBelow", 0.6f, "Where you grip to take the tablet: this far below your head (metres), so it works seated and standing.");
		TabletGrabLeft = ui.Number("TabletGrabLeft", 0.20f, "Where you grip to take the tablet: this far left of your head (metres, across the way your body faces).");
		TabletGrabForward = ui.Number("TabletGrabForward", -0.18f, "Where you grip to take the tablet: this far in front of your head (metres, the way your body faces).");
		TabletGrabSize = ui.Number("TabletGrabSize", 0.20f, "How near that spot your hand must be to take the tablet (metres).");
		TabletBar = ui.Flag("TabletBar", true, "Finger buttons on the tablet: under a menu on it, Back, Home and a button for each of the menu's button hints (and the map's zoom), so it needs no controller buttons.");
		ShowTabletZone = ui.Flag("ShowTabletZone", false, "(Testing) A ring where you grip to take the tablet, gold when your hand is in it.");
		PointNearTouch = ui.Flag("PointNearTouch", true, "A hand that holds nothing points (index straight, the others closed) within 12 cm of something to touch: the watch face, the tablet, a menu screen.");
		TouchHover = ui.Number("TouchHover", 1f, "A menu under your fingertip reacts to it (its highlight, its tooltip) only this near the screen (cm); a press is at contact.");
		TapToTrack = ui.Flag("TapToTrack", true, "A finger tap on a duty, event or collection entry tracks it, as a tap on a quest does (the menu's own Track hint, fired after the tap selects the entry).");
		ShowTouchPoint = ui.Flag("ShowTouchPoint", false, "(Testing) A bright dot at the exact point each hand touches with (the drawn index fingertip).");
		WatchTimer = ui.Flag("WatchTimer", true, "A timer the game shows over play (the obstacle course's) is projected above the watch while it runs, instead of on the flat screen. Off: the flat one.");
		WatchTimerSize = ui.Number("WatchTimerSize", 1f, "Size of the timer projected from the watch (1 = 12 cm wide).");
		WatchPickupList = ui.Flag("WatchPickupList", true, "Items you gain gather on the watch while your wrist is down; raise it and the list shows (icon, name, +amount, newest first), cleared when you lower it again or tap the watch.");
		WatchModel = ui.Text("WatchModel2", "51100000", "(Testing) The watch drawn on your wrist: a wrist item's ID, any the game has, worn or not (51100000: the red fitness watch, whose screen the display lies on; any other gets the display floating over it), or Worn (the one you wear, else the Gray Watch).");
		ChestPhone = ui.Flag("ChestPhone", true, "A phone hangs in front of your chest, its back outward: grip it with either hand to take it, let go and it goes back. Its screen shows the watch's pages, touched with the other index finger; a camera icon opens the game's camera.");
		PhoneHeight = ui.Number("PhoneHeight", 0f, "The phone on your chest moved up (+) or down (cm).");
		PhoneForward = ui.Number("PhoneForward", 4f, "The phone this far clear of the front of your chest (whatever you wear there) (cm).");
		PhoneSideways = ui.Number("PhoneSideways", 0f, "The phone on your chest moved to your right (+) or left (cm).");
		PhoneTilt = ui.Number("PhoneTilt", 0f, "The phone on your chest tipped with its top out (+) or in (degrees).");
		PhoneSize = ui.Number("PhoneSize", 1f, "The phone's size (1 = the game's own phone model, as the character's hand holds it).");
		// (watch51: new keys for the new hold; the watch50 PhoneGrip* keys are no longer read)
		PhoneGripTip = ui.Number("PhoneHoldTip", 0f, "The held phone tipped back, its top away from you (degrees).");
		PhoneGripLong = ui.Number("PhoneHoldLong", 0f, "The held phone turned round its long side (degrees).");
		PhoneGripFace = ui.Number("PhoneHoldFace", 0f, "The held phone turned on its face (degrees).");
		PhoneGripAlong = ui.Number("PhoneHoldAlong", 0f, "The held phone moved along your fingers, toward the fingertips (+) (cm).");
		PhoneGripPalm = ui.Number("PhoneHoldPalm", 0f, "The held phone moved away from your palm (+) or into it (cm).");
		PhoneGripUp = ui.Number("PhoneHoldUp", 0f, "The held phone moved up toward your thumb (+) or down in your hand (cm).");
		PhoneCamera = ui.Flag("PhoneCamera", true, "The camera icon on the held phone opens the camera in the phone itself: its screen is the viewfinder, you stay in your own view, and the pictures still go the game's way (saved, photo tasks counted). Off: the game's own camera (its view, its menu).");
		PhoneCameraFps = ui.Number("PhoneCameraFps", 30f, "The phone camera's viewfinder: pictures a second at most (it only draws while the camera is open).");
		PhoneCameraFov = ui.Number("PhoneCameraFov", 60f, "The phone camera's lens: how much it sees, top to bottom of a wide picture (degrees).");
		PhoneHologram = ui.Flag("PhoneHologram", false, "The phone camera's bigger view: the live picture as a hologram over the phone (also its button on the screen).");
		PhoneHologramSize = ui.Number("PhoneHologramSize", 2.5f, "The phone camera's hologram: its size against the picture on the phone's screen.");
		WatchTwistFollow = ui.Number("WatchTwistFollow", 100f, "How much of the forearm's twist the watch turns with (%: 0 = none, 100 = as the drawn forearm, up to 200 = more).");
		WatchAlong = ui.Number("WatchAlong2", 0f, "The watch moved along the forearm (cm; + towards the hand).");
		WatchOut = ui.Number("WatchOut", 0f, "The watch moved out from the forearm (cm; + away from the skin).");
		WatchRound = ui.Number("WatchRound", 0f, "The watch moved round the forearm (cm; + towards its 12 o'clock).");
		WatchRoll = ui.Number("WatchRoll", 0f, "The watch turned round the forearm (degrees), to bring its face towards you.");
		WatchTilt = ui.Number("WatchTilt2", 4f, "The watch tipped towards the hand or the elbow (degrees; + the face towards the hand).");
		WatchSpin = ui.Number("WatchSpin2", -4f, "The watch turned on its face (degrees; + clockwise).");
		WatchSlideTravel = ui.Number("WatchSlideTravel", 1.2f, "A finger on the face sliding this far sideways turns the page (cm).");
		WatchTapTravel3 = ui.Number("WatchTapTravel3", 1.0f, "A tap moves at most this far sideways on the face (cm).");
		WatchTapDwell = ui.Number("WatchTapDwell", 0.12f, "A finger resting this long on the face is a tap, fired while it is still there; a quicker one fires as it lifts (seconds).");
		NoticeLook = ui.Choice("NoticeLook", "Toast", "What notices (the backpack's \"no\") sit on: Toast = the game's own notice band (blue, gold lines), Cloud = the tool wheel's purple cloud.", "Toast", "Cloud");
		BackpackCardStyle = ui.Choice("BackpackCardStyle", "Collectible", "The item card's look: Collectible = a band with the item's kind over a deep blue face, Art = a window with the item's inventory picture over it.", "Collectible", "Art");
		BackpackCompanionPlace = ui.Choice("BackpackCompanionPlace", "Right", "Where the companion's slots are: Lower = under the items with a gap around the bag's handle (to grab it), Handle = at the handle's height, Left / Right = a column beside the items.", "Lower", "Handle", "Left", "Right");
		BackpackCompanionX = ui.Number("BackpackCompanionX", -7f, "The companion's slots moved to your right (cm; - to your left), from where BackpackCompanionPlace puts them.");
		BackpackCompanionY = ui.Number("BackpackCompanionY", -30f, "The companion's slots moved up (cm; - down).");
		BackpackCompanionZ = ui.Number("BackpackCompanionZ", -5f, "The companion's slots moved towards you (cm; - away).");
		BackpackCompanionTurn = ui.Number("BackpackCompanionTurn", 0f, "The companion's slots face you, then turned this much more (degrees; + to your right).");
		BackpackCompanionTilt = ui.Number("BackpackCompanionTilt", 0f, "The companion's slots tipped (degrees; + their top away from you).");
		BackpackGainFlight = ui.Flag("BackpackGainFlight", true, "Items you gain (picked up, harvested, fished, given...) fly from your hand over your shoulder into the backpack, with a light buzz.");
		PresentsInHands = ui.Flag("PresentsInHands", true, "Presents (clothing bags, chests, gifts) open in your hands instead of the game's present menu: the items come out in front of you; hold a piece against your chest to put it on, let go to put it away. Off: the game's menu.");
		HandPickup = ui.Flag("HandPickup", true, "Pick up and shop by hand (first person): grip an item on the ground or on a shop shelf, or point an empty hand at it and grip; let go over your shoulder or over the open backpack to pick it up or buy it, anywhere else and it goes back. Off: the game's button and shop menu only.");
		PickupNearReach = ui.Number("PickupNearReach", 0.1f, "How near an item on the ground or a shelf the hand takes it (metres).");
		PickupFarRange = ui.Number("PickupFarRange", 2f, "How far away an item can be to take it by pointing at it (metres).");
		PickupCone = ui.Number("PickupCone", 8f, "How far beside an item the hand may point and still mean it (degrees).");
		PickupPullTime = ui.Number("PickupPullTime", 0.2f, "How long an item pointed at takes to fly into the hand (seconds).");
		PickupStowZone = ui.Number("PickupStowZone", 0f, "How much larger the places to stow an item are than the backpack's own grab spots, on every side (metres).");
		PickupFlyBack = ui.Number("PickupFlyBack", 0.3f, "How long an item let go of takes to fly back to its place (seconds).");
		PickupHoldSide = ui.Number("PickupHoldSide", 0f, "An item from the ground or a shelf in the hand, moved from where the hand closes round it: to the right (metres).");
		PickupHoldUp = ui.Number("PickupHoldUp", 0f, "The same as PickupHoldSide, up (metres).");
		// (2: the hold starts from the item's surface now, not from its middle; the old one's 0.03 would push it out again)
		PickupHoldForward = ui.Number("PickupHoldForward2", 0f, "The same as PickupHoldSide, forward (metres).");
		PickupRing = ui.Number("PickupRing", 0.5f, "How strong the thin ring round an item on the ground or a shelf that your hand means is (0: none).");
		PickupAmountGrowth = ui.Number("PickupAmountGrowth", 1f, "How fast the amount grows as your hands pull a shelf's item apart, after the first few (0: 3 cm for each).");
		HandCooking = ui.Flag("HandCooking", true, "Cook with your hands (first person): at a stove the pot is the menu. Drop ingredients from the crate or the backpack into it, stir with the spoon to cook, take the meal. Off: the game's cooking menu.");
		PotZone = ui.Number("PotZone", 0f, "How far beside the pot's opening something dropped still falls in (metres).");
		PotStirTurns = ui.Number("PotStirTurns", 2.5f, "How many times round the pot the spoon goes to start the cook.");
		PotSpoonSize = ui.Number("PotSpoonSize", 0.38f, "The spoon's length (metres).");
		PotSpoonLean = ui.Number("PotSpoonLean", 20f, "How far the spoon leans in the pot (degrees).");
		PotSpoonTurn = ui.Number("PotSpoonTurn", 0f, "How far the spoon is turned round its handle where it stands (degrees; 0: its bowl faces the pot's middle).");
		PotStirFollow = ui.Number("PotStirFollow", 1f, "How much the ingredients are carried round while they go to the middle (1: a little, 0.1: hardly).");
		PotStirSwirl = ui.Number("PotStirSwirl", 1f, "How many turns of the spoon until the ingredients are in the middle of the pot; from there they go under.");
		PotStirThick = ui.Number("PotStirThick", 0.5f, "How thick the soup feels: how far the spoon stays behind your hand in it (0: not at all).");
		PotSoupTurn = ui.Number("PotSoupTurn", 1f, "How fast the soup turns with the spoon (1: as fast as it, 0: it stays still).");
		PotFlickHelp = ui.Number("PotFlickHelp", 0.5f, "How far beside the crate or the pot an ingredient flicked off the spoon may point and still land in it (0: no help, 0.5: 35 degrees, 1: 70 degrees).");
		PotScoopWithin = ui.Number("PotScoopWithin", 0.09f, "How far beside the spoon's bowl an ingredient may float that it lifts out of the pot (metres).");
		PotItems = ui.Choice("PotItems", "InPot", "The ingredients in the pot: InPot = they float in it, AbovePot = in slots over it.", "InPot", "AbovePot");
		PotItemSize = ui.Number("PotItemSize", 0.1f, "How large an ingredient floating in the pot is (its longest side, metres; never so large that five don't fit).");
		PotItemDeep = ui.Number("PotItemDeep", 0.45f, "How much of a floating ingredient is under the soup (0 to 1).");
		PotSlotsUp = ui.Number("PotSlotsUp", 0.4f, "How high above the pot its ingredients show (metres).");
		PotCardHigh = ui.Number("PotCardHigh", 0.42f, "How high above the pot the middle of its card hangs (metres).");
		PotCardSway = ui.Number("PotCardSway", 0.5f, "How much the pot's card sways in the air (0: it hangs still, 2: twice as much).");
		PotCloudAmount = ui.Number("PotCloudAmount", 0.25f, "How far out and how thick the clouds are that the crate and the cook book float on at the stove (0: none, 2: twice as much).");
		PotCloudBright = ui.Number("PotCloudBright", 1f, "How bright those clouds are (1: as white paper is there).");
		PotCloudParts = ui.Number("PotCloudParts", 1.5f, "How large the parts of those clouds are (1: many small ones, 3: a few big ones); the whole cloud stays as large.");
		PotHover = ui.Number("PotHover", 0.75f, "How much the crate and the cook book bob in the air (0: they hold still, 2: twice as much).");
		PotMealDelay = ui.Number("PotMealDelay", 5f, "How long a cooked meal floats over the pot before it flies into the backpack (seconds).");
		PotMealHigh = ui.Number("PotMealHigh", 0.16f, "How high above the soup a cooked meal floats (metres, its underside).");
		PotCrateSide = ui.Number("PotCrateSide", -0.65f, "How far to the left of the way to the pot the crate of ingredients is (metres; under 0: to the right).");
		PotCrateForward = ui.Number("PotCrateForward", 0.65f, "How far in front of where you stand the crate is (metres).");
		PotCrateUp = ui.Number("PotCrateUp", 0f, "How high the crate's rim is above the soup (metres).");
		PotCrateWide = ui.Number("PotCrateWide", 0.45f, "How wide the crate is inside (metres); always that size, whatever lies in it.");
		PotCrateThick = ui.Number("PotCrateThick", 0.02f, "How thick the boards of the game's boxes are at most (metres; 0.08: as the game has them).");
		PotCrateFree = ui.Flag("PotCrateFree", true, "The crate looks for a free place when the one set is in a wall or in furniture: the other side, then closer to you. Off: always where PotCrateSide and PotCrateForward say.");
		PotBook = ui.Flag("PotBook", true, "The cook book at the stove while you cook with your hands: touch a recipe to turn to its page; what it needs is ringed, and a button there puts it in the pot. Off: no book.");
		PotAgain = ui.Flag("PotAgain", true, "After a meal cooked with your hands a button on the pot's card puts the same ingredients in again, while you have them.");
		PotBookSize = ui.Number("PotBookSize", 0.55f, "How wide the open cook book is (metres).");
		PotBookSide = ui.Number("PotBookSide", 0.6f, "How far to the side of the way to the pot the cook book is, away from the crate (metres).");
		PotBookForward = ui.Number("PotBookForward", 0.35f, "How far in front of where you stand the cook book is (metres).");
		PotBookUp = ui.Number("PotBookUp", 0.1f, "How high the cook book is above the soup (metres).");
		PotBookTilt = ui.Number("PotBookTilt", 40f, "How far the cook book leans towards you (degrees; 0: lying flat).");
		PotBookPer = ui.Number("PotBookPer", 3f, "How many recipes stand on a page of the cook book (1 to 4).");
		PotBookGlow = ui.Number("PotBookGlow", 0.25f, "How much the cook book's pages can be read in the dark (0: only the light of the place).");
		PotWalk = ui.Flag("PotWalk", true, "Walk and turn as usual while you cook with your hands. Off: you stand still at the stove, as in the flat game.");
		PotLeaveAt = ui.Number("PotLeaveAt", 2f, "Cooking with your hands ends when you are this far from the pot (metres, 1.2 to 4).");
		PotCrateItem = ui.Number("PotCrateItem", 0.15f, "How large the ingredients in the crate are (their longest side, metres).");
		PotCrateRoll = ui.Flag("PotCrateRoll", true, "The ingredients in the crate roll and your hands push them; one that falls out flies back. Off: one of each kind, lying still.");
		PotCrateLook = ui.Choice("PotCrateLook", "Game", "The crate by the pot: Game = the game's wooden toy box, Planks = the game's low plank box, Built = the mod's own slatted crate.", "Game", "Planks", "Built");
		PotCrateEach = ui.Number("PotCrateEach", 3f, "How many of each ingredient lie in the crate at most (1 to 5; as many as you have, 45 in all).");
		PotCratePush = ui.Number("PotCratePush", 1.5f, "How fast a hand pushes the ingredients at most (metres a second); a faster hand passes through them.");
		PotCrateDamp = ui.Number("PotCrateDamp", 0.6f, "How soon rolling ingredients come to rest (0: they roll on for long).");
		PotCrateSpeed = ui.Number("PotCrateSpeed", 2f, "How fast an ingredient in the crate moves at most (metres a second).");
		PickupNote = ui.Flag("PickupNote", true, "A note where an item you gain came from: its icon, name and +amount, facing you for 1.5 s.");
		BackpackFlyBack = ui.Choice("BackpackFlyBack", "Ball", "A bag left behind when you walk away goes back to your back: Ball = it shrinks to a small ball and flies over your shoulder, Bag = the whole bag flies back in an arc.", "Ball", "Bag");
		BackpackCardOpacity = ui.Number("BackpackCardOpacity", 0.7f, "How solid the item card is (0 = see-through, 1 = solid); its texts and pictures stay solid.");
		BackpackSplitPull = ui.Number("BackpackSplitPull", 0.4f, "Splitting a stack (grip at a held stack with your other hand and pull apart): this far apart (metres, from where you gripped) takes all but one.");
		BackpackHoverMotion = ui.Choice("BackpackHoverMotion", "Sway", "The item your hand is at: Sway = it rocks and bobs gently, Spin = it turns slowly, Off = still.", "Sway", "Spin", "Off");
		BackpackMarkerPlace = ui.Choice("BackpackMarkerPlace", "Front", "The quest, gift and amount markers on the items: Front = a little in front of its middle; Clear = further in front, clear of the item; Beside = at its middle.", "Front", "Clear", "Beside");
		BackpackCloudRadius = ui.Number("BackpackCloudRadius2", 0.2f, "Cloud slots: the ring's radius, times the item size.");
		BackpackCloudBand = ui.Number("BackpackCloudBand2", 0f, "Cloud slots: how far each puff may sit off the ring line, as a part of its radius (0.06 = 6%).");
		BackpackCloudPuff = ui.Number("BackpackCloudPuff2", 1.2f, "Cloud slots: each puff's size, times the item size.");
		BackpackCloudCount = ui.Number("BackpackCloudCount2", 60f, "Cloud slots: the most puffs on a ring at once (new ones come at 0.7 of this a second).");
		BackpackCloudSpeed = ui.Number("BackpackCloudSpeed2", 0f, "Cloud slots: how fast the puffs go round (turns of a radian a second, on average; each its own).");
		BackpackCloudLife = ui.Number("BackpackCloudLife", 0.4f, "Cloud slots: how fast the puffs come and go (1 = the effect's own pace; lower = each lasts longer, fewer changing at once). Their circling is set by BackpackCloudSpeed2.");
		BackpackCloudEvery = ui.Number("BackpackCloudEvery", 1f, "Cloud slots: the puffs are placed on their rings every this many frames (1 to 4; more = cheaper, the circling less smooth). Compare in the log's \"Backpack: perf\" lines.");
		// TEMPORARY, until the card's place is chosen: then these go and the chosen values are written in
		BackpackSlotLook = ui.Choice("BackpackSlotLook2", "Cloud", "What marks each slot in the bag: Ring = a faint disc, Cloud = a ring of the tool wheel's cloud circling it (BackpackCloud*).", "Ring", "Cloud");
		BackpackItemsPlace = ui.Choice("BackpackItemsPlace2", "Above", "Where your items float: Front = in front of the bag, Above = over its opening.", "Front", "Above");
		BackpackLayout = ui.Choice("BackpackLayout2", "Rows", "How a page of slots is laid out: Blocks = two of the game's sets of 7, each a block of 4 over 3; Rows = rows of BackpackSlotsPerRow3, BackpackSlotsPerPage4 a page.", "Blocks", "Rows");
		BackpackSlotsPerPage = ui.Number("BackpackSlotsPerPage4", 14f, "Rows layout: how many slots show at a time; more slots go on further pages (14: two of the game's sets of 7).");
		BackpackSlotsPerRow = ui.Number("BackpackSlotsPerRow3", 5f, "Rows layout: how many slots side by side in a row.");
		BackpackPanelGap = ui.Number("BackpackPanelGap", 0.02f, "How far the items float in front of the bag's front face (metres).");
		BackpackTakeAllHold = ui.Number("BackpackTakeAllHold", 0.5f, "Keep your hand on an item this long after gripping it and you hold the whole stack (seconds); pull away sooner and you hold one.");
		BackpackEatHold = ui.Number("BackpackEatHold", 0.4f, "Keep food or an elixir at your mouth this long to eat or drink it (seconds); move it away sooner and nothing is used.");
		BackpackUseHold = ui.Number("BackpackUseHold", 0.8f, "Hold the trigger this long to use or open the item in your hand (seconds); let go sooner and nothing is used.");
		BackpackThrowSpeed = ui.Number("BackpackThrowSpeed", 1.5f, "Letting go of an item from the bag with the hand moving faster than this, away from the bag, drops it on the ground (metres per second).");
		BackpackHold = ui.Text("BackpackHold", "0,-0.02,0.02", "The backpack's handle relative to the hand holding it (metres; x right, y up, z forward).");
		BackpackHoldTurn = ui.Text("BackpackHoldTurn", "0,0,0", "The backpack's turn in the hand holding it (degrees: pitch, yaw, roll).");
		ToolCloudScale = ui.Number("ToolCloudScale2", 0.6f, "Size of the purple tool cloud at the centre of the tool ring.");
		ToolRing = ui.Flag("ToolRing", true, "The tool wheel puts your actual tools in a ring around your hand; reach into one to choose it.");
		ToolRingRadius = ui.Number("ToolRingRadius", 0.12f, "Radius of the tool ring (metres).");
		ToolRingModelSize = ui.Number("ToolRingModelSize", 0.07f, "Size of each tool in the ring (metres).");
		WorldPrompts = ui.Flag("WorldPrompts", true,
			"The game's floating prompts (interact button, progress circle, locked, speech) hang in the world above what they belong to, shown when it is close or you look at it.");
		ScreenOnlyPrompts = ui.Text("ScreenOnlyPrompts",
			"ItemSelector,GardeningTaskInfo,ItemAmount,HudLimit,AddressablesHud,FishingReel,StallShelf,HourglassMaterialization",
			"Game pop-ups, by type name and comma-separated, kept on the VR screen rather than floating in the world: item pickers (seeds...), items gained or given.");
		WorldPromptSize = ui.Number("WorldPromptSize", 0.001f, "Size of prompts in the world (they scale with distance, so they always look the same size).");
		WorldPromptHeight = ui.Number("WorldPromptHeight", 0.3f, "How far above the top of their object prompts float (game units).");
		PromptNear = ui.Number("PromptNear", 4.5f, "Prompts appear for things within this distance of your character (game units)...");
		PromptLookAngle = ui.Number("PromptLookAngle", 10f, "...or when your gaze is within this angle of them (degrees).");
		PromptPictureSize = ui.Number("PromptPictureSize", 1.8f,
			"How much bigger the button pictures on prompts in the world are drawn than the game draws them (1 = the game's size).");
		ControllerHints = ui.Flag("ControllerHints", true,
			"The HUD's button hints (dismount, dive, rise, sprint, salvage, mount and boat controls) float beside the controller that has the button, not on the screen.");
		ControllerHintSize = ui.Number("ControllerHintSize", 1f, "Size of the hints beside the controllers (1 = a 2.6 cm high row).");
		VRButtonPictures = ui.Flag("VRButtonPictures", true,
			"Button prompts show the VR controller's own buttons (Steam Frame, or Quest / Index) that do the action right now. Off = the game's Xbox pictures.");
		FlatHudInPlay = ui.Choice("FlatHudInPlay2", "Hidden",
			"The flat HUD screen in front of you during play (no menu open). Hidden: not drawn; the watch, hints, notes and timer still work, menus and pop-ups still come up within reach, and the screen comes back for a tutorial or message the game puts up, in the diorama view, and while the watch, its notes or its timer are switched off.",
			"Shown", "Hidden");
		UIDistance = ui.Number("Distance", 1.6f, "Distance of the HUD screen shown when no menu is open (metres).");
		UIWidth = ui.Number("Width", 1.6f, "Width of the HUD screen (metres).");
		UIHeightOffset = ui.Number("HeightOffset", -0.1f, "Height of the HUD screen relative to your eyes (metres).");
		UIFollowAngle = ui.Number("FollowAngle", 40f, "The HUD screen (no menu open) turns to follow you once you look this far away from it (degrees).");
		PanelDistance = ui.Number("PanelDistance", 0.7f, "Menus open on a panel this far in front of you (metres), within reach of your fingers.");
		PanelHeight = ui.Number("PanelHeight", -0.25f, "Height of the menu panel relative to your eyes (metres).");
		PanelWidth = ui.Number("PanelWidth", 0.75f, "Width of the menu panel (metres).");
		BubbleHeight = ui.Number("BubbleHeight", 0.1f, "Conversations: space between the speaker's head and the bottom of their text bubble (metres).");
		BubbleScale = ui.Number("BubbleScale", 1f, "Conversations: size of the speaker's text bubble (1 = the text size of the menu panel).");
		TouchMenus = ui.Flag("TouchMenus", true, "Press the menu panel with a fingertip of either hand; the stick and buttons still work too.");
		FingerTip = ui.Text("FingerTip", "0,-0.01,0.06", "Your fingertip's place relative to the controller when no hand is drawn (metres; x right, y up, z forward); a drawn hand's index fingertip is used otherwise.");
		MenuTheater = ui.Flag("MenuTheater", true,
			"The title screen, intros and loading before the world appear on a big fixed screen in a quiet room.");
		TheaterScreenDistance = ui.Number("TheaterScreenDistance", 3f, "Title screen room: distance to the big screen (metres).");
		TheaterScreenWidth = ui.Number("TheaterScreenWidth", 3.6f, "Title screen room: width of the big screen (metres).");
		MenusInFirstPerson = ui.Flag("MenusInFirstPerson", true,
			"First person: you stay in first person while a menu (map, quests, settings, inventory...) or a conversation is open. Scenes where the game moves its own camera to show something (build mode, wardrobe) still use that camera.");
		HudOnScreen = ui.Flag("HudOnScreen", true, "The game's HUD and menus appear on the floating VR screen.");
	}

	/// <summary>MSAA samples per pixel for the eyes, from [Camera] AntiAliasing (1 = no MSAA).</summary>
	internal static int EyeMsaa => AntiAliasing?.Value switch
	{
		"MSAA2" => 2,
		"MSAA4" => 4,
		"MSAA8" => 8,
		_ => 1,
	};

	// A new anti-aliasing mode needs new eye textures, the right URP asset, the eye cameras' AA set again and a
	// fresh DLSS state.
	/// <summary>The eyes' anti-aliasing set up again (Dlss: the chosen one can't run here).</summary>
	internal static void AntiAliasingAgain() => AntiAliasingChanged(null, null);

	private static void AntiAliasingChanged(object sender, EventArgs e)
	{
		VRRig.I?.ApplyEyeTextures();
		RenderFix.RefreshAssets();
		EyeCameras.FollowGameCamera(full: true);
		Dlss.Reset();
	}

	// ---- "x,y,z" settings ----

	private static readonly Dictionary<string, Vector3> parsedVectors = new Dictionary<string, Vector3>();

	/// <summary>Reads "x,y,z" (invariant culture); anything else gives <paramref name="fallback"/>.</summary>
	internal static Vector3 ParseVector(string text, Vector3 fallback)
	{
		string[] parts = text?.Split(',');
		if (parts == null || parts.Length != 3)
		{
			return fallback;
		}
		Vector3 v = default;
		for (int i = 0; i < 3; i++)
		{
			if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float f))
			{
				return fallback;
			}
			v[i] = f;
		}
		return v;
	}

	/// <summary>ParseVector with zero as the fallback, remembered per string (called every frame).</summary>
	internal static Vector3 Vec(string text)
	{
		if (text == null)
		{
			return Vector3.zero;
		}
		if (!parsedVectors.TryGetValue(text, out Vector3 v))
		{
			v = ParseVector(text, Vector3.zero);
			parsedVectors[text] = v;
		}
		return v;
	}

	// ---- Live reload: an edit to dreamlightvr.cfg takes effect without a restart ----
	// A file watcher flags the change (on its own thread); the main thread reloads in ConfigTick. The
	// file's write time tells our own saves (from the settings menu) apart from edits made outside the game.

	private static FileSystemWatcher cfgWatcher;

	private static int cfgTouched;

	private static DateTime cfgSavedAt;

	private void WatchConfigFile()
	{
		MarkOwnSave();
		try
		{
			string path = Config.ConfigFilePath;
			cfgWatcher = new FileSystemWatcher(Path.GetDirectoryName(path), Path.GetFileName(path))
			{
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
			};
			cfgWatcher.Changed += ConfigTouched;
			cfgWatcher.Created += ConfigTouched;
			cfgWatcher.Renamed += ConfigTouched;
			cfgWatcher.EnableRaisingEvents = true;
		}
		catch (Exception ex)
		{
			L.LogWarning("Config edits outside the game will need a restart (the file can't be watched: " + ex.Message + ").");
		}
	}

	// The watcher's thread: only note it, the reload happens on the main thread.
	private static void ConfigTouched(object sender, FileSystemEventArgs e)
	{
		Interlocked.Exchange(ref cfgTouched, 1);
	}

	/// <summary>Main thread, every frame: reloads the config if the file was changed outside the game.</summary>
	internal static void ConfigTick()
	{
		if (Interlocked.Exchange(ref cfgTouched, 0) == 1)
		{
			ReloadIfEdited();
		}
	}

	/// <summary>Called after the mod saved the config itself, so that save is not reloaded.</summary>
	internal static void MarkOwnSave()
	{
		cfgSavedAt = ConfigWriteTime();
	}

	internal static void ReloadIfEdited()
	{
		if (Instance == null)
		{
			return;
		}
		DateTime written = ConfigWriteTime();
		if (written == default || written == cfgSavedAt)
		{
			return;
		}
		ConfigFile cfg = Instance.Config;
		bool saveOnSet = cfg.SaveOnConfigSet;
		cfg.SaveOnConfigSet = false;
		try
		{
			cfg.Reload();
			L.LogInfo("Config file changed: settings reloaded.");
		}
		catch (Exception ex)
		{
			L.LogWarning("Reloading the config failed: " + ex.Message);
		}
		finally
		{
			cfg.SaveOnConfigSet = saveOnSet;
			cfgSavedAt = ConfigWriteTime();
		}
	}

	private static DateTime ConfigWriteTime()
	{
		try
		{
			string path = Instance?.Config.ConfigFilePath;
			return path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
		}
		catch (IOException)
		{
			return default;
		}
		catch (UnauthorizedAccessException)
		{
			return default;
		}
	}
}
