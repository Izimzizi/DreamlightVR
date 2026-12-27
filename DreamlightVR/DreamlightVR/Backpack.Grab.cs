using System;
using System.Collections.Generic;
using Mdl.Avatar;
using Mdl.Grid;
using Mdl.Systems;
using Mdl.Ui;
using Meta;
using Meta.Grids;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Picking up and shopping by hand ([UI] HandPickup, first person): items on the ground and goods on a shop's shelves
// (which ones: Backpack.Goods.cs) taken with a hand, near (the hand at it) or far (an empty hand pointing at it).
//
// Taking one changes nothing in the game: the hand gets a copy (ItemModel of the object as it stands there, real size,
// turning with the hand); a ground item's own object is only not drawn meanwhile, a shelf keeps its item. The game acts
// when it is stowed: let go over the shoulder (where the backpack is taken from) or over the open bag:
//  - from the ground: the request PickUpAction sends after its animation (Client.PickUpItem: grid, object, item);
//  - from a shelf: the stall's own ShoppingStall.BuyItem, as the flat panel calls it. It needs neither the stall's
//    interaction nor an open panel.
// Let go anywhere else, or refused by the game: it flies back and the ground item is drawn again.
//
// A shelf's item: one per grab; the other hand gripping the copy and pulling apart sets how many (small numbers slowly,
// large ones faster: MoreFor), up to what the slot, the coins and the bag allow.
//
// Everything else that uses a grip goes first (this runs after it: VrHost). An error puts everything back; after five
// the hands leave the world alone until the next start (the game's own ways always work).
internal static partial class Backpack
{
	private enum Phase { Held, Stowing, Back }

	private sealed class Grab
	{
		public Hand H;
		public Goods G;
		public Phase P;
		// its middle; what turns to you (the amount) in front of it
		public Transform T, Face;
		public TextMeshPro Count;
		public int Amount = 1, Most = 1, Shown = -1;
		// where it was (its middle), and how large it is (world)
		public Vector3 Home;
		public Quaternion HomeTurn, Turn;
		// where the hand holds it (Backpack.Hold.cs)
		public HoldPoint Hold;
		public float Half;
		// taken / let go / refused at; from there it flies
		public float At, PhaseAt, PullTime;
		public Vector3 From;
		public Quaternion FromTurn;
		public float Size = 1f, FromSize = 1f;
		public bool Shake;
		// the ground object's renderers that aren't drawn meanwhile
		public List<Renderer> Hidden;
		// let go while the VR settings were open: back, not stowed
		public bool Paused;
		// the other hand sets the amount
		public bool Splitting;
		public float SplitFrom;
		public float SplitBase;
		// the game's answer to the stow
		public Func<Answer> Ask;
	}

	private sealed class Answer
	{
		public bool Ok;
		public string Result, Why;
	}

	private sealed class CardWish
	{
		public string Key;
		public ItemText Text;
		public Vector3 At;
	}

	private const float AnswerWait = 10f;

	private static readonly Grab[] grabs = new Grab[2];
	private static readonly List<Grab> allGrabs = new List<Grab>();
	private static readonly Goods[] pointed = new Goods[2];
	// the ring round an item a hand is at or points at (one per hand, kept)
	private static readonly SpriteRenderer[] halos = new SpriteRenderer[2];
	private static readonly Dictionary<int, float> stowedByHand = new Dictionary<int, float>();
	// ground objects picked up and still there a moment later (a flower's plant): drawn again then
	private static readonly List<(List<Renderer> R, float At)> showLater = new List<(List<Renderer>, float)>();
	private static CardWish cardWish;
	private static bool grabHooked, grabWasOn;
	private static int grabErrors;

	// that hand holds something from the world, or sets the amount of what the other holds (or could, gripping now)
	private static bool GrabHas(Hand h)
	{
		return grabs[(int)h] != null || crateHeld[(int)h] != null || Splits(h, out _);
	}

