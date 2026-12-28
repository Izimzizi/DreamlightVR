using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

// What is on each page of the settings menu. Every change is saved to dreamlightvr.cfg at once (BepInEx saves on set).
internal static partial class SettingsMenu
{
	/// <summary>One line on a page: a heading, or a setting / action that can be picked.</summary>
	private sealed class Row
	{
		internal string Heading;

		internal string Label;

		internal string Help;

		// The value shown on the right (null = none).
		internal Func<string> Shows;

		// Left / right (-1 / +1).
		internal Action<int> Step;

		// A or the trigger; null = the same as a step to the right.
		internal Action Press;
	}

	private sealed class Page
	{
		internal readonly string Title;

		internal readonly bool Testing;

		internal readonly List<Row> Rows = new List<Row>();

		internal Page(string title, bool testing)
		{
			Title = title;
			Testing = testing;
		}
	}

	private static readonly List<Page> pages = new List<Page>();

	private static Page filling;

	/// <summary>(Re)builds every page from the current settings; the picked row stays picked if it still exists.</summary>
	private static void BuildPages()
	{
		pages.Clear();

		NewPage("General");
		Button("Re-centre view", () => VRRig.I?.RequestRecenter(full: true),
			"Also: hold both stick clicks. Seated: takes how far you are lifted again; the diorama goes back to the character.");
		Toggle("Skip startup logos / intro video", Plugin.SkipIntros, "Takes effect the next time the game starts.");
		Toggle("Hear from your head", Plugin.HearFromHead, "Sounds come from around you as you turn your head. Off = from the game's camera.");
		Toggle("Show the headset view on the monitor", Plugin.MirrorToDesktop, "The game window shows what your left eye sees. Off = the window keeps its last picture (saves a little GPU).");

		NewPage("View");
		Options("View", Plugin.ViewMode, "Diorama = the valley as a model on a table in front of you. FirstPerson = you are the character.");
		Slider("Diorama: starting scale", Plugin.DioramaScale, 2f, Diorama.MinScale, Diorama.MaxScale, "0",
			"Game metres per real metre (bigger = a smaller model). Zoom while playing: both grips or the right stick.");
		Slider("Diorama: table top above floor (m)", Plugin.DioramaTableTop, 0.05f, 0.2f, 1.8f);
		Slider("Diorama: table distance (m)", Plugin.DioramaTableDistance, 0.05f, 0f, 1.5f);

		NewPage("First person");
		Add(new Row
		{
			Label = "Measure your height",
			Help = "Stand up straight (Seated off), look ahead and press: your eye height above the floor is stored. Playing seated: type it below instead.",
			Shows = () => VRRig.MeasureResult,
			Press = () => VRRig.I?.MeasureHeight(),
		});
		Add(new Row
		{
			Label = "Your eye height (m)",
			Help = "Standing, above the floor. 1.60 until it is measured or set here.",
			Shows = () => VRRig.UserEyeHeight.ToString("0.00", CultureInfo.InvariantCulture) + (VRRig.EyeHeightKnown ? "" : " (not measured)"),
			Step = dir => Apply(() => Plugin.YourEyeHeight.Value = Mathf.Clamp(OnGrid(VRRig.UserEyeHeight + dir * 0.01f, 0.01f), 0.51f, 2.3f)),
		});
		Toggle("Seated", Plugin.Seated, "You play sitting: you are lifted to your standing eye height (taken when you switch this on or re-centre).");
		Toggle("Match the character's size", Plugin.MatchCharacterSize,
			"The world is scaled so your eyes are at the character's eyes (your floor on its feet). Off = life size.");
		Toggle("Body faces where you look", Plugin.BodyFacesHead, "Off = the character turns to the walking direction, as in the game.");
		Options("Body", Plugin.BodyShown,
			"FullBody = your whole body (not the head): its arms reach your controllers, it leans and crouches with you. HandsOnly = just the hands. HandAndForearm = hands and forearms. Tools stay in your tools hand.");
		Button("  Calibrate body (T-pose) ...", LeaveFor(BodyCalibration.Start),
			"Arms straight out to the sides, hold both triggers for 2 s, let go to save: your arm length and shoulders for the full body.");
		Button("  Rebuild body", () => FullBody.RebuildByHand(),
			"Builds your body again from the character as it is now (if an arm looks wrong after changing clothes).");
		Toggle("Room scale", Plugin.RoomScale, "Walk around your room and the character comes with you (where it can walk).");

		NewPage("Controls");
		Heading("Turning / walking (first person)");
		Toggle("Snap turn", Plugin.SnapTurn, "Off = smooth turn.");
		Slider("Snap turn angle", Plugin.SnapTurnAngle, 15f, 15f, 90f, "0");
		Slider("Smooth turn speed", Plugin.SmoothTurnSpeed, 15f, 30f, 360f, "0");
		Options("Turn vignette", Plugin.TurnVignette, "First person: the edges of the view darken while you turn with the stick.");
		Options("Walk direction", Plugin.MoveDirection,
			"Head = where you look, OffHand = where the left controller points, Aim = where the right controller points.");
		Heading("Buttons");
		Toggle("Gestures", Plugin.GesturesOn,
			"Reach over your shoulder + grip = inventory, wave a raised hand at a villager = talk to them.");

		NewPage("Hands");
		Toggle("  grab tools by their handles", Plugin.GrabTools,
			"Grip near a tool's handle to hold it there, with either or both hands. Off = the tool sits in the character's hand as in the game.");
		Toggle("  tools float in front - grip to take", Plugin.FloatTools,
			"A tool you pick floats in front of you until you grip it; let go and it floats back. Off = it goes straight into your tools hand and stays there.");
		Slider("    follow you after a turn of (degrees)", Plugin.FloatFollowAngle, 5f, 20f, 180f, "0",
			"Turn this far away from a floating tool and it follows you slowly. It holds still while a hand is near it.");
		Slider("    follow slowness (s)", Plugin.FloatFollowTime, 0.1f, 0.1f, 3f, "0.0");
		Toggle("  tools have weight", Plugin.ToolWeight,
			"Held in one hand, the watering can dangles from its handle and the other tools feel heavy (a little lag and droop). In both hands they are held still.");
		Slider("    pickaxe weight", Plugin.WeightPickaxe, 0.25f, 0f, 3f, "0.00", "0 = no weight, 1 = normal.");
		Slider("    shovel weight", Plugin.WeightShovel, 0.25f, 0f, 3f, "0.00", "0 = no weight, 1 = normal.");
		Slider("    watering can swing", Plugin.WeightCan, 0.25f, 0f, 3f, "0.00", "0 = held still, 1 = normal.");
		Slider("    fishing rod weight", Plugin.WeightRod, 0.25f, 0f, 3f, "0.00", "0 = no weight, 1 = normal.");
		Slider("  fishing rod: reel angle", Plugin.ReelAngle, 5f, -90f, 90f, "0",
			"Turns the rod round its grip in your hand, so the reel sits where you like it (mirrored for the left hand).");
		Editor("  Set float position ...", HeldItem.StartFloatEdit, HeldItem.CantFloatEdit,
			"With a tool floating: grip it with either hand to move and turn it, A = save for that tool, B = default, right stick click = cancel.");
		Options("  tools in which hand", Plugin.ToolsHand);
		Editor("  Calibrate left hand ...", () => ItemCalibration.StartHand(leftController: true), () => ItemCalibration.CantStartHand(leftController: true),
			"Right grip = grab and move it, A = save, B = default, right stick click = cancel.");
		Editor("  Calibrate right hand ...", () => ItemCalibration.StartHand(leftController: false), () => ItemCalibration.CantStartHand(leftController: false),
			"Left grip = grab and move it, A = save, B = default, right stick click = cancel.");
		Editor("  Adjust finger poses ...", FingerEditor.Start, FingerEditor.CantStart,
			"Make the pose with your other hand. Tools-hand stick = bend / sideways, grip + stick = roll, trigger + stick = move the joint "
			+ "(up / down along the finger, left / right toward the palm), A / B = next / previous joint, trigger + A = reset joint, "
			+ "stick click = save, trigger + B = cancel.");

		Toggle("Point when near things to touch", Plugin.PointNearTouch, "A free hand points within 12 cm of the watch face, the tablet or a menu screen.");
		Toggle("  tap a duty, event or collection to track it", Plugin.TapToTrack, "As a tap on a quest tracks it.");
		Slider("  menus react to the finger from (cm)", Plugin.TouchHover, 0.5f, 0f, 12f, "0.0");
		Toggle("  show the finger touch point", Plugin.ShowTouchPoint, "(Testing) A bright dot at the exact point each hand touches with.");

		NewPage("Tools");
		Toggle("Item plays the game's animation", Plugin.ItemAnimDetach,
			"While used (watering, digging...) the item leaves your hand, plays the game's animation, then comes back.");
		Heading("Pickaxe / shovel");
		Toggle("Swing to use", Plugin.PhysicalSwing);
		Slider("  swing speed needed (m/s)", Plugin.SwingSpeed, 0.25f, 1f, 6f);
		Toggle("Hit where the tool head is", Plugin.AimWithTool, "Off = in front of the character, as in the game.");
		Heading("Watering can");
		Toggle("Tilt to water", Plugin.PhysicalPour);
		Heading("Fishing");
		Toggle("Rod back + fling to cast, pull up to hook", Plugin.PhysicalCast);
		Slider("  cast speed needed (m/s)", Plugin.CastSpeed, 0.25f, 0.5f, 6f);
		Slider("  hook / reel pull speed needed (m/s)", Plugin.YankSpeed, 0.25f, 0.5f, 6f);
		Toggle("Grip the reel with your other hand, crank", Plugin.TwoHandedReel, "Needs 'tools float in front' (Hands).");
		Slider("  crank needed (degrees)", Plugin.ReelCrankDegrees, 30f, 30f, 720f, "0");

		NewPage("Backpack");
		Toggle("Backpack over your shoulder", Plugin.Backpack, "Reach over a shoulder + grip: the backpack comes into your hand, your items float above it.");
		Slider("  item size (m)", Plugin.BackpackItemSize, 0.01f, 0.02f, 0.2f, "0.00");
		Options("  companion", Plugin.BackpackCompanionPlace, "Lower: under the items, a gap to grab the handle. Handle: at the handle. Left / Right: beside the items.");
		Slider("    companion right (cm)", Plugin.BackpackCompanionX, 1f, -40f, 40f, "0");
		Slider("    companion up (cm)", Plugin.BackpackCompanionY, 1f, -40f, 40f, "0");
		Slider("    companion towards you (cm)", Plugin.BackpackCompanionZ, 1f, -30f, 30f, "0");
		Slider("    companion turn (degrees)", Plugin.BackpackCompanionTurn, 5f, -90f, 90f, "0");
		Slider("    companion tilt (degrees)", Plugin.BackpackCompanionTilt, 5f, -60f, 60f, "0");
		Toggle("  items fly into the backpack", Plugin.BackpackGainFlight, "Items you gain fly from your hand over your shoulder into the bag, with a light buzz.");
		Toggle("  presents open in your hands", Plugin.PresentsInHands, "Items come out in front of you; hold a piece to your chest to wear it, let go to put it away. Off: the game's present menu.");
		Toggle("  note at the pick-up spot", Plugin.PickupNote, "Where an item you gain came from, a note with its icon, name and +amount, for 1.5 s.");
		Options("  fly back", Plugin.BackpackFlyBack, "Ball: shrinks to a ball and flies over your shoulder. Bag: the whole bag flies back.");
		Slider("  split: pull for all but one (m)", Plugin.BackpackSplitPull, 0.05f, 0.15f, 0.8f, "0.00");
		Options("  items", Plugin.BackpackItemsPlace, "Front: in front of the bag. Above: over its opening.");
		Slider("  items in front of the bag (m)", Plugin.BackpackPanelGap, 0.01f, 0.02f, 0.5f, "0.00");
		Options("  layout", Plugin.BackpackLayout, "Blocks: the game's sets of 7 as blocks of 4 over 3. Rows: rows of slots.");
		Slider("  rows: slots per page", Plugin.BackpackSlotsPerPage, 1f, 4f, 40f, "0");
		Slider("  rows: slots per row", Plugin.BackpackSlotsPerRow, 1f, 2f, 10f, "0");
		Slider("  let go: away at (m)", Plugin.BackpackFloatDistance, 0.5f, 0.5f, 10f, "0.0");
		Slider("  hand on item: whole stack after (s)", Plugin.BackpackTakeAllHold, 0.1f, 0.2f, 2f, "0.0");
		Slider("  at the mouth to eat (s)", Plugin.BackpackEatHold, 0.1f, 0.2f, 1f, "0.0");
		Slider("  hold trigger to use (s)", Plugin.BackpackUseHold, 0.1f, 0.5f, 1.5f, "0.0");
		Slider("  throw to drop: speed (m/s)", Plugin.BackpackThrowSpeed, 0.1f, 0.5f, 5f, "0.0");

		NewPage("Pick up by hand");
		Toggle("Pick up and shop by hand", Plugin.HandPickup, "Grip an item on the ground or a shop shelf, or point at it and grip. Let go over your shoulder or the open bag = yours; elsewhere it goes back.");
		// for tuning in the headset: baked in and removed once chosen
		Slider("  near: reach (m)", Plugin.PickupNearReach, 0.01f, 0.02f, 0.4f, "0.00");
		Slider("  far: range (m)", Plugin.PickupFarRange, 0.25f, 0f, 5f, "0.00");
		Slider("  far: pointing cone (degrees)", Plugin.PickupCone, 1f, 1f, 30f, "0");
		Slider("  far: time to the hand (s)", Plugin.PickupPullTime, 0.05f, 0f, 1f, "0.00");
		Slider("  ring on what you point at", Plugin.PickupRing, 0.05f, 0f, 1f, "0.00");
		Slider("  shop amount: how fast it grows", Plugin.PickupAmountGrowth, 0.1f, 0f, 3f, "0.0");
		Slider("  stow zones: larger by (m)", Plugin.PickupStowZone, 0.02f, -0.04f, 0.3f, "0.00");
		Slider("  fly back time (s)", Plugin.PickupFlyBack, 0.05f, 0.05f, 1.5f, "0.00");
		Slider("  in the hand: right (m)", Plugin.PickupHoldSide, 0.01f, -0.3f, 0.3f, "0.00");
		Slider("  in the hand: up (m)", Plugin.PickupHoldUp, 0.01f, -0.3f, 0.3f, "0.00");
		Slider("  in the hand: forward (m)", Plugin.PickupHoldForward, 0.01f, -0.3f, 0.5f, "0.00");

		Toggle("Cook with your hands", Plugin.HandCooking, "At a stove the pot is the menu: drop ingredients in, stir with the spoon to cook. Off: the game's cooking menu.");
		Slider("  pot: wider by (m)", Plugin.PotZone, 0.02f, 0f, 0.4f, "0.00");
		Slider("  spoon: turns to cook", Plugin.PotStirTurns, 0.5f, 0.5f, 6f, "0.0");
		Slider("  spoon: length (m)", Plugin.PotSpoonSize, 0.02f, 0.2f, 0.7f, "0.00");
		Slider("  spoon: lean (degrees)", Plugin.PotSpoonLean, 5f, 0f, 50f, "0");
		Slider("  spoon: turned round its handle (degrees)", Plugin.PotSpoonTurn, 15f, -180f, 180f, "0");
		Slider("  stirring: ingredients carried round", Plugin.PotStirFollow, 0.1f, 0.2f, 3f, "0.0");
		Slider("  stirring: turns until they are in the middle", Plugin.PotStirSwirl, 0.1f, 0.5f, 5f, "0.0");
		Slider("  stirring: how thick the soup feels", Plugin.PotStirThick, 0.1f, 0f, 2f, "0.0");
		Slider("  stirring: how fast the soup turns", Plugin.PotSoupTurn, 0.1f, 0f, 2f, "0.0");
		Slider("  spoon: flick helps you aim", Plugin.PotFlickHelp, 0.1f, 0f, 1f, "0.0");
		Slider("  spoon: scoops within (m)", Plugin.PotScoopWithin, 0.01f, 0.02f, 0.2f, "0.00");
		Options("  pot: ingredients", Plugin.PotItems, "InPot: they float in the pot. AbovePot: in slots over it.");
		Slider("  pot: ingredient size (m)", Plugin.PotItemSize, 0.01f, 0.04f, 0.25f, "0.00");
		Slider("  pot: under the soup (part)", Plugin.PotItemDeep, 0.05f, 0f, 1f, "0.00");
		Slider("  slots: above the pot (m)", Plugin.PotSlotsUp, 0.02f, 0.1f, 0.8f, "0.00");
		Slider("  card: height above the pot (m)", Plugin.PotCardHigh, 0.02f, 0.2f, 0.9f, "0.00");
		Slider("  card: sway (0: still)", Plugin.PotCardSway, 0.25f, 0f, 2f, "0.00");
		Slider("  cloud: amount (0: none)", Plugin.PotCloudAmount, 0.25f, 0f, 2f, "0.00");
		Slider("  cloud: size of its parts", Plugin.PotCloudParts, 0.25f, 1f, 3f, "0.00");
		Slider("  cloud: brightness", Plugin.PotCloudBright, 0.1f, 0.3f, 2f, "0.0");
		Slider("  book and crate: floating (0: still)", Plugin.PotHover, 0.25f, 0f, 2f, "0.00");
		Slider("  meal: height above the pot (m)", Plugin.PotMealHigh, 0.02f, 0.05f, 0.6f, "0.00");
		Slider("  meal: into the bag after (s)", Plugin.PotMealDelay, 0.5f, 1f, 15f, "0.0");
		Toggle("  cook book at the stove", Plugin.PotBook, "Touch a recipe to open its page; a button there fills the pot.");
		Slider("  book: width (m)", Plugin.PotBookSize, 0.05f, 0.3f, 1f, "0.00");
		Slider("  book: to the side (m)", Plugin.PotBookSide, 0.05f, 0.3f, 1.2f, "0.00");
		Slider("  book: in front of you (m)", Plugin.PotBookForward, 0.05f, -0.5f, 1.2f, "0.00");
		Slider("  book: higher by (m)", Plugin.PotBookUp, 0.02f, -0.5f, 0.6f, "0.00");
		Slider("  book: leans towards you (degrees)", Plugin.PotBookTilt, 5f, 0f, 80f, "0");
		Slider("  book: recipes on a page", Plugin.PotBookPer, 1f, 1f, 4f, "0");
		Slider("  book: light of its pages at night", Plugin.PotBookGlow, 0.05f, 0f, 0.8f, "0.00");
		Toggle("  cook again button", Plugin.PotAgain, "After a meal: puts the same ingredients in again.");
		Toggle("  walk while cooking", Plugin.PotWalk, "On: the stick walks and turns you at the stove too. Off: you stand still there.");
		Slider("  cooking ends this far away (m)", Plugin.PotLeaveAt, 0.1f, 1.2f, 4f, "0.0");
		Toggle("  crate: finds a free spot", Plugin.PotCrateFree, "On: it floats elsewhere when the place set below is in a wall or in furniture. Off: always at the place set.");
		Slider("  crate: to the left (m)", Plugin.PotCrateSide, 0.05f, -1.2f, 1.2f, "0.00");
		Slider("  crate: in front of you (m)", Plugin.PotCrateForward, 0.05f, -0.5f, 1.2f, "0.00");
		Slider("  crate: higher by (m)", Plugin.PotCrateUp, 0.02f, -0.8f, 0.4f, "0.00");
		Slider("  crate: size, width inside (m)", Plugin.PotCrateWide, 0.05f, 0.3f, 0.8f, "0.00");
		Slider("  crate: ingredients' size (m)", Plugin.PotCrateItem, 0.01f, 0.04f, 0.3f, "0.00");
		Options("  crate: look", Plugin.PotCrateLook, "Game: the game's wooden toy box. Planks: the game's low plank box. Built: the mod's slatted crate.");
		Slider("  crate: boards at most (m)", Plugin.PotCrateThick, 0.005f, 0.01f, 0.08f, "0.000");
		Toggle("  crate: ingredients roll", Plugin.PotCrateRoll, "On: they roll and your hands push them. Off: one of each kind, lying still.");
		Slider("  crate: of each kind, at most", Plugin.PotCrateEach, 1f, 1f, 5f, "0");
		Slider("  crate: hands push up to (m/s)", Plugin.PotCratePush, 0.25f, 0.25f, 5f, "0.00");
		Slider("  crate: comes to rest sooner", Plugin.PotCrateDamp, 0.1f, 0f, 5f, "0.0");
		Slider("  crate: items' top speed (m/s)", Plugin.PotCrateSpeed, 0.25f, 0.5f, 6f, "0.00");

		NewPage("UI look");
		// one look for every VR UI (backpack, tool wheel, watch...): UiLook
		Options("Item card", Plugin.BackpackItemCard, "Where an item's card shows. AboveItem: over the item your hand is at. Watch: over your watch's face. Off: none.");
		Slider("Card opacity", Plugin.BackpackCardOpacity, 0.05f, 0.2f, 1f, "0.00");
		Options("Notices", Plugin.NoticeLook, "Toast: the game's notice band (blue, gold lines). Cloud: the tool wheel's purple cloud.");
		Options("Card look", Plugin.BackpackCardStyle, "Collectible: the item's kind on a band. Art: the item's picture in a window.");
		Options("Hovered item", Plugin.BackpackHoverMotion, "Sway: rocks and bobs gently. Spin: turns slowly. Off: still.");
		Options("Markers", Plugin.BackpackMarkerPlace, "Front: a little in front of each item's middle. Clear: further, clear of the item. Beside: at its middle.");
		Options("Slots", Plugin.BackpackSlotLook, "Ring: a faint disc. Cloud: a ring of the tool wheel's cloud circling it.");
		Slider("  cloud ring size", Plugin.BackpackCloudRadius, 0.02f, 0.2f, 0.8f, "0.00");
		Slider("  cloud band width", Plugin.BackpackCloudBand, 0.01f, 0f, 0.4f, "0.00");
		Slider("  cloud puff size", Plugin.BackpackCloudPuff, 0.01f, 0.05f, 1.2f, "0.00");
		Slider("  cloud puffs", Plugin.BackpackCloudCount, 1f, 4f, 60f, "0");
		Slider("  cloud speed", Plugin.BackpackCloudSpeed, 0.1f, 0f, 5f, "0.0");
		Slider("  cloud puff life pace", Plugin.BackpackCloudLife, 0.05f, 0.05f, 1.5f, "0.00");
		Slider("  cloud update every (frames)", Plugin.BackpackCloudEvery, 1f, 1f, 4f, "0");

		NewPage("Watch");
		Toggle("Watch on your left wrist", Plugin.Watch, "Your energy and a quest mark on its screen; bright while you look at it. Tap it with your right index finger for the quest you track; slide across it for the active effects.");
		Toggle("  pick-up list on the watch", Plugin.WatchPickupList, "Items you gain gather while your wrist is down; raise it to see the list. Lower it again or tap the watch to clear it.");
		Toggle("  timer projected from the watch", Plugin.WatchTimer, "A running timer (the obstacle course's) floats above the watch until it ends. Off: the flat one.");
		Slider("    timer size", Plugin.WatchTimerSize, 0.1f, 0.5f, 2.5f, "0.0");
		Button("    show a test timer", () => Watch.TestTimer(), "Runs a 30 s timer on the game's own obstacle course display, nothing else in the game changes.");
		Toggle("  notes from the watch", Plugin.WatchNotes, "The game's pop-ups buzz your wrist and rise from the watch when you look at it; a badge counts those waiting. Off: they show on the flat screen.");
		Add(new Row
		{
			Label = "  watch model (test)",
			Help = "Any of the game's wrist items, worn or not, to check the watch on each; Worn: the one you wear.",
			Shows = () => Watch.ModelName,
			Step = dir => Apply(() => Watch.NextModel(dir)),
			Press = () => Apply(() => Watch.NextModel(1)),
		});
		Heading("The watch on your forearm");
		Slider("  follows the forearm's twist (%)", Plugin.WatchTwistFollow, 5f, 0f, 200f, "0");
		Slider("  turn round the forearm (degrees)", Plugin.WatchRoll, 2f, -90f, 90f, "0");
		Slider("  tip to hand / elbow (degrees)", Plugin.WatchTilt, 2f, -45f, 45f, "0");
		Slider("  turn on its face (degrees)", Plugin.WatchSpin, 2f, -90f, 90f, "0");
		Slider("  along the forearm (cm)", Plugin.WatchAlong, 0.2f, -6f, 6f, "0.0");
		Slider("  out from the skin (cm)", Plugin.WatchOut, 0.1f, -2f, 3f, "0.0");
		Slider("  round the forearm (cm)", Plugin.WatchRound, 0.2f, -4f, 4f, "0.0");
		Heading("Phone");
		Toggle("  the phone at your chest", Plugin.ChestPhone, "A phone in front of your chest: grip it with either hand, let go and it goes back. Its screen shows the pages; its camera icon opens the camera.");
		Slider("    on the chest: up / down (cm)", Plugin.PhoneHeight, 0.5f, -25f, 25f, "0.0");
		Slider("    on the chest: clear of the chest (cm)", Plugin.PhoneForward, 0.5f, 0f, 20f, "0.0");
		Slider("    on the chest: sideways (cm)", Plugin.PhoneSideways, 0.5f, -20f, 20f, "0.0");
		Slider("    on the chest: tilt (degrees)", Plugin.PhoneTilt, 2f, -60f, 60f, "0");
		Slider("    size", Plugin.PhoneSize, 0.05f, 0.5f, 2f, "0.00");
		Slider("    held: tipped back (degrees)", Plugin.PhoneGripTip, 2f, -90f, 90f, "0");
		Slider("    held: turned round its long side (degrees)", Plugin.PhoneGripLong, 2f, -90f, 90f, "0");
		Slider("    held: turned on its face (degrees)", Plugin.PhoneGripFace, 2f, -90f, 90f, "0");
		Slider("    held: along the fingers (cm)", Plugin.PhoneGripAlong, 0.1f, -6f, 6f, "0.0");
		Slider("    held: away from the palm (cm)", Plugin.PhoneGripPalm, 0.1f, -4f, 4f, "0.0");
		Slider("    held: up / down (cm)", Plugin.PhoneGripUp, 0.1f, -8f, 8f, "0.0");
		Toggle("  the camera in the phone", Plugin.PhoneCamera, "The camera icon opens the camera in the phone: its screen is the viewfinder and you stay in your own view. Off: the game's own camera.");
		Slider("    viewfinder pictures a second", Plugin.PhoneCameraFps, 5f, 5f, 30f, "0");
		Slider("    lens: field of view (degrees)", Plugin.PhoneCameraFov, 2f, 30f, 90f, "0");
		Toggle("    bigger view: a hologram over the phone", Plugin.PhoneHologram, "The live picture as a hologram over the phone (the button on its screen switches it too).");
		Slider("    hologram size", Plugin.PhoneHologramSize, 0.1f, 1.5f, 4f, "0.0");
		Heading("Touch");
		Slider("  slide to turn the page (cm)", Plugin.WatchSlideTravel, 0.1f, 0.5f, 4f, "0.0");
		Slider("  a slide may start this far outside (cm)", Plugin.WatchSwipeStart, 0.5f, 0f, 6f, "0.0");
		Slider("  a tap moves at most (cm)", Plugin.WatchTapTravel3, 0.1f, 0.2f, 2f, "0.0");
		Slider("  a tap rests on the glass (s)", Plugin.WatchTapDwell, 0.02f, 0.04f, 0.5f, "0.00");

		NewPage("Tablet");
		Toggle("Tablet at the left hip", Plugin.Tablet, "Grip at your left hip with the off hand to take it; let go and it flies back. Its buttons open the game's menus on it.");
		Slider("  tablet size (m wide)", Plugin.TabletWidth, 0.01f, 0.25f, 0.45f, "0.00");
		Toggle("  show it at the hip", Plugin.TabletAtHip, "The tablet at your left hip while you aren't holding it.");
		Slider("  held: tipped back (degrees)", Plugin.TabletTilt3, 2f, -90f, 90f, "0");
		Slider("  held: turned round the edge (degrees)", Plugin.TabletGripTurn2, 2f, -90f, 90f, "0");
		Slider("  grip: edge out of the fist (cm)", Plugin.TabletGripPalm2, 0.1f, -4f, 4f, "0.0");
		Slider("  grip: toward its back (cm)", Plugin.TabletGripAlong2, 0.1f, -4f, 4f, "0.0");
		Slider("  grip: height on the edge", Plugin.TabletGripHeight, 0.02f, -0.25f, 0.65f, "0.00");
		Slider("  button pictures in menus on it", Plugin.TabletButtonPictures, 0.1f, 1f, 3f, "0.0");
		Slider("  grab spot: below your head (m)", Plugin.TabletGrabBelow, 0.01f, 0.25f, 0.9f, "0.00");
		Slider("  grab spot: left of your head (m)", Plugin.TabletGrabLeft, 0.01f, -0.1f, 0.5f, "0.00");
		Slider("  grab spot: in front of your head (m)", Plugin.TabletGrabForward, 0.01f, -0.2f, 0.4f, "0.00");
		Slider("  grab spot: size (m)", Plugin.TabletGrabSize, 0.01f, 0.08f, 0.4f, "0.00");
		Toggle("  finger buttons on the tablet", Plugin.TabletBar, "Under a menu on it: Back, Home and a button for each of the menu's button hints.");
		Toggle("  show the grab spot", Plugin.ShowTabletZone, "(Testing) A ring where you grip to take the tablet, gold when your hand is in it.");

		NewPage("Tool wheel");
		Toggle("Real tools in a ring", Plugin.ToolRing, "Hold the tool button: your tools float around your hand; reach into one to pick it.");
		Slider("  ring size (m)", Plugin.ToolRingRadius, 0.01f, 0.06f, 0.3f, "0.00");
		Slider("  tool size (m)", Plugin.ToolRingModelSize, 0.005f, 0.03f, 0.15f, "0.000");
		Slider("  purple cloud size", Plugin.ToolCloudScale, 0.1f, 0.1f, 3f);

		NewPage("Screen");
		Heading("Menu panel");
		Toggle("Press menus with a finger", Plugin.TouchMenus, "Push a fingertip into the panel to press; drag to scroll. Stick and buttons work as well.");
		Slider("  panel distance (m)", Plugin.PanelDistance, 0.05f, 0.25f, 1.5f);
		Slider("  panel width (m)", Plugin.PanelWidth, 0.05f, 0.3f, 2f);
		Slider("  panel height", Plugin.PanelHeight, 0.05f, -1f, 0.5f);
		Heading("HUD screen (no menu open)");
		Options("Flat HUD during play", Plugin.FlatHudInPlay,
			"Hidden: no flat screen in front of you during play; the watch, hints, notes and timer carry its information. Shown all the same in the diorama view and with the watch, its notes or its timer off. Menus and pop-ups still come up within reach.");
		Slider("  distance (m)", Plugin.UIDistance, 0.1f, 0.5f, 4f);
		Slider("  width (m)", Plugin.UIWidth, 0.1f, 0.4f, 4f);
		Slider("  height", Plugin.UIHeightOffset, 0.05f, -1f, 1f);
		Toggle("Menus stay in first person", Plugin.MenusInFirstPerson, "Map, quest log, settings... open in front of you without leaving first person.");
		Heading("Title screen");
		Toggle("Title screen room", Plugin.MenuTheater, "Before the game world: a quiet room with a big fixed screen.");
		Slider("  big screen distance (m)", Plugin.TheaterScreenDistance, 0.25f, 1f, 10f);
		Slider("  big screen width (m)", Plugin.TheaterScreenWidth, 0.25f, 1f, 12f);
		Heading("Prompts");
		Toggle("Prompts float in the world", Plugin.WorldPrompts,
			"Interact buttons, progress circles, speech hang over what they belong to, when it is near you or you look at it.");
		Slider("  prompt size", Plugin.WorldPromptSize, 0.0001f, 0.0001f, 0.005f, "0.####");
		Slider("  show within (game units)", Plugin.PromptNear, 0.5f, 0f, 30f, "0.0");
		Slider("  button picture size", Plugin.PromptPictureSize, 0.1f, 1f, 3f, "0.0");
		Toggle("VR button pictures", Plugin.VRButtonPictures, "Button prompts show your VR controller's buttons. Off: Xbox pictures.");
		Toggle("Button hints by the controllers", Plugin.ControllerHints,
			"Dismount, dive, rise, sprint, salvage, mount and boat hints float beside the controller with the button, not on the screen.");
		Slider("  hint size", Plugin.ControllerHintSize, 0.1f, 0.5f, 2.5f, "0.0");

		NewPage("Picture");
		Options("Anti-aliasing", Plugin.AntiAliasing,
			"Smooths jagged edges. MSAA = steadiest in VR, costs GPU (more samples, more cost). FXAA / SMAA = cheap blur pass. "
			+ "TAA = temporal, also smooths leaves, a little soft; may smear a little on fast moves. DLAA = NVIDIA DLSS, temporal and sharper (RTX cards). "
			+ "DLSS Quality / Balanced / Performance = drawn smaller and upscaled by DLSS: faster, softer. Auto = the game's preset.");
		Options("DLSS preset", Plugin.DlssPreset,
			"DLAA and DLSS modes: which DLSS model. Default = DLSS's choice (K). J = like K, a little less ghosting, a little more flicker. "
			+ "L / M = lighter models. F = the older CNN model (deprecated). Applies at once.");
		Options("UI anti-aliasing", Plugin.UiAntiAliasing,
			"Off = the UI (backpack, tool wheel, screen) is drawn after the world: sharp, and in its own colours. On = smoothed and colour-graded with the world. "
			+ "Either way your hands and the world in front cover it.");
		Toggle("No depth-of-field blur", Plugin.NoDepthOfField);
		Toggle("No fog / haze", Plugin.NoFog);
		Options("Smart cull (small far objects)", Plugin.SmartCull,
			"Hides small objects far away; buildings, ground and trees stay. Auto = only as much as the frame rate needs, up to the size below.");
		Slider("  smart cull size (deg)", Plugin.SmartCullSize, 0.25f, 0.25f, 5f, "0.##",
			"Objects that look smaller than this are hidden past 25 m (Auto: at most this).");
		Toggle("Occlusion culling (objects behind others)", Plugin.OcclusionCulling, "The game's own skipping of hidden objects. Off only to test what it saves.");
		Slider("Cull distance (m, 0 = off)", Plugin.CullDistance, 25f, 0f, 300f, "0",
			"The eyes stop drawing objects past this distance (Ultra Low uses 75 m). Less work per eye.");
		Toggle("Extra lights (lamps...)", Plugin.ExtraLights, "Off = only the sun lights the world. Less work per eye.");
		Slider("Shadow layers (0 = game)", Plugin.MaxShadowCascades, 1f, 0f, 4f, "0",
			"At most this many sun shadow layers; each is drawn for both eyes. Fewer = less work, coarser far shadows.");
		Toggle("Unity frame limiter", Plugin.UnityFrameLimiter, "Off = only the VR runtime paces the frames. Try off if the view judders.");
		RenderPassRows();

		NewPage("Eye matching", testing: true);
		Toggle("Match shadows in both eyes", Plugin.MatchEyeShadows);
		Slider("Detail distance (x game)", Plugin.DetailDistance, 0.25f, 1f, 6f, "0.##",
			"Models keep their detailed version further away, so they don't switch differently in each eye nearby.");
		Toggle("Match grass / sky / fog in both eyes", Plugin.MatchEyeEffects);
		Slider("  grass distance (x game)", Plugin.GrassDistance, 0.25f, 0.5f, 4f);
		Toggle("  sky / fog noise", Plugin.SkyNoise);

		if (Current == null || Current.Heading != null)
		{
			row = FirstRow(page);
		}
	}

