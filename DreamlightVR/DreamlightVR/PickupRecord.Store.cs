using System.Collections.Generic;
using System.Text;
using Definitions.Items;
using Definitions.Shops;
using Mdl.Buildings;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.UI;
using Display = Mdl.Buildings.Display;

namespace DreamlightVR;

// The pickup record's purchase at a store display (Scrooge's store; StoreDisplay.BuyItem): the display and slot, the
// menu it opens with its texts and buttons, the game's calls as they come (its dialogue's BuyItem action, then
// Display.OnSlotItemBought), and what the bag and the coins do (PickupRecord.World.cs). StoreDisplay.BuyItem itself takes
// a CancellationToken, a struct: it can't be patched.
internal static partial class PickupRecord
{
	private static Display store;
	private static float storeAt = -1000f;
	private static string storeText = "";
	private static readonly HashSet<string> storeMenus = new HashSet<string>();

	private static void StoreStart(Display d)
	{
		store = d;
		storeAt = Time.unscaledTime;
		storeText = "";
		Line("STORE", d.GetIl2CppType().Name + " index " + d.Index + ", building " + Name(d.CurrentBuildingItem.ItemID) + ", at hand: " + Get(() => SlotText(d.CurrentInteractibleSlot?.Data)));
	}

	private static string SlotText(DisplaySlotData s)
	{
		Definitions.Displays.DisplaySlot d = s?.DisplaySlot;
		if (d == null)
		{
			return "no slot";
		}
		int item = d.Item != null ? d.Item.Item.ItemID : 0;
		return "slot " + Get(() => SlotIndex(s)) + ", " + Name(item) + ", amount " + Get(() => d.Item?.Amount) + ", available " + d.IsAvailable + ", currency " + Name(d.CurrencyId)
			+ ", price " + Get(() => ItemPriceDatabases.TryGetPrice(Item.New(item), Item.New(d.CurrencyId), out int price) ? price.ToString() : "none in this currency");
	}

	private static object SlotIndex(DisplaySlotData s)
	{
		Display c = s.DisplayContainer;
		for (int i = 0; i < c.SlotList.Length; i++)
		{
			if (c.SlotList[i]?.Data != null && c.SlotList[i].Data.Pointer == s.Pointer)
			{
				return i + " of " + c.SlotList.Length;
			}
		}
		return "not in the list";
	}

	private static bool AtStore => store != null && !store.WasCollected && Time.unscaledTime - storeAt < 120f;

	private static void StoreBuyPost(Assets.Scripts.Requests.Actions.BuyItem __instance)
	{
		if (!on || full)
		{
			return;
		}
		Try("BuyItem.DoActionAsync", () => Line("STOREBUY", "the dialogue's BuyItem action runs, " + Get(() => __instance.GetIl2CppType().FullName) + "; at hand: " + Get(() => SlotText(store?.CurrentInteractibleSlot?.Data))));
	}

	private static void StoreBoughtPost(Display __instance, DisplaySlotData slotItemBought)
	{
		if (!on || full)
		{
			return;
		}
		Try("Display.OnSlotItemBought", () => Line("STOREBUY", "OnSlotItemBought: " + __instance.GetIl2CppType().Name + " index " + __instance.Index + ", " + SlotText(slotItemBought)));
	}

	// a menu opened from a display: its objects, once per kind
	private static void StoreMenuTop(string top)
	{
		Menu m = ScreenPlace.TopMenuRef;
		if (AtStore && m != null && top != "" && storeMenus.Add(top))
		{
			jobs.Add(("store menu", WriteStoreMenu(m, top)));
		}
	}

	private static IEnumerator<bool> WriteStoreMenu(Menu m, string top)
	{
		// (its texts come in a moment later)
		float at = Time.unscaledTime + 1f;
		while (Time.unscaledTime < at)
		{
			yield return true;
		}
		if (m == null || m.WasCollected)
		{
			yield break;
		}
		var sb = new StringBuilder();
		IEnumerator<bool> walk = Walk(sb, m.transform, 500);
		while (walk.MoveNext())
		{
			yield return false;
		}
		Block("STOREMENU", top, sb);
	}

	// twice a second at a display: the texts you see and the buttons, when they change
	private static void StoreTick()
	{
		if (!AtStore)
		{
			return;
		}
		Menu m = ScreenPlace.TopMenuRef;
		if (m == null || m.WasCollected || !Game.InMenu)
		{
			return;
		}
		storeAt = Time.unscaledTime;
		var parts = new List<string>();
		foreach (TMPro.TMP_Text t in m.GetComponentsInChildren<TMPro.TMP_Text>(false))
		{
			if (!string.IsNullOrWhiteSpace(t.text))
			{
				parts.Add(PathOf(t.transform, 2) + " \"" + Clip(t.text, 80) + "\"");
			}
		}
		foreach (Selectable b in m.GetComponentsInChildren<Selectable>(false))
		{
			parts.Add("[" + b.name + (b.interactable ? "" : " off") + "]");
		}
		string now = string.Join("; ", parts);
		if (now != storeText)
		{
			storeText = now;
			Line("STORETEXT", ScreenPlace.TopMenu + ": " + Clip(now, 1500));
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
