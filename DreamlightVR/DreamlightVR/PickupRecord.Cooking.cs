using System;
using System.Collections.Generic;
using System.Text;
using Definitions.Activities;
using Definitions.Items;
using Mdl.Avatar;
using Mdl.Buildings;
using Mdl.Ui;
using Meta;
using Rewired;
using UnityEngine;

namespace DreamlightVR;

// The pickup record's cooking: what each station is made of, what its interaction does to the player, what may go in
// the pot, and the order of a cook.
internal static partial class PickupRecord
{
	private static readonly HashSet<string> stationsDone = new HashSet<string>();

	private static CookingMenu cookMenu;
	private static CookingStall cookStall;
	private static bool cookOpen, cookListed;
	private static float cookOpenAt, cookClosedAt = -1f;
	private static string cookState = "", poseState = "", potState = "", potAnswer = "";
	private static float potAskAt;

	private static float cookStartedAt = -1000f;
	private static CookingStall resultStall;
	private static readonly HashSet<int> resultKnown = new HashSet<int>();

	// ---- a station, once

	private static IEnumerator<bool> WriteStation(CookingStall s)
	{
		if (s == null || s.WasCollected)
		{
			yield break;
		}
		Transform root = s.GridObjectScript != null ? s.GridObjectScript.transform : s.transform;
		int item = s.ItemData != null ? s.ItemData.ID : 0;
		var sb = new StringBuilder();
		Try("station fields", () =>
		{
			sb.AppendLine("  path " + PathOf(s.transform) + " at " + V(s.transform.position) + ", root " + root.name + ", grid " + GridOf(s.GridObjectScript));
			sb.AppendLine("  State " + s.State + ", IsTutorial " + s.IsTutorial + ", StartCookingClosesMenu " + s.StartCookingClosesMenu + ", NeedEmployee " + s.NeedEmployee + ", IsBusy " + Get(() => s.IsBusy));
			sb.AppendLine("  " + Interaction(item));
			sb.AppendLine("  menu " + Get(() => s.MenuToOpen?.AssetGUID) + ", ControlMaps " + Get(() => s.ControlMaps == null ? "none" : string.Join(", ", MapNames(s.ControlMaps))) + ", result pop-up " + Get(() => s.EndFlowResultPopup?.AssetGUID));
			Spot(sb, "_cookingPot", s._cookingPot, root);
			Spot(sb, "EndFlowMealPosition", s.EndFlowMealPosition, root);
			Spot(sb, "EndFlowEmployeePosition", s.EndFlowEmployeePosition, root);
			Spot(sb, "EndFlowInitialCameraPosition", s.EndFlowInitialCameraPosition, root);
			Spot(sb, "EndFlowFinalCameraPosition", s.EndFlowFinalCameraPosition, root);
			Spot(sb, "EndFlowLargeInitialCameraPosition", s.EndFlowLargeInitialCameraPosition, root);
			Spot(sb, "EndFlowLargeFinalCameraPosition", s.EndFlowLargeFinalCameraPosition, root);
			Spot(sb, "CameraPosition", s._cameraPosition, root);
			Spot(sb, "EmployeePosition", s._employeePosition, root);
			Objects(sb, "EndFlowToDisable", s.EndFlowToDisable);
			Objects(sb, "ToEnableWhenInteracting", s.ToEnableWhenInteracting);
			Objects(sb, "ToDisableWhenInteracting", s.ToDisableWhenInteracting);
		});
		yield return false;
		Try("station drag and drop", () =>
		{
			CookingDragAndDrop(sb, s, root);
		});
		Block("STATION", Name(item), sb);
		yield return false;
		if (stationsDone.Add(item + ":" + root.name))
		{
			var tree = new StringBuilder();
			IEnumerator<bool> walk = Walk(tree, root, 1500);
			while (walk.MoveNext())
			{
				yield return false;
			}
			Block("STATIONTREE", Name(item) + " (" + root.name + ")", tree);
			Plugin.L.LogInfo("Pickup record: cooking station " + Name(item) + " written");
		}
	}