	private static bool Splits(Hand h, out Grab g)
	{
		g = grabs[(int)Other(h)];
		if (g == null || Gone(g.T))
		{
			return false;
		}
		return g.Splitting || g.G.OnShelf && held[(int)h] == null && (HandT(h).position - g.T.position).magnitude < SplitReach * VRRig.S + g.Half;
	}

	private static bool StowedByHand(int id) => stowedByHand.TryGetValue(id, out float until) && Time.unscaledTime < until;

	/// <summary>Each frame (VrHost), after everything else that takes a grip.</summary>
	public static void GrabTick()
	{
		bool on = Plugin.HandPickup.Value && grabErrors < 5;
		if (!on && !grabWasOn)
		{
			return;
		}
		try
		{
			VRRig rig = VRRig.I;
			if (!on || !VRRig.Ready || rig == null || rig.Head == null)
			{
				grabWasOn = false;
				DropAll("switched off");
				return;
			}
			grabWasOn = true;
			if (!grabHooked)
			{
				grabHooked = true;
				VRRig.PoseUpdated += GrabPlace;
			}
			SortObjects();
			AnswerTick();
			ShowLaterTick();
			if (SettingsMenu.Open)
			{
				// what is held stays, to look at while its place in the hand is tuned
				Unpoint();
				cardWish = null;
				foreach (Grab g in grabs)
				{
					if (g != null)
					{
						g.Paused = true;
						g.Splitting = false;
					}
				}
				return;
			}
			bool play = rig.TrackingValid && Game.FirstPerson && !Game.InMenu && !Game.BuildMode && !PresentActive && !ItemCalibration.Active && !FingerEditor.Active;
			if (!play)
			{
				Unpoint();
				cardWish = null;
				foreach (Hand h in new[] { Hand.Main, Hand.Off })
				{
					if (grabs[(int)h] != null)
					{
						GoBack(grabs[(int)h], "a menu, or not in your own view");
					}
				}
				return;
			}
			float now = Time.unscaledTime;
			NearTick(now);
			foreach (Hand h in new[] { Hand.Main, Hand.Off })
			{
				if (grabs[(int)h] != null)
				{
					HoldTick(grabs[(int)h]);
				}
			}
			foreach (Hand h in new[] { Hand.Main, Hand.Off })
			{
				PointTick(h);
			}
			WishCard();
		}
		catch (Exception ex)
		{
			GrabFailed("tick", ex);
		}
	}

	private static void GrabFailed(string what, Exception ex)
	{
		grabErrors++;
		Plugin.L.LogWarning("Pickup: " + what + " failed, everything goes back; the game's own way still works"
			+ (grabErrors >= 5 ? " (fifth error: picking up by hand is off until the next start)" : "") + ": " + ex);
		DropAll("an error");
	}

	// everything back at once, no flying
	private static void DropAll(string why)
	{
		if (allGrabs.Count > 0)
		{
			Plugin.L.LogInfo("Pickup: " + allGrabs.Count + " item(s) put back: " + why);
		}
		foreach (Grab g in allGrabs)
		{
			EndGrab(g);
		}
		allGrabs.Clear();
		grabs[0] = grabs[1] = null;
		foreach (var s in showLater)
		{
			Draw(s.R);
		}
		showLater.Clear();
		Unpoint();
		if (noAway && state == State.Away && !Gone(noLabel))
		{
			noLabel.gameObject.SetActive(false);
		}
		if (cardWish != null)
		{
			cardWish = null;
			if (infoCard != null && !infoCard.WasCollected)
			{
				infoCard.gameObject.SetActive(false);
			}
			infoShown = 0;
			Watch.ItemCardUp = false;
		}
	}

	// ---- a free hand: what it is at or points at

	private static bool GrabFree(Hand h)
	{
		if (OwnsHand(h) || held[(int)h] != null || HeldItem.HandHoldsTool(h) || HeldItem.FloatTakes(h, out _) || HeldItem.SecondTakes(h) || ToolReel.Held || ToolRing.WheelOpen
			|| ChestPhone.OwnsHand(h) || PhoneCamera.OwnsTrigger(h) || Gestures.OverShoulder(h, 0f))
		{
			return false;
		}
		return h != Hand.Off || !Tablet.Held && !Tablet.SpotNearer(float.MaxValue);
	}