	// Each of the game's own render effects on / off (saved in [Camera] DisabledRenderFeatures).
	private static void RenderPassRows()
	{
		Heading("Game effects");
		HashSet<string> listed = new HashSet<string>();
		foreach (var feature in RenderFix.Features)
		{
			if (feature == null || feature.WasCollected || !listed.Add(feature.name))
			{
				continue;
			}
			ScriptableRendererFeature pass = feature;
			Action flip = () => Apply(() => RenderFix.Flip(pass));
			Add(new Row
			{
				Label = "  " + pass.name,
				Help = "One of the game's own render effects (weather / haze, film look, painterly look, SSAO...). Off = skipped in the headset. Saved.",
				Shows = () => RenderFix.IsSwitchedOff(pass) ? "off" : "ON",
				Step = _ => flip(),
				Press = flip,
			});
		}
	}

	// ---- Row makers ----

	private static void NewPage(string title, bool testing = false)
	{
		filling = new Page(title, testing);
		pages.Add(filling);
	}

	private static void Add(Row r)
	{
		filling.Rows.Add(r);
	}

	private static void Heading(string text)
	{
		Add(new Row { Heading = text });
	}

	private static void Toggle(string label, ConfigEntry<bool> entry, string help = null)
	{
		Action flip = () => Apply(() => entry.Value = !entry.Value);
		Add(new Row
		{
			Label = label,
			Help = help,
			Shows = () => entry.Value ? "ON" : "off",
			Step = _ => flip(),
			Press = flip,
		});
	}