	private static void CookingDragAndDrop(StringBuilder sb, CookingStall s, Transform root)
	{
		var d = s.CookingDragAndDropSettings;
		if (d == null)
		{
			sb.AppendLine("  CookingDragAndDropSettings: none");
			return;
		}
		sb.AppendLine("  CookingDragAndDropSettings on " + PathOf(d.transform, 4) + ": force " + d.force + ", magnet " + d.magnet.ToString("F3") + ", positionMultiplier " + d.positionMultiplier.ToString("F3") + ", cameraDistance " + d.cameraDistance
			+ ", catchDistance " + d.catchDistance + ", catchLerp " + d.catchLerp + ", inRadius " + d.inRadius + ", inOffset " + d.inOffset);
		Spot(sb, "  surface", d.surface, root);
		Spot(sb, "  target", d.target, root);
		Spot(sb, "  audio emitter", d.cookingPotAudioEmitter != null ? d.cookingPotAudioEmitter.transform : null, root);
		sb.AppendLine("    smoke " + Get(() => d.smokeVFX?.name) + ", splash " + Get(() => d.splashVFX?.name) + ", pot smoke " + Get(() => d.potSmokeVFX?.name) + ", hit sound " + Get(() => d.sfxIngredientHitPot?.Name) + ", start sound " + Get(() => s._sfxStartCooking?.Name));
	}

	private static void Spot(StringBuilder sb, string name, Transform t, Transform root)
	{
		sb.AppendLine("  " + name + ": " + (t != null ? PathOf(t, 4) + ", from the root " + V(root.InverseTransformPoint(t.position)) + ", turned " + V((Quaternion.Inverse(root.rotation) * t.rotation).eulerAngles) : "none"));
	}

	private static void Objects(StringBuilder sb, string name, Il2CppSystem.Collections.Generic.List<GameObject> list)
	{
		var names = new List<string>();
		for (int i = 0; list != null && i < list.Count; i++)
		{
			names.Add(list[i] != null ? PathOf(list[i].transform, 3) : "none");
		}
		sb.AppendLine("  " + name + ": " + (names.Count > 0 ? string.Join(", ", names) : "none"));
	}

	// the item data's cooking-station flags
	private static string Interaction(int item)
	{
		return "item data " + Get(() => Data(item)?.Cast<Il2CppSystem.Object>().GetIl2CppType().Name) + ", CookingStationInteraction " + Get(() =>
		{
			CookingStationInteraction c = Data(item)?.TryCast<FurnitureItemData>()?.CookingStation;
			return c == null ? "none" : "RestrictMealsToCurrentScene " + c.RestrictMealsToCurrentScene + ", NoCombustibleSpent " + c.NoCombustibleSpent + ", StartWithIngredientsTab " + c.StartWithIngredientsTab;
		});
	}

	// ---- the menu

	private static void CookMenuTop(string before, string main)
	{
		if (main == "CookingMenu" && before != "CookingMenu")
		{
			// (null while a pop-up is over it: CookTick asks again)
			cookMenu = ScreenPlace.TopMenuRef?.TryCast<CookingMenu>();
			cookStall = null;
			cookOpen = true;
			cookListed = false;
			cookOpenAt = Time.unscaledTime;
			cookClosedAt = -1f;
			cookState = poseState = potState = "";
			Line("COOKMENU", "open");
		}
		else if (cookOpen && main != "CookingMenu")
		{
			cookOpen = false;
			cookClosedAt = Time.unscaledTime;
			Line("COOKMENU", "closed after " + (cookClosedAt - cookOpenAt).ToString("F1") + " s");
		}
	}