	private static void PointTick(Hand h)
	{
		int i = (int)h;
		Goods was = pointed[i];
		bool near = false;
		Goods g = GrabFree(h) ? Find(h, out near) : null;
		pointed[i] = g;
		if (g != null && g != was)
		{
			// as the bag's hover
			Controls.Haptic(h, 0.25f, 0.02f);
		}
		if (!Controls.Pressed(h, Btn.Grip))
		{
			return;
		}
		if (g != null)
		{
			pointed[i] = null;
			Take(h, g, near);
		}
		else if (GrabFree(h))
		{
			CheckMissed(HandT(h).position);
		}
	}

	private static void Unpoint()
	{
		pointed[0] = pointed[1] = null;
		HaloPlace();
	}

	// the item the hand is at (the nearest), else the one it points at (the least beside it)
	private static Goods Find(Hand h, out bool near)
	{
		float s = VRRig.S;
		Vector3 hand = HandT(h).position;
		Transform aim = h == Hand.Main ? VRRig.I.MainAim : VRRig.I.OffAim;
		Vector3 dir = aim.forward, from = aim.position;
		float reach = Plugin.PickupNearReach.Value * s, range = Plugin.PickupFarRange.Value * s, cone = Plugin.PickupCone.Value;
		Goods at = null, far = null;
		float best = reach, beside = cone;
		foreach (Goods g in nearGoods)
		{
			if (Gone(g.G) || allGrabs.Exists(x => x.G == g && (!g.OnShelf || x.P == Phase.Held)))
			{
				continue;
			}
			float d = (Within(hand, g) - hand).magnitude;
			if (d <= best && MayTake(g))
			{
				best = d;
				at = g;
			}
			if (at != null || range <= 0f)
			{
				continue;
			}
			float along = Mathf.Clamp(Vector3.Dot(g.Centre - from, dir), 0f, range);
			Vector3 to = Within(from + dir * along, g) - from;
			if (to.magnitude > range)
			{
				continue;
			}
			float angle = to.sqrMagnitude > 1e-6f ? Vector3.Angle(dir, to) : 0f;
			if (angle < beside && MayTake(g))
			{
				beside = angle;
				far = g;
			}
		}
		near = at != null;
		return at ?? far;
	}

	// the point of its box nearest to p
	private static Vector3 Within(Vector3 p, Goods g) => Vector3.Max(g.Min, Vector3.Min(g.Max, p));

	// ---- taking it

	private static void Take(Hand h, Goods goods, bool near)
	{
		// asked again: this is the moment it counts
		goods.AskedAt = -10f;
		if (!MayTake(goods))
		{
			return;
		}
		var g = new Grab { H = h, G = goods, At = Time.unscaledTime };
		allGrabs.Add(g);
		grabs[(int)h] = g;
		Transform o = goods.G.transform;
		float s = VRRig.S, scale = o.lossyScale.x;
		GameObject go = new GameObject("VR_Grab");
		g.T = go.transform;
		Transform m = ItemModel(goods.G, g.T, scale / s, "in the world: item " + goods.Id, true);
		Vector3 middle = m != null ? modelBox.center : Vector3.zero;
		g.Home = o.TransformPoint(middle);
		g.HomeTurn = o.rotation;
		g.Half = goods.Largest * 0.5f;
		g.Turn = Quaternion.Inverse(HandT(h).rotation) * g.HomeTurn;
		// (one the hand is at has no way to fly)
		g.PullTime = near ? Mathf.Min(0.08f, Plugin.PickupPullTime.Value) : Plugin.PickupPullTime.Value;
		GameObject face = new GameObject("Face");
		g.Face = face.transform;
		g.Face.SetParent(g.T, false);
		g.Count = CountBadge(g.Face, Plugin.BackpackItemSize.Value);
		ToPanelLayer(g.T);
		g.T.localScale = new Vector3(s, s, s);
		g.T.position = g.Home;
		g.T.rotation = g.HomeTurn;
		g.Hold = FindHold(g.T, m, Quaternion.Inverse(g.HomeTurn) * PalmOut(h, out _));
		if (goods.OnShelf)
		{
			g.Most = goods.Facts.Limit;
		}
		else
		{
			g.Amount = GroundAmount(goods);
			g.Hidden = Hide(goods.G);
		}
		Controls.Haptic(h, 0.3f, 0.03f);
		float away = (g.Home - HandT(h).position).magnitude / s;
		Plugin.L.LogInfo("Pickup: took " + g.Amount + " x " + NameOf(goods.Id) + (goods.OnShelf ? " from shelf " + goods.Shelf + " of " + goods.Stall.ShopName + " (" + (goods.Facts.Free ? "free" : goods.Facts.Price + " each") + ")" : " from the ground")
			+ (near ? ", the hand at it" : ", pointing at it") + ", " + away.ToString("F2") + " m from the " + (h == Hand.Main ? "main" : "off") + " hand, " + goods.Largest.ToString("F2") + " m large" + (m == null ? ", no model" : "") + "; held " + g.Hold.How);
	}

