using System;
using System.Collections.Generic;
using System.IO;
using Definitions.Items;
using HarmonyLib;
using Mdl.Ui;
using Meta;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace DreamlightVR;

/// <summary>
/// RECORDING BUILD ONLY (not for main): data for the native VR backpack and watch, written to
/// BepInEx\dreamlightvr_uidiag.txt.
///  - Once, at the first inventory open: every clothing item of the back (AccBack) and wrist (AccWrist) slots in
///    the game's item database, with its prefab address (are there backpack and watch models?).
///  - Every time the inventory opens: the backpack's size (unlocked / bought / extra slots) and each slot's item,
///    amount, type and prefab / icon address; then each distinct prefab is loaded and its renderers listed (does
///    the item have a 3D model, how big is it?), and released again.
///  - Every time the inventory opens: the renderers on your character (to find the equipped backpack's mesh).
/// Changes nothing in the game.
/// </summary>
internal static class UiDiag
{
	private static StreamWriter file;
	private static bool clothingDone;
	private static readonly List<(string addr, AsyncOperationHandle<GameObject> h)> loads = new List<(string, AsyncOperationHandle<GameObject>)>();
	private static readonly HashSet<string> loaded = new HashSet<string>();

	public static void ApplyPatches(Harmony harmony)
	{
		try
		{
			harmony.Patch(AccessTools.Method(typeof(InventoryMenu), "OnPush"), postfix: new HarmonyMethod(typeof(UiDiag), nameof(InventoryPushed)));
			Plugin.L.LogInfo("UI diag: on, writing " + FilePath());
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("UI diag: patch failed: " + ex.Message);
		}
	}

	private static string FilePath() => Path.Combine(BepInEx.Paths.BepInExRootPath, "dreamlightvr_uidiag.txt");

	private static void W(string line)
	{
		file ??= new StreamWriter(FilePath(), append: false) { AutoFlush = true };
		file.WriteLine(line);
	}

	private static void InventoryPushed()
	{
		W("==== inventory opened at " + DateTime.Now.ToString("HH:mm:ss"));
		Try("clothing", () =>
		{
			if (!clothingDone)
			{
				clothingDone = true;
				Clothing();
			}
		});
		Try("backpack", Backpack);
		Try("character", Character);
	}

	private static void Try(string what, Action a)
	{
		try
		{
			a();
		}
		catch (Exception ex)
		{
			W("!! " + what + ": " + ex);
		}
	}

