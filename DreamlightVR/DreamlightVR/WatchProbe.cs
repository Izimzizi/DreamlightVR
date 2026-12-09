using System;
using System.Collections.Generic;
using System.Text;
using Definitions.Items;
using Mdl;
using Mdl.Avatar;
using Mdl.Missions;
using Mdl.Systems;
using Mdl.Ui;
using Mdl.Utils;
using Meta;
using Meta.Missions;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace DreamlightVR;

// TEMPORARY: records what the watch will be built from, for checking against the game before building it.
// - the worn wrist accessory (ClothingItemType.AccWrist): its item, prefab address and the worn instance on the
//   character (the bone it hangs from, its meshes, sizes and materials), again whenever the avatar changes;
// - once, every clothing item whose name or address looks like a wrist item (to find a plain watch);
// - your energy (ProfilePlayer.Mana, the maximum for your level), when it changes;
// - the valley's time (SystemRoot.Client.MetaClient.LocalTime, what the game's clocks show) next to the PC's;
// - the quest tracker's quest (HudQuestTracker._missionSlot: its title as the HUD resolves it) and objectives
//   (_currentAllObjectives), when they change.
internal static class WatchProbe
{
	private static float next;
	private static bool catalogued;
	private static string lastWrist, lastEnergy, lastQuest;
	private static AvatarAppearance appHooked;
	private static AvatarAppearance.AvatarChanged avatarChanged;
	private static AsyncOperationHandle<GameObject> handle;
	private static bool loading;
	private static int lastMinute = -1;

	public static void Tick()
	{
		if (loading && handle.IsDone)
		{
			loading = false;
			LogWorn(handle.Status == AsyncOperationStatus.Succeeded ? handle.Result : null);
		}
		if (Time.unscaledTime < next || Game.LocalPlayer == null || Game.LocalPlayer.WasCollected)
		{
			return;
		}
		next = Time.unscaledTime + 3f;
		Step("avatar", Hook);
		Step("wrist", Wrist);
		Step("catalogue", Catalogue);
		Step("energy", Energy);
		Step("time", Clock);
		Step("quest", Quest);
	}

	private static void Step(string what, Action a)
	{
		try
		{
			a();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch probe: " + what + ": " + ex.Message);
		}
	}

	private static AvatarAppearance App()
	{
		PlayerAvatar p = Game.LocalPlayer;
		return p != null && !p.WasCollected ? p.GetComponentInChildren<AvatarAppearance>(true) : null;
	}

	private static void Hook()
	{
		AvatarAppearance app = App();
		if (app == null || (appHooked != null && !appHooked.WasCollected && appHooked.Pointer == app.Pointer))
		{
			return;
		}
		avatarChanged ??= Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<AvatarAppearance.AvatarChanged>((Action<AvatarAppearance>)(a => lastWrist = null));
		app.add_OnAvatarChanged(avatarChanged);
		appHooked = app;
	}