	private static int GroundAmount(Goods g)
	{
		GridObjectScript o = g.G.GetComponentInParent<GridObjectScript>();
		var a = Gone(o) ? null : o.GridObject?.State?.ItemAmountState;
		if (a == null)
		{
			return 1;
		}
		if (!Util.NullableInt(a, "amount_", out int? n))
		{
			Plugin.L.LogWarning("Pickup: the game's amount field wasn't found: a stack shows 1");
		}
		return Math.Max(1, n ?? 1);
	}

	private static List<Renderer> Hide(GameObject o)
	{
		var list = new List<Renderer>();
		foreach (Renderer r in o.GetComponentsInChildren<Renderer>(true))
		{
			if (!Gone(r) && !r.forceRenderingOff)
			{
				r.forceRenderingOff = true;
				list.Add(r);
			}
		}
		return list;
	}

	private static void Draw(List<Renderer> list)
	{
		if (list == null)
		{
			return;
		}
		foreach (Renderer r in list)
		{
			if (!Gone(r))
			{
				r.forceRenderingOff = false;
			}
		}
		list.Clear();
	}

	// ---- in the hand

	private static void HoldTick(Grab g)
	{
		Hand h = g.H;
		if (Gone(g.T))
		{
			// (its scene went away)
			allGrabs.Remove(g);
			grabs[(int)h] = null;
			EndGrab(g);
			return;
		}
		if (g.G.OnShelf ? Gone(g.G.Stall) : Gone(g.G.G) || !g.G.G.activeInHierarchy)
		{
			GoBack(g, "it is gone from its place");
			return;
		}
		SplitTick(g);
		if (Controls.Held(h, Btn.Grip))
		{
			g.Paused = false;
			return;
		}
		if (g.Paused)
		{
			GoBack(g, "let go in the VR settings");
			return;
		}
		string zone = StowZone(h);
		if (zone == null && !Gone(g.T) && PotRefusesGrab(h, g.T.position))
		{
			g.Shake = true;
			GoBack(g, "let go over the pot, not from the bag");
			return;
		}
		if (zone == null)
		{
			GoBack(g, "let go elsewhere");
			return;
		}
		Stow(g, zone);
	}

	// the place that hand lets go into the bag at, or null
	private static string StowZone(Hand h)
	{
		float more = Plugin.PickupStowZone.Value;
		if (Gestures.OverShoulder(h, more))
		{
			return "over the shoulder";
		}
		if (state != State.Away && flyStart < 0f && !Gone(root)
			&& ((HandT(h).position - BagCentre()).magnitude < (TakeReach + more) * VRRig.S || SpotAtHand(h) != null))
		{
			return "over the open bag";
		}
		return null;
	}