	/// <summary>A number changed in steps of <paramref name="step"/>, kept on the step grid and inside min..max.</summary>
	private static void Slider(string label, ConfigEntry<float> entry, float step, float min, float max, string format = "0.##", string help = null)
	{
		Add(new Row
		{
			Label = label,
			Help = help,
			Shows = () => entry.Value.ToString(format, CultureInfo.InvariantCulture),
			Step = dir => Apply(() => entry.Value = Mathf.Clamp(OnGrid(entry.Value + dir * step, step), min, max)),
		});
	}

	/// <summary>One of the entry's allowed values; left / right go round them. Skipped if the entry has no list.</summary>
	private static void Options(string label, ConfigEntry<string> entry, string help = null)
	{
		string[] values = (entry.Description.AcceptableValues as AcceptableValueList<string>)?.AcceptableValues;
		if (values == null || values.Length == 0)
		{
			return;
		}
		Action<int> turn = dir =>
		{
			int at = Array.IndexOf(values, entry.Value);
			int next = at < 0 ? 0 : ((at + dir) % values.Length + values.Length) % values.Length;
			Apply(() => entry.Value = values[next]);
		};
		Add(new Row
		{
			Label = label,
			Help = help,
			Shows = () => entry.Value,
			Step = turn,
			Press = () => turn(1),
		});
	}

