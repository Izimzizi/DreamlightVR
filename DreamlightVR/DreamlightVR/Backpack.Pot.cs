using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Definitions.Activities;
using Definitions.Items;
using Mdl.Buildings;
using Mdl.Ui;
using Mdl.Utils;
using Meta;
using TMPro;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands ([UI] HandCooking): at a stove the game's cooking menu stays open but isn't shown, and the pot
// is the menu. The game walks you to the stove, opens its menu and lets you go as ever; while it is open:
//  - an item taken from the bag and let go over the pot, or thrown into it, goes in (one of it: CookingStall's own
//    AddIngredientImmediately, with the splash of its own drop path); the rest of a stack goes back to its slot.
//    What can't go in is refused as everything else is.
//  - what this stove offers lies in a crate beside the pot (Backpack.Pot.Crate.cs).
//  - what is in the pot floats in it (Backpack.Pot.Float.cs), or shows above it in the backpack's slots; gripped there, it comes out again (the flat menu's own
//    remove button) into your hand; let go, it flies to the crate.
//  - a card by the pot: the meal and its stars as the flat menu shows them (only for a recipe you know), and the coal.
//  - a spoon stands in the pot: gripped and stirred round, a ring fills; full, the cook starts as the flat menu's
//    button starts it.
//  - the meal lies where the game puts it (EndFlowMealPosition): take it, or it flies into the bag by itself.
//  - a cook book stands on the other side (Backpack.Pot.Book.cs); it, or a "Cook again" button after a meal, fills the
//    pot for you (Backpack.Pot.Fill.cs).
// The way back: a button by the pot shows the flat menu for this visit; any error here does the same.
// What the game does was read from its code (docs/PICKUP_COOKING.md, section 2).
internal static partial class Backpack
{
	// the spoon in the pot: an item of the game (one plain spoon, although its name says spoons)
	private const int SpoonItem = 31201214;
	// CookingIngredientsContent.AddIngredientTask: with 5 in, a sixth gets the game's "too many" message
	private const int PotMost = 5;
	private const float CookWait = 12f;

	private sealed class PotLoad
	{
		public string Address;
		public AsyncOperationHandle<GameObject> Handle;
		public bool Done;
		public GameObject Prefab;
	}

	// an ingredient on its way into the pot
	private sealed class PotDrop
	{
		public Transform T;
		public Vector3 From, Velocity, Scale;
		public float At, Time;
		public int Id, Slot;
		public Item Item;
		public Hand H;
	}

	private sealed class PotSpot
	{
		public Transform T, Model;
		public int Id;
		// floating (Backpack.Pot.Float.cs), real metres from the soup's middle: where, how fast, how far round it reaches
		public Vector2 P, V;
		public float Y, Vy, Yaw, R, High = 0.05f, SunkAt, FromAt;
		public Quaternion Lies = Quaternion.identity, From = Quaternion.identity;
		// no model: its name
		public bool Named;
	}

	private static CookingMenu pot;
	private static CookingStall potStall;
	// the flat menu is shown for this visit (asked for, or after an error)
	private static bool potFlat;
	// our cooking menu is the game's top menu (ScreenPlace.ReadTop)
	private static bool potTop;
	private static Vector3 potScale = Vector3.one;
	private static readonly List<Canvas> potHidden = new List<Canvas>();
	private static float potHideAt;

	private static Transform potRoot, potRow, potRingT, potCard, potCardBody, potButton;
	private static MeshRenderer[] potRing;
	private static readonly List<PotSpot> potSpots = new List<PotSpot>();
	private static readonly List<PotDrop> potDrops = new List<PotDrop>();
	private static readonly Dictionary<string, PotLoad> potLoads = new Dictionary<string, PotLoad>();
	// what is in the pot (item ids, the game's list), and the slot each was taken from by hand
	private static readonly List<int> potIn = new List<int>();
	private static readonly List<(int Id, int Slot)> potCame = new List<(int, int)>();
	private static readonly Dictionary<int, int> potOut = new Dictionary<int, int>();
	private static HashSet<int> potAllowed;
	// the same in the menu's order
	private static readonly List<int> potOffer = new List<int>();
	private static string potCardKey;
	private static float potCardAt;
	private static readonly bool[] potButtonArmed = new bool[2];
	private static float potBackAt = -1f;

	// the spoon
	private static Transform spoon;
	private static bool spoonBuilt;
	private static float spoonLength;
	private static int spoonHand = -1;
	private static float spoonAngle, spoonSweep, spoonLast, spoonTick;
	private static bool spoonIn;
	private static Vector3 spoonAxis = Vector3.up;
	// how it lies in the hand (the hand's space, real metres), and where it was let go or taken: from there it glides
	private static Vector3 spoonAt, spoonFrom;
	private static Quaternion spoonTurn, spoonFromTurn;
	private static float spoonMoveAt = -1f;

	// a cook
	private static float cookAt = -1f, skipBackAt = -1f;
	// (a pop-up of the game came over the cook)
	private static bool cookLeft;
	// since when the pot is on top again after a pop-up of the game during a cook
	private static float cookBackAt = -1f;
	private static bool skipWas, skipSet, cookKnown;
	private static int cookMeal, cookHad;
	private static string cookName = "", cookPrefab;
	private static int cookStars;

	// the meal by the stove
	private static Transform meal;
	private static int mealId, mealSlot = -1;
	private static string mealPrefab;
	private static float mealAt = -1f;

	/// <summary>The pot is the menu now: the game's cooking menu is on top, open and not shown.</summary>
	public static bool PotActive => pot != null && !potFlat && potTop;

	/// <summary>That hand stirs.</summary>
	private static bool Stirs(Hand h) => spoonHand == (int)h;

