using System;
using System.Collections.Generic;
using Definitions.Items;
using HarmonyLib;
using Mdl.Avatar;
using Mdl.Ui;
using Mdl.Ui.PresentPopup;
using Mdl.Utils;
using TMPro;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Presents open in your hands ([UI] PresentsInHands), instead of the game's present menu (PresentPopUp: a clothing
// bag, a chest, a gift, opened from the backpack or given).
//
// What the game's code shows: the menu is pushed once the present has been opened (the bag's "item removed" and the
// contents' "item added" come first, watch17's log), so the items are already yours when it shows: it only shows them
// (PresentPopUpParam.Rewards; its RewardItems bundle of RewardItemViewModel: the item, its name and icon), plays the
// opening (OnScreenClicked: open, then reveal; SkipOpening), and offers Equip (PresentPopUp.Equip of the item's view
// model: clothing through AvatarCustomization.SelectClothes, a character skin, a companion, a tool skin;
// CanBeEquipped / IsEquipped say which) and Close (OnCloseClicked). Its Update reads any button: a click opens or
// skips, the cancel button closes.
//
// Here (postfix on PresentPopUp.OnPush and OnPop, prefix on its Update; no struct arguments): its canvases are
// switched off, every frame while it is open (watch20 did it once: the menu switches its canvases on again as it
// takes focus, and its item preview makes a canvas of its own later, Preview/_CameraDepthTexture, which the VR screen
// then drew: the flat menu was back), and given back when it closes, as for the hidden inventory (Backpack.Menu.cs);
// its Update doesn't run, so your buttons don't close it. The canvases alone weren't enough (watch21): most of the
// menu has no canvas of its own and is drawn by its parent's (UiRoot/PopupStack), which the VR screen then showed in
// its gameplay place, far off; so the menu is also drawn at no size (its scale 0) while it is open, given back after. The game isn't counted as in a menu meanwhile (Game, ScreenPlace) and both hands are the
// present's (OwnsHand).
//  - Opened from the backpack (already opened by the trigger hold there; to the game a clothing bag is a
//    "consumable"): the gift bag stays in your hand (its model kept, though the game has used the item up), the
//    backpack flies back to your back, and the present's items rise out of the gift bag and float above it, following
//    it gently. Let go of the gift bag and it floats where you left it; grip it to take it again. When the present is
//    done the gift bag shrinks away. Otherwise the present floats 0.45 m in front of you; one not opened yet opens with a trigger held at it for [UI] BackpackUseHold
//    (the same rumble and filling ring). The game's own opening and reveal sounds play.
//  - The items rise out of it in an arc in front of you as their models (as the bag draws its items; else their
//    icon on the item card, never spun), clothing as the garment itself (the avatar's male or female prefab, baked in
//    its bind pose, about 28 cm; its look is a material of its own, ClothingItemScript.materialRef, loaded apart from
//    the prefab, whose meshes carry only a plain white one (watch22), coloured as the game does,
//    AvatarClothingColorConfig with the item's ColorSettings), their name (the localised display name) in the shared
//    notice look above the one your hand is at; models turn only with [UI] BackpackHoverMotion Spin.
//  - Grip at one to take it. Hold it against your chest for 0.4 s (the ring fills): it is put on (the game's Equip;
//    refused, the "no", when the game says it can't be). Let go anywhere else: it goes away (backpack items over the
//    shoulder into the bag, the rest up and away to the wardrobe or storage they are already in), a light buzz.
//    Taking back a piece once put on isn't done: the game's code has no "take off" here, only the next Equip.
//  - When every item has gone (or 60 s without a hand near them), the game's own Close runs (OnCloseClicked), as the
//    flat Close button.
// Anything failing gives the flat menu back on the screen.
internal static partial class Backpack
{
	private sealed class Gift
	{
		public int Id, Amount;
		public string Name, Prefab, Icon;
		public IRewardItemViewModel Vm;
		public Transform T, Model;
		public TextMeshPro Label;
		public Transform LabelT;
		public Notice LabelBack;
		// a garment's own material, loading
		public AsyncOperationHandle<Material> MatHandle;
		public bool MatLoading;
		public ClothingColorSettings Colors;
		// its place over the gift bag (x across, y up, in the view's turn)
		public Vector3 Over;
		public float Size;
		public bool Card;
		public AsyncOperationHandle<GameObject> Handle;
		public bool Loading;
		public Vector3 Home;
		public Hand? HeldBy;
		public float ChestAt = -1f;
		public MeshRenderer[] Ring;
		// going away: since then, to where (backpack: over the shoulder)
		public float GoneAt = -1f;
		public bool ToBag;
		public Vector3 GoneFrom;
	}

