using System;
using System.Collections.Generic;
using Definitions.Items;
using HarmonyLib;
using Mdl.Activities;
using Mdl.Items;
using Mdl.Navigation;
using Mdl.Systems;
using Mdl.Ui;
using Mdl.Utils;
using Meta;
using TMPro;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Items gained in play fly into the backpack ([UI] BackpackGainFlight) with a label on them ([UI] PickupLabel), and
// can show on the watch ([UI] WatchItemCard2, off by default).
//
// How a gain is noticed: the backpack's contents (BackpackContent.LocalPlayerBackpack, every slot, the companion's
// too) are added up per item four times a second and compared with the last count. Every method an item passes
// through on its way in (PickUpAction.DisplayPickUpGizmo, HudGainItemNotif.OnItemAdded,
// AudioCharacterController.SetPickupSwitch) takes the Item struct, and methods with struct arguments break when
// patched. So a gain is anything new in the bag: picked up, harvested, fished, mined, dug, given, a reward, or taken
// from a chest. An item the game drops because the bag is full never arrives, so it doesn't fly. The counting goes
// on in menus and while you do something (the game's PlayerMovement controls are off then, which Game.InMenu counts
// as a menu: watch17 lost every pick-up to that); while the bag is out the gains are only counted (its slots show
// them).
//
// Where it came from (Places): the game doesn't say, so the places things are taken from are remembered as they
// happen, all from postfixes on methods taking no structs, and a gain takes the newest fitting one:
//  - AutomaticPickup.Start: an item the world drops for you (mining, digging, harvest drops, trees, rewards in the
//    world) appears with this and flies to you on its own; its spot and item (ItemScript) are kept for 4 s.
//  - PlayerTask.Execute: anything you walk up to and do (pick up, harvest, pull a weed, open a chest, talk to a
//    villager); the target's spot (its PlayerTaskCollider) and item if it has one. Kept for 4 s, or for as long as
//    the menu or conversation it opened lasts (a chest, a villager's gift).
//  - FishingLine.UpdatePoints: the line's end while you fish, kept for 3 s.
// An item seen at a place goes with it; otherwise the newest place. With none, it starts at your main hand.
//
// The flight: the item's model (loaded and drawn as the bag draws its items: ItemModel) waits at the place for half
// a second with its label (name and "+n" in the shared notice look: Notice.Brief), then arcs up and over the
// shoulder on the bag's side and down to your back (0.6 s, longer from further), shrinking as it goes in; a light
// buzz on that side when it lands. The same item within 0.3 s flies as one.
internal static partial class Backpack
{
	private sealed class Gain
	{
		public int Id, Amount;
		public float Last;
	}

	private sealed class GainPlace
	{
		public string Kind;
		public Vector3 At;
		public int Id;
		public float Time, Until;
		public bool UntilMenuEnds;
	}

	private sealed class Flight
	{
		public string Prefab, Label;
		public AsyncOperationHandle<GameObject> Handle;
		public bool Loading, Loaded;
		public Transform T, Model, Tag;
		public TextMeshPro Text;
		public Notice Back;
		public Vector3 From;
		public float Made, Start = -1f, Time = 0.6f;
		public float Side;
	}

	private const float GainEvery = 0.25f, GainMerge = 0.3f, FlightSize = 0.12f, LabelHold = 0.5f;

	private static readonly Dictionary<int, int> gainCounts = new Dictionary<int, int>();
	private static readonly Dictionary<int, int> gainNow = new Dictionary<int, int>();
	private static readonly List<Gain> gains = new List<Gain>();
	private static readonly List<Flight> flights = new List<Flight>();
	private static readonly List<GainPlace> places = new List<GainPlace>();
	private static bool gainBase, menuSincePlace;
	private static float gainAt;
	private static int gainsLogged, placesLogged;

	public static void PatchGains(Harmony h)
	{
		Post(h, typeof(AutomaticPickup), "Start", nameof(DropPost));
		Post(h, typeof(PlayerTask), "Execute", nameof(TaskPost));
		Post(h, typeof(FishingLine), "UpdatePoints", nameof(LinePost));
	}

	private static void Post(Harmony h, Type t, string method, string post)
	{
		try
		{
			h.Patch(AccessTools.Method(t, method), postfix: new HarmonyMethod(typeof(Backpack), post));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Backpack: no " + t.Name + "." + method + " for where gains come from: " + ex.Message);
		}
	}

	private static bool Watching => (Plugin.BackpackGainFlight.Value || (Plugin.Watch.Value && Plugin.WatchItemCard.Value)) && VRRig.Ready;

	private static int ItemOn(GameObject g)
	{
		try
		{
			ItemScript s = g != null ? g.GetComponentInParent<ItemScript>() : null;
			return s != null ? s.Item.ItemID : 0;
		}
		catch
		{
			return 0;
		}
	}

