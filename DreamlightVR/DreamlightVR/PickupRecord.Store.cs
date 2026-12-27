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
// Display.OnSlotItemBought), and what the bag and the coins do (PickupRecord.World.cs). At the first display used in a
// store also every display there, one a frame: its slots' items and prices, places, colliders and models.
// StoreDisplay.BuyItem itself takes a CancellationToken, a struct: it can't be patched.
internal static partial class PickupRecord
{
	private static Display store;
	private static float storeAt = -1000f;
	private static string storeText = "";
	private static readonly HashSet<string> storeMenus = new HashSet<string>();

	private static readonly HashSet<string> storesWritten = new HashSet<string>();

	private static void StoreStart(Display d)
	{
		if (storesWritten.Add(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name + " " + d.gameObject.scene.name))
		{
			jobs.Add(("store displays", WriteDisplays(d.gameObject.scene.name)));
		}
		store = d;
		storeAt = Time.unscaledTime;
		storeText = "";
		Line("STORE", d.GetIl2CppType().Name + " index " + d.Index + ", building " + Name(d.CurrentBuildingItem.ItemID) + ", at hand: " + Get(() => SlotText(d.CurrentInteractibleSlot?.Data)));
	}

	private static IEnumerator<bool> WriteDisplays(string scene)
	{
		int n = 0;
		foreach (Display d in Object.FindObjectsByType<Display>(FindObjectsSortMode.None))
		{
			yield return true;
			if (d == null || d.WasCollected || d.gameObject.scene.name != scene)
			{
				continue;
			}
			n++;
			var sb = new StringBuilder();
			Try("a display", () => DisplayText(sb, d));
			Block("DISPLAY", d.GetIl2CppType().Name + " index " + d.Index + " " + PathOf(d.transform, 4), sb);
		}
		Line("STORE", n + " displays in " + scene);
	}

	private static void DisplayText(StringBuilder sb, Display d)
	{
		sb.Append("at ").Append(V(d.transform.position)).Append(", turned ").Append(V(d.transform.eulerAngles)).Append(", building ").Append(Name(d.CurrentBuildingItem.ItemID)).Append('\n');
		for (int i = 0; d.SlotList != null && i < d.SlotList.Length; i++)
		{
			var s = d.SlotList[i];
			sb.Append(Get(() => SlotText(s?.Data))).Append('\n');
			GameObject g = s?.GO;
			if (g == null)
			{
				sb.Append("  no object\n");
				continue;
			}
			sb.Append("  object ").Append(PathOf(g.transform, 3)).Append(g.activeInHierarchy ? "" : " (hidden)").Append(" at ").Append(V(g.transform.position)).Append(", turned ").Append(V(g.transform.eulerAngles)).Append(", scale ").Append(V(g.transform.lossyScale)).Append('\n');
			int more = 0;
			foreach (MeshFilter m in g.GetComponentsInChildren<MeshFilter>(true))
			{
				Renderer r = m.GetComponent<Renderer>();
				if (r != null && m.sharedMesh != null && more++ < 12)
				{
					sb.Append("  model ").Append(m.name).Append(" mesh ").Append(m.sharedMesh.name).Append(", box ").Append(V(r.bounds.size)).Append(" at ").Append(V(r.bounds.center)).Append(r.enabled ? "" : " (off)").Append('\n');
				}
			}
			foreach (SkinnedMeshRenderer m in g.GetComponentsInChildren<SkinnedMeshRenderer>(true))
			{
				sb.Append("  skinned ").Append(m.name).Append(", box ").Append(V(m.bounds.size)).Append(" at ").Append(V(m.bounds.center)).Append('\n');
			}
		}
		foreach (Collider c in d.GetComponentsInChildren<Collider>(true))
		{
			sb.Append("  collider ").Append(PathOf(c.transform, 3)).Append(' ').Append(c.GetIl2CppType().Name).Append(" layer ").Append(LayerMask.LayerToName(c.gameObject.layer)).Append(c.isTrigger ? " trigger" : "").Append(c.enabled ? "" : " (off)").Append(", box ").Append(V(c.bounds.size)).Append(" at ").Append(V(c.bounds.center)).Append("; ").Append(Components(c.gameObject)).Append('\n');
		}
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
