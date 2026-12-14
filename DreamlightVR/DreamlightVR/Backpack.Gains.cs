using System;
using System.Collections.Generic;
using Definitions.Items;
using Mdl.Systems;
using Mdl.Ui;
using Mdl.Utils;
using Meta;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Items gained in play fly into the backpack ([UI] BackpackGainFlight) and show on the watch ([UI] WatchItemCard).
//
// How a gain is noticed: the backpack's contents (BackpackContent.LocalPlayerBackpack, every slot, the companion's
// too) are added up per item four times a second and compared with the last count. The game's own ways in don't
// reach us safely: its inventory events (ProfileEventDispatcher OnItemAdded / OnItemPickedUp, which HudGainItemNotif
// listens to on the same dispatcher) never reached our listeners (backpack8 / 9), and every method an item passes
// through (PickUpAction.DisplayPickUpGizmo, HudGainItemNotif.OnItemAdded, AudioCharacterController.SetPickupSwitch)
// takes the Item struct, and methods with struct arguments break when patched. So a gain is anything new in the bag:
// picked up, harvested, fished, mined, dug, given, a reward, or taken out of a chest. An item the game drops because
// the bag is full never arrives, so it doesn't fly.
//
// The flight: the item's model (loaded and drawn as the bag draws its items: ItemModel) starts at your main hand (the
// game doesn't tell us where the item was), arcs up and over the shoulder on the bag's side (the main hand's) and down
// to your back in 0.6 s, shrinking as it goes in, and a light buzz on that side when it lands. The same item again
// within 0.3 s flies with it as one (the count on the watch's card). While the bag is out nothing flies (its slots
// show the item), and in menus nothing flies; the counts are taken again then, so what came in meanwhile isn't flown
// later.
internal static partial class Backpack
{
	private sealed class Gain
	{
		public int Id, Amount;
		public float Last;
	}

	private sealed class Flight
	{
		public string Prefab;
		public AsyncOperationHandle<GameObject> Handle;
		public bool Loading;
		public Transform T;
		public Vector3 From;
		public float Start = -1f;
		public float Side;
	}

	private const float GainEvery = 0.25f, GainMerge = 0.3f, FlightTime = 0.6f, FlightSize = 0.12f;

	private static readonly Dictionary<int, int> gainCounts = new Dictionary<int, int>();
	private static readonly Dictionary<int, int> gainNow = new Dictionary<int, int>();
	private static readonly List<Gain> gains = new List<Gain>();
	private static readonly List<Flight> flights = new List<Flight>();
	private static bool gainBase;
	private static float gainAt;
	private static int gainsLogged;

	// each frame (Tick, whatever the bag is doing)
	private static void GainTick()
	{
		bool watching = (Plugin.BackpackGainFlight.Value || (Plugin.Watch.Value && Plugin.WatchItemCard.Value)) && VRRig.Ready;
		if (!watching || Game.InMenu || state != State.Away)
		{
			// counted again when it's time to watch: what came in meanwhile is in the bag already
			gainBase = false;
			gains.Clear();
			FlightsTick();
			return;
		}
		float now = Time.unscaledTime;
		if (now >= gainAt)
		{
			gainAt = now + GainEvery;
			CountGains(now);
		}
		for (int i = gains.Count - 1; i >= 0; i--)
		{
			if (now - gains[i].Last >= GainMerge)
			{
				Gain g = gains[i];
				gains.RemoveAt(i);
				Gained(g);
			}
		}
		FlightsTick();
	}

	private static void CountGains(float now)
	{
		ContainerInventory inv = BackpackContent.LocalPlayerBackpack;
		if (inv == null)
		{
			gainBase = false;
			return;
		}
		gainNow.Clear();
		int size = inv.Size;
		for (int i = 0; i < size; i++)
		{
			ContainerInventory.Types.Slot s = inv.GetSlot(i);
			if (s != null && s.Amount > 0)
			{
				int id = s.Item.ItemID;
				gainNow.TryGetValue(id, out int n);
				gainNow[id] = n + s.Amount;
			}
		}
		if (gainBase)
		{
			foreach (KeyValuePair<int, int> kv in gainNow)
			{
				gainCounts.TryGetValue(kv.Key, out int was);
				if (kv.Value > was)
				{
					Gain g = gains.Find(x => x.Id == kv.Key);
					if (g == null)
					{
						gains.Add(g = new Gain { Id = kv.Key });
					}
					g.Amount += kv.Value - was;
					g.Last = now;
				}
			}
		}
		gainCounts.Clear();
		foreach (KeyValuePair<int, int> kv in gainNow)
		{
			gainCounts[kv.Key] = kv.Value;
		}
		gainBase = true;
	}