	// the other hand grips the copy of a shelf's item: pulling apart takes more, together fewer
	private static void SplitTick(Grab g)
	{
		if (!g.G.OnShelf)
		{
			return;
		}
		Hand o = Other(g.H);
		if (!g.Splitting)
		{
			if (Controls.Pressed(o, Btn.Grip) && Splits(o, out _))
			{
				g.Splitting = true;
				g.SplitFrom = (HandT(o).position - HandT(g.H).position).magnitude;
				// (the pull that gives the amount it has now)
				g.SplitBase = PullFor(g.Amount - 1);
				g.Most = MostToBuy(g.G.Facts);
				Controls.Haptic(o, 0.3f, 0.03f);
				Controls.Haptic(g.H, 0.3f, 0.03f);
				Plugin.L.LogInfo("Pickup: setting the amount of " + NameOf(g.G.Id) + ": from " + g.Amount + ", at most " + g.Most + " (slot " + g.G.Facts.Limit + ", then coins and room in the bag)");
			}
			return;
		}
		if (!Controls.Held(o, Btn.Grip))
		{
			g.Splitting = false;
			Plugin.L.LogInfo("Pickup: amount set to " + g.Amount);
			return;
		}
		float pulled = ((HandT(o).position - HandT(g.H).position).magnitude - g.SplitFrom) / VRRig.S;
		float want = Mathf.Clamp(1f + MoreFor(g.SplitBase + pulled), 1f, g.Most);
		int n = Mathf.RoundToInt(want);
		// (between two numbers it stays on the one it has)
		if (n != g.Amount && Mathf.Abs(want - g.Amount) > 0.65f || n != g.Amount && (n == 1 || n == g.Most))
		{
			g.Amount = n;
			Controls.Haptic(o, 0.15f, 0.015f);
		}
	}

	// how many more than one for hands pulled that far apart (real metres): 3 cm each for the first few, then ever faster
	// ([UI] PickupAmountGrowth; at 1: 5 more at 9 cm, 10 at 15 cm, 98 at 39 cm)
	private static float MoreFor(float pull)
	{
		float p = Mathf.Max(0f, pull), k = p / 0.15f;
		return p / 0.03f * (1f + k * k * Mathf.Max(0f, Plugin.PickupAmountGrowth.Value));
	}

	private static float PullFor(float more)
	{
		float lo = 0f, hi = 4f;
		for (int i = 0; i < 24; i++)
		{
			float mid = (lo + hi) * 0.5f;
			if (MoreFor(mid) < more)
			{
				lo = mid;
			}
			else
			{
				hi = mid;
			}
		}
		return more <= 0f ? 0f : hi;
	}

	// ---- into the bag: now the game acts

	private static void Stow(Grab g, string zone)
	{
		string what = g.Amount + " x " + NameOf(g.G.Id);
		if (g.G.OnShelf)
		{
			// (the shelf may have been filled with something else meanwhile)
			ShelfFacts was = g.G.Facts, f = ReadShelf(g.G, out string why);
			if (f == null || f.Price != was.Price || f.Free != was.Free)
			{
				Refuse(g, "The shelf has changed", f == null ? why : "its price has changed");
				return;
			}
			g.G.Facts = f;
			g.Ask = Buy(g);
		}
		else
		{
			g.Ask = PickUp(g);
		}
		Plugin.L.LogInfo("Pickup: stowed " + what + " " + zone + ", " + (g.G.OnShelf ? "asked to buy it" : "asked to pick it up"));
		Controls.Haptic(g.H, 0.4f, 0.05f);
		stowedByHand[g.G.Id] = Time.unscaledTime + AnswerWait;
		AddPlace("taken by hand", g.Home, g.G.Id, AnswerWait, false);
		Leave(g, Phase.Stowing);
	}

