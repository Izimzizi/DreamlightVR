using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Definitions;
using Definitions.Items;
using Definitions.Shops;
using Mdl.Buildings;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.UI;
using Display = Mdl.Buildings.Display;

namespace DreamlightVR;

// The pickup record's shops. Two kinds: a ShoppingStall (Goofy's stall, a kitchen's pantry: its goods stand on its
// Shelves, slot i of its shop data on shelf i) and a Display (a store's stand, mannequin or StoreShelf: bought one by
// one through its slots). Both are written once per object, a ShoppingStall again when its menu opens.
internal static partial class PickupRecord
{
	private static readonly HashSet<int> stallsDone = new HashSet<int>();
	private static readonly HashSet<int> displaysDone = new HashSet<int>();

	private static GardeningStallShelfItemInfoContent panel;
	private static ItemAmountSelector amount;
	private static Menu shopMenu;
	private static float shopMenuAt;
	private static string panelText = "", amountText = "";
	private static int hovered;

	private static void ListStalls()
	{
		long t = Stopwatch.GetTimestamp();
		var found = UnityEngine.Object.FindObjectsByType<Stall>(FindObjectsInactive.Include, FindObjectsSortMode.None);
		double ms = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;
		searchSlow |= ms > 5.0;
		var sb = new StringBuilder();
		foreach (Stall s in found)
		{
			if (s == null || !stallsDone.Add(s.GetInstanceID()))
			{
				continue;
			}
			sb.AppendLine("  " + s.GetIl2CppType().Name + " " + PathOf(s.transform) + " at " + V(s.transform.position) + (s.isActiveAndEnabled ? "" : " (inactive)") + ", item " + Get(() => Name(s.ItemData?.ID ?? 0))
				+ ", menu " + Get(() => s.MenuToOpen?.AssetGUID) + ", needs an employee " + s.NeedEmployee);
			ShoppingStall shop = s.TryCast<ShoppingStall>();
			if (shop != null)
			{
				jobs.Add(("shopping stall", WriteShop(shop, "found")));
			}
			CookingStall cook = s.TryCast<CookingStall>();
			if (cook != null)
			{
				jobs.Add(("cooking stall", WriteStation(cook)));
			}
		}
		if (sb.Length > 0)
		{
			Block("STALLS", found.Length + " in the scenes, the new ones (search took " + ms.ToString("F1") + " ms)", sb);
			Plugin.L.LogInfo("Pickup record: new stalls written (search took " + ms.ToString("F1") + " ms)");
		}
	}

	// a stall's shelves: what stands on each, its slot in the shop data and its price
	private static IEnumerator<bool> WriteShop(ShoppingStall s, string why)
	{
		if (s == null || s.WasCollected)
		{
			yield break;
		}
		var sb = new StringBuilder();
		Meta.Shop shop = null;
		Definitions.Shops.Shop def = null;
		Definitions.Activities.ShopData data = null;
		Try("shop data", () =>
		{
			shop = s.GetShop();
			def = shop?.Definition;
			data = shop != null ? s.GetShopData(shop) : null;
		});
		sb.AppendLine("  path " + PathOf(s.transform) + ", grid " + GridOf(s.GridObjectScript));
		sb.AppendLine("  AreShelvesShown " + Get(() => s.AreShelvesShown) + ", IsBusy " + Get(() => s.IsBusy) + ", shop " + (shop == null ? "none (its building is locked?)" : "there"));
		if (def != null)
		{
			sb.AppendLine("  definition: IsDispenser (free) " + Get(() => def.IsDispenser) + ", RestrictItemsToCurrentScene " + Get(() => def.RestrictItemsToCurrentScene) + ", slots " + Get(() => def.Slots.Count));
		}
		if (data != null)
		{
			sb.AppendLine("  data: refreshes " + Get(() => data.NumRefresh) + ", slots " + Get(() => data.Slots.Count));
		}
		yield return false;
		var items = s.shelfItems;
		var shelves = s.Shelves;
		int n = Math.Max(items != null ? items.Length : 0, shelves != null ? shelves.Count : 0);
		for (int i = 0; i < n; i++)
		{
			Try("shelf", () =>
			{
				GameObject shelf = shelves != null && i < shelves.Count ? shelves[i] : null;
				GameObject g = items != null && i < items.Length ? items[i] : null;
				sb.AppendLine("  shelf " + i + ": spot " + (shelf != null ? PathOf(shelf.transform, 4) + " at " + V(shelf.transform.position) : "none"));
				sb.AppendLine("    slot data: " + SlotText(data, def, i));
				if (g == null)
				{
					sb.AppendLine("    item object: none");
					return;
				}
				ShelfItem(sb, g);
				int k = 0;
				foreach (Transform t in g.GetComponentsInChildren<Transform>(true))
				{
					if (++k > 10)
					{
						sb.AppendLine("      ... more objects");
						break;
					}
					WriteNode(sb, t, g.transform, 3);
				}
			});
			yield return false;
		}
		Block("SHOP", why + ": " + Get(() => s.ShopName), sb);
	}