	// twice a second while it is open: what changed
	private static void CookTick()
	{
		if (!cookOpen)
		{
			if (cookClosedAt > 0f && Time.unscaledTime > cookClosedAt + 1.5f)
			{
				cookClosedAt = -1f;
				PoseLine("after the cooking menu", cookStall);
			}
			return;
		}
		if (cookMenu == null)
		{
			cookMenu = ScreenPlace.TopMenuRef?.TryCast<CookingMenu>();
		}
		if (cookMenu == null || cookMenu.WasCollected)
		{
			return;
		}
		cookStall ??= cookMenu.cookingStall;
		CookingStall s = cookStall;
		if (s == null || s.WasCollected)
		{
			return;
		}
		string pose = PoseText(s);
		if (pose != poseState)
		{
			poseState = pose;
			Line("POSE", "cooking menu open: " + pose + ", " + Where());
		}
		if (!cookListed && Time.unscaledTime > cookOpenAt + 1f)
		{
			cookListed = true;
			Try("cooking menu bag", () => BagSnapshot("the cooking menu is open", s));
			jobs.Add(("cooking menu lists", WriteCookLists(cookMenu, s)));
			if (stallsDone.Add(s.GetInstanceID()))
			{
				jobs.Add(("cooking stall", WriteStation(s)));
			}
			StartSurvey();
		}
		CookingStation ui = cookMenu._mcCookingStation;
		string inPot = "ingredients " + Get(() => Ingredients(s)) + "; SelectedRecipe " + Get(() => Name(s.SelectedRecipe.ItemID));
		// (the game goes through its recipes for these two: asked on a change, else every 2 s)
		if (inPot != potState || Time.unscaledTime >= potAskAt)
		{
			potState = inPot;
			potAskAt = Time.unscaledTime + 2f;
			potAnswer = "; recipe of the ingredients " + Get(() => Name(s.GetChosenRecipeFromIngredients()?.ID ?? 0)) + "; CanStartCooking " + Get(() => s.CanStartCooking);
		}
		string now = inPot + potAnswer + "; coal cost shown " + Get(() => ui._coalCost != null && ui._coalCost.activeInHierarchy) + " " + Get(() => Label(ui._cookButtonAmount)) + ", start button " + Get(() => Live(ui._btnStartCooking))
			+ ", coal held " + Get(Coal) + "; autofilling " + Get(() => ui.IsAutoFilling);
		if (now != cookState)
		{
			cookState = now;
			Line("COOK", now);
		}
	}

	private static object Coal()
	{
		CookingData c = CookingData.Instance;
		return BackpackContent.PlayerProfile.GetItemAmount(Item.New(c.CombustibleItemID), null, true, false) + " x " + Name(c.CombustibleItemID) + " (a cook takes " + c.CombustileAmount + ")";
	}

	private static string Ingredients(CookingStall s)
	{
		var names = new List<string>();
		var list = s.selectedIngredients;
		for (int i = 0; list != null && i < list.Count; i++)
		{
			names.Add(Name(list[i].ItemID));
		}
		return names.Count + " [" + string.Join(", ", names) + "]";
	}