	// the request of PickUpAction after its animation
	private static Func<Answer> PickUp(Grab g)
	{
		GridObjectScript o = g.G.G.GetComponentInParent<GridObjectScript>();
		GridObject on = o.GridObject;
		PlayerAvatar p = Game.LocalPlayer;
		var client = SystemRoot.Instance.Client.MetaClient;
		var t = client.PickUpItem((uint)o.GridScript.GridID, on.ID, on.ItemID, p.AvatarCallOptions, Il2CppSystem.Threading.CancellationToken.None);
		return () =>
		{
			if (!t.IsCompleted)
			{
				return null;
			}
			if (t.IsFaulted || t.IsCanceled)
			{
				return new Answer { Result = t.IsCanceled ? "cancelled" : "failed: " + t.Exception?.Message, Why = "Can't be picked up" };
			}
			PickUpItem.Types.Result r = t.Result.Result;
			return new Answer
			{
				Ok = r == PickUpItem.Types.Result.Success,
				Result = r.ToString(),
				Why = r == PickUpItem.Types.Result.InventoryFull ? "Backpack is full" : "Can't be picked up",
			};
		};
	}

	// the call of the flat panel's buy button
	private static Func<Answer> Buy(Grab g)
	{
		// (BuyItem finds the slot by the shelf's spot)
		var t = g.G.Stall.BuyItem(g.G.Stall.Shelves[g.G.Shelf], g.Amount, Il2CppSystem.Threading.CancellationToken.None, false);
		return () =>
		{
			if (!t.IsCompleted)
			{
				return null;
			}
			if (t.IsFaulted || t.IsCanceled)
			{
				return new Answer { Result = t.IsCanceled ? "cancelled" : "failed: " + t.Exception?.Message, Why = "Can't be bought" };
			}
			ShopBuyItem.Types.Result r = t.Result.Result;
			return new Answer
			{
				Ok = r == ShopBuyItem.Types.Result.Success,
				Result = r.ToString(),
				Why = r switch
				{
					ShopBuyItem.Types.Result.NotEnoughCurrency => "Not enough coins",
					ShopBuyItem.Types.Result.InventoryFull => "Backpack is full",
					ShopBuyItem.Types.Result.NotEnoughItem or ShopBuyItem.Types.Result.SlotIsEmpty => "Not that many left",
					ShopBuyItem.Types.Result.MaximumOwnedReached => "You can't own more",
					_ => "Can't be bought",
				},
			};
		};
	}

	// the game's answers to what was stowed
	private static void AnswerTick()
	{
		for (int i = allGrabs.Count - 1; i >= 0; i--)
		{
			Grab g = allGrabs[i];
			if (g.P != Phase.Stowing)
			{
				continue;
			}
			float since = Time.unscaledTime - g.PhaseAt;
			Answer a = g.Ask();
			if (a == null)
			{
				if (since < AnswerWait)
				{
					continue;
				}
				a = new Answer { Result = "no answer in " + AnswerWait + " s", Why = "No answer from the game" };
			}
			Plugin.L.LogInfo("Pickup: the game's answer for " + g.Amount + " x " + NameOf(g.G.Id) + ": " + a.Result + ", after " + since.ToString("F2") + " s");
			if (!a.Ok)
			{
				stowedByHand.Remove(g.G.Id);
				Refuse(g, a.Why, a.Result);
				continue;
			}
			// (its place in the bag is noticed within a second or so: Backpack.Gains.cs)
			stowedByHand[g.G.Id] = Time.unscaledTime + 3f;
			if (g.G.OnShelf)
			{
				BoughtSound(g.G.Facts.Free);
			}
			else if (g.Hidden != null)
			{
				showLater.Add((g.Hidden, Time.unscaledTime + 1.5f));
				g.Hidden = null;
			}
			allGrabs.RemoveAt(i);
			EndGrab(g);
		}
	}

	private static void ShowLaterTick()
	{
		for (int i = showLater.Count - 1; i >= 0; i--)
		{
			if (Time.unscaledTime >= showLater[i].At)
			{
				Draw(showLater[i].R);
				showLater.RemoveAt(i);
			}
		}
	}

	// the flat panel's own sounds, if the game has it loaded
	private static void BoughtSound(bool free)
	{
		try
		{
			foreach (GardeningStallShelfItemInfoContent c in Resources.FindObjectsOfTypeAll<GardeningStallShelfItemInfoContent>())
			{
				var e = c == null ? null : free ? c._collectSFX : c._purchaseSFX;
				if (e != null && Game.LocalPlayer != null)
				{
					e.Post(Game.LocalPlayer.gameObject);
					return;
				}
			}
		}
		catch (Exception ex)
		{
			Warn("buy sound", ex);
		}
	}