	private static void AddPlace(string kind, Vector3 at, int id, float keep, bool untilMenu)
	{
		float now = Time.unscaledTime;
		places.Add(new GainPlace { Kind = kind, At = at, Id = id, Time = now, Until = now + keep, UntilMenuEnds = untilMenu });
		if (places.Count > 24)
		{
			places.RemoveAt(0);
		}
		if (placesLogged++ < 30)
		{
			Plugin.L.LogInfo("Backpack: a place things come from: " + kind + (id != 0 ? " (item " + id + ")" : "") + " at " + at.ToString("F2"));
		}
	}

	private static void DropPost(AutomaticPickup __instance)
	{
		try
		{
			if (Watching && __instance != null)
			{
				AddPlace("dropped for you", __instance.transform.position, ItemOn(__instance.gameObject), 4f, false);
			}
		}
		catch
		{
		}
	}

	private static void TaskPost(PlayerTask __instance)
	{
		try
		{
			if (!Watching || __instance == null || __instance.Avatar == null || __instance.Avatar.Pointer != Game.LocalPlayer?.Pointer)
			{
				return;
			}
			PlayerTaskCollider c = __instance.TaskCollider;
			if (c == null)
			{
				return;
			}
			string kind = __instance._action != null ? __instance._action.GetIl2CppType().Name : "task";
			menuSincePlace = false;
			AddPlace(kind, c.transform.position, ItemOn(c.gameObject), 4f, true);
		}
		catch
		{
		}
	}

	private static float lineAt;

	private static void LinePost(FishingLine __instance)
	{
		try
		{
			if (!Watching || __instance == null || Time.unscaledTime < lineAt)
			{
				return;
			}
			lineAt = Time.unscaledTime + 0.2f;
			LineRenderer r = __instance.GetComponent<LineRenderer>();
			if (r == null || r.positionCount == 0)
			{
				return;
			}
			Vector3 end = r.GetPosition(r.positionCount - 1);
			if (!r.useWorldSpace)
			{
				end = r.transform.TransformPoint(end);
			}
			GainPlace last = places.Count > 0 ? places[places.Count - 1] : null;
			if (last != null && last.Kind == "fishing line")
			{
				last.At = end;
				last.Time = Time.unscaledTime;
				last.Until = Time.unscaledTime + 3f;
			}
			else
			{
				AddPlace("fishing line", end, 0, 3f, false);
			}
		}
		catch
		{
		}
	}

	// the place a gain of item id came from, if one fits
	private static GainPlace PlaceFor(int id)
	{
		float now = Time.unscaledTime;
		GainPlace best = null;
		for (int i = places.Count - 1; i >= 0; i--)
		{
			GainPlace p = places[i];
			bool fresh = now <= p.Until || (p.UntilMenuEnds && menuSincePlace && Game.InMenu);
			if (!fresh)
			{
				continue;
			}
			if (p.Id == id && id != 0)
			{
				return p;
			}
			// (a drop of another item is that item's place)
			if (best == null && !(p.Kind == "dropped for you" && p.Id != 0))
			{
				best = p;
			}
		}
		return best;
	}