	// what the station lets in: the menu's own lists, the pantry and the stall's answer for each
	private static IEnumerator<bool> WriteCookLists(CookingMenu m, CookingStall s)
	{
		var sb = new StringBuilder();
		CookingIngredientsContent c = m._mcIngredientsContent;
		ListInventory pantry = BackpackContent.PlayerProfile?.Pantry;
		sb.AppendLine("  station item " + Get(() => Name(s.ItemData?.ID ?? 0)) + ", " + Interaction(s.ItemData != null ? s.ItemData.ID : 0));
		sb.AppendLine("  featureOverride " + Get(() => s.featureOverride?.Cast<Il2CppSystem.Object>().GetIl2CppType().FullName));
		sb.AppendLine("  menu's ingredientState " + Get(() => c.ingredientState == null ? "null" : c.ingredientState.StateCase + " " + (c.ingredientState.StateCase == ItemState.StateOneofCase.SceneRestriction ? Name(c.ingredientState.SceneRestriction) : Clip(c.ingredientState.ToString(), 200)))
			+ ", _showBackpackItems " + Get(() => c._showBackpackItems) + ", StartWithIngredientsTab setting " + Get(() => CookingMenu.Settings.StartWithIngredientsTab) + ", SkipCookingResult setting " + Get(() => CookingMenu.Settings.SkipCookingResult));
		sb.AppendLine("  pantry: id " + Get(() => pantry.ID) + ", type " + Get(() => pantry.CompatibleItemType) + ", NumberOfItems " + Get(() => pantry.NumberOfItems) + ", kinds " + Get(() => pantry.Inventory.Count) + ", the menu's pantry is " + Get(() => c._pantry == null ? "null" : c._pantry.Pointer == pantry.Pointer ? "the same" : "another"));
		yield return false;
		var allowed = new HashSet<int>();
		var list = c._allAllowedIngredients;
		sb.AppendLine("  _allAllowedIngredients: " + (list != null ? list.Length.ToString() : "null"));
		for (int i = 0; list != null && i < list.Length; i++)
		{
			IItemData d = list[i]?.TryCast<IItemData>();
			if (d != null)
			{
				allowed.Add(d.ID);
			}
			yield return false;
		}
		list = c._allIngredientItems;
		sb.AppendLine("  _allIngredientItems: " + (list != null ? list.Length.ToString() : "null") + "; each: allowed, in the pantry, the stall's GetItemAmount with the menu's state / without");
		for (int i = 0; list != null && i < list.Length; i++)
		{
			IItemData d = list[i]?.TryCast<IItemData>();
			if (d != null)
			{
				int id = d.ID;
				bool known = allowed.Remove(id);
				sb.AppendLine("    " + Name(id) + ": " + (known ? "allowed" : "not allowed") + ", pantry " + Get(() => pantry.GetItemAmount(Item.New(id))) + ", stall " + Get(() => s.GetItemAmount(Item.New(id), c.ingredientState)) + " / " + Get(() => s.GetItemAmount(Item.New(id), null)));
			}
			yield return false;
		}
		foreach (int id in allowed)
		{
			sb.AppendLine("    " + Name(id) + ": allowed, not among the menu's items");
			yield return false;
		}
		Block("COOKLISTS", "what the station lets in", sb);
	}

	// ---- the player at a stall

	private static readonly Il2CppSystem.Collections.Generic.List<ControllerMap> maps = new Il2CppSystem.Collections.Generic.List<ControllerMap>();

	private static List<string> MapNames(IEnumerable<int> ids)
	{
		var names = new List<string>();
		foreach (int id in ids)
		{
			names.Add(id + " " + Get(() => ReInput.mapping.GetMapCategory(id)?.name));
		}
		return names;
	}

	private static string MapsOn()
	{
		if (GameControls.Player == null)
		{
			return "no player";
		}
		maps.Clear();
		GameControls.Player.controllers.maps.GetAllMaps(maps);
		var ids = new SortedSet<int>();
		for (int i = 0; i < maps.Count; i++)
		{
			if (maps[i] != null && maps[i].enabled)
			{
				ids.Add(maps[i].categoryId);
			}
		}
		return string.Join(", ", MapNames(ids));
	}

	// what holds still while you stand there
	private static string PoseText(Stall s)
	{
		PlayerAvatar p = Game.LocalPlayer;
		return "MovementEnabled " + Get(() => p.MovementEnabled) + ", nav agent on " + Get(() => p.Agent.enabled) + ", walking context " + Get(() => GameControls.ContextOn("PlayerMovement")) + ", maps on: " + Get(MapsOn)
			+ (s != null ? ", stall IsBusy " + Get(() => s.IsBusy) + ", employee " + Get(() => s.CurrentEmployee != null ? s.CurrentEmployee.name : "none") : "") + ", view " + Game.View;
	}

