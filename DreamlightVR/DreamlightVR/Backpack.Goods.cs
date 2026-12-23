using System;
using System.Collections.Generic;
using System.Diagnostics;
using Definitions;
using Definitions.Items;
using Definitions.Shops;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Mdl.Activities;
using Mdl.Avatar;
using Mdl.Buildings;
using Mdl.Grid;
using Mdl.Items;
using Mdl.Navigation;
using Mdl.Ui;
using Meta;
using Meta.Grids;
using UnityEngine;

namespace DreamlightVR;

// What the hands can take from the world ([UI] HandPickup; the taking itself: Backpack.Grab.cs): items lying on the
// ground, and the goods on a ShoppingStall's shelves.
//
// Ground items are known from the game's own event: GridScript.OnGridGameObjectAdded, raised for every object put on a
// grid, a level's own at its load and dropped ones too (looked at a few a frame, off that call). Kept: those with an
// ItemScript whose task (PlayerTaskCollider) is PickUpAction (a Flower hands its task out through Flower.GetTask). If a
// grip ever finds an item by its collider that isn't in the list, that is logged and a slow search by colliders (twice
// a second, the way the game itself finds what is near) runs from then on. Stalls come from ShoppingStall.Start.
//
// Whether an item may be taken is the game's answer: its task is on now, PlayerTaskDefinition.CanQueueTask (which asks
// PickUpAction.CanQueueTask; no distance in either), and ItemExtensions.IsBackpackItem. AutomaticPickup drops are left
// alone.
internal static partial class Backpack
{
	private sealed class Goods
	{
		public GameObject G;
		public int Id;
		// on the ground
		public PlayerTaskCollider Task;
		public ItemScript Script;
		public Flower Flower;
		// on a shelf
		public ShoppingStall Stall;
		public int Shelf;
		// the space it takes up (world)
		public Vector3 Min, Max;
		public bool Sized;
		// the game's last answer
		public float AskedAt = -10f;
		public bool May, Refused;
		public ShelfFacts Facts;

		public bool OnShelf => Stall != null;
		public Vector3 Centre => (Min + Max) * 0.5f;
		public float Largest => Mathf.Max(Max.x - Min.x, Mathf.Max(Max.y - Min.y, Max.z - Min.z));
	}

	private sealed class ShelfFacts
	{
		public Item Item, Currency;
		public int Price, Limit;
		public bool Free, SoftCurrency;
		public ItemState State;
	}

	private static readonly Queue<(GameObject O, float At, int Tries)> newObjects = new Queue<(GameObject, float, int)>();
	private static Il2CppSystem.EventHandler<NewGridObjectEventArgs> objectAdded;
	private static readonly Dictionary<int, Goods> ground = new Dictionary<int, Goods>();
	private static readonly List<ShoppingStall> stalls = new List<ShoppingStall>();
	private static readonly Dictionary<(IntPtr, int), Goods> shelfGoods = new Dictionary<(IntPtr, int), Goods>();
	private static readonly Dictionary<IntPtr, bool> pickUpTasks = new Dictionary<IntPtr, bool>();
	// what is near enough to be taken now
	private static readonly List<Goods> nearGoods = new List<Goods>();
	private static readonly List<int> goneGoods = new List<int>();
	private static float nearAt, searchAt;
	private static bool searching;
	private static int goodsLayer = -1;

	public static void PatchGrab(Harmony h)
	{
		Post(h, typeof(ShoppingStall), "Start", nameof(StallPost));
		try
		{
			objectAdded = DelegateSupport.ConvertDelegate<Il2CppSystem.EventHandler<NewGridObjectEventArgs>>(new Action<Il2CppSystem.Object, NewGridObjectEventArgs>(ObjectAdded));
			GridScript.add_OnGridGameObjectAdded(objectAdded);
		}
		catch (Exception ex)
		{
			searching = true;
			Plugin.L.LogWarning("Pickup: the game's event for new objects can't be listened to, a slow search by colliders runs instead: " + ex.Message);
		}
	}

	private static void ObjectAdded(Il2CppSystem.Object sender, NewGridObjectEventArgs e)
	{
		if (!Plugin.HandPickup.Value)
		{
			// (nothing is kept while it is off; switched on later, the search finds what is there)
			searching = true;
			return;
		}
		try
		{
			GameObject o = e?.gameObject;
			if (o is not null)
			{
				newObjects.Enqueue((o, 0f, 0));
			}
		}
		catch
		{
		}
	}