	/// <summary>The cooking menu while it isn't shown (the pickup record), else null.</summary>
	internal static CookingMenu PotMenu => PotActive ? pot : null;

	private static bool Cooking => cookAt >= 0f;

	public static void PatchPot(Harmony h)
	{
		try
		{
			h.Patch(AccessTools.Method(typeof(CookingMenu), "OnPush"), postfix: new HarmonyMethod(typeof(Backpack), nameof(PotPushPost)));
			h.Patch(AccessTools.Method(typeof(CookingMenu), "OnPop"), postfix: new HarmonyMethod(typeof(Backpack), nameof(PotPopPost)));
			Plugin.L.LogInfo("Cooking: patches installed (CookingMenu.OnPush, OnPop)");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Cooking: the patches are not installed, the flat menu stays: " + ex.Message);
		}
	}

	private static void PotPushPost(CookingMenu __instance)
	{
		try
		{
			if (!Plugin.HandCooking.Value || !Active || Plugin.ViewMode.Value != "FirstPerson" || __instance == null)
			{
				return;
			}
			CookingStall s = __instance.cookingStall;
			if (Gone(s) || s.State != CookingStallState.PlayerCookingStation || s.IsTutorial || s.CookingDragAndDropSettings == null || PotTarget(s) == null)
			{
				Plugin.L.LogInfo("Cooking: the flat menu: " + (Gone(s) ? "no stove" : s.State != CookingStallState.PlayerCookingStation ? "state " + s.State : s.IsTutorial ? "the tutorial" : "no pot"));
				return;
			}
			PotClear();
			pot = __instance;
			potStall = s;
			potFlat = false;
			potTop = true;
			// (caught growing in: its full size)
			potScale = __instance.transform.localScale.x > 0.5f ? __instance.transform.localScale : Vector3.one;
			HidePot();
			var d = s.CookingDragAndDropSettings;
			Plugin.L.LogInfo("Cooking: at " + (s.ItemData != null ? NameOf(s.ItemData.ID) : s.name) + ": the pot is the menu, the flat one not shown (" + potHidden.Count + " canvas(es) off); pot at " + PotTarget(s).position.ToString("F2")
				+ ", radius " + d.inRadius.ToString("F2") + ", height " + d.inOffset.ToString("F2") + ", catch " + d.catchDistance.ToString("F2"));
		}
		catch (Exception ex)
		{
			PotFailed("opening", ex);
		}
	}

	private static void PotPopPost(CookingMenu __instance)
	{
		try
		{
			if (pot != null && __instance != null && __instance.Pointer == pot.Pointer)
			{
				Plugin.L.LogInfo("Cooking: the game's menu closed");
				PotEnd();
			}
		}
		catch (Exception ex)
		{
			Warn("cooking menu closed", ex);
		}
	}

	/// <summary>ScreenPlace.ReadTop: the game's top menu this frame; true: it is the one the pot stands for, not shown.</summary>
	public static bool PotTakes(Menu top)
	{
		potTop = pot != null && top != null && top.Pointer == pot.Pointer;
		return PotActive;
	}

	private static Transform PotTarget(CookingStall s)
	{
		var d = s.CookingDragAndDropSettings;
		return d == null ? null : !Gone(d.target) ? d.target : !Gone(d.surface) ? d.surface : null;
	}

	// ---- the flat menu, not shown

	private static void HidePot()
	{
		pot.transform.localScale = Vector3.zero;
		foreach (Canvas c in pot.GetComponentsInChildren<Canvas>(true))
		{
			if (c.enabled)
			{
				c.enabled = false;
				if (!potHidden.Exists(x => x.Pointer == c.Pointer))
				{
					potHidden.Add(c);
				}
			}
		}
	}

	private static void ShowPot()
	{
		if (!Gone(pot))
		{
			pot.transform.localScale = potScale;
		}
		foreach (Canvas c in potHidden)
		{
			if (!Gone(c))
			{
				c.enabled = true;
			}
		}
		potHidden.Clear();
	}

	private static void PotToFlat(string why)
	{
		if (pot == null || potFlat)
		{
			return;
		}
		potFlat = true;
		Plugin.L.LogInfo("Cooking: the flat menu for this visit: " + why);
		ShowPot();
		PotClear();
	}

	private static readonly HashSet<string> potBroken = new HashSet<string>();
	private static float potMadeAt, potSaidAt;
	private static int potFrames, potPlaced;

	// a part of the pot on its own: failing it is left out for this visit (its error once in the log), the rest goes on
	private static void PotPart(string name, Action run)
	{
		if (pot == null || potFlat || potBroken.Contains(name))
		{
			return;
		}
		try
		{
			run();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Cooking: the " + name + " failed: " + ex);
			try
			{
				if (name == "crate" && CrateSimpler())
				{
					return;
				}
				if (name == "floating")
				{
					FloatFail();
					return;
				}
				potBroken.Add(name);
				if (name == "crate")
				{
					CrateClear();
				}
				else if (name == "card")
				{
					Shown(potCard, false);
				}
				else if (name == "book")
				{
					BookClear();
				}
				else if (name == "fill")
				{
					fillIds.Clear();
				}
				else if (name == "again")
				{
					againIds = null;
					Shown(againButton, false);
				}
				else
				{
					// (without the spoon or the button nothing can be cooked by hand)
					PotToFlat("no " + name);
				}
			}
			catch (Exception ex2)
			{
				potBroken.Add(name);
				Warn("leaving out the " + name, ex2);
			}
		}
	}