	/// <summary>One component (0 = x, 1 = y, 2 = z) of an "x,y,z" entry, in steps.</summary>
	private static void Axis(string label, ConfigEntry<string> entry, int axis, float step)
	{
		Add(new Row
		{
			Label = label,
			Shows = () => Plugin.Vec(entry.Value)[axis].ToString("0.##", CultureInfo.InvariantCulture),
			Step = dir => Apply(() =>
			{
				Vector3 v = Plugin.Vec(entry.Value);
				v[axis] = OnGrid(v[axis] + dir * step, step);
				entry.Value = string.Join(",", Num3(v.x), Num3(v.y), Num3(v.z));
			}),
		});
	}

	private static void Button(string label, Action run, string help = null)
	{
		Add(new Row { Label = label, Help = help, Press = run });
	}

	/// <summary>An action that has its own controls (calibration, finger poses): the menu closes first.</summary>
	private static Action LeaveFor(Action start)
	{
		return () =>
		{
			Close();
			start();
		};
	}

	/// <summary>Such an action that can't always start: cant gives the reason, shown in the row, and the menu stays open
	/// (null: it can).</summary>
	private static void Editor(string label, Action start, Func<string> cant, string help)
	{
		Action leave = LeaveFor(start);
		Add(new Row
		{
			Label = label,
			Help = help,
			Shows = () => cant() ?? "",
			Press = () =>
			{
				if (cant() == null)
				{
					leave();
				}
				else
				{
					Controls.Haptic(Hand.Main, 0.3f, 0.3f);
				}
			},
		});
	}

	private static float OnGrid(float value, float step)
	{
		return (float)Math.Round(value / step) * step;
	}

	private static string Num3(float f)
	{
		return f.ToString("0.###", CultureInfo.InvariantCulture);
	}

	/// <summary>Makes a change, then rebuilds the pages so every row shows the new state, keeping the picked row.</summary>
	private static void Apply(Action change)
	{
		try
		{
			change();
			Plugin.MarkOwnSave();
			string picked = Current?.Label;
			BuildPages();
			int again = pages[page].Rows.FindIndex(r => r.Heading == null && r.Label == picked);
			if (again >= 0)
			{
				row = again;
			}
			Controls.Haptic(Hand.Main, 0.25f, 0.03f);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("The setting could not be changed: " + ex.Message);
		}
	}
}
