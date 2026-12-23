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

// The pickup record's bag (what it gains and loses, coins) and every interaction.
internal static partial class PickupRecord
{
	// the last interaction, for what the bag gains after it
	private static string lastTask = "none";
	private static float lastTaskAt = -1000f;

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
			if (display != null)
			{
				StoreStart(display);
			}
			if (stall != null || display != null)
			{
				PoseLine("before the interaction", stall);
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
		return ", " + (now - lastTaskAt).ToString("F1") + " s after " + lastTask
			+ (now - cookStartedAt < 60f ? ", " + (now - cookStartedAt).ToString("F2") + " s after the cook started" : "");
	}
}