	// where the parts are, once per visit, and whether a camera draws them
	private static void PotSays()
	{
		if (potSaidAt < 0f || Time.unscaledTime < potSaidAt)
		{
			return;
		}
		potSaidAt = -1f;
		Plugin.L.LogInfo("Cooking: shown: " + PartSays("spoon", spoon) + "; " + PartSays("card", potCard) + "; " + PartSays("button", potButton) + "; " + PartSays("crate", crateBoards) + "; " + PartSays("cook book", bookRoot) + "; " + PartSays("first ingredient", crateBodies.Count > 0 ? crateBodies[0].T : null) + "; you at " + VRRig.I.Head.position.ToString("F2") + ", scale " + VRRig.S.ToString("F2"));
	}

	private static string PartSays(string name, Transform t)
	{
		if (Gone(t))
		{
			return name + " none";
		}
		int all = 0, on = 0, seen = 0;
		foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
		{
			all++;
			on += r.enabled && r.gameObject.activeInHierarchy ? 1 : 0;
			seen += r.isVisible ? 1 : 0;
		}
		return name + " at " + t.position.ToString("F2") + " layer " + t.gameObject.layer + ", renderers " + all + ", on " + on + ", drawn " + seen;
	}

	private static void PotFailed(string what, Exception ex)
	{
		Plugin.L.LogWarning("Cooking: " + what + " failed, the flat menu instead: " + ex);
		// (a meal that can't be shown is in the bag all the same)
		Destroy(meal);
		meal = null;
		mealWait = -1f;
		try
		{
			PotToFlat("an error");
		}
		catch (Exception ex2)
		{
			potFlat = true;
			Warn("the flat cooking menu", ex2);
		}
	}

	private static void PotEnd()
	{
		// (a pooled menu must come back as it was)
		ShowPot();
		PotClear();
		pot = null;
		potStall = null;
		potFlat = potTop = false;
	}

	// everything of ours at the pot gone; the meal still flies into the bag by itself
	private static void PotClear()
	{
		SkipBack();
		foreach (PotDrop d in potDrops)
		{
			Destroy(d.T);
		}
		potDrops.Clear();
		potSpots.Clear();
		FloatReset();
		potForm = -2;
		soupKnown = floatBroken = false;
		potRing = null;
		potCardBody = null;
		Destroy(potRoot);
		Destroy(potCard);
		Destroy(spoon);
		potRoot = potRow = potRingT = potCard = potButton = spoon = null;
		spoonBuilt = false;
		spoonHand = -1;
		spoonSweep = 0f;
		potIn.Clear();
		potCame.Clear();
		potOut.Clear();
		potAllowed = null;
		potOffer.Clear();
		CrateClear();
		BookClear();
		FillReset();
		PicturesFree();
		potBroken.Clear();
		potCardKey = null;
		potBackAt = -1f;
		cookAt = -1f;
		WalkReset();
		MealHome();
	}

	private static void Destroy(Transform t)
	{
		if (!Gone(t))
		{
			Object.Destroy(t.gameObject);
		}
	}

	// once nothing drawn from them is left (a meal on its way, an ingredient still in a hand)
	private static void FreeLoads()
	{
		if (potLoads.Count == 0 || held[0] != null || held[1] != null || flying.Count > 0)
		{
			return;
		}
		foreach (PotLoad l in potLoads.Values)
		{
			try
			{
				MdlAddressables.Release(l.Handle);
			}
			catch
			{
			}
		}
		potLoads.Clear();
	}