	private static void StallPost(ShoppingStall __instance)
	{
		if (__instance != null && !stalls.Exists(s => !Gone(s) && s.Pointer == __instance.Pointer))
		{
			stalls.Add(__instance);
		}
	}

	private static bool Gone(UnityEngine.Object o) => o is null || o.WasCollected || o == null;

	// each frame: the new objects, half a millisecond of them at most
	private static void SortObjects()
	{
		if (newObjects.Count == 0)
		{
			return;
		}
		long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 2000;
		float now = Time.unscaledTime;
		for (int n = newObjects.Count; n > 0 && Stopwatch.GetTimestamp() < until; n--)
		{
			(GameObject o, float at, int tries) = newObjects.Dequeue();
			if (now < at)
			{
				newObjects.Enqueue((o, at, tries));
				continue;
			}
			PlayerTaskCollider c = Gone(o) ? null : o.GetComponentInChildren<PlayerTaskCollider>(true);
			if (Gone(c))
			{
				continue;
			}
			// (just made: it gets its item later)
			if (!Sort(c, out bool noItemYet) && noItemYet && tries < 5)
			{
				newObjects.Enqueue((o, now + 1f, tries + 1));
			}
		}
	}

	// on the list if it is an item to pick up; true: it is (now)
	private static bool Sort(PlayerTaskCollider c, out bool noItemYet)
	{
		noItemYet = false;
		PlayerTaskDefinition d = c.TaskDefinition;
		Flower flower = null;
		if (Gone(d))
		{
			flower = c.GetComponent<Flower>();
			if (Gone(flower))
			{
				return false;
			}
		}
		else if (!IsPickUp(d))
		{
			return false;
		}
		ItemScript s = c.GetComponentInParent<ItemScript>();
		if (Gone(s) || !Gone(s.GetComponent<AutomaticPickup>()))
		{
			return false;
		}
		int item = s.Item.ItemID;
		if (item == 0)
		{
			noItemYet = true;
			return false;
		}
		int id = s.gameObject.GetInstanceID();
		if (!ground.ContainsKey(id))
		{
			ground[id] = new Goods { G = s.gameObject, Id = item, Task = c, Script = s, Flower = flower };
		}
		return true;
	}

	private static bool IsPickUp(PlayerTaskDefinition d)
	{
		if (Gone(d))
		{
			return false;
		}
		if (!pickUpTasks.TryGetValue(d.Pointer, out bool yes))
		{
			PlayerAction a = d.Action != null ? d.Action.GetComponent<PlayerAction>() : null;
			pickUpTasks[d.Pointer] = yes = a != null && a.TryCast<PickUpAction>() != null;
		}
		return yes;
	}

	// five times a second: what is within reach of a pointing hand
	private static void NearTick(float now)
	{
		if (now < nearAt)
		{
			return;
		}
		nearAt = now + 0.2f;
		Vector3 head = VRRig.I.Head.position;
		float reach = (Plugin.PickupFarRange.Value + 1.5f) * VRRig.S;
		if (searching && now >= searchAt)
		{
			searchAt = now + 0.5f;
			SearchColliders(head, reach);
		}
		nearGoods.Clear();
		goneGoods.Clear();
		foreach (KeyValuePair<int, Goods> kv in ground)
		{
			Goods g = kv.Value;
			if (Gone(g.G) || Gone(g.Task) || Gone(g.Script))
			{
				goneGoods.Add(kv.Key);
				continue;
			}
			if ((g.G.transform.position - head).sqrMagnitude > reach * reach || !g.G.activeInHierarchy)
			{
				continue;
			}
			// (the game may use the object again for another item)
			int item = g.Script.Item.ItemID;
			if (item != g.Id)
			{
				g.Id = item;
				g.AskedAt = -10f;
			}
			if (item != 0 && Measure(g))
			{
				nearGoods.Add(g);
			}
		}
		foreach (int id in goneGoods)
		{
			ground.Remove(id);
		}
		NearShelves(head, reach);
	}