	private static PresentPopUp present;
	private static readonly List<Gift> gifts = new List<Gift>();
	private static readonly List<Canvas> presentHidden = new List<Canvas>();
	private static Transform presentT;
	private static MeshRenderer[] presentRing;
	private static bool presentOpen, presentClosing;
	private static float presentAt, presentChargeAt = -1f, presentIdleAt;
	private static Hand presentChargeHand;
	// the last present opened from the backpack: the hand, where, when
	private static Vector3 presentFrom;
	private static float presentFromAt = -10f;
	// opened from the backpack: the gift bag stays in the hand, the items over it
	private static bool presentFromBag;
	private static Transform giftBag;
	private static Hand giftHand;
	private static bool giftHeld;
	private static float giftAt = -10f, giftGoneAt = -1f;
	private static Vector3 presentScale = Vector3.one;
	private const float GarmentSize = 0.28f;

	/// <summary>Backpack.Tick: the game's task for a use from the bag (eating, opening a bag) doesn't put it away.</summary>
	private static float lastUseAt = -10f;

	/// <summary>The VR present is showing: the game's menu is hidden, both hands are the present's.</summary>
	public static bool PresentActive => present != null;

	public static void PatchPresent(Harmony h)
	{
		try
		{
			h.Patch(AccessTools.Method(typeof(PresentPopUp), "OnPush"), postfix: new HarmonyMethod(typeof(Backpack), nameof(PresentPushPost)));
			h.Patch(AccessTools.Method(typeof(PresentPopUp), "Update"), prefix: new HarmonyMethod(typeof(Backpack), nameof(PresentUpdatePre)));
			h.Patch(AccessTools.Method(typeof(PresentPopUp), "OnPop"), postfix: new HarmonyMethod(typeof(Backpack), nameof(PresentPopPost)));
			Plugin.L.LogInfo("Backpack: the present menu's patches installed (OnPush, Update, OnPop)");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Backpack: the present patches not installed: " + ex.Message);
		}
	}

	// Use (Backpack.Use.cs): a present opened from the bag with the trigger
	private static void PresentOpenedFrom(Vector3 at)
	{
		presentFrom = at;
		presentFromAt = Time.unscaledTime;
		lastUseAt = Time.unscaledTime;
	}

	private static void PresentPopPost(PresentPopUp __instance)
	{
		try
		{
			if (present != null && __instance != null && __instance.Pointer == present.Pointer)
			{
				EndPresent("closed (OnPop)");
			}
		}
		catch (Exception ex)
		{
			Warn("present pop", ex);
		}
	}

	private static int presentRehidden;
	private static float presentCloseAt;

	private static bool PresentUpdatePre(PresentPopUp __instance) => present == null || __instance == null || __instance.Pointer != present.Pointer;

	private static void PresentPushPost(PresentPopUp __instance)
	{
		try
		{
			if (!Plugin.PresentsInHands.Value || !VRRig.Ready || __instance == null || present != null)
			{
				return;
			}
			present = __instance;
			presentScale = __instance.transform.localScale;
			presentFromBag = giftBag != null && !giftBag.WasCollected && giftGoneAt < 0f && Time.unscaledTime - giftAt < 3f;
			presentOpen = presentClosing = false;
			presentAt = presentIdleAt = Time.unscaledTime;
			presentChargeAt = -1f;
			HidePresentMenu();
			ReadGifts();
			Transform head = VRRig.I.Head;
			Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
			bool fromHand = Time.unscaledTime - presentFromAt < 3f;
			Vector3 at = presentFromBag ? giftBag.position : fromHand ? presentFrom : head.position + yaw * new Vector3(0f, -0.25f, 0.45f) * VRRig.S;
			// the backpack goes back to your back: the gift bag and the items have your hands
			if (presentFromBag && state != State.Away && root != null && !root.WasCollected && flyStart < 0f)
			{
				if (state == State.InHand)
				{
					state = State.Left;
					hangAt = root.position;
				}
				FlyBack();
			}
			int presentId = 0;
			bool toOpen = false;
			try
			{
				presentId = __instance._param != null ? __instance._param.LootPresentItem.ItemID : 0;
				toOpen = presentId != 0 && __instance._param.IsLootbox;
			}
			catch
			{
			}
			MakePresent(presentFromBag ? 0 : presentId, at);
			Plugin.L.LogInfo("Backpack: the game's present menu, in your hands instead: present " + presentId + ", " + gifts.Count + " item(s)"
				+ (presentFromBag ? ", opened from the backpack: the gift bag stays in your hand" : fromHand ? ", opened" : toOpen ? ", to open" : ", nothing to open: its items at once"));
			// (a plain "new item" of the game has no box to open; the game shows its items at once too: PresentPopUp.OnFocusIn)
			if (fromHand || presentFromBag || !toOpen)
			{
				OpenPresent();
			}
		}
		catch (Exception ex)
		{
			Warn("present", ex);
			PresentFallback();
		}
	}

