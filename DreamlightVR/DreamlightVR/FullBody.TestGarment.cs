using System;
using System.Collections.Generic;
using Definitions.Items;
using Mdl.Avatar;
using Mdl.Utils;
using Meta;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The test rig only: a garment drawn on the mod's body copy (the clone), never on the game's character, so the
// armband can be checked over a sleeve without changing the outfit in the save. The garment's prefab is loaded as the
// game would (MdlAddressables, the male or female address), and each of its skinned renderers is drawn under the clone
// with the clone's bones of the same names (a bone the clone hasn't: its nearest parent the clone has). The clone is
// made again when the body is built again (outfit, character): the garment goes with it.
internal static partial class FullBody
{
	private static AsyncOperationHandle<GameObject> garmentHandle;
	private static bool garmentLoading;
	private static string garmentWhat = "";
	private static readonly List<GameObject> garment = new List<GameObject>();

	/// <summary>The test rig: put on the clone the garment of that ID (0: the first outer top the game has); "off": none.</summary>
	internal static string TestGarment(string arg)
	{
		foreach (GameObject g in garment)
		{
			if (g != null && !g.WasCollected)
			{
				Object.Destroy(g);
			}
		}
		garment.Clear();
		if (arg == "off")
		{
			return "garment taken off the body copy";
		}
		int id = int.TryParse(arg, out int n) ? n : 0;
		ClothingItemData d = null;
		try
		{
			if (id != 0)
			{
				d = ItemDatabase.Instance.GetItemData(Item.New(id))?.TryCast<ClothingItemData>();
			}
			else
			{
				Il2CppSystem.Collections.IEnumerator e = ItemDatabase.Instance.GetAllByType(ItemType.Clothing).Cast<Il2CppSystem.Collections.IEnumerable>().GetEnumerator();
				int best = int.MaxValue;
				while (e.MoveNext())
				{
					ClothingItemData c = e.Current?.TryCast<ClothingItemData>();
					if (c != null && c.ID / 100000 == 507 && c.ID < best && !string.IsNullOrEmpty(c.PrefabAddress))
					{
						best = c.ID;
						d = c;
					}
				}
			}
		}
		catch (Exception ex)
		{
			return "FAIL garment: " + ex.Message;
		}
		if (d == null)
		{
			return "FAIL garment: no such item";
		}
		bool male = false;
		try
		{
			male = Game.LocalPlayer.GetComponentInChildren<AvatarAppearance>(true).IsMale;
		}
		catch
		{
		}
		string addr = male && !string.IsNullOrEmpty(d.MalePrefabAddress) ? d.MalePrefabAddress : d.PrefabAddress;
		garmentHandle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)addr);
		garmentLoading = true;
		garmentWhat = d.ID + " " + d.Name + " (" + addr + ")";
		return "garment " + garmentWhat + " loading for the body copy";
	}

	/// <summary>The test rig, each frame: the garment loaded is put on the clone.</summary>
	internal static string TestGarmentTick()
	{
		if (!garmentLoading || !garmentHandle.IsDone)
		{
			return null;
		}
		garmentLoading = false;
		GameObject prefab = garmentHandle.Status == AsyncOperationStatus.Succeeded ? garmentHandle.Result : null;
		if (prefab == null || cloneGo == null || cloneGo.WasCollected)
		{
			return "FAIL garment " + garmentWhat + ": " + (prefab == null ? "didn't load" : "no body copy");
		}
		var byName = new Dictionary<string, Transform>();
		foreach (Transform t in cloneGo.GetComponentsInChildren<Transform>(true))
		{
			if (t != null && !byName.ContainsKey(t.name))
			{
				byName[t.name] = t;
			}
		}
		GameObject hide = new GameObject("VR_GarmentTemp");
		hide.SetActive(false);
		int pieces = 0, missing = 0;
		try
		{
			GameObject inst = Object.Instantiate(prefab, hide.transform);
			foreach (SkinnedMeshRenderer src in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
			{
				if (src == null || src.sharedMesh == null || src.bones == null)
				{
					continue;
				}
				var bones = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Transform>(src.bones.Length);
				for (int i = 0; i < src.bones.Length; i++)
				{
					Transform b = src.bones[i], found = null;
					for (Transform p = b; p != null && found == null; p = p.parent)
					{
						byName.TryGetValue(p.name, out found);
					}
					if (found == null || (b != null && found.name != b.name))
					{
						missing++;
					}
					bones[i] = found ?? cloneGo.transform;
				}
				GameObject g = new GameObject("VR_TestGarment_" + src.name);
				g.layer = cloneGo.layer;
				g.transform.SetParent(cloneGo.transform, false);
				SkinnedMeshRenderer r = g.AddComponent<SkinnedMeshRenderer>();
				r.sharedMesh = src.sharedMesh;
				r.sharedMaterials = src.sharedMaterials;
				r.bones = bones;
				r.rootBone = src.rootBone != null && byName.TryGetValue(src.rootBone.name, out Transform rb) ? rb : cloneGo.transform;
				r.updateWhenOffscreen = true;
				garment.Add(g);
				pieces++;
			}
		}
		finally
		{
			Object.Destroy(hide);
		}
		return "garment " + garmentWhat + " on the body copy: " + pieces + " pieces, " + missing + " bones taken from a parent";
	}
}