	private static void ShelfItem(StringBuilder sb, GameObject g)
	{
		Mdl.Items.ItemScript s = g.GetComponentInChildren<Mdl.Items.ItemScript>(true);
		sb.AppendLine("    item object: " + PathOf(g.transform, 4) + " at " + V(g.transform.position) + ", scale " + V(g.transform.lossyScale) + ", layer " + LayerMask.LayerToName(g.layer) + ", its ItemScript " + (s != null ? Name(s.Item.ItemID) : "none"));
	}

	private static string SlotText(Definitions.Activities.ShopData data, Definitions.Shops.Shop def, int i)
	{
		if (data == null)
		{
			return "no shop data";
		}
		Definitions.Activities.ShopSlot slot = null;
		for (int k = 0; k < data.Slots.Count; k++)
		{
			if (data.Slots[k] != null && data.Slots[k].SlotId == i)
			{
				slot = data.Slots[k];
			}
		}
		if (slot == null)
		{
			return "no slot " + i;
		}
		ItemAmount a = slot.Item;
		string s = (a != null ? Name(a.Item.ItemID) + ", amount " + a.Amount : "empty") + ", HasLimit " + slot.HasLimit + ", MaxAmount " + slot.MaxAmount;
		if (def != null && i < def.Slots.Count)
		{
			Definitions.Shops.ShopSlot d = def.Slots[i];
			s += ", defined limit " + Get(() => d.HasLimit ? d.LimitAmount.ToString() : "none") + ", currency " + Name(d.CurrencyId);
			if (a != null)
			{
				s += ", price " + PriceOf(a.Item.ItemID, d.CurrencyId);
			}
		}
		return s;
	}

	private static string PriceOf(int item, int currency)
	{
		return Get(() => ItemPriceDatabases.TryGetPrice(Item.New(item), Item.New(currency), out int price) ? price.ToString() : "none in this currency");
	}

	// ---- store displays (Scrooge's store): not a ShoppingStall

	private static void ListDisplays()
	{
		long t = Stopwatch.GetTimestamp();
		var found = UnityEngine.Object.FindObjectsByType<Display>(FindObjectsInactive.Include, FindObjectsSortMode.None);
		double ms = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;
		searchSlow |= ms > 5.0;
		var fresh = new List<Display>();
		foreach (Display d in found)
		{
			// (its slots are filled after it is made: one still empty is looked at again)
			if (d != null && d._slotList != null && !displaysDone.Contains(d.GetInstanceID()))
			{
				displaysDone.Add(d.GetInstanceID());
				fresh.Add(d);
			}
		}
		if (fresh.Count > 0)
		{
			Plugin.L.LogInfo("Pickup record: " + fresh.Count + " new store displays (search took " + ms.ToString("F1") + " ms)");
			jobs.Add(("store displays", WriteDisplays(fresh)));
		}
	}

	private static IEnumerator<bool> WriteDisplays(List<Display> list)
	{
		foreach (Display d in list)
		{
			if (d == null || d.WasCollected)
			{
				continue;
			}
			var sb = new StringBuilder();
			Try("store display", () =>
			{
				sb.AppendLine("  path " + PathOf(d.transform) + " at " + V(d.transform.position) + ", index " + d.Index + ", owner " + Name(d.CurrentOwnerItem.ItemID) + ", building " + Name(d.CurrentBuildingItem.ItemID) + ", any item available " + Get(() => d.HasAnySlotItemAvailable)
					+ ", task " + Get(() => d.InteractWithDisplayTask?.name));
				var spots = d.TryCast<StoreShelf>()?.SlotPositions;
				for (int i = 0; spots != null && i < spots.Length; i++)
				{
					sb.AppendLine("  StoreShelf.SlotPositions " + i + ": " + (spots[i] != null ? PathOf(spots[i], 3) + " at " + V(spots[i].position) : "none"));
				}
			});
			yield return false;
			var slots = d._slotList;
			for (int i = 0; i < slots.Length; i++)
			{
				Try("store display slot", () =>
				{
					Display.SlotInfo s = slots[i];
					Definitions.Displays.DisplaySlot ds = s?.Data?.DisplaySlot;
					int item = ds?.Item != null ? ds.Item.Item.ItemID : 0;
					sb.AppendLine("  slot " + i + ": " + Name(item) + ", amount " + Get(() => ds?.Item?.Amount) + ", IsAvailable " + Get(() => ds?.IsAvailable) + ", currency " + Get(() => Name(ds?.CurrencyId ?? 0)) + ", price " + (ds != null ? PriceOf(item, ds.CurrencyId) : "?"));
					if (s?.GO != null)
					{
						int k = 0;
						foreach (Transform t in s.GO.GetComponentsInChildren<Transform>(true))
						{
							if (++k > 6)
							{
								break;
							}
							WriteNode(sb, t, s.GO.transform, 2);
						}
					}
				});
				yield return false;
			}
			Block("DISPLAY", Get(() => d.GetIl2CppType().Name), sb);
		}
	}