	private static void Gained(Gain g)
	{
		string name = "", icon = null, prefab = null;
		try
		{
			IItemData d = ItemDatabase.Instance.GetItemData(new Item(g.Id));
			if (d != null)
			{
				name = Localized(d.DisplayName);
				icon = d.IconAddress;
				prefab = d.PrefabAddress;
			}
		}
		catch
		{
		}
		if (gainsLogged++ < 30)
		{
			Plugin.L.LogInfo("Backpack: gained item " + g.Id + " x " + g.Amount + " (" + name + ")" + (prefab == null ? ", no model" : ""));
		}
		Watch.ItemCard(name, g.Amount, icon);
		if (Plugin.Backpack.Value && Plugin.BackpackGainFlight.Value && !string.IsNullOrEmpty(prefab) && flights.Count < 8)
		{
			try
			{
				Transform hand = VRRig.I.MainHand;
				Transform head = VRRig.I.Head;
				Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
				flights.Add(new Flight
				{
					Prefab = prefab,
					Handle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)prefab),
					Loading = true,
					From = hand != null ? hand.position : head.position + yaw * new Vector3(0.2f, -0.3f, 0.3f) * VRRig.S,
					Side = hand != null && (Quaternion.Inverse(yaw) * (hand.position - head.position)).x < 0f ? -1f : 1f,
				});
			}
			catch (Exception ex)
			{
				Warn("gain flight " + prefab, ex);
			}
		}
	}

	private static void FlightsTick()
	{
		float now = Time.unscaledTime;
		for (int i = flights.Count - 1; i >= 0; i--)
		{
			Flight f = flights[i];
			try
			{
				if (f.Loading)
				{
					if (!f.Handle.IsDone)
					{
						continue;
					}
					f.Loading = false;
					GameObject p = f.Handle.Status == AsyncOperationStatus.Succeeded ? f.Handle.Result : null;
					if (p != null)
					{
						GameObject g = new GameObject("VR_GainFlight");
						KeepOnReset.Keep(g);
						Transform m = ItemModel(p, g.transform, FlightSize, f.Prefab);
						if (m != null)
						{
							f.T = g.transform;
							ToPanelLayer(f.T);
							f.Start = now;
						}
						else
						{
							Object.Destroy(g);
						}
					}
				}
				if (f.T == null || f.T.WasCollected || now - f.Start >= FlightTime)
				{
					if (f.T != null && !f.T.WasCollected)
					{
						Controls.Haptic(f.Side < 0f ? Hand.Off : Hand.Main, 0.25f, 0.04f);
					}
					EndFlight(f);
					flights.RemoveAt(i);
					continue;
				}
				FlightPlace(f, (now - f.Start) / FlightTime);
			}
			catch (Exception ex)
			{
				Warn("gain flight", ex);
				EndFlight(f);
				flights.RemoveAt(i);
			}
		}
	}

	// up and over the shoulder on its side (a curve through a point above it, as the bag's own way back), shrinking
	private static void FlightPlace(Flight f, float t)
	{
		float s = VRRig.S;
		float e = t * t * (3f - 2f * t);
		Transform head = VRRig.I.Head;
		Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
		Vector3 over = head.position + yaw * new Vector3(0.25f * f.Side, 0.25f, 0.05f) * s;
		Vector3 a = Vector3.Lerp(f.From, over, e), b = Vector3.Lerp(over, BackSpot(), e);
		f.T.position = Vector3.Lerp(a, b, e);
		f.T.localScale = Vector3.one * (s * Mathf.Lerp(1f, 0.15f, t * t));
		f.T.rotation = Quaternion.AngleAxis(t * 360f, Vector3.up) * yaw;
	}

	private static void EndFlight(Flight f)
	{
		if (f.T != null && !f.T.WasCollected)
		{
			Object.Destroy(f.T.gameObject);
		}
		f.T = null;
		try
		{
			MdlAddressables.Release(f.Handle);
		}
		catch
		{
		}
	}
}