	// every canvas of the menu off (the first time, and any it turns on again or makes later), and the menu at no size
	private static void HidePresentMenu()
	{
		present.transform.localScale = Vector3.zero;
		bool first = presentHidden.Count == 0;
		foreach (Canvas c in present.GetComponentsInChildren<Canvas>(true))
		{
			if (c.enabled)
			{
				c.enabled = false;
				if (!presentHidden.Exists(x => x.Pointer == c.Pointer))
				{
					presentHidden.Add(c);
				}
				if (!first && presentRehidden++ < 10)
				{
					Plugin.L.LogInfo("Backpack: the present menu's canvas " + Util.Path(c.transform) + " came on again: off");
				}
			}
		}
		if (first)
		{
			Plugin.L.LogInfo("Backpack: the present menu's " + presentHidden.Count + " canvas(es) off");
		}
	}

	private static void ShowPresentMenu()
	{
		if (present != null && !present.WasCollected)
		{
			present.transform.localScale = presentScale;
		}
		foreach (Canvas c in presentHidden)
		{
			if (c != null && !c.WasCollected)
			{
				c.enabled = true;
			}
		}
		presentHidden.Clear();
	}

	private static void ReadGifts()
	{
		gifts.Clear();
		var amounts = new Dictionary<int, int>();
		try
		{
			var rewards = present._param?.Rewards;
			if (rewards != null)
			{
				for (int i = 0; i < rewards.Count; i++)
				{
					var r = rewards[i]?.ItemReward;
					if (r != null)
					{
						amounts.TryGetValue(r.Id, out int n);
						amounts[r.Id] = n + r.Amount;
					}
				}
			}
		}
		catch
		{
		}
		var bundle = present.RewardItems?.TryCast<RewardBundleViewModel>();
		var items = bundle?._items;
		if (items == null)
		{
			throw new Exception("no reward list");
		}
		ItemDatabase db = ItemDatabase.Instance;
		for (int i = 0; i < items.Count; i++)
		{
			IRewardItemViewModel vm = items[i];
			RewardItemViewModel rv = vm?.TryCast<RewardItemViewModel>();
			if (rv == null)
			{
				continue;
			}
			var g = new Gift { Vm = vm, Id = rv._item.ItemID, Name = Localized(rv._displayname), Icon = rv._icon, Size = Plugin.BackpackItemSize.Value };
			amounts.TryGetValue(g.Id, out g.Amount);
			try
			{
				IItemData d = db.GetItemData(rv._item);
				if (d != null)
				{
					g.Prefab = d.PrefabAddress;
					// clothing: the garment for your avatar (male or female, as the game picks: WornAddress)
					ClothingItemData cd = d.TryCast<ClothingItemData>();
					if (cd != null)
					{
						AvatarAppearance app = Appearance();
						string male = app != null && app.IsMale ? cd.MalePrefabAddress : null;
						g.Prefab = string.IsNullOrEmpty(male) ? cd.PrefabAddress : male;
						g.Size = GarmentSize;
						g.Colors = cd.ColorSettings;
					}
					if (string.IsNullOrEmpty(g.Icon))
					{
						g.Icon = d.IconAddress;
					}
					if (string.IsNullOrEmpty(g.Name))
					{
						g.Name = Localized(d.DisplayName);
					}
				}
				g.ToBag = ItemExtensions.IsBackpackItem(rv._item);
			}
			catch
			{
			}
			gifts.Add(g);
		}
	}