	// ---- shelf events and the buying panel

	private static void ShelfClickedPost(ShoppingStall __instance, GameObject itemClicked)
	{
		if (!on || full)
		{
			return;
		}
		Try("ShoppingStall.OnShelfClicked", () => Line("SHELFCLICK", Get(() => __instance.ShopName) + ", " + (itemClicked != null ? PathOf(itemClicked.transform, 5) + ", components: " + Components(itemClicked) : "nothing")));
	}

	private static void ShelfEventPost(StallShelfInteractionEventArgs e)
	{
		if (!on || full || e == null)
		{
			return;
		}
		Try("StallShelfInteractionEvent", () => Line("SHELFEVENT", "interaction: " + ShelfEvent(e)));
	}

	private static void ShelfHoverPost(StallShelfInteractionEventArgs e)
	{
		if (!on || full)
		{
			return;
		}
		Try("StallShelfHoverEvent", () =>
		{
			// (comes every frame the pointer moves over it)
			int id = e != null && e.Shelf != null ? e.Shelf.GetInstanceID() : 0;
			if (id == hovered)
			{
				return;
			}
			hovered = id;
			Line("SHELFEVENT", "hover: " + (id != 0 ? ShelfEvent(e) : "nothing"));
		});
	}

	private static string ShelfEvent(StallShelfInteractionEventArgs e)
	{
		return "stall " + Get(() => e.Stall?.ShopName) + ", item " + Get(() => Name(e.Item.ItemID)) + ", shelf " + Get(() => PathOf(e.Shelf?.transform, 5));
	}

	private static void ShopMenuTop(string top)
	{
		Menu m = ScreenPlace.TopMenuRef;
		amount = m != null ? m.GetComponentInChildren<ItemAmountSelector>(true) : null;
		amountText = "";
		if (top != "RemiShopMenu" && top != "GardeningStallMenu")
		{
			return;
		}
		RemiShopMenu remi = m?.TryCast<RemiShopMenu>();
		GardeningStallMenu garden = m?.TryCast<GardeningStallMenu>();
		panel = remi != null ? remi._mcShelfItemInfoContent : garden != null ? garden._mcShelfItemInfoContent : null;
		panelText = "";
		shopMenu = m;
		shopMenuAt = Time.unscaledTime;
	}

	// a second after the menu opened, or once it knows its stall
	private static void ShopMenuStall()
	{
		if (shopMenu == null || shopMenu.WasCollected || Time.unscaledTime < shopMenuAt + 1f)
		{
			return;
		}
		RemiShopMenu remi = shopMenu.TryCast<RemiShopMenu>();
		ShoppingStall s = remi != null ? remi._currentStall : shopMenu.TryCast<GardeningStallMenu>()?.CurrentStall;
		if (s != null)
		{
			jobs.Add(("shopping stall", WriteShop(s, "its menu is open")));
			shopMenu = null;
		}
		else if (Time.unscaledTime > shopMenuAt + 10f)
		{
			Line("SHOP", "the shop menu has no stall after 10 s");
			shopMenu = null;
		}
	}

	private static void ShopTick()
	{
		ShopMenuStall();
		if (panel != null && !panel.WasCollected)
		{
			string now = !panel.IsVisible ? "hidden" : "item " + Name(panel._item.ItemID) + ", selected " + panel._selectedAmount + ", most " + panel._maxAmount + ", price each " + panel._price + " of " + Name(panel._currencyItem.ItemID)
				+ ", NotEnoughCurrency " + panel.NotEnoughCurrency + ", buy button " + Live(panel._btnBuy) + ", texts: title " + Label(panel._tfItemTitle) + ", selected " + Label(panel._tfSelectedAmount) + ", in the bag " + Label(panel._tfInventoryAmount)
				+ ", buy label " + Label(panel._tfBuyLabel) + ", button " + Label(panel._btnBuy);
			if (now != panelText)
			{
				panelText = now;
				Line("SHOPPANEL", now);
			}
		}
		if (amount != null && !amount.WasCollected)
		{
			string now = !amount.isActiveAndEnabled ? "hidden" : "count " + Label(amount._countLabel) + ", least " + amount._min + ", ok button " + Live(amount._btnValidation) + ", for " + amount.AssociatedMenu;
			if (now != amountText)
			{
				amountText = now;
				Line("AMOUNT", ScreenPlace.TopMenu + ": " + now);
			}
		}
	}

	private static string Live(Component button)
	{
		if (button == null)
		{
			return "none";
		}
		Selectable s = button.GetComponentInChildren<Selectable>(true);
		return (s != null ? (s.interactable ? "live" : "off") : "no Selectable") + (button.gameObject.activeInHierarchy ? "" : " (hidden)");
	}
}