	private static void Refuse(Grab g, string why, string log)
	{
		Plugin.L.LogInfo("Pickup: refused: " + NameOf(g.G.Id) + ": " + log);
		No(g.H, why);
		noAway = true;
		g.Shake = true;
		GoBack(g, "refused");
	}

	// ---- back to its place

	private static void GoBack(Grab g, string why)
	{
		Plugin.L.LogInfo("Pickup: " + NameOf(g.G.Id) + " goes back: " + why);
		Leave(g, Phase.Back);
	}

	private static void Leave(Grab g, Phase p)
	{
		if (grabs[(int)g.H] == g)
		{
			grabs[(int)g.H] = null;
		}
		g.Splitting = false;
		g.P = p;
		g.PhaseAt = Time.unscaledTime;
		if (!Gone(g.T))
		{
			g.T.gameObject.SetActive(true);
			g.From = g.T.position;
			g.FromTurn = g.T.rotation;
			g.FromSize = g.Size;
			SetCount(g.Count, 0);
		}
	}

	private static void EndGrab(Grab g)
	{
		Draw(g.Hidden);
		if (!Gone(g.T))
		{
			Object.Destroy(g.T.gameObject);
		}
	}

	// ---- what you see

	// the card: of what is in a hand from a shelf (its price for that many), else of what a hand is at or points at
	private static void WishCard()
	{
		if (CrateCard())
		{
			return;
		}
		foreach (Grab g in grabs)
		{
			if (g != null && g.G.OnShelf && !Gone(g.T))
			{
				// (while the pull changes the amount: built again ten times a second at most)
				string key = "held " + g.G.Stall.Pointer + " " + g.G.Shelf + " x" + g.Amount;
				if (cardWish == null || cardWish.Key != key && Time.unscaledTime >= cardAt)
				{
					cardAt = Time.unscaledTime + 0.1f;
					cardWish = new CardWish { Key = key, Text = ShelfText(g.G, g.Amount) };
				}
				cardWish.At = g.T.position + Vector3.up * g.Half;
				return;
			}
		}
		Goods p = pointed[0] ?? pointed[1];
		if (p == null || Gone(p.G))
		{
			cardWish = null;
			return;
		}
		string k = "at " + p.G.GetInstanceID() + " " + p.Id;
		if (cardWish == null || cardWish.Key != k)
		{
			cardWish = new CardWish { Key = k, Text = p.OnShelf ? ShelfText(p, 1) : TextsFor(p.Id) };
		}
		cardWish.At = new Vector3(p.Centre.x, p.Max.y, p.Centre.z);
	}

	private static float cardAt;

	// just before drawing
	private static void GrabPlace()
	{
		if (!grabWasOn)
		{
			return;
		}
		try
		{
			for (int i = allGrabs.Count - 1; i >= 0; i--)
			{
				Grab g = allGrabs[i];
				if (Gone(g.T))
				{
					if (g.P == Phase.Back)
					{
						allGrabs.RemoveAt(i);
						EndGrab(g);
					}
					continue;
				}
				if (!PlaceGrab(g))
				{
					allGrabs.RemoveAt(i);
					EndGrab(g);
				}
			}
			HaloPlace();
			NoTick();
			// (with the bag out it comes with the bag's items: CloudPlace)
			InfoPlace();
		}
		catch (Exception ex)
		{
			GrabFailed("place", ex);
		}
	}