	private static void Wrist()
	{
		AvatarAppearance app = App();
		if (app == null || app.CurrentAvatar == null || loading)
		{
			return;
		}
		Item item = app.CurrentAvatar.CurrentClothingItem(ClothingItemType.AccWrist);
		string key = item.ItemID + (app.IsMale ? "m" : "f");
		if (key == lastWrist)
		{
			return;
		}
		lastWrist = key;
		if (item.ItemID == 0)
		{
			Plugin.L.LogInfo("Watch probe: nothing worn on the wrist" + (app.IsMale ? " (male)" : " (female)"));
			return;
		}
		ClothingItemData d = ItemDatabase.Instance.GetItemData(item)?.TryCast<ClothingItemData>();
		if (d == null)
		{
			Plugin.L.LogInfo("Watch probe: wrist item " + item.ItemID + " has no clothing data");
			return;
		}
		string addr = app.IsMale && !string.IsNullOrEmpty(d.MalePrefabAddress) ? d.MalePrefabAddress : d.PrefabAddress;
		Plugin.L.LogInfo("Watch probe: wrist item " + item.ItemID + " '" + d.Name + "' ('" + Localized(d.DisplayName) + "')" + (app.IsMale ? " (male)" : " (female)")
			+ ", address " + addr + " (female " + d.PrefabAddress + ", male " + d.MalePrefabAddress + ")");
		handle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)addr);
		loading = true;
	}

	private static void LogWorn(GameObject prefab)
	{
		if (prefab == null)
		{
			Plugin.L.LogInfo("Watch probe: the wrist prefab didn't load");
			return;
		}
		Transform player = Game.PlayerRoot;
		string want = prefab.name + "(Clone)";
		Transform worn = null;
		if (player != null)
		{
			foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
			{
				if (t != null && t.name == want)
				{
					worn = t;
					break;
				}
			}
		}
		var sb = new StringBuilder("Watch probe: prefab '" + prefab.name + "'");
		if (worn == null)
		{
			sb.Append(", no worn instance found under the player");
			Describe(sb, prefab.transform);
			Plugin.L.LogInfo(sb.ToString());
			return;
		}
		sb.Append(", worn under ");
		for (Transform p = worn.parent; p != null && p != player; p = p.parent)
		{
			sb.Append(p.name).Append(" < ");
		}
		sb.Append("\n  local pos " + worn.localPosition.ToString("F4") + " rot " + worn.localEulerAngles.ToString("F1") + " scale " + worn.localScale.ToString("F3")
			+ ", lossy scale " + worn.lossyScale.ToString("F3") + ", active " + worn.gameObject.activeInHierarchy);
		Transform bone = worn.parent;
		if (bone != null)
		{
			sb.Append("\n  parent '" + bone.name + "' world pos " + bone.position.ToString("F3") + ", worn world pos " + worn.position.ToString("F3")
				+ ", worn up/fwd/right in the parent's space " + (Quaternion.Inverse(bone.rotation) * worn.up).ToString("F2") + " / "
				+ (Quaternion.Inverse(bone.rotation) * worn.forward).ToString("F2") + " / " + (Quaternion.Inverse(bone.rotation) * worn.right).ToString("F2"));
		}
		Describe(sb, worn);
		Plugin.L.LogInfo(sb.ToString());
		LogHands(player);
	}

	private static void Describe(StringBuilder sb, Transform src)
	{
		foreach (Renderer r in src.GetComponentsInChildren<Renderer>(true))
		{
			if (r == null)
			{
				continue;
			}
			Mesh m = r.TryCast<SkinnedMeshRenderer>()?.sharedMesh ?? r.GetComponent<MeshFilter>()?.sharedMesh;
			sb.Append("\n  " + r.GetIl2CppType().Name + " '" + r.name + "' mesh '" + (m != null ? m.name : "-") + "'"
				+ (m != null ? " local bounds " + m.bounds.center.ToString("F3") + " size " + m.bounds.size.ToString("F3") + ", " + m.vertexCount + " verts" : "")
				+ ", world size " + r.bounds.size.ToString("F3") + " at " + r.bounds.center.ToString("F3") + ", enabled " + r.enabled);
			SkinnedMeshRenderer s = r.TryCast<SkinnedMeshRenderer>();
			if (s != null)
			{
				sb.Append(", root bone " + (s.rootBone != null ? s.rootBone.name : "-") + ", " + (s.bones != null ? s.bones.Length : 0) + " bones:");
				if (s.bones != null)
				{
					foreach (Transform b in s.bones)
					{
						sb.Append(' ').Append(b != null ? b.name : "-");
					}
				}
			}
			foreach (Material mat in r.sharedMaterials)
			{
				sb.Append("\n    material '" + (mat != null ? mat.name : "-") + "' shader '" + (mat != null && mat.shader != null ? mat.shader.name : "-") + "'");
			}
		}
	}

	private static void LogHands(Transform player)
	{
		var sb = new StringBuilder("Watch probe: the character's wrist and hand bones:");
		foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
		{
			string n = t.name.ToLowerInvariant();
			if (n.Contains("wrist") || n.EndsWith("hand") || n.Contains("forearm") || n.Contains("hand_l") || n.Contains("hand_r") || n.Contains("l_hand") || n.Contains("r_hand"))
			{
				sb.Append("\n  " + t.name + " < " + (t.parent != null ? t.parent.name : "-") + " at " + t.position.ToString("F3"));
			}
		}
		Plugin.L.LogInfo(sb.ToString());
	}

	private static void Catalogue()
	{
		if (catalogued)
		{
			return;
		}
		catalogued = true;
		var sb = new StringBuilder();
		int n = 0, all = 0;
		Il2CppSystem.Collections.IEnumerator e = ItemDatabase.Instance.GetAllByType(ItemType.Clothing).Cast<Il2CppSystem.Collections.IEnumerable>().GetEnumerator();
		while (e.MoveNext())
		{
			all++;
			ClothingItemData d = e.Current?.TryCast<ClothingItemData>();
			if (d == null)
			{
				continue;
			}
			string name = d.Name ?? "";
			string addr = d.PrefabAddress ?? "";
			string low = (name + " " + addr).ToLowerInvariant();
			if (!low.Contains("wrist") && !low.Contains("watch") && !low.Contains("bracelet"))
			{
				continue;
			}
			n++;
			sb.Append("\n  " + d.ID + " '" + name + "' ('" + Localized(d.DisplayName) + "') " + addr + (string.IsNullOrEmpty(d.MalePrefabAddress) ? "" : " / male " + d.MalePrefabAddress));
		}
		Plugin.L.LogInfo("Watch probe: " + n + " wrist-like clothing items of " + all + ":" + sb);
	}

	private static void Energy()
	{
		ProfilePlayer p = BackpackContent.PlayerProfile;
		if (p == null)
		{
			return;
		}
		int lvl = p.Level;
		string s = p.Mana + " of " + p.GetMaximumManaAmountForLevel(lvl) + " (level " + lvl + ")";
		if (s != lastEnergy)
		{
			lastEnergy = s;
			Plugin.L.LogInfo("Watch probe: energy " + s);
		}
	}

	private static void Clock()
	{
		Il2CppSystem.DateTime t = SystemRoot.Instance.Client.MetaClient.LocalTime;
		int m = t.Hour * 60 + t.Minute;
		if (m / 10 == lastMinute)
		{
			return;
		}
		lastMinute = m / 10;
		Plugin.L.LogInfo("Watch probe: valley time " + t.Hour.ToString("00") + ":" + t.Minute.ToString("00") + ", PC time " + DateTime.Now.ToString("HH:mm")
			+ ", culture " + System.Globalization.CultureInfo.CurrentCulture.Name + " short time '" + System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern + "'");
	}

	private static void Quest()
	{
		HudQuestTracker tr = null;
		foreach (HudQuestTracker h in Resources.FindObjectsOfTypeAll<HudQuestTracker>())
		{
			if (h != null && h.gameObject.scene.IsValid())
			{
				tr = h;
				break;
			}
		}
		if (tr == null)
		{
			if (lastQuest != "none")
			{
				lastQuest = "none";
				Plugin.L.LogInfo("Watch probe: no quest tracker in the HUD");
			}
			return;
		}
		var sb = new StringBuilder();
		MissionSlot slot = tr._missionSlot;
		if (slot == null)
		{
			sb.Append("no tracked quest");
		}
		else
		{
			MissionItemData d = slot.Data;
			sb.Append("tracked '" + (d != null ? MissionSlotExtenstions.ResolveString(slot, d.DisplayName, null) : "?") + "' (" + (d != null ? d.Name : "?") + ", valid " + slot.IsValid + ")");
		}
		sb.Append(", tracker shown " + tr.IsShowQuestTracker + ", active " + tr.gameObject.activeInHierarchy);
		var objs = tr._currentAllObjectives;
		if (objs != null)
		{
			for (int i = 0; i < objs.Count; i++)
			{
				DescriptionInfo o = objs[i];
				if (o == null)
				{
					continue;
				}
				sb.Append("\n  " + new string(' ', Math.Max(0, o.Indentation) * 2) + (o.Completed ? "[x] " : "[ ] ") + o.Description
					+ (o.CurrentAmount.HasValue || o.TargetAmount.HasValue ? " (" + (o.CurrentAmount.HasValue ? o.CurrentAmount.Value : 0f) + "/" + (o.TargetAmount.HasValue ? o.TargetAmount.Value : 0f) + ")" : ""));
			}
		}
		string s = sb.ToString();
		if (s != lastQuest)
		{
			lastQuest = s;
			Plugin.L.LogInfo("Watch probe: quest tracker: " + s);
		}
	}

	private static string Localized(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return "";
		}
		try
		{
			string s = Mdl.LocalizationManager.FromStringID(id, (Gameloft.Localization.Formatter.IResolver)null, null);
			return string.IsNullOrEmpty(s) ? id : s;
		}
		catch
		{
			return id;
		}
	}
}