	// a prefab by its address; ready: it is there, or it never will be (null)
	private static GameObject PotPrefab(string address, out bool ready)
	{
		ready = true;
		if (string.IsNullOrEmpty(address))
		{
			return null;
		}
		if (!potLoads.TryGetValue(address, out PotLoad l))
		{
			potLoads[address] = l = new PotLoad { Address = address, Handle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)address) };
		}
		if (!l.Done)
		{
			if (!l.Handle.IsDone)
			{
				ready = false;
				return null;
			}
			l.Done = true;
			l.Prefab = l.Handle.Status == AsyncOperationStatus.Succeeded ? l.Handle.Result : null;
		}
		return l.Prefab;
	}

	private static string PrefabOf(int id) => id == 0 ? null : ItemDatabase.Instance.GetItemData(Item.New(id))?.PrefabAddress;

	// ---- each frame

	/// <summary>Backpack.Tick, before the bag's own: the grips the pot takes are the pot's.</summary>
	private static void PotTick()
	{
		SkipTick();
		if (PotActive)
		{
			PotStands();
		}
		WalkTick();
		if (pot == null && meal == null)
		{
			FreeLoads();
			return;
		}
		try
		{
			if (pot != null && (Gone(pot) || Gone(potStall)))
			{
				Plugin.L.LogInfo("Cooking: the stove or its menu is gone");
				PotEnd();
			}
			MealTick();
			if (pot == null || potFlat)
			{
				return;
			}
			if (Cooking)
			{
				CookTick();
			}
			if (!PotActive)
			{
				// (a pop-up of the game over it: shown as ever, ours out of the way)
				Shown(potRoot, false);
				Shown(potCard, false);
				Shown(spoon, false);
				Shown(floatRoot, false);
				FloatRings(false);
				Shown(crateRoot, false);
				Shown(crateNote, false);
				CrateDrop();
				BookHide();
				spoonHand = -1;
				cookLeft |= Cooking;
				return;
			}
			pot.transform.localScale = Vector3.zero;
			if (Time.unscaledTime >= potHideAt)
			{
				potHideAt = Time.unscaledTime + 0.5f;
				HidePot();
			}
			if (!Plugin.HandCooking.Value)
			{
				PotToFlat("cooking with your hands was switched off");
				return;
			}
			if (Gone(potRoot))
			{
				MakePot();
				potMadeAt = Time.unscaledTime;
				potSaidAt = potMadeAt + 2.5f;
				potFrames = potPlaced = 0;
			}
			if (++potFrames > 30 && potPlaced == 0 && Time.unscaledTime - potMadeAt > 1f)
			{
				Plugin.L.LogWarning("Cooking: the pot's parts were never put in their place");
				PotToFlat("nothing was put in its place");
				return;
			}
			Shown(potRoot, true);
			Shown(potCard, !potBroken.Contains("card"));
			Shown(spoon, true);
			Shown(floatRoot, true);
			Shown(crateRoot, true);
			Shown(crateNote, true);
			DropsTick();
			ReadPot();
			if (SettingsMenu.Open)
			{
				spoonHand = -1;
				foreach (CrateHold g in crateHeld)
				{
					if (g != null)
					{
						// (stays in the hand to look at; let go while the settings are open it goes back)
						g.Paused = true;
					}
				}
				return;
			}
			BackTick();
			FarTick();
			if (!PotActive)
			{
				return;
			}
			PotPart("spoon", SpoonTick);
			if (potFlat)
			{
				return;
			}
			PotGrips();
			PotPart("crate", CrateTick);
			PotPart("button", ButtonTick);
			PotPart("book", BookTick);
			PotPart("fill", FillTick);
			PotPart("again", AgainTick);
			if (!potFlat)
			{
				PotSays();
			}
		}
		catch (Exception ex)
		{
			PotFailed("the pot", ex);
		}
	}

	private static void Shown(Transform t, bool on)
	{
		if (!Gone(t) && t.gameObject.activeSelf != on)
		{
			t.gameObject.SetActive(on);
		}
	}

	private static Vector3 PotCentre => PotTarget(potStall).position;

	private static void MakePot()
	{
		potRing = null;
		potCardBody = null;
		Destroy(potCard);
		potRoot = NewPart("VR_Pot", null);
		potRow = NewPart("Slots", potRoot);
		potRingT = NewPart("Ring", potRoot);
		potCard = NewPart("VR_PotCard", null);
		potButton = NewPart("FlatMenu", potRoot);
		UiLook.CardPart(potButton, "Frame", new Vector2(0.106f, 0.036f), new Vector3(0f, 0f, 0.002f), UiLook.Faded(UiLook.Frame, UiLook.CardOpacity), 4400);
		UiLook.CardPart(potButton, "Face", new Vector2(0.1f, 0.03f), new Vector3(0f, 0f, 0.001f), UiLook.Faded(UiLook.Face, UiLook.CardOpacity), 4401);
		TextMeshPro t = Text(potButton, "Flat menu", 0.12f, new Vector2(0.095f, 0.026f), Vector3.zero);
		t.color = UiLook.Ink;
		OnTop(t, 4403);
		potIn.Clear();
		potIn.Add(-1);
		potCardKey = null;
		potCardAt = 0f;
		potButtonArmed[0] = potButtonArmed[1] = false;
	}

	private static Transform NewPart(string name, Transform parent)
	{
		GameObject g = new GameObject(name);
		g.layer = UiPass.Layer;
		if (parent != null)
		{
			g.transform.SetParent(parent, false);
		}
		return g.transform;
	}

	// what the game says is in the pot; on a change the slots, the bag's counts and what may go in are read again
	private static void ReadPot()
	{
		var list = potStall.selectedIngredients;
		int n = list != null ? list.Count : 0;
		bool same = n == potIn.Count;
		for (int i = 0; same && i < n; i++)
		{
			same = list[i].ItemID == potIn[i];
		}
		if (!same)
		{
			potIn.Clear();
			for (int i = 0; i < n; i++)
			{
				potIn.Add(list[i].ItemID);
			}
			CountOut();
			potRebuild = true;
			Plugin.L.LogInfo("Cooking: in the pot: " + (n == 0 ? "nothing" : string.Join(", ", potIn.Select(NameOf))));
			potCardAt = 0f;
			CrateCount(true);
			markDirty = true;
			if (n == 0)
			{
				// (the game has taken what was cooked a moment later)
				BookCounts(1.1f);
			}
		}
		int form = PotForm();
		if (form != potForm)
		{
			potForm = form;
			foreach (PotSpot s in potSpots)
			{
				Destroy(s.T);
			}
			potSpots.Clear();
			FloatReset();
			potRebuild = true;
		}
		if (potRebuild && form >= 0)
		{
			potRebuild = false;
			if (form == 1)
			{
				PotPart("floating", FloatSync);
			}
			else
			{
				BuildSlots();
			}
		}
		if (form == 1)
		{
			PotPart("floating", FloatLoad);
		}
		foreach (PotSpot s in potSpots)
		{
			if (form == 0 && s.Id != 0 && s.Model == null)
			{
				GameObject prefab = PotPrefab(PrefabOf(s.Id), out bool ready);
				if (ready)
				{
					s.Model = prefab != null ? ItemModel(prefab, s.T, Plugin.BackpackItemSize.Value, "in the pot: " + s.Id) : null;
					if (s.Model == null)
					{
						TextMeshPro t = Text(s.T, NameOf(s.Id), 0.06f, new Vector2(0.07f, 0.03f), Vector3.zero);
						t.enableWordWrapping = true;
						s.Model = t.transform;
					}
					ToPanelLayer(s.T);
				}
			}
		}
		float now = Time.unscaledTime;
		if (now >= potCardAt)
		{
			potCardAt = now + 0.25f;
			PotPart("card", PotCard);
		}
	}

	private static void BuildSlots()
	{
		foreach (PotSpot s in potSpots)
		{
			Destroy(s.T);
		}
		potSpots.Clear();
		float size = Plugin.BackpackItemSize.Value;
		for (int i = 0; i < PotMost; i++)
		{
			var s = new PotSpot { T = NewPart("Slot " + i, potRow), Id = i < potIn.Count ? potIn[i] : 0 };
			s.T.localPosition = new Vector3((i - (PotMost - 1) * 0.5f) * size * Spacing, 0f, 0f);
			Quad(s.T, "Ring", new Vector2(size * 1.2f, size * 1.2f), new Color(1f, 1f, 1f, s.Id != 0 ? 0.12f : 0.18f), Vector3.forward * size * 0.4f);
			potSpots.Add(s);
		}
		ToPanelLayer(potRow);
	}

	// the bag still counts what is in the pot (the game takes it when it cooks): how many of each slot that is
	private static void CountOut()
	{
		potOut.Clear();
		var came = new List<(int Id, int Slot)>(potCame);
		potCame.Clear();
		foreach (int id in potIn)
		{
			int k = came.FindIndex(c => c.Id == id && Peek(c.Slot).Id == id);
			int slot = k >= 0 ? came[k].Slot : SlotWith(id);
			if (k >= 0)
			{
				came.RemoveAt(k);
			}
			if (slot >= 0)
			{
				potCame.Add((id, slot));
				potOut.TryGetValue(slot, out int n);
				potOut[slot] = n + 1;
			}
		}
	}

	private static int PotOut(int slot) => pot != null && !potFlat && potOut.TryGetValue(slot, out int n) ? n + Dropping(slot) : Dropping(slot);

	private static int Dropping(int slot) => potDrops.Count == 0 ? 0 : potDrops.Count(d => d.Slot == slot);

	// a slot with some of that item left (what is in the hands and the pot aside), -1: none
	private static int SlotWith(int id)
	{
		ContainerInventory inv = BackpackContent.LocalPlayerBackpack;
		int size = inv != null ? inv.Size : 0;
		for (int i = 0; i < size; i++)
		{
			SlotPeek p = Peek(i);
			if (p.Id == id && p.Amount - HeldFrom(i) > 0)
			{
				return i;
			}
		}
		return -1;
	}

	private static int CountInBag(int id)
	{
		ContainerInventory inv = BackpackContent.LocalPlayerBackpack;
		int n = 0, size = inv != null ? inv.Size : 0;
		for (int i = 0; i < size; i++)
		{
			SlotPeek p = Peek(i);
			n += p.Id == id ? p.Amount : 0;
		}
		return n;
	}

	// ---- what may go in

	// null: it may; else why not
	private static string PotRefuses(int slot, int id)
	{
		if (!Allowed(id))
		{
			return "Can't be cooked here";
		}
		if (potIn.Count + potDrops.Count >= PotMost)
		{
			return Localized("cooking.cooking_ingredient_number_exeeded_title");
		}
		var s = SlotAt(slot);
		if (s == null || s.Amount <= 0 || s.Item.ItemID != id)
		{
			return "Not in the backpack any more";
		}
		if (!RightKitchen(s))
		{
			return "Only this kitchen's own food here";
		}
		var menu = pot._mcIngredientsContent;
		int have = potStall.GetItemAmount(s.Item, menu.IngredientState) - potIn.Count(x => x == id) - potDrops.Count(x => x.Id == id);
		return have > 0 ? null : "None of it left for this stove";
	}

	// a stove that cooks only for its own place (Remy's realm kitchen) takes only food marked as taken there: the menu
	// asks for its ingredients with that mark
	private static bool RightKitchen(ContainerInventory.Types.Slot s)
	{
		ItemState asks = pot._mcIngredientsContent.IngredientState;
		if (asks == null || asks.StateCase != ItemState.StateOneofCase.SceneRestriction)
		{
			return true;
		}
		ItemState has = s?.State;
		return has != null && has.StateCase == ItemState.StateOneofCase.SceneRestriction && has.SceneRestriction == asks.SceneRestriction;
	}

	// the flat menu's own list for this stove
	private static bool Allowed(int id)
	{
		if (potAllowed == null)
		{
			var menu = pot._mcIngredientsContent;
			var all = menu._allAllowedIngredients;
			if (all == null || all.Length == 0)
			{
				all = menu.AllIngredientsItem;
			}
			if (all == null || all.Length == 0)
			{
				return false;
			}
			potAllowed = new HashSet<int>();
			potOffer.Clear();
			foreach (ICookingIngredient x in all)
			{
				IItemData d = x?.TryCast<IItemData>();
				if (d != null && potAllowed.Add(d.ID))
				{
					potOffer.Add(d.ID);
				}
			}
			Plugin.L.LogInfo("Cooking: this stove takes " + potAllowed.Count + " kinds of item");
		}
		return potAllowed.Contains(id);
	}

	// ---- into the pot

	// let go there (v: the hand's speed, real metres): it goes in, straight down or thrown; time: until it is in
	private static bool PotCatches(Vector3 p, Vector3 v, out float time)
	{
		time = 0f;
		if (!PotActive || Cooking)
		{
			return false;
		}
		float s = VRRig.S;
		var d = potStall.CookingDragAndDropSettings;
		Vector3 c = PotCentre;
		float wide = d.inRadius + Plugin.PotZone.Value * s, top = c.y + d.inOffset;
		if (Flat(p - c) < wide && p.y > c.y - 0.15f * s && p.y < c.y + 0.6f * s && v.magnitude < 1.5f)
		{
			time = Mathf.Clamp(Mathf.Sqrt(2f * Mathf.Max(0f, p.y - top) / 9.81f), 0.08f, 0.4f);
			return true;
		}
		// thrown: where it comes down
		Vector3 w = v * s;
		for (float t = 0.02f; t < 1.5f; t += 0.02f)
		{
			Vector3 at = p + w * t + Vector3.down * (0.5f * 9.81f * t * t);
			if (w.y - 9.81f * t < 0f && at.y <= top)
			{
				time = t;
				return Flat(at - c) < wide;
			}
		}
		return false;
	}

	private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

	// LetGo: null: not into the pot; else what happened
	private static string PotLetGo(Hand h, Held hd, Vector3 v)
	{
		if (!PotActive)
		{
			return null;
		}
		if (Gone(hd.T))
		{
			return null;
		}
		if (!PotCatches(hd.T.position, v, out float time))
		{
			// at the stove nothing is thrown on the ground: a throw beside the pot comes back
			if (v.magnitude > Plugin.BackpackThrowSpeed.Value)
			{
				FlyBack(h);
				return "beside the pot, back to its slot";
			}
			return null;
		}
		string why = PotRefuses(hd.Slot, hd.Id);
		if (why != null)
		{
			PotNo(h, why);
			FlyBack(h, true);
			return "the pot refuses it: " + why;
		}
		GameObject g = new GameObject("VR_PotDrop");
		g.layer = UiPass.Layer;
		var d = new PotDrop { T = g.transform, From = hd.T.position, Velocity = v * VRRig.S, At = Time.unscaledTime, Time = time, Id = hd.Id, Slot = hd.Slot, Item = SlotAt(hd.Slot).Item, H = h };
		d.T.SetPositionAndRotation(hd.T.position, hd.T.rotation);
		d.T.localScale = hd.T.localScale;
		if (!Gone(hd.Model))
		{
			Transform copy = Object.Instantiate(hd.Model.gameObject).transform;
			copy.SetParent(d.T, false);
			copy.localPosition = hd.Model.localPosition;
			copy.localRotation = hd.Model.localRotation;
			copy.localScale = hd.Model.localScale;
		}
		potDrops.Add(d);
		int more = hd.Amount - 1;
		if (more > 0)
		{
			hd.Amount = more;
			SetCount(hd.Count, more);
			FlyBack(h);
		}
		else
		{
			Release(h);
		}
		return "into the pot" + (more > 0 ? ", " + more + " back to the slot" : "");
	}

	private static void DropsTick()
	{
		for (int i = potDrops.Count - 1; i >= 0; i--)
		{
			PotDrop d = potDrops[i];
			float t = Time.unscaledTime - d.At, f = Mathf.Clamp01(t / d.Time);
			if (!Gone(d.T))
			{
				// its own flight, drawn onto the pot's middle by the time it lands
				Vector3 end = d.From + d.Velocity * d.Time + Vector3.down * (0.5f * 9.81f * d.Time * d.Time);
				d.T.position = d.From + d.Velocity * t + Vector3.down * (0.5f * 9.81f * t * t) + ((Floats ? FloatLand(end) : PotCentre) - end) * (f * f);
				if (Floats)
				{
					// (as large as it floats by the time it is in)
					if (d.Scale == Vector3.zero)
					{
						d.Scale = d.T.localScale;
					}
					float size = (d.Slot >= 0 ? Plugin.BackpackItemSize.Value : crateItemSize) * d.Scale.x;
					d.T.localScale = d.Scale * Mathf.Lerp(1f, floatSize * VRRig.S / Mathf.Max(1e-4f, size), f);
				}
			}
			if (f < 1f)
			{
				continue;
			}
			potDrops.RemoveAt(i);
			if (Floats && !Gone(d.T))
			{
				floatFell.Add((d.Id, d.T.position, d.T.rotation));
			}
			Destroy(d.T);
			AddNow(d);
		}
	}

	private static void AddNow(PotDrop d)
	{
		int before = potStall.selectedIngredients.Count;
		potStall.AddIngredientImmediately(d.Item);
		bool went = potStall.selectedIngredients.Count > before;
		Plugin.L.LogInfo("Cooking: add " + NameOf(d.Id) + (d.Slot >= 0 ? " from slot " + d.Slot : " from the crate") + ": " + (went ? "in, " + (before + 1) + " now" : "the game didn't take it"));
		if (!went)
		{
			CrateCount();
			PotNo(d.H, "Not taken by the pot");
			return;
		}
		if (d.Slot >= 0)
		{
			potCame.Add((d.Id, d.Slot));
		}
		Controls.Haptic(d.H, 0.4f, 0.05f);
		try
		{
			// the splash of the game's own drop
			var s = potStall.CookingDragAndDropSettings;
			if (s.sfxIngredientHitPot != null && s.cookingPotAudioEmitter != null)
			{
				s.sfxIngredientHitPot.Post(s.cookingPotAudioEmitter);
			}
			s.Success(null);
		}
		catch (Exception ex)
		{
			Warn("the pot's splash", ex);
		}
	}

	private static void PotNo(Hand h, string why)
	{
		Plugin.L.LogInfo("Cooking: refused: " + why);
		No(h, why);
		noAway = true;
	}

	/// <summary>Backpack.Grab.cs: something from the ground let go over the pot: it isn't in the bag, so not in the pot.</summary>
	private static bool PotRefusesGrab(Hand h, Vector3 at)
	{
		if (!PotCatches(at, Vector3.zero, out _))
		{
			return false;
		}
		PotNo(h, "Put it in the backpack first");
		return true;
	}

	// ---- out of the pot

	private static bool PotFree(Hand h) => held[(int)h] == null && !GrabHas(h) && !(state == State.InHand && holder == h) && !HeldItem.HandHoldsTool(h);

	// what that hand's grip would take at the stove: 0 nothing, 1 an ingredient, 2 the spoon, 3 the meal, 4 something in the crate
	private static int PotAt(Hand h, out PotSpot spot)
	{
		spot = null;
		if (!PotFree(h))
		{
			return 0;
		}
		Vector3 p = HandT(h).position;
		float s = VRRig.S;
		if (!Gone(meal) && meal.gameObject.activeSelf && (meal.position - p).magnitude < 0.18f * s)
		{
			return 3;
		}
		if (!PotActive || Cooking)
		{
			return 0;
		}
		float best = Plugin.BackpackItemSize.Value * s;
		if (Floats)
		{
			spot = FloatAt(p, out best);
			if (spot != null && !Gone(spoon) && SpoonFrom(p) < Mathf.Min(best, 0.08f * s))
			{
				// (the spoon's handle is nearer)
				spot = null;
			}
		}
		foreach (PotSpot x in potSpots)
		{
			if (Floats)
			{
				break;
			}
			float d = x.Id != 0 && !Gone(x.T) ? (x.T.position - p).magnitude : float.MaxValue;
			if (d < best)
			{
				best = d;
				spot = x;
			}
		}
		if (spot != null)
		{
			return 1;
		}
		if (!Gone(spoon) && SpoonFrom(p) < 0.08f * s)
		{
			return 2;
		}
		return CrateAt(h) != null ? 4 : 0;
	}

	// how far from the part of the spoon that is taken (above its bowl)
	private static float SpoonFrom(Vector3 p)
	{
		float s = VRRig.S, along = Mathf.Clamp(Vector3.Dot(p - spoon.position, spoonAxis), spoonLength * 0.35f * s, spoonLength * s);
		return (spoon.position + spoonAxis * along - p).magnitude;
	}

	/// <summary>That hand is at something of the stove's, or stirs: its grip is the pot's.</summary>
	private static bool PotHas(Hand h) => (pot != null || meal != null) && (spoonHand == (int)h || PotAt(h, out _) != 0);

	private static void PotGrips()
	{
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			if (!Controls.Pressed(h, Btn.Grip))
			{
				continue;
			}
			int what = PotAt(h, out PotSpot spot);
			if (what == 1)
			{
				TakeOutOfPot(h, spot);
			}
			else if (what == 4)
			{
				PotPart("crate", () =>
				{
					CrateBody c = CrateAt(h);
					CrateTake(h, c.Of, c, null, "crate");
				});
			}
			else if (what == 2 && spoonHand < 0)
			{
				TakeSpoon(h);
				Controls.Haptic(h, 0.3f, 0.03f);
				Plugin.L.LogInfo("Cooking: the spoon taken by the " + (h == Hand.Main ? "main" : "off") + " hand");
			}
		}
	}

	// the flat menu's own button for one in the pot; true: it is out
	private static bool TakeOut(int id)
	{
		SelectedIngredientItem button = null;
		foreach (SelectedIngredientItem x in pot._mcCookingStation._selectedIngredientsContent.GetComponentsInChildren<SelectedIngredientItem>(true))
		{
			if (x != null && x.Item.ItemID == id)
			{
				button = x;
				break;
			}
		}
		int before = potStall.selectedIngredients.Count;
		button?.OnRemoveClickHandler();
		bool out1 = potStall.selectedIngredients.Count < before;
		Plugin.L.LogInfo("Cooking: take " + NameOf(id) + " out: " + (button == null ? "the flat menu has no button for it" : out1 ? "out" : "the game kept it"));
		return out1;
	}

	private static void TakeOutOfPot(Hand h, PotSpot spot)
	{
		if (!TakeOut(spot.Id))
		{
			PotNo(h, "Can't be taken out");
			return;
		}
		int k = potCame.FindIndex(c => c.Id == spot.Id);
		int slot = k >= 0 ? potCame[k].Slot : SlotWith(spot.Id);
		if (k >= 0)
		{
			potCame.RemoveAt(k);
		}
		// (its place is the crate; without one there, the bag)
		CrateItem home = crate.Find(c => c.Id == spot.Id);
		if (home != null && CrateReady)
		{
			CrateTake(h, home, null, spot.T, "pot");
		}
		else if (slot >= 0)
		{
			Transform look = spot.Model;
			if (Floats)
			{
				GameObject prefab = PotPrefab(PrefabOf(spot.Id), out _);
				look = prefab != null ? ItemModel(prefab, spot.T, Plugin.BackpackItemSize.Value, "out of the pot: " + spot.Id) : look;
			}
			HoldFromStove(h, slot, spot.Id, look);
		}
		if (Floats)
		{
			// (this very one, not another of its kind)
			potSpots.Remove(spot);
			Destroy(spot.T);
		}
		Controls.Haptic(h, 0.3f, 0.03f);
	}

	// one of the bag's item in that hand, as if taken from its slot
	private static void HoldFromStove(Hand h, int slot, int id, Transform look)
	{
		var hd = new Held { Slot = slot, Id = id, Amount = 1, At = Time.unscaledTime };
		GameObject g = new GameObject("VR_BackpackHeld");
		g.layer = UiPass.Layer;
		hd.T = g.transform;
		if (!Gone(look))
		{
			hd.Model = Object.Instantiate(look.gameObject).transform;
			hd.Model.SetParent(hd.T, false);
			hd.Model.localPosition = look.localPosition;
			hd.Model.localRotation = look.localRotation;
			hd.Model.localScale = look.localScale;
		}
		hd.T.position = HandT(h).position;
		hd.Count = CountBadge(hd.T, Plugin.BackpackItemSize.Value);
		hd.Shown = -1;
		ToPanelLayer(hd.T);
		held[(int)h] = hd;
		mouthArmed[(int)h] = !Gestures.AtMouth(h);
	}

	// ---- the card: the meal, its stars, the coal

	private static void PotCard()
	{
		CookingStation ui = pot._mcCookingStation;
		// (named only when you know the recipe, as in the flat menu)
		RecipeItemData r = potIn.Count > 0 ? potStall.GetChosenRecipeFromIngredients() : null;
		MealItemData m = KnowsRecipe(r) ? r.ResultItemData : null;
		string name = Cooking ? "Cooking..." : potIn.Count == 0 ? "The pot is empty" : m != null ? Localized(m.DisplayName) : "Unknown dish";
		int stars = m != null && !Cooking ? m.StarRating : 0;
		CookingData c = CookingData.Instance;
		bool coal = !Gone(ui._coalCost) && ui._coalCost.activeSelf;
		int cost = coal ? c.CombustileAmount : 0, have = coal ? CoalHeld() : 0;
		Texture icon = null;
		Rect uv = new Rect(0f, 0f, 1f, 1f);
		var raw = coal && !Gone(ui._cookButtonIcon) ? ui._cookButtonIcon.RawImage : null;
		if (!Gone(raw) && raw.texture != null)
		{
			icon = raw.texture;
			uv = raw.uvRect;
		}
		string mark = MarkSays();
		string key = name + "|" + mark + "|" + stars + "|" + cost + "|" + have + "|" + (icon != null) + "|" + UiLook.CardOpacity + "|" + (starIcon != null);
		if (key == potCardKey)
		{
			return;
		}
		potCardKey = key;
		Destroy(potCardBody);
		Transform body = potCardBody = NewPart("Body", potCard);
		float inner = UiLook.CardWidth - 2f * UiLook.CardPad;
		float faceTop = UiLook.Band(body, "MEAL");
		float y = UiLook.Block(body, name, 0.085f, UiLook.Ink, true, inner, faceTop - UiLook.CardPad);
		y = UiLook.Line(body, y);
		if (stars > 0)
		{
			var row = new List<(Texture tex, Rect uv, string text, Color color)>();
			if (starIcon != null)
			{
				for (int i = 0; i < stars; i++)
				{
					row.Add((starIcon, starUv, null, UiLook.StarInk));
				}
			}
			else
			{
				row.Add((null, default, stars + (stars == 1 ? " star" : " stars"), UiLook.StarInk));
			}
			y = ValuesRow(row, y, body);
		}
		if (cost > 0)
		{
			string coalName = icon != null ? "" : " " + NameOf(c.CombustibleItemID);
			y = ValuesRow(new List<(Texture tex, Rect uv, string text, Color color)> { (icon, uv, cost + coalName + " of " + have, have >= cost ? UiLook.Ink : UiLook.Notify) }, y, body);
		}
		if (mark != "")
		{
			y = UiLook.Block(body, mark, 0.055f, UiLook.GoldLight, false, inner, y - 0.003f);
		}
		y = UiLook.Block(body, potIn.Count == 0 ? "Drop ingredients from the crate or your backpack into the pot" : "Stir with the spoon to cook", 0.055f, UiLook.DescInk, false, inner, y - 0.003f);
		UiLook.Finish(body, faceTop, y);
	}

	private static int CoalHeld() => (int)BackpackContent.PlayerProfile.GetItemAmount(Item.New(CookingData.Instance.CombustibleItemID), null, true, false);

	// ---- the way out, and the way back

	private static void ButtonTick()
	{
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			Vector3 at = potButton.InverseTransformPoint(Tip(h));
			bool on = Mathf.Abs(at.x) < 0.05f && Mathf.Abs(at.y) < 0.018f && Mathf.Abs(at.z) < 0.015f;
			if (on && potButtonArmed[(int)h] && spoonHand != (int)h)
			{
				Controls.Haptic(h, 0.3f, 0.03f);
				PotToFlat("its button by the pot");
				return;
			}
			potButtonArmed[(int)h] = !on;
		}
	}

	// B is the game's back button here as ever (GameControls). Its menu takes it with its canvases off, as far as its code
	// shows; if nothing has happened half a second later, its own exit is called
	private static void BackTick()
	{
		if (Controls.Pressed(Hand.Main, Btn.Secondary) && !Cooking)
		{
			potBackAt = potIn.Count == 0 ? Time.unscaledTime + 0.5f : -1f;
		}
		if (potBackAt > 0f && Time.unscaledTime >= potBackAt)
		{
			potBackAt = -1f;
			Plugin.L.LogInfo("Cooking: still open after the back button: the menu's own exit");
			pot.OnExitClickHandler();
		}
	}

	// ---- just before drawing

	private static void PotPlace()
	{
		if (pot == null || potFlat || !PotActive || Gone(potRoot))
		{
			if (!Gone(noLabel) && noLabel.gameObject.activeSelf && state == State.Away)
			{
				// (why the cook ended)
				NoTick();
			}
			return;
		}
		try
		{
			float s = VRRig.S;
			Vector3 c = PotCentre, head = VRRig.I.Head.position;
			Vector3 away = Vector3.ProjectOnPlane(c - head, Vector3.up);
			potRoot.SetPositionAndRotation(c, Quaternion.LookRotation(away.sqrMagnitude > 1e-4f ? away : VRRig.I.Head.forward, Vector3.up));
			potRoot.localScale = Vector3.one * s;
			potRow.localPosition = Vector3.up * Plugin.PotSlotsUp.Value;
			potRingT.localPosition = Vector3.up * 0.1f;
			potButton.localPosition = new Vector3(Mathf.Abs(Plugin.PotCardSide.Value), Plugin.PotCardUp.Value, 0f);
			PotPart("card", () =>
			{
				Vector3 at = potRoot.TransformPoint(new Vector3(-Plugin.PotCardSide.Value, Plugin.PotCardUp.Value, 0f));
				potCard.SetPositionAndRotation(at, UiLook.FacingYou(at, head, VRRig.I.Head.forward, CardTilt));
				potCard.localScale = Vector3.one * (s * 1.3f);
			});
			potPlaced++;
			PotPart("spoon", SpoonPlace);
			PotPart("floating", FloatFrame);
			PotPart("crate", CratePlace);
			PotPart("book", BookPlace);
			PotPart("again", AgainPlace);
			NoTick();
		}
		catch (Exception ex)
		{
			PotFailed("placing it", ex);
		}
	}
}