	private static string Where()
	{
		PlayerAvatar p = Game.LocalPlayer;
		Transform head = VRRig.I != null ? VRRig.I.Head : null;
		return "character at " + Get(() => V(p.transform.position) + " facing " + p.transform.eulerAngles.y.ToString("F0")) + ", head at " + (head != null ? V(head.position) + " facing " + head.eulerAngles.y.ToString("F0") : "?")
			+ ", game camera at " + V(Game.GameCamPos);
	}

	private static void PoseLine(string when, Stall s)
	{
		bool there = s != null && !s.WasCollected;
		Line("POSE", when + ": " + PoseText(there ? s : null) + ", " + Where() + (there ? ", stall at " + V(s.transform.position) + ", employee at " + Get(() => s.CurrentEmployee != null ? V(s.CurrentEmployee.transform.position) : "none") : ""));
	}

	// ---- a cook

	private static void IngredientsPost(CookingStall __instance, bool add)
	{
		if (!on || full || __instance == null)
		{
			return;
		}
		Try("CookingStall.OnIngredientsChanged", () => Line("INGREDIENT", (add ? "added" : "removed") + ": " + Ingredients(__instance)));
	}

	private static void CookStartedPost(CookingMenu __instance)
	{
		if (!on || full)
		{
			return;
		}
		Try("CookingMenu.OnCookingStarted", () =>
		{
			cookStartedAt = Time.unscaledTime;
			resultStall = __instance != null ? __instance.cookingStall : null;
			resultKnown.Clear();
			Line("COOKSTART", "SkipCookingResult " + Get(() => CookingMenu.Settings.SkipCookingResult) + ", " + (resultStall != null ? Ingredients(resultStall) + ", SelectedRecipe " + Name(resultStall.SelectedRecipe.ItemID) : "no stall"));
			foreach (Transform t in ResultObjects())
			{
				resultKnown.Add(t.GetInstanceID());
			}
			Plugin.L.LogInfo("Pickup record: a cook has started");
		});
	}

	private static void CookCancelledPost()
	{
		if (!on || full)
		{
			return;
		}
		Line("COOKCANCEL", (Time.unscaledTime - cookStartedAt).ToString("F2") + " s after the start");
		cookStartedAt = -1000f;
		resultStall = null;
	}

	// where the meal and its pop-up can turn up: under the station, at the top of its scene, in the game's UI (3 levels)
	private static List<Transform> ResultObjects()
	{
		var list = new List<Transform>();
		CookingStall s = resultStall;
		if (s == null || s.WasCollected)
		{
			return list;
		}
		foreach (Transform t in s.GetComponentsInChildren<Transform>(true))
		{
			list.Add(t);
		}
		foreach (GameObject g in s.gameObject.scene.GetRootGameObjects())
		{
			if (g != null)
			{
				list.Add(g.transform);
			}
		}
		BaseUiRoot ui = BaseUiRoot.Instance;
		if (ui != null)
		{
			Under(ui.transform, 3, list);
		}
		return list;
	}

	private static void Under(Transform t, int levels, List<Transform> list)
	{
		for (int i = 0; i < t.childCount; i++)
		{
			Transform c = t.GetChild(i);
			list.Add(c);
			if (levels > 1)
			{
				Under(c, levels - 1, list);
			}
		}
	}

	// for 20 s after the start, twice a second: the objects that are new
	private static void ResultTick()
	{
		if (resultStall == null || resultStall.WasCollected)
		{
			return;
		}
		float t = Time.unscaledTime - cookStartedAt;
		if (t > 20f)
		{
			resultStall = null;
			return;
		}
		Transform spot = resultStall.EndFlowMealPosition;
		int n = 0;
		foreach (Transform o in ResultObjects())
		{
			if (!resultKnown.Add(o.GetInstanceID()) || ++n > 40)
			{
				continue;
			}
			Line("COOKRESULT", t.ToString("F2") + " s: new " + PathOf(o, 5) + " at " + V(o.position) + (spot != null ? ", " + (o.position - spot.position).magnitude.ToString("F2") + " m from EndFlowMealPosition" : "") + ", components: " + Components(o.gameObject));
		}
	}
}
