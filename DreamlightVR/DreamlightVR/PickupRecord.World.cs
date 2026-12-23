using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Definitions.Items;
using Mdl.Avatar;
using Mdl.Buildings;
using Mdl.Grid;
using Mdl.Items;
using Mdl.Navigation;
using Mdl.Ui;
using Meta;
using Meta.Grids;
using UnityEngine;
using Display = Mdl.Buildings.Display;

namespace DreamlightVR;

// The pickup record's floor items (within 3 m, each once), what the bag gains and loses, and every interaction.
internal static partial class PickupRecord
{
	private const float FloorRange = 3f;

	// colliders that aren't part of an item the player can take (by instance id), and the items written
	private static readonly HashSet<int> notItems = new HashSet<int>();
	private static readonly Dictionary<int, float> itemsSeen = new Dictionary<int, float>();
	private static readonly Dictionary<int, int> floorOf = new Dictionary<int, int>();
	private static readonly HashSet<string> floorDone = new HashSet<string>();
	private static readonly HashSet<int> modelAsked = new HashSet<int>();

	private static readonly Dictionary<string, float> canQueue = new Dictionary<string, float>();

	// the last interaction, for what the bag gains after it
	private static string lastTask = "none";
	private static float lastTaskAt = -1000f;

	// twice a second: the colliders around the character
	private static void FloorTick()
	{
		PlayerAvatar p = Game.LocalPlayer;
		if (p == null || p.WasCollected || Game.InMenu)
		{
			return;
		}
		Vector3 at = p.transform.position;
		if (notItems.Count > 20000)
		{
			notItems.Clear();
		}
		long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1000;
		foreach (Collider c in Physics.OverlapSphere(at, FloorRange, ~0, QueryTriggerInteraction.Collide))
		{
			if (Stopwatch.GetTimestamp() > until)
			{
				// (the rest next time: those looked at are known by then)
				return;
			}
			if (c == null)
			{
				continue;
			}
			int id = c.GetInstanceID();
			if (notItems.Contains(id) || (itemsSeen.TryGetValue(id, out float again) && Time.unscaledTime < again))
			{
				continue;
			}
			ItemScript s = c.GetComponentInParent<ItemScript>();
			PlayerTaskCollider task = s != null ? c.GetComponentInParent<PlayerTaskCollider>() ?? s.GetComponentInChildren<PlayerTaskCollider>() : null;
			string action = ActionOf(task);
			if (s != null && s.Item.ItemID == 0)
			{
				// (just made: it gets its item later)
				continue;
			}
			if (s == null || (action != "PickUpAction" && !ItemExtensions.IsBackpackItem(s.Item)))
			{
				notItems.Add(id);
				continue;
			}
			// known for 5 s, then looked at again (the game may use the object for another item)
			itemsSeen[id] = Time.unscaledTime + 5f;
			int item = s.Item.ItemID;
			GridObjectScript g = s.GetComponentInParent<GridObjectScript>();
			// (an object the game uses again for another item is a new one)
			string key = s.GetInstanceID() + ":" + item + ":" + Get(() => g?.GridObject?.ID);
			floorOf.TryGetValue(item, out int same);
			// (three of a kind are enough: a berry bush field would fill the file)
			if (same < 3 && floorDone.Add(key))
			{
				floorOf[item] = same + 1;
				WriteFloor(s, item, task, action, g, at);
			}
		}
	}

	private static string ActionOf(PlayerTaskCollider c)
	{
		GameObject a = c != null && c.TaskDefinition != null ? c.TaskDefinition.Action : null;
		PlayerAction pa = a != null ? a.GetComponent<PlayerAction>() : null;
		return pa != null ? pa.GetIl2CppType().Name : "none";
	}

	private static void WriteFloor(ItemScript s, int item, PlayerTaskCollider task, string action, GridObjectScript g, Vector3 from)
	{
		var sb = new StringBuilder();
		Transform root = g != null ? g.transform : s.transform;
		sb.AppendLine("  path " + PathOf(root) + ", layer " + root.gameObject.layer + " " + LayerMask.LayerToName(root.gameObject.layer));
		sb.AppendLine("  position " + V(root.position) + ", rotation " + V(root.eulerAngles) + ", scale " + V(root.lossyScale) + ", from the character " + (root.position - from).magnitude.ToString("F2") + " m");
		sb.AppendLine("  action " + action + ", task " + Get(() => task?.TaskDefinition?.name) + " (" + Get(() => task?.TaskDefinition?.TaskId) + "), task collider on " + PathOf(task != null ? task.transform : null));
		sb.AppendLine("  IsBackpackItem " + Get(() => ItemExtensions.IsBackpackItem(Item.New(item))) + ", IsIngredientItem " + Get(() => ItemExtensions.IsIngredientItem(Item.New(item))) + ", data " + Get(() => Data(item)?.Cast<Il2CppSystem.Object>().GetIl2CppType().Name));
		sb.AppendLine("  grid " + GridOf(g));
		sb.AppendLine("  prefab address " + Get(() => Data(item)?.PrefabAddress));
		int n = 0;
		foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
		{
			if (++n > 40)
			{
				sb.AppendLine("  ... more objects");
				break;
			}
			WriteNode(sb, t, root, 1);
		}
		Block("FLOOR", Name(item), sb);
		if (floorDone.Count <= 40)
		{
			Plugin.L.LogInfo("Pickup record: floor item " + Name(item) + " written");
		}
		if (modelAsked.Add(item))
		{
			loads.Add(("model of a floor item", LoadModel(item, "FLOORMODEL")));
		}
	}