	private static void NearShelves(Vector3 head, float reach)
	{
		for (int k = stalls.Count - 1; k >= 0; k--)
		{
			ShoppingStall s = stalls[k];
			if (Gone(s))
			{
				stalls.RemoveAt(k);
				continue;
			}
			// (a stall is some metres wide)
			float far = reach + 2f;
			if ((s.transform.position - head).sqrMagnitude > far * far || !s.isActiveAndEnabled || !s.AreShelvesShown)
			{
				continue;
			}
			var items = s.shelfItems;
			var spotsOf = s.Shelves;
			for (int i = 0; items != null && spotsOf != null && i < items.Length && i < spotsOf.Count; i++)
			{
				GameObject o = items[i];
				if (Gone(o) || !o.activeInHierarchy || (o.transform.position - head).sqrMagnitude > reach * reach)
				{
					continue;
				}
				var key = (s.Pointer, i);
				if (!shelfGoods.TryGetValue(key, out Goods g) || Gone(g.G) || g.G.Pointer != o.Pointer)
				{
					ItemScript script = o.GetComponentInChildren<ItemScript>(true);
					int item = Gone(script) ? 0 : script.Item.ItemID;
					shelfGoods[key] = g = new Goods { G = o, Id = item, Stall = s, Shelf = i };
				}
				if (g.Id != 0 && Measure(g))
				{
					nearGoods.Add(g);
				}
			}
		}
	}

	// the space its renderers take up
	private static bool Measure(Goods g)
	{
		if (g.Sized && !g.OnShelf)
		{
			return true;
		}
		bool any = false;
		Vector3 min = default, max = default;
		foreach (Renderer r in g.G.GetComponentsInChildren<Renderer>(false))
		{
			if (!Drawn(r) || r.TryCast<ParticleSystemRenderer>() != null)
			{
				continue;
			}
			Bounds b = r.bounds;
			min = any ? Vector3.Min(min, b.min) : b.min;
			max = any ? Vector3.Max(max, b.max) : b.max;
			any = true;
		}
		if (any)
		{
			g.Min = min;
			g.Max = max;
			g.Sized = true;
		}
		return any;
	}

	private static bool Drawn(Renderer r) => !Gone(r) && r.enabled && r.name.IndexOf("Grass Mask", StringComparison.OrdinalIgnoreCase) < 0;

	private static int GoodsMask()
	{
		if (goodsLayer < 0)
		{
			goodsLayer = LayerMask.NameToLayer("GridObjects");
		}
		return goodsLayer >= 0 ? 1 << goodsLayer : 0;
	}

	// the items whose colliders are there, onto the list; how many were new
	private static int SearchColliders(Vector3 at, float radius)
	{
		int added = 0;
		foreach (Collider c in Physics.OverlapSphere(at, radius, GoodsMask(), QueryTriggerInteraction.Ignore))
		{
			PlayerTaskCollider t = Gone(c) ? null : c.GetComponentInParent<PlayerTaskCollider>();
			if (Gone(t))
			{
				continue;
			}
			int before = ground.Count;
			Sort(t, out _);
			added += ground.Count - before;
		}
		return added;
	}

	// a grip that took nothing: was there an item the list doesn't know?
	private static void CheckMissed(Vector3 hand)
	{
		if (searching)
		{
			return;
		}
		int n = SearchColliders(hand, 0.5f * VRRig.S);
		if (n > 0)
		{
			searching = true;
			nearAt = 0f;
			Plugin.L.LogInfo("Pickup: " + n + " item(s) at the hand weren't known from the game's events: a slow search by colliders runs from now on");
		}
	}

	// ---- may it be taken: the game's answer, asked at most once a second

	private static bool MayTake(Goods g)
	{
		float now = Time.unscaledTime;
		if (now - g.AskedAt < 1f)
		{
			return g.May;
		}
		g.AskedAt = now;
		bool was = g.May;
		string why = null;
		g.May = g.OnShelf ? ShelfOpen(g, out why) : GroundOpen(g, out why);
		if (!g.May && (was || !g.Refused))
		{
			g.Refused = true;
			Plugin.L.LogInfo("Pickup: not by hand: " + NameOf(g.Id) + ": " + why);
		}
		return g.May;
	}

	private static bool GroundOpen(Goods g, out string why)
	{
		why = "its task isn't a pickup now";
		PlayerTaskDefinition d = !Gone(g.Flower) ? g.Flower.GetTask() : g.Task.GetTask(true, false);
		if (Gone(d) || !IsPickUp(d))
		{
			return false;
		}
		why = "it doesn't go to the backpack";
		if (!ItemExtensions.IsBackpackItem(g.Script.Item))
		{
			return false;
		}
		why = "the game says no (CanQueueTask)";
		PlayerAvatar p = Game.LocalPlayer;
		return p != null && d.CanQueueTask(p, g.Task);
	}