	// false: it is back in its place
	private static bool PlaceGrab(Grab g)
	{
		float now = Time.unscaledTime, s = VRRig.S;
		Vector3 at;
		Quaternion turn;
		switch (g.P)
		{
			case Phase.Held:
			{
				float t = g.PullTime > 0f ? Mathf.Clamp01((now - g.At) / g.PullTime) : 1f;
				turn = HandT(g.H).rotation * g.Turn;
				at = Vector3.Lerp(g.Home, FistSpot(g.H) - turn * g.Hold.At * s, t * t * (3f - 2f * t));
				break;
			}
			case Phase.Stowing:
			{
				float t = Mathf.Clamp01((now - g.PhaseAt) / FlyTime);
				float e = t * t * (3f - 2f * t);
				Vector3 to = state != State.Away && !Gone(root) ? BagCentre() : BackSpot();
				at = Vector3.Lerp(g.From, to, e);
				turn = g.FromTurn;
				g.Size = Mathf.Lerp(g.FromSize, 0.05f, e);
				// in the bag: out of sight until the game has answered
				if (t >= 1f && g.T.gameObject.activeSelf)
				{
					g.T.gameObject.SetActive(false);
				}
				break;
			}
			default:
			{
				float since = now - g.PhaseAt - (g.Shake ? ShakeTime : 0f);
				float t = Mathf.Clamp01(since / Mathf.Max(0.05f, Plugin.PickupFlyBack.Value));
				if (t >= 1f)
				{
					return false;
				}
				float e = t * t * (3f - 2f * t);
				at = Vector3.Lerp(g.From, g.Home, e) + (since < 0f ? Shake(now - g.PhaseAt) : Vector3.zero);
				turn = Quaternion.Slerp(g.FromTurn, g.HomeTurn, e);
				g.Size = Mathf.Lerp(g.FromSize, 1f, e);
				break;
			}
		}
		g.T.position = at;
		g.T.rotation = turn;
		g.T.localScale = Vector3.one * (s * g.Size);
		Vector3 look = at - VRRig.I.Head.position;
		if (look.sqrMagnitude > 1e-6f)
		{
			// the amount in front of the item, facing you
			g.Face.position = at - look.normalized * Mathf.Min(g.Half, look.magnitude * 0.5f);
			g.Face.rotation = Quaternion.LookRotation(look, Vector3.up);
		}
		if (g.P == Phase.Held && g.Shown != g.Amount)
		{
			g.Shown = g.Amount;
			SetCount(g.Count, g.Amount);
		}
		return true;
	}

	// a thin ring round what a hand is at or points at ([UI] PickupRing: how strong, 0 none). The item itself is the
	// game's: never moved or grown
	private static void HaloPlace()
	{
		float strength = Mathf.Clamp01(Plugin.PickupRing.Value);
		for (int i = 0; i < 2; i++)
		{
			Goods p = pointed[i];
			bool show = strength > 0f && p != null && !Gone(p.G) && !(i == 1 && pointed[0] == p);
			SpriteRenderer r = halos[i];
			if (!show)
			{
				if (!Gone(r) && r.gameObject.activeSelf)
				{
					r.gameObject.SetActive(false);
				}
				continue;
			}
			if (Gone(r))
			{
				halos[i] = r = ThinRing("VR_GrabRing");
			}
			r.color = UiLook.Faded(UiLook.Frame, strength);
			r.gameObject.SetActive(true);
			Transform t = r.transform;
			Vector3 c = p.Centre, look = c - VRRig.I.Head.position;
			t.position = c;
			t.rotation = Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : Vector3.forward, Vector3.up);
			t.localScale = Vector3.one * (p.Largest * 1.15f / RingUnits);
		}
	}

	// the ring's sprite: RingUnits across, its line 1/80 of that
	private const float RingUnits = 2.56f;
	private static Sprite thinRing;

	// over the world: half of a ring round something on the ground would be in it
	private static SpriteRenderer ThinRing(string name)
	{
		if (Gone(thinRing))
		{
			thinRing = Shapes.Make(256, (u, v) => 2.2f - Mathf.Abs(new Vector2(u - 0.5f, v - 0.5f).magnitude * 256f - 124f));
		}
		GameObject g = new GameObject(name);
		g.layer = UiPass.Layer;
		SpriteRenderer r = g.AddComponent<SpriteRenderer>();
		r.sprite = thinRing;
		Material m = UiLook.OnTopMaterial(3000, Color.white);
		if (m != null)
		{
			r.sharedMaterial = m;
		}
		return r;
	}
}