	// what the pickup request needs (Meta.PickUpItem: GridID, GridObjectID, GridObjectItemID), as the grid script gives it
	private static string GridOf(GridObjectScript g)
	{
		if (g == null)
		{
			return "none: no GridObjectScript above the item";
		}
		return "GridID " + Get(() => g.GridScript?.GridID) + " (" + Get(() => g.GridScript?.name) + "), GridObjectID " + Get(() => g.GridObject?.ID) + ", GridObjectItemID " + Get(() => g.GridObject?.ItemID)
			+ ", cell " + Get(() => g.GridObject?.X) + "," + Get(() => g.GridObject?.Y) + " " + Get(() => g.GridObject?.Orientation)
			+ ", state " + Get(() => g.GridObject?.State?.StateCase) + " " + Get(() => Clip(g.GridObject?.State?.ToString(), 400));
	}

	private static bool Local(PlayerAvatar a) => a != null && a.Pointer == Game.LocalPlayer?.Pointer;

	// the game asks this for whatever is in reach, often: written when the target or the answer changes
	private static void CanQueuePost(PlayerAvatar avatar, GameObject target, bool __result)
	{
		if (!on || full || target == null)
		{
			return;
		}
		try
		{
			string key = target.GetInstanceID() + (__result ? "y" : "n");
			float now = Time.unscaledTime;
			if (canQueue.TryGetValue(key, out float last))
			{
				canQueue[key] = now;
				if (now - last < 5f)
				{
					return;
				}
			}
			if (!Local(avatar))
			{
				return;
			}
			if (canQueue.Count > 2000)
			{
				canQueue.Clear();
			}
			canQueue[key] = now;
			Transform t = target.transform;
			ItemScript s = target.GetComponentInParent<ItemScript>();
			Line("CANPICKUP", (__result ? "yes" : "no") + ", " + (s != null ? Name(s.Item.ItemID) : "no ItemScript") + ", " + PathOf(t, 4) + ", from the character " + (t.position - avatar.transform.position).magnitude.ToString("F2")
				+ " m, from the head " + (VRRig.I != null && VRRig.I.Head != null ? (t.position - VRRig.I.Head.position).magnitude.ToString("F2") : "?") + " m, grid " + GridOf(target.GetComponentInParent<GridObjectScript>()));
		}
		catch (Exception ex)
		{
			Failed("PickUpAction.CanQueueTask", ex);
		}
	}

	private static void TaskPost(PlayerTask __instance)
	{
		if (!on || full || __instance == null)
		{
			return;
		}
		try
		{
			if (!Local(__instance.Avatar))
			{
				return;
			}
			PlayerTaskCollider c = __instance.TaskCollider;
			string action = __instance._action != null ? __instance._action.GetIl2CppType().Name : "none";
			lastTask = action;
			lastTaskAt = Time.unscaledTime;
			if (c == null)
			{
				Line("TASK", action + ", no task collider, definition " + Get(() => __instance.Definition?.name));
				return;
			}
			ItemScript s = c.GetComponentInParent<ItemScript>();
			Stall stall = c.GetComponentInParent<Stall>();
			Display display = c.GetComponentInParent<Display>();
			Line("TASK", action + ", definition " + Get(() => __instance.Definition?.name) + ", item " + (s != null ? Name(s.Item.ItemID) : "none") + ", target " + PathOf(c.transform, 6) + " at " + V(c.transform.position)
				+ ", from the character " + (c.transform.position - __instance.Avatar.transform.position).magnitude.ToString("F2") + " m, components: " + Components(c.gameObject)
				+ (s != null && s.gameObject.Pointer != c.gameObject.Pointer ? "; on the item's object: " + Components(s.gameObject) : "")
				+ (stall != null ? "; stall " + stall.GetIl2CppType().Name + " " + PathOf(stall.transform, 4) : "") + (display != null ? "; store display " + display.GetIl2CppType().Name + " index " + display.Index : ""));
			if (stall != null || display != null)
			{
				PoseLine("before the interaction", stall);
				// the grid streams in as you walk: whatever wasn't there on the scene's load is listed now
				listStallsAt = Time.unscaledTime + 0.5f;
				listDisplaysAt = Time.unscaledTime + 1f;
			}
		}
		catch (Exception ex)
		{
			Failed("PlayerTask.Execute", ex);
		}
	}