	// back and wrist accessories in the item database
	private static void Clothing()
	{
		ItemDatabase db = ItemDatabase.Instance;
		int total = 0, shown = 0;
		var e = db.AllItemsData.GetEnumerator();
		var move = e.Cast<Il2CppSystem.Collections.IEnumerator>();
		while (move.MoveNext())
		{
			IItemData d = e.Current;
			total++;
			if (d == null)
			{
				continue;
			}
			Item item = d.Item;
			if (item.Type != ItemType.Clothing)
			{
				continue;
			}
			string sub = "";
			try
			{
				sub = item.GetSubTypeEnum()?.ToString() ?? "";
			}
			catch
			{
			}
			string name = d.Name ?? "";
			bool watchName = name.IndexOf("watch", StringComparison.OrdinalIgnoreCase) >= 0;
			if (sub == "AccBack" || sub == "AccWrist" || watchName)
			{
				shown++;
				ClothingItemData cd = null;
				try
				{
					cd = d.TryCast<ClothingItemData>();
				}
				catch
				{
				}
				string male = cd != null ? Safe(() => cd.MalePrefabAddress) : "?";
				W("clothing " + sub + " id=" + item.ItemID + " name=" + name + " shown=" + Safe(() => d.DisplayName) + " prefab=" + Safe(() => d.PrefabAddress)
					+ " malePrefab=" + male + " icon=" + Safe(() => d.IconAddress) + " maleIcon=" + (cd != null ? Safe(() => cd.MaleIconAddress) : "?"));
				// v2: load only bags / backpacks and wrist items, female and male prefabs
				bool bag = name.IndexOf("Backpack", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Bag", StringComparison.OrdinalIgnoreCase) >= 0;
				if (sub == "AccWrist" || (sub == "AccBack" && bag))
				{
					Load(d.PrefabAddress);
					if (cd != null)
					{
						Load(male);
					}
				}
			}
		}
		W("clothing: " + shown + " back / wrist items of " + total + " items");
	}

	private static void Backpack()
	{
		BackpackContent bc = UnityEngine.Object.FindObjectOfType<BackpackContent>(true);
		if (bc == null)
		{
			W("backpack: no BackpackContent");
			return;
		}
		ContainerInventory inv = BackpackContent.LocalPlayerBackpack;
		if (inv == null)
		{
			W("backpack: no inventory");
			return;
		}
		W("backpack: Size=" + inv.Size + " SizeWithoutExtras=" + inv.SizeWithoutExtras + " ExtraSize=" + inv.ExtraSize
			+ " Unlocked=" + Safe(() => bc.GetNbOfUnlockedSlots().ToString()) + " Items=" + inv.NumberOfItems);
		Try("companion", () => Companion(bc, inv));
		ItemDatabase db = ItemDatabase.Instance;
		for (int i = 0; i < inv.Size; i++)
		{
			ContainerInventory.Types.Slot s = inv.GetSlot(i);
			if (s == null || s.Amount <= 0)
			{
				W("slot " + i + ": empty" + (i >= inv.SizeWithoutExtras ? " [companion]" : ""));
				continue;
			}
			Item item = s.Item;
			IItemData d = null;
			try
			{
				d = db.GetItemData(item);
			}
			catch
			{
			}
			string sub = Safe(() => item.GetSubTypeEnum()?.ToString());
			W("slot " + i + (i >= inv.SizeWithoutExtras ? " [companion]" : "") + ": id=" + item.ItemID + " x" + s.Amount + " type=" + item.Type + "/" + sub
				+ " name=" + (d != null ? d.Name : "?") + " shown=" + (d != null ? Safe(() => d.DisplayName) : "?")
				+ " prefab=" + (d != null ? Safe(() => d.PrefabAddress) : "?") + " icon=" + (d != null ? Safe(() => d.IconAddress) : "?"));
			if (d != null)
			{
				Load(d.PrefabAddress);
			}
		}
	}

	// v3: the companion slots (the backpack's extra slots) and the pets that grant them
	private static void Companion(BackpackContent bc, ContainerInventory inv)
	{
		W("companion: firstSlot=" + inv.SizeWithoutExtras + " lastSlot=" + (inv.Size - 1) + " ExtraSize=" + inv.ExtraSize
			+ " FirstCompanionGrantedSlots=" + Safe(() => bc.GetFirstCompanionGrantedSlotsCount().ToString()));
		ProfilePlayer pp = BackpackContent.PlayerProfile;
		if (pp == null)
		{
			W("companion: no player profile");
			return;
		}
		ItemDatabase db = ItemDatabase.Instance;
		var assigned = pp.AssignedPetsItems;
		W("companion: assigned pet items=" + (assigned != null ? assigned.Count : -1) + " NumAssignedPets=" + Safe(() => pp.NumAssignedPets.ToString()));
		var pets = pp.Pets;
		int n = pets != null ? pets.Count : 0;
		for (int i = 0; i < n; i++)
		{
			Pet pet = pets[i];
			if (pet == null || !pet.IsAssigned)
			{
				continue;
			}
			IItemData d = null;
			try
			{
				d = db.GetItemData(pet.PetItem);
			}
			catch
			{
			}
			W("companion pet: id=" + pet.PetItemID + " name=" + (d != null ? d.Name : "?") + " custom=" + Safe(() => pet.CustomName)
				+ " granted=" + Safe(() => pet.GrantedInventorySlots.ToString()) + " maxBonus=" + Safe(() => pet.MaxInventorySlotsBonus.ToString())
				+ " avatarIcon=" + Safe(() => pet.AvatarIconAddress) + " icon=" + (d != null ? Safe(() => d.IconAddress) : "?")
				+ " prefab=" + (d != null ? Safe(() => d.PrefabAddress) : "?"));
		}
	}

	// the renderers on your character, to find what the equipped backpack is drawn with
	private static void Character()
	{
		Transform root = Game.PlayerRoot;
		if (root == null)
		{
			W("character: none");
			return;
		}
		foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
		{
			string mesh = "";
			SkinnedMeshRenderer smr = r.TryCast<SkinnedMeshRenderer>();
			if (smr != null)
			{
				mesh = smr.sharedMesh != null ? smr.sharedMesh.name + " bones=" + smr.bones.Length + " root=" + (smr.rootBone != null ? smr.rootBone.name : "-") : "-";
			}
			else
			{
				MeshFilter mf = r.GetComponent<MeshFilter>();
				mesh = mf != null && mf.sharedMesh != null ? mf.sharedMesh.name : "-";
			}
			W("renderer " + r.GetIl2CppType().Name + " on=" + r.enabled + "/" + r.gameObject.activeInHierarchy + " path=" + Util.Path(r.transform)
				+ " mesh=" + mesh + " size=" + r.bounds.size.ToString("F3"));
		}
	}

	private static void Load(string addr)
	{
		if (string.IsNullOrEmpty(addr) || addr == "?" || !loaded.Add(addr))
		{
			return;
		}
		try
		{
			loads.Add((addr, Mdl.Utils.MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)addr)));
		}
		catch (Exception ex)
		{
			W("load " + addr + ": " + ex.Message);
		}
	}

	/// <summary>Each frame: report the prefabs that finished loading, then release them.</summary>
	public static void Tick()
	{
		for (int i = loads.Count - 1; i >= 0; i--)
		{
			var (addr, h) = loads[i];
			try
			{
				if (!h.IsDone)
				{
					continue;
				}
				GameObject go = h.Status == AsyncOperationStatus.Succeeded ? h.Result : null;
				if (go == null)
				{
					W("prefab " + addr + ": failed (" + h.Status + ")");
				}
				else
				{
					var rs = go.GetComponentsInChildren<Renderer>(true);
					Bounds b = default;
					bool any = false;
					string names = "";
					foreach (Renderer r in rs)
					{
						MeshFilter mf = r.GetComponent<MeshFilter>();
						SkinnedMeshRenderer smr = r.TryCast<SkinnedMeshRenderer>();
						Mesh m = smr != null ? smr.sharedMesh : mf != null ? mf.sharedMesh : null;
						if (m != null)
						{
							Bounds mb = m.bounds;
							if (!any)
							{
								b = mb;
								any = true;
							}
							else
							{
								b.Encapsulate(mb);
							}
						}
						if (names.Length < 200)
						{
							names += r.name + "(" + r.GetIl2CppType().Name + (m != null ? ":" + m.name : "") + ") ";
						}
					}
					string skinned = "";
					foreach (Renderer r in rs)
					{
						SkinnedMeshRenderer smr = r.TryCast<SkinnedMeshRenderer>();
						if (smr != null)
						{
							skinned += r.name + ":" + (smr.bones != null ? smr.bones.Length : 0) + " ";
						}
					}
					W("prefab " + addr + ": root=" + go.name + " children=" + go.transform.childCount + " renderers=" + rs.Length + " meshSize=" + (any ? b.size.ToString("F3") : "-")
						+ " skinned=" + (skinned.Length > 0 ? "yes bones " + skinned : "no ") + names);
				}
				Mdl.Utils.MdlAddressables.Release(h);
			}
			catch (Exception ex)
			{
				W("prefab " + addr + ": " + ex.Message);
			}
			loads.RemoveAt(i);
		}
	}

	private static string Safe(Func<string> f)
	{
		try
		{
			return f() ?? "";
		}
		catch
		{
			return "?";
		}
	}
}