	private static void MakePresent(int id, Vector3 at)
	{
		GameObject g = new GameObject("VR_Present");
		KeepOnReset.Keep(g);
		presentT = g.transform;
		presentT.position = at;
		string prefab = null;
		try
		{
			prefab = id != 0 ? ItemDatabase.Instance.GetItemData(new Item(id))?.PrefabAddress : null;
		}
		catch
		{
		}
		if (!string.IsNullOrEmpty(prefab))
		{
			var holder = new Gift { Prefab = prefab, T = presentT };
			holder.Handle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)prefab);
			holder.Loading = true;
			presentModel = holder;
		}
	}

	private static Gift presentModel;

	// the present opens: the game's sounds, the items rise out of it
	private static void OpenPresent()
	{
		presentOpen = true;
		try
		{
			GameObject on = Game.LocalPlayer != null && !Game.LocalPlayer.WasCollected ? Game.LocalPlayer.gameObject : present.gameObject;
			present._sfxOpenPresentEvent?.Post(on);
			present._sfxRevealItem?.Post(on);
		}
		catch
		{
		}
		Transform head = VRRig.I.Head;
		Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
		float s = VRRig.S;
		int n = gifts.Count;
		for (int i = 0; i < n; i++)
		{
			Gift g = gifts[i];
			// an arc in front of you at chest height, 0.12 m apart
			float x = (i - (n - 1) * 0.5f) * 0.14f;
			float z = 0.42f - Mathf.Abs(x) * 0.25f;
			g.Home = head.position + yaw * new Vector3(x, -0.22f, z) * s;
			// over the gift bag: a row 0.22 m above it, leaning towards you
			g.Over = new Vector3(x, 0.22f, -0.04f - Mathf.Abs(x) * 0.2f);
			GameObject go = new GameObject("VR_PresentItem");
			KeepOnReset.Keep(go);
			g.T = go.transform;
			g.T.position = presentFromBag ? giftBag.position : presentT.position;
			// the name: its own holder (the notice's back is made round the text in it: Notice), shown on hover
			string label = (string.IsNullOrEmpty(g.Name) ? "" : g.Name) + (g.Amount > 1 ? "  x" + g.Amount : "");
			GameObject lt = new GameObject("VR_PresentLabel");
			KeepOnReset.Keep(lt);
			g.LabelT = lt.transform;
			g.Label = UiLook.Text(g.LabelT, label, 0.12f, new Vector2(0.3f, 0.05f), Vector3.zero);
			UiLook.OnTop(g.Label, 4561);
			Vector2 pref = g.Label.GetPreferredValues(label, 0.3f, 0f);
			g.Label.rectTransform.sizeDelta = new Vector2(Mathf.Min(0.3f, pref.x), pref.y);
			ToPanelLayer(g.LabelT);
			lt.SetActive(false);
			if (!string.IsNullOrEmpty(g.Prefab))
			{
				g.Handle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)g.Prefab);
				g.Loading = true;
			}
			else
			{
				GiftIcon(g);
			}
		}
		if (presentT != null && !presentT.WasCollected)
		{
			presentT.gameObject.SetActive(false);
		}
		Plugin.L.LogInfo("Backpack: the present opened: " + string.Join(", ", gifts.ConvertAll(x => x.Id + " " + x.Name + (x.ToBag ? " (backpack)" : ""))));
	}

	private static void GiftIcon(Gift g)
	{
		Transform card = Card(g.T, "Icon", Plugin.BackpackItemSize.Value);
		SetIcon(card, g.Icon);
		g.Model = card;
		g.Card = true;
		ToPanelLayer(g.T);
	}

	/// <summary>Each frame (Tick): the present and its items.</summary>
	private static void PresentTick()
	{
		GiftBagTick();
		if (present == null)
		{
			return;
		}
		try
		{
			if (present.WasCollected || !present.isActiveAndEnabled && Time.unscaledTime - presentAt > 1f)
			{
				EndPresent("the game closed it");
				return;
			}
			HidePresentMenu();
			if (presentClosing)
			{
				// (both hands are the present's until it is gone)
				if (Time.unscaledTime - presentCloseAt > 3f)
				{
					Plugin.L.LogInfo("Backpack: the game didn't close the present in 3 s");
					PresentFallback();
				}
				return;
			}
			float s = VRRig.S;
			GiftBagHold();
			// icons still loading (the bag's loader: its own tick doesn't run meanwhile)
			PendingIcons();
			LoadPresentModels();
			GarmentMaterials();
			if (!presentOpen)
			{
				// a box that can't be seen, or left alone: it opens by itself
				bool unseen = presentModel == null || !presentModel.Loading && presentModel.Model == null;
				if (unseen || Time.unscaledTime - presentAt > 60f)
				{
					Plugin.L.LogInfo("Backpack: the present opens by itself (" + (unseen ? "no model to show" : "60 s untouched") + ")");
					presentIdleAt = Time.unscaledTime;
					OpenPresent();
				}
				else
				{
					PresentCharge();
				}
				return;
			}
			bool any = false;
			foreach (Gift g in gifts)
			{
				if (g.T == null || g.T.WasCollected)
				{
					continue;
				}
				any = true;
				GiftTick(g, s);
			}
			if (!any || Time.unscaledTime - presentIdleAt > 60f)
			{
				ClosePresent(any ? "60 s untouched" : "every item gone");
			}
		}
		catch (Exception ex)
		{
			Warn("present", ex);
			PresentFallback();
		}
	}

	private static void LoadPresentModels()
	{
		var all = new List<Gift>(gifts);
		if (presentModel != null)
		{
			all.Add(presentModel);
		}
		foreach (Gift g in all)
		{
			if (!g.Loading || !g.Handle.IsDone || g.T == null || g.T.WasCollected)
			{
				continue;
			}
			g.Loading = false;
			GameObject p = g.Handle.Status == AsyncOperationStatus.Succeeded ? g.Handle.Result : null;
			Transform m = p != null ? ItemModel(p, g.T, g == presentModel ? Plugin.BackpackItemSize.Value * 1.5f : g.Size, g.Prefab) : null;
			if (g != presentModel)
			{
				Plugin.L.LogInfo("Backpack: present item " + g.Id + (m != null ? " drawn as its model " + g.Prefab : " has no model (" + g.Prefab + "): its icon " + g.Icon));
			}
			if (m != null)
			{
				g.Model = m;
				ToPanelLayer(g.T);
				if (g != presentModel)
				{
					LoadGarmentMaterial(g, p);
				}
			}
			else if (g != presentModel)
			{
				GiftIcon(g);
			}
		}
	}

	// a garment's look: its ClothingItemScript's material, loaded apart (the prefab's meshes carry a plain white one)
	private static void LoadGarmentMaterial(Gift g, GameObject prefab)
	{
		ClothingItemScript cis = prefab.GetComponentInChildren<ClothingItemScript>(true);
		if (cis == null)
		{
			return;
		}
		try
		{
			var r = cis.materialRef;
			if (r == null || !r.RuntimeKeyIsValid())
			{
				Plugin.L.LogInfo("Backpack: present item " + g.Id + ": its clothing script has no material reference");
				return;
			}
			g.MatHandle = MdlAddressables.LoadAssetAsync<Material>(r.RuntimeKey);
			g.MatLoading = true;
			Plugin.L.LogInfo("Backpack: present item " + g.Id + ": loading its material " + r.AssetGUID);
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Backpack: present item " + g.Id + ": its material didn't load: " + ex.Message);
		}
	}

	private static void GarmentMaterials()
	{
		foreach (Gift g in gifts)
		{
			if (!g.MatLoading || !g.MatHandle.IsDone)
			{
				continue;
			}
			g.MatLoading = false;
			Material mat = g.MatHandle.Status == AsyncOperationStatus.Succeeded ? g.MatHandle.Result : null;
			if (mat == null || g.Model == null || g.Model.WasCollected)
			{
				Plugin.L.LogInfo("Backpack: present item " + g.Id + ": its material didn't load (" + g.MatHandle.Status + ")");
				continue;
			}
			MaterialPropertyBlock mpb = null;
			string colours = "none";
			try
			{
				ClothingColorSettings c = g.Colors;
				AvatarClothingColorConfig cfg = AvatarConfigs.clothingColorConfig;
				if (c != null && cfg != null)
				{
					mpb = new MaterialPropertyBlock();
					cfg.SetMaterialPropertyBlock(mpb, c.Color1, c.Color2, c.Color3);
					colours = c.Color1 + ", " + c.Color2 + ", " + c.Color3;
				}
			}
			catch (Exception ex)
			{
				colours = "failed: " + ex.Message;
				mpb = null;
			}
			int n = 0;
			foreach (MeshRenderer r in g.Model.GetComponentsInChildren<MeshRenderer>(true))
			{
				var mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
				for (int k = 0; k < mats.Length; k++)
				{
					mats[k] = mat;
				}
				r.sharedMaterials = mats;
				if (mpb != null)
				{
					r.SetPropertyBlock(mpb);
				}
				n++;
			}
			Plugin.L.LogInfo("Backpack: present item " + g.Id + ": its material " + mat.name + " (" + (mat.shader != null ? mat.shader.name : "?") + ") on " + n + " mesh(es), colours " + colours);
		}
	}

	// the gift bag in your hand (opened from the backpack): it follows the hand while gripped; let go, it floats there
	private static void GiftBagHold()
	{
		if (!presentFromBag || giftBag == null || giftBag.WasCollected)
		{
			return;
		}
		float s = VRRig.S;
		if (giftHeld)
		{
			if (!Controls.Held(giftHand, Btn.Grip))
			{
				giftHeld = false;
				Controls.Haptic(giftHand, 0.2f, 0.03f);
				Plugin.L.LogInfo("Backpack: the gift bag let go: it floats there");
			}
			else
			{
				PlaceGiftBag();
			}
			return;
		}
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			if (!gifts.Exists(x => x.HeldBy == h) && Controls.Pressed(h, Btn.Grip) && (HandT(h).position - giftBag.position).magnitude < Plugin.BackpackItemSize.Value * 1.2f * s)
			{
				giftHeld = true;
				giftHand = h;
				Controls.Haptic(h, 0.3f, 0.03f);
				break;
			}
		}
	}

	private static void PlaceGiftBag()
	{
		float s = VRRig.S;
		Transform hand = HandT(giftHand);
		Vector3 head = VRRig.I.Head.position;
		Vector3 at = hand.position + hand.forward * (0.03f * s);
		giftBag.position = at;
		giftBag.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(at - head, Vector3.up).normalized + Vector3.up * 1e-4f, Vector3.up);
		giftBag.localScale = new Vector3(s, s, s);
	}

	/// <summary>Use (Backpack.Use.cs): the item used may be a gift bag; its model stays in the hand (the last one's, or a
	/// copy) until the game's present comes (within 3 s), else it goes.</summary>
	private static void KeepGiftBag(Hand h, Held hd)
	{
		if (hd?.T == null || hd.T.WasCollected)
		{
			return;
		}
		DropGiftBag();
		Transform t;
		if (hd.Amount <= 0)
		{
			t = hd.T;
			hd.T = null;
		}
		else
		{
			t = Object.Instantiate(hd.T.gameObject).transform;
		}
		// no count, no ring
		foreach (TextMeshPro tm in t.GetComponentsInChildren<TextMeshPro>(true))
		{
			Object.Destroy(tm.gameObject);
		}
		foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
		{
			if (c.name == "RingDot")
			{
				Object.Destroy(c.gameObject);
			}
		}
		t.name = "VR_GiftBag";
		giftBag = t;
		giftHand = h;
		giftHeld = true;
		giftAt = Time.unscaledTime;
		giftGoneAt = -1f;
		// the hold is done: the backpack goes to your back now, not when the game's present comes
		if (state != State.Away && root != null && !root.WasCollected && flyStart < 0f)
		{
			if (state == State.InHand)
			{
				state = State.Left;
				hangAt = root.position;
			}
			FlyBack();
		}
	}

	/// <summary>Backpack.Tick, every frame: the kept gift bag in the hand before the present comes, shrinking away after.</summary>
	private static void GiftBagTick()
	{
		if (giftBag == null)
		{
			return;
		}
		if (giftBag.WasCollected)
		{
			giftBag = null;
			return;
		}
		float now = Time.unscaledTime;
		if (giftGoneAt >= 0f)
		{
			// a quick swell and shrink away, with a small buzz
			float t = Mathf.Clamp01((now - giftGoneAt) / 0.35f);
			float k = t < 0.3f ? 1f + t / 0.3f * 0.15f : 1.15f * (1f - (t - 0.3f) / 0.7f);
			giftBag.localScale = Vector3.one * (VRRig.S * Mathf.Max(0.001f, k));
			if (t >= 1f)
			{
				DropGiftBag();
			}
			return;
		}
		if (present == null)
		{
			if (now - giftAt > 3f)
			{
				// no present came: it was used up as any item
				DropGiftBag();
				return;
			}
			if (giftHeld && Controls.Held(giftHand, Btn.Grip))
			{
				PlaceGiftBag();
			}
		}
	}

	private static void DropGiftBag()
	{
		if (giftBag != null && !giftBag.WasCollected)
		{
			Object.Destroy(giftBag.gameObject);
		}
		giftBag = null;
		giftGoneAt = -1f;
		giftHeld = false;
	}

	// not opened yet: a trigger held at it opens it
	private static void PresentCharge()
	{
		float s = VRRig.S;
		Transform head = VRRig.I.Head;
		Vector3 look = presentT.position - head.position;
		presentT.rotation = Quaternion.LookRotation(new Vector3(look.x, 0f, look.z).sqrMagnitude > 1e-6f ? new Vector3(look.x, 0f, look.z) : Vector3.forward, Vector3.up);
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			bool near = (HandT(h).position - presentT.position).magnitude < 0.25f * s;
			if (presentChargeAt < 0f && near && Controls.Pressed(h, Btn.Trigger))
			{
				presentChargeAt = Time.unscaledTime;
				presentChargeHand = h;
			}
		}
		if (presentChargeAt < 0f)
		{
			return;
		}
		Hand ch = presentChargeHand;
		if (!Controls.Held(ch, Btn.Trigger))
		{
			presentChargeAt = -1f;
			DotRing(ref presentRing, presentT, 0f, Plugin.BackpackItemSize.Value * 1.5f);
			return;
		}
		float p = Mathf.Clamp01((Time.unscaledTime - presentChargeAt) / Mathf.Max(0.1f, Plugin.BackpackUseHold.Value));
		DotRing(ref presentRing, presentT, p, Plugin.BackpackItemSize.Value * 1.5f);
		if (p < 1f)
		{
			Controls.Haptic(ch, Mathf.Lerp(0.04f, 0.7f, p * p), Mathf.Max(0.02f, Time.unscaledDeltaTime * 1.5f));
			return;
		}
		presentChargeAt = -1f;
		Controls.Haptic(ch, 0.4f, 0.06f);
		OpenPresent();
	}

	private static Vector3 ChestSpot()
	{
		Transform head = VRRig.I.Head;
		Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
		return head.position + yaw * new Vector3(0f, -0.35f, 0.08f) * VRRig.S;
	}

	private static void GiftTick(Gift g, float s)
	{
		float now = Time.unscaledTime;
		Transform head = VRRig.I.Head;
		if (g.GoneAt >= 0f)
		{
			float t = Mathf.Clamp01((now - g.GoneAt) / 0.6f);
			float e = t * t * (3f - 2f * t);
			Vector3 to;
			if (g.ToBag && state != State.Away && root != null && !root.WasCollected)
			{
				// the bag is out: straight into its top
				to = Vector3.Lerp(g.GoneFrom, RiseFrom(), e) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 0.1f * s);
			}
			else if (g.ToBag)
			{
				Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
				Vector3 over = head.position + yaw * new Vector3(0.25f, 0.25f, 0.05f) * s;
				to = Vector3.Lerp(Vector3.Lerp(g.GoneFrom, over, e), Vector3.Lerp(over, BackSpot(), e), e);
			}
			else
			{
				to = g.GoneFrom + Vector3.up * (0.8f * e * s);
			}
			g.T.position = to;
			g.T.localScale = Vector3.one * (s * Mathf.Lerp(1f, 0.1f, t * t));
			if (g.LabelT != null && !g.LabelT.WasCollected && g.LabelT.gameObject.activeSelf)
			{
				g.LabelT.gameObject.SetActive(false);
			}
			if (t >= 1f)
			{
				Controls.Haptic(g.ToBag ? Hand.Main : Hand.Off, 0.2f, 0.04f);
				Object.Destroy(g.T.gameObject);
				g.T = null;
			}
			return;
		}
		g.T.localScale = Vector3.one * s;
		if (g.HeldBy == null)
		{
			// rising out of the present to its place, turning slowly; over the gift bag, following it gently
			if (presentFromBag && giftBag != null && !giftBag.WasCollected)
			{
				Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
				g.Home = giftBag.position + yaw * g.Over * s;
			}
			float u = Mathf.Clamp01((now - presentAt) / 0.8f);
			g.T.position = Vector3.Lerp(g.T.position, g.Home, 1f - Mathf.Pow(0.001f, Time.unscaledDeltaTime * (0.5f + u)));
			// facing you; a model turns only with [UI] BackpackHoverMotion Spin, a card never
			Vector3 toYou = head.position - g.T.position;
			toYou.y = 0f;
			Quaternion face = Quaternion.LookRotation(toYou.sqrMagnitude > 1e-6f ? -toYou : Vector3.forward, Vector3.up);
			g.T.rotation = !g.Card && Plugin.BackpackHoverMotion.Value == "Spin" ? Quaternion.AngleAxis(now * 30f, Vector3.up) * face : face;
			foreach (Hand h in new[] { Hand.Main, Hand.Off })
			{
				if (gifts.Exists(x => x.HeldBy == h) || (presentFromBag && giftHeld && giftHand == h) || held[(int)h] != null)
				{
					continue;
				}
				bool near = (HandT(h).position - g.T.position).magnitude < Plugin.BackpackItemSize.Value * s;
				if (near)
				{
					presentIdleAt = now;
				}
				if (near && Controls.Pressed(h, Btn.Grip))
				{
					g.HeldBy = h;
					Controls.Haptic(h, 0.3f, 0.03f);
					break;
				}
			}
		}
		else
		{
			Hand h = g.HeldBy.Value;
			presentIdleAt = now;
			g.T.position = HandT(h).position;
			g.T.rotation = HandT(h).rotation;
			if (!Controls.Held(h, Btn.Grip))
			{
				g.HeldBy = null;
				g.ChestAt = -1f;
				DotRing(ref g.Ring, g.T, 0f, Plugin.BackpackItemSize.Value);
				g.GoneAt = now;
				g.GoneFrom = g.T.position;
				Plugin.L.LogInfo("Backpack: present item " + g.Id + " let go: " + (g.ToBag ? "into the bag" : "away"));
				return;
			}
			Wear(g, h, s);
		}
		bool hover = g.HeldBy != null || (HandT(Hand.Main).position - g.T.position).magnitude < Plugin.BackpackItemSize.Value * 1.5f * s
			|| (HandT(Hand.Off).position - g.T.position).magnitude < Plugin.BackpackItemSize.Value * 1.5f * s;
		if (g.LabelT == null || g.LabelT.WasCollected)
		{
			return;
		}
		if (g.LabelT.gameObject.activeSelf != hover)
		{
			g.LabelT.gameObject.SetActive(hover);
			g.LabelBack?.Destroy();
			g.LabelBack = hover ? Notice.Brief(g.LabelT, 4559, g.Label, 1e6f) : null;
		}
		if (hover)
		{
			// above the item, clear of it (its size is its biggest side)
			g.LabelT.position = g.T.position + Vector3.up * ((g.Size * 0.55f + 0.04f) * s);
			g.LabelT.rotation = Quaternion.LookRotation(g.LabelT.position - head.position, Vector3.up);
			g.LabelT.localScale = new Vector3(s, s, s);
			g.LabelBack?.Tick(g.Label);
		}
	}

	// held against the chest for 0.4 s: put on
	private static void Wear(Gift g, Hand h, float s)
	{
		bool atChest = (g.T.position - ChestSpot()).magnitude < 0.2f * s;
		if (!atChest)
		{
			if (g.ChestAt >= 0f)
			{
				g.ChestAt = -1f;
				DotRing(ref g.Ring, g.T, 0f, Plugin.BackpackItemSize.Value);
			}
			return;
		}
		if (g.ChestAt == -2f)
		{
			return;
		}
		if (g.ChestAt < 0f)
		{
			bool can = false;
			try
			{
				can = present.CanBeEquipped(g.Vm) && !present.IsEquipped(g.Vm);
			}
			catch
			{
			}
			if (!can)
			{
				g.ChestAt = -2f;
				No(h, "Can't be worn");
				return;
			}
			g.ChestAt = Time.unscaledTime;
		}
		float p = Mathf.Clamp01((Time.unscaledTime - g.ChestAt) / 0.4f);
		DotRing(ref g.Ring, g.T, p, Plugin.BackpackItemSize.Value);
		if (p < 1f)
		{
			Controls.Haptic(h, Mathf.Lerp(0.04f, 0.7f, p * p), Mathf.Max(0.02f, Time.unscaledDeltaTime * 1.5f));
			return;
		}
		g.ChestAt = -2f;
		DotRing(ref g.Ring, g.T, 0f, Plugin.BackpackItemSize.Value);
		try
		{
			present.Equip(g.Vm);
			Controls.Haptic(h, 0.5f, 0.08f);
			Plugin.L.LogInfo("Backpack: present item " + g.Id + " put on (the game's Equip)");
		}
		catch (Exception ex)
		{
			Warn("equip", ex);
			No(h, "Can't be worn");
		}
	}

	// a ring of dots round a thing (as the held item's: Ring), that part shown
	private static void DotRing(ref MeshRenderer[] ring, Transform t, float p, float size)
	{
		if (t == null || t.WasCollected)
		{
			return;
		}
		if (ring == null)
		{
			if (p <= 0f)
			{
				return;
			}
			ring = new MeshRenderer[RingDots];
			for (int k = 0; k < RingDots; k++)
			{
				float a = Mathf.PI * 0.5f - k * Mathf.PI * 2f / RingDots;
				Vector3 at = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (size * 0.75f);
				ring[k] = Quad(t, "RingDot", new Vector2(size * 0.1f, size * 0.1f), new Color(1f, 1f, 1f, 0.9f), at);
			}
			ToPanelLayer(t);
		}
		int on = Mathf.FloorToInt(p * RingDots + 0.001f);
		for (int k = 0; k < RingDots; k++)
		{
			if (ring[k] != null && !ring[k].WasCollected && ring[k].gameObject.activeSelf != (k < on))
			{
				ring[k].gameObject.SetActive(k < on);
			}
		}
	}

	// the game's own Close, as the flat menu's button; its canvases come back once it has gone
	private static void ClosePresent(string why)
	{
		presentClosing = true;
		presentCloseAt = Time.unscaledTime;
		Plugin.L.LogInfo("Backpack: the present closed (" + why + "): the game's Close");
		try
		{
			present.OnCloseClicked();
		}
		catch (Exception ex)
		{
			Warn("present close", ex);
			PresentFallback();
		}
	}

	private static void EndPresent(string how)
	{
		Plugin.L.LogInfo("Backpack: the present menu " + how);
		ShowPresentMenu();
		if (presentFromBag && giftBag != null && !giftBag.WasCollected)
		{
			giftGoneAt = Time.unscaledTime;
			Controls.Haptic(giftHand, 0.25f, 0.05f);
		}
		presentFromBag = false;
		foreach (Gift g in gifts)
		{
			DropGift(g);
		}
		gifts.Clear();
		if (presentModel != null)
		{
			try
			{
				MdlAddressables.Release(presentModel.Handle);
			}
			catch
			{
			}
			presentModel = null;
		}
		if (presentT != null && !presentT.WasCollected)
		{
			Object.Destroy(presentT.gameObject);
		}
		presentT = null;
		presentRing = null;
		present = null;
	}

	private static void DropGift(Gift g)
	{
		g.LabelBack?.Destroy();
		g.LabelBack = null;
		if (g.LabelT != null && !g.LabelT.WasCollected)
		{
			Object.Destroy(g.LabelT.gameObject);
		}
		g.LabelT = null;
		// (null, not empty, for anything but a garment: the handle is a class here)
		if (g.MatHandle != null && g.MatHandle.IsValid())
		{
			try
			{
				MdlAddressables.Release(g.MatHandle);
			}
			catch
			{
			}
		}
		if (g.T != null && !g.T.WasCollected)
		{
			Object.Destroy(g.T.gameObject);
		}
		g.T = null;
		if (!string.IsNullOrEmpty(g.Prefab))
		{
			try
			{
				MdlAddressables.Release(g.Handle);
			}
			catch
			{
			}
		}
	}

	// something failed: the flat menu is back, as the game made it, so you are never stuck
	private static void PresentFallback()
	{
		if (present == null)
		{
			return;
		}
		EndPresent("given back to the flat screen (something failed)");
	}
}