	// ---- the bag

	private static Dictionary<(int Id, int State, int Scene), int> bag = new Dictionary<(int, int, int), int>(), bagNow = new Dictionary<(int, int, int), int>();
	private static bool bagKnown;
	private static int coins = -1;

	private static ContainerInventory BagInventory()
	{
		try
		{
			// (throws until the profile is loaded)
			return BackpackContent.LocalPlayerBackpack;
		}
		catch
		{
			return null;
		}
	}

	private static (int, int, int) KeyOf(ContainerInventory.Types.Slot s)
	{
		ItemState st = s.State;
		ItemState.StateOneofCase k = st != null ? st.StateCase : ItemState.StateOneofCase.None;
		return (s.Item.ItemID, (int)k, k == ItemState.StateOneofCase.SceneRestriction ? st.SceneRestriction : 0);
	}

	private static string KeyText((int Id, int State, int Scene) k)
	{
		return Name(k.Id) + (k.State != 0 ? " {" + (ItemState.StateOneofCase)k.State + (k.Scene != 0 ? " " + Name(k.Scene) : "") + "}" : "");
	}

	// four times a second: what came in and what went out, with the interaction before it
	private static void BagTick()
	{
		ContainerInventory inv = BagInventory();
		if (inv == null)
		{
			// (the last count stays: what a scene change took out shows when the bag is back)
			return;
		}
		bagNow.Clear();
		int size = inv.Size;
		for (int i = 0; i < size; i++)
		{
			ContainerInventory.Types.Slot s = inv.GetSlot(i);
			if (s != null && s.Amount > 0)
			{
				var k = KeyOf(s);
				bagNow.TryGetValue(k, out int n);
				bagNow[k] = n + s.Amount;
			}
		}
		if (bagKnown)
		{
			var what = new List<string>();
			foreach (var kv in bagNow)
			{
				bag.TryGetValue(kv.Key, out int was);
				if (kv.Value > was)
				{
					what.Add("+" + (kv.Value - was) + " " + KeyText(kv.Key));
				}
				else if (kv.Value < was)
				{
					what.Add("-" + (was - kv.Value) + " " + KeyText(kv.Key));
				}
			}
			foreach (var kv in bag)
			{
				if (!bagNow.ContainsKey(kv.Key))
				{
					what.Add("-" + kv.Value + " " + KeyText(kv.Key));
				}
			}
			if (what.Count > 0)
			{
				Line("BAG", string.Join("; ", what) + After());
			}
		}
		(bag, bagNow) = (bagNow, bag);
		bagKnown = true;

		ProfilePlayer pp = BackpackContent.PlayerProfile;
		if (pp != null)
		{
			int n = pp.GetCurrencyAmount(CurrencyItem.SoftCurrencyItem, false);
			if (coins >= 0 && n != coins)
			{
				Line("COINS", coins + " -> " + n + " (" + (n - coins).ToString("+0;-0") + ")" + After());
			}
			coins = n;
		}
	}

	private static string After()
	{
		float now = Time.unscaledTime;
		return ", " + (now - lastTaskAt).ToString("F1") + " s after " + lastTask + (now - sceneChangedAt < 20f ? ", " + (now - sceneChangedAt).ToString("F1") + " s after a scene change" : "")
			+ (now - cookStartedAt < 60f ? ", " + (now - cookStartedAt).ToString("F2") + " s after the cook started" : "");
	}

	// every slot; at a stall also what it lets you use of each
	private static void BagSnapshot(string why, CookingStall stall = null)
	{
		ContainerInventory inv = BagInventory();
		if (inv == null)
		{
			return;
		}
		var sb = new StringBuilder();
		int size = inv.Size;
		for (int i = 0; i < size; i++)
		{
			ContainerInventory.Types.Slot s = inv.GetSlot(i);
			if (s == null || s.Amount <= 0)
			{
				continue;
			}
			sb.Append("  slot " + i + ": " + s.Amount + " x " + KeyText(KeyOf(s)));
			if (s.State != null)
			{
				sb.Append(", state " + Get(() => Clip(s.State.ToString(), 200)));
			}
			if (stall != null)
			{
				sb.Append(", ingredient " + Get(() => Data(s.Item.ItemID)?.TryCast<ICookingIngredient>()?.CanBeUsedAsIngredient) + ", the stall's GetItemAmount: with its state " + Get(() => stall.GetItemAmount(s.Item, s.State))
					+ ", without " + Get(() => stall.GetItemAmount(s.Item, null)));
			}
			sb.AppendLine();
		}
		Block("BAGALL", why + ", " + size + " slots, id " + Get(() => inv.ID), sb);
	}
}