	// each frame (Tick, whatever the bag is doing)
	private static void GainTick()
	{
		if (Game.InMenu)
		{
			menuSincePlace = true;
		}
		else if (menuSincePlace)
		{
			// a menu or conversation a task opened has ended: its place is done with
			menuSincePlace = false;
			places.RemoveAll(p => p.UntilMenuEnds && Time.unscaledTime > p.Until);
		}
		if (!Watching)
		{
			gainBase = false;
			gains.Clear();
			FlightsTick();
			return;
		}
		float now = Time.unscaledTime;
		if (now >= gainAt)
		{
			gainAt = now + GainEvery;
			CountGains(now, state == State.Away);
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

	// keep: what went up is a gain (else only the counts are taken: the bag is out)
	private static void CountGains(float now, bool keep)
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
		if (gainBase && keep)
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
		GainPlace p = PlaceFor(g.Id);
		if (gainsLogged++ < 30)
		{
			Plugin.L.LogInfo("Backpack: gained item " + g.Id + " x " + g.Amount + " (" + name + ")" + (prefab == null ? ", no model" : "")
				+ ", from " + (p != null ? p.Kind + (p.Id == g.Id ? " (same item)" : "") + ", " + (Time.unscaledTime - p.Time).ToString("F1") + " s ago" : "your hand (no place known)"));
		}
		Watch.ItemCard(name, g.Amount, icon);
		if (!Plugin.Backpack.Value || !Plugin.BackpackGainFlight.Value || string.IsNullOrEmpty(prefab) || flights.Count >= 8)
		{
			return;
		}
		try
		{
			Transform hand = VRRig.I.MainHand;
			Transform head = VRRig.I.Head;
			Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
			Vector3 from = p != null ? p.At + Vector3.up * (0.3f * VRRig.S) : hand != null ? hand.position : head.position + yaw * new Vector3(0.2f, -0.3f, 0.3f) * VRRig.S;
			float far = (from - head.position).magnitude / VRRig.S;
			flights.Add(new Flight
			{
				Prefab = prefab,
				Label = (string.IsNullOrEmpty(name) ? "" : name + "  ") + "+" + g.Amount,
				Handle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)prefab),
				Loading = true,
				From = from,
				Made = Time.unscaledTime,
				Time = Mathf.Clamp(0.6f + (far - 1.5f) * 0.08f, 0.6f, 1.1f),
				Side = (Quaternion.Inverse(yaw) * ((hand != null ? hand.position : from) - head.position)).x < 0f ? -1f : 1f,
			});
		}
		catch (Exception ex)
		{
			Warn("gain flight " + prefab, ex);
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
				if (f.Loading && f.Handle.IsDone)
				{
					f.Loading = false;
					Build(f);
				}
				if (!f.Loading && f.T == null || f.T != null && f.T.WasCollected || now - f.Made > 5f)
				{
					EndFlight(f);
					flights.RemoveAt(i);
					continue;
				}
				if (f.T == null)
				{
					continue;
				}
				// the label first, at the place; then away (once loaded)
				if (f.Start < 0f && now - f.Made >= LabelHold)
				{
					f.Start = now;
				}
				float t = f.Start < 0f ? 0f : (now - f.Start) / f.Time;
				if (t >= 1f)
				{
					Controls.Haptic(f.Side < 0f ? Hand.Off : Hand.Main, 0.25f, 0.04f);
					EndFlight(f);
					flights.RemoveAt(i);
					continue;
				}
				FlightPlace(f, t);
			}
			catch (Exception ex)
			{
				Warn("gain flight", ex);
				EndFlight(f);
				flights.RemoveAt(i);
			}
		}
	}

	private static void Build(Flight f)
	{
		GameObject p = f.Handle.Status == AsyncOperationStatus.Succeeded ? f.Handle.Result : null;
		if (p == null)
		{
			return;
		}
		GameObject g = new GameObject("VR_GainFlight");
		KeepOnReset.Keep(g);
		Transform m = ItemModel(p, g.transform, FlightSize, f.Prefab);
		if (m == null)
		{
			Object.Destroy(g);
			return;
		}
		f.T = g.transform;
		f.Model = m;
		ToPanelLayer(f.T);
		if (Plugin.PickupLabel.Value == "OnItem" && !string.IsNullOrEmpty(f.Label))
		{
			GameObject tg = new GameObject("Tag");
			tg.layer = UiPass.Layer;
			f.Tag = tg.transform;
			f.Tag.SetParent(f.T, false);
			f.Text = UiLook.Text(f.Tag, f.Label, 0.16f, new Vector2(0.4f, 0.06f), Vector3.zero);
			UiLook.OnTop(f.Text, 4581);
			Vector2 pref = f.Text.GetPreferredValues(f.Label, 0.4f, 0f);
			f.Text.rectTransform.sizeDelta = new Vector2(Mathf.Min(0.4f, pref.x), pref.y);
			// what's left of the flight after it shows, so it stays readable to the end
			f.Back = Notice.Brief(f.Tag, 4579, f.Text, LabelHold + f.Time + 0.1f);
		}
		// it has waited for its model: the label's time starts now
		f.Made = Time.unscaledTime;
	}

	// at the place, then up and over the shoulder on its side (a curve through a point above it, as the bag's own way
	// back), shrinking; the label beside it, facing you, readable at the distance
	private static void FlightPlace(Flight f, float t)
	{
		float s = VRRig.S;
		float e = t * t * (3f - 2f * t);
		Transform head = VRRig.I.Head;
		Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
		Vector3 over = head.position + yaw * new Vector3(0.25f * f.Side, 0.25f, 0.05f) * s;
		Vector3 a = Vector3.Lerp(f.From, over, e), b = Vector3.Lerp(over, BackSpot(), e);
		f.T.position = Vector3.Lerp(a, b, e);
		f.T.localScale = Vector3.one * s;
		float far = (f.T.position - head.position).magnitude / s;
		// bigger the further it is (so the far ones are seen), then shrinking into the bag
		float size = Mathf.Max(1f, far * 0.6f) * Mathf.Lerp(1f, 0.15f, t * t);
		f.Model.localScale = Vector3.one * size;
		f.Model.localRotation = Quaternion.AngleAxis((Time.unscaledTime - f.Made) * 180f, Vector3.up);
		if (f.Tag != null)
		{
			float k = Mathf.Max(0.6f, far * 0.5f);
			f.Tag.localScale = Vector3.one * k;
			f.Tag.localPosition = Vector3.up * (FlightSize * size * 0.5f + 0.03f * k);
			Vector3 look = f.Tag.position - head.position;
			if (look.sqrMagnitude > 1e-6f)
			{
				f.Tag.rotation = Quaternion.LookRotation(look, Vector3.up);
			}
			f.Back?.Tick(f.Text);
		}
	}

	private static void EndFlight(Flight f)
	{
		f.Back?.Destroy();
		f.Back = null;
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