	private static bool ShelfOpen(Goods g, out string why)
	{
		g.Facts = ReadShelf(g, out why);
		return g.Facts != null;
	}

	// what the flat panel reads for that shelf (GardeningStallShelfItemInfoContent); null: nothing to buy there
	private static ShelfFacts ReadShelf(Goods g, out string why)
	{
		why = "the shop has no data";
		Meta.Shop shop = g.Stall.GetShop();
		Definitions.Shops.Shop def = shop?.Definition;
		Definitions.Activities.ShopData data = shop != null ? g.Stall.GetShopData(shop) : null;
		if (def == null || data == null || g.Shelf >= def.Slots.Count)
		{
			return null;
		}
		Definitions.Activities.ShopSlot slot = null;
		for (int k = 0; k < data.Slots.Count; k++)
		{
			if (data.Slots[k] != null && data.Slots[k].SlotId == g.Shelf)
			{
				slot = data.Slots[k];
				break;
			}
		}
		why = "the shelf is empty or holds something else by now";
		if (slot?.Item == null || slot.Item.Item.ItemID != g.Id)
		{
			return null;
		}
		Definitions.Shops.ShopSlot d = def.Slots[g.Shelf];
		var f = new ShelfFacts { Item = slot.Item.Item, Currency = Item.New(d.CurrencyId), Free = def.IsDispenser, Limit = 99 };
		if (d.HasLimit && slot.Item.Amount >= 0)
		{
			f.Limit = Math.Min(slot.Item.Amount, d.LimitAmount);
		}
		why = "none left";
		if (f.Limit <= 0)
		{
			return null;
		}
		why = "it has no price";
		if (!f.Free && !ItemPriceDatabases.TryGetPrice(f.Item, f.Currency, out f.Price))
		{
			return null;
		}
		f.SoftCurrency = f.Currency.ItemID == CurrencyItem.SoftCurrencyItem.ItemID;
		if (def.RestrictItemsToCurrentScene)
		{
			ProfilePlayer p = BackpackContent.FullProfile?.Player;
			if (p != null)
			{
				f.State = new ItemState { SceneRestriction = p.CurrentScene.ItemID };
			}
		}
		return f;
	}

	// the most that can be bought at once: the slot's limit, the coins, the room in the bag (each as the game's own
	// checks give it); at least one: a refusal of that one is the game's to give
	private static int MostToBuy(ShelfFacts f)
	{
		int most = f.Limit;
		Profile p = BackpackContent.FullProfile;
		if (p == null)
		{
			return 1;
		}
		if (!f.Free && f.Price > 0)
		{
			most = Math.Min(most, p.Player.GetCurrencyAmount(f.Currency, false) / f.Price);
		}
		int fits = 0, over = most + 1;
		while (over - fits > 1)
		{
			int n = (fits + over) / 2;
			if (p.CanAddItem(f.Item, n, f.State))
			{
				fits = n;
			}
			else
			{
				over = n;
			}
		}
		return Math.Max(1, fits);
	}

	// ---- names and cards

	private static string NameOf(int id)
	{
		return id + " \"" + TextsFor(id).Name + "\"";
	}

	private static readonly Dictionary<int, ItemText> worldTexts = new Dictionary<int, ItemText>();

	// an item's card texts without a slot in the bag
	private static ItemText TextsFor(int id)
	{
		if (worldTexts.TryGetValue(id, out ItemText t))
		{
			return t;
		}
		t = new ItemText();
		try
		{
			FillText(t, Item.New(id), null);
		}
		catch (Exception ex)
		{
			Warn("item text " + id, ex);
		}
		worldTexts[id] = t;
		return t;
	}

	// a shelf item's card: what it costs in place of what it sells for
	private static ItemText ShelfText(Goods g, int amount)
	{
		ItemText t = TextsFor(g.Id);
		ShelfFacts f = g.Facts;
		var s = new ItemText { Name = t.Name, Description = t.Description, Energy = t.Energy, Stars = t.Stars, Icon = t.Icon };
		if (f.Free)
		{
			s.Cost = Localized("menu.stall_dispenser_free");
		}
		else if (f.SoftCurrency)
		{
			s.Price = f.Price * amount;
		}
		else
		{
			s.Cost = f.Price * amount + " " + TextsFor(f.Currency.ItemID).Name;
		}
		return s;
	}
}
