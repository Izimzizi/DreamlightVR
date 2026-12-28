using System;
using System.Collections.Generic;
using Definitions;
using Definitions.Items;
using Definitions.Shops;
using Mdl.Ui;
using Mdl.Ui.Game.Items;
using Meta;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// What the game's inventory shows about an item, by the bag's items:
//  - the amount, as the inventory's slot shows it: a number on a small badge at the top right (its counter's own
//    picture, BackpackInventoryItem._mcInventoryCounterContent, and its text's colour; a rounded dark badge until that
//    slot has been loaded), shown for more than one;
//  - the markers on a slot, as the game's slot sets them (BackpackContent.InitInventoryItem): a quest marker when
//    the item is a mission item or a mission needs it (ItemDataExtensions.IsMissionItem, ProfileWorld.FilterGenerator
//    .GetMissionsByItem), a gift marker when a villager would like it as a gift (ItemUtils.GetGiftRequestersFor). The
//    pictures are the game's own: every image of its inventory slot's marker (BackpackSlotInventoryItem._questMarker /
//    _giftMarker: a background and the icon over it), laid out as the slot lays them out; a plain "!" / heart until
//    that slot has been loaded;
//  - a small card over the item your hand is at in the bag ([UI] BackpackItemCard; the watch will be a
//    second place for it): the item's name and description (IItemData.DisplayName, IBackpackItem.Description, both
//    string ids, through LocalizationManager.FromStringID) and its values as the inventory's item info shows them:
//    the energy it gives (ManaRecovered), a meal's stars, what it sells for (ItemPriceDatabases
//    .GetSoftCurrencySellPrice), on a card (Backpack.Cards.cs).
internal static partial class Backpack
{
	private sealed class ItemText
	{
		public string Name = "";
		public string Description = "";
		public int Energy, Stars, Price;
		// a price in words ("free", another currency), without the coin icon
		public string Cost;
		// the inventory picture's address (IItemData.IconAddress)
		public string Icon;
	}

	// one image of a game marker: its sprite and colour, its middle and size as parts of the marker's size
	private sealed class MarkerPart
	{
		public Sprite Sprite;
		public Color Color;
		public Vector2 At;
		public Vector2 Size;
	}

	private static readonly Dictionary<int, ItemText> itemTexts = new Dictionary<int, ItemText>();
	private static List<MarkerPart> questParts, giftParts;
	private static bool markerSpritesRead;
	private static Transform infoCard;
	private static Transform infoBody;
	private static int infoShown;
	private static int marksWarned;
	private static int marksQuest, marksGift;

	// the slot's quest and gift markers, as the game's inventory decides them
	private static void Marks(SlotInfo info, ContainerInventory.Types.Slot s, IItemData d)
	{
		try
		{
			bool quest = ItemDataExtensions.IsMissionItem(d);
			if (!quest)
			{
				Profile p = BackpackContent.FullProfile;
				if (p?.World != null)
				{
					quest = Any(ProfileWorld.FilterGenerator.GetMissionsByItem(p.World, d, s.State).Cast<Il2CppSystem.Collections.IEnumerable>());
				}
			}
			info.Quest = quest;
			info.Gift = Any(ItemUtils.GetGiftRequestersFor(s.Item, true).Cast<Il2CppSystem.Collections.IEnumerable>());
			marksQuest += quest ? 1 : 0;
			marksGift += info.Gift ? 1 : 0;
		}
		catch (Exception ex)
		{
			if (marksWarned++ < 2)
			{
				Warn("item markers", ex);
			}
		}
	}

	private static bool Any(Il2CppSystem.Collections.IEnumerable e)
	{
		return e != null && e.GetEnumerator().MoveNext();
	}

	// the game's markers, from its inventory slot (there once the inventory menu was loaded)
	private static void ReadMarkerSprites()
	{
		if (markerSpritesRead)
		{
			return;
		}
		foreach (BackpackSlotInventoryItem slot in Resources.FindObjectsOfTypeAll<BackpackSlotInventoryItem>())
		{
			if (slot == null)
			{
				continue;
			}
			questParts ??= MarkerParts(slot._questMarker);
			giftParts ??= MarkerParts(slot._giftMarker);
			if (questParts != null && giftParts != null)
			{
				break;
			}
		}
		if (questParts != null || giftParts != null)
		{
			markerSpritesRead = true;
			Plugin.L.LogInfo("Backpack: the game's slot markers: quest " + Describe(questParts) + "; gift " + Describe(giftParts));
		}
	}

	private static string Describe(List<MarkerPart> parts)
	{
		if (parts == null)
		{
			return "none";
		}
		List<string> s = new List<string>();
		foreach (MarkerPart p in parts)
		{
			s.Add(p.Sprite.name + " at " + p.At.ToString("F2") + " size " + p.Size.ToString("F2"));
		}
		return string.Join(", ", s);
	}

	// every image of the marker (inactive ones too: the slot shows the marker only when it applies), in drawing order,
	// placed and sized as parts of the marker's own rectangle
	private static List<MarkerPart> MarkerParts(GameObject g)
	{
		if (g == null)
		{
			return null;
		}
		RectTransform box = g.GetComponent<RectTransform>();
		if (box == null)
		{
			return null;
		}
		Vector2 boxSize = box.rect.size;
		if (boxSize.x < 1e-3f || boxSize.y < 1e-3f)
		{
			return null;
		}
		List<MarkerPart> parts = new List<MarkerPart>();
		foreach (Image im in g.GetComponentsInChildren<Image>(true))
		{
			if (im == null || im.sprite == null || !im.enabled)
			{
				continue;
			}
			RectTransform rt = im.rectTransform;
			Vector3 mid = box.InverseTransformPoint(rt.TransformPoint(rt.rect.center)) - (Vector3)box.rect.center;
			Vector3 scale = new Vector3(rt.lossyScale.x / Mathf.Max(1e-6f, box.lossyScale.x), rt.lossyScale.y / Mathf.Max(1e-6f, box.lossyScale.y), 1f);
			parts.Add(new MarkerPart
			{
				Sprite = im.sprite,
				Color = im.color,
				At = new Vector2(mid.x / boxSize.x, mid.y / boxSize.y),
				Size = new Vector2(rt.rect.width * scale.x / boxSize.x, rt.rect.height * scale.y / boxSize.y)
			});
		}
		return parts.Count > 0 ? parts : null;
	}

	// the markers on a spot, at the item's corners: gift at its top left, quest at its bottom right. [UI]
	// BackpackMarkerPlace: Front = a little in front of the model's middle; Clear = further, clear of the model; Beside =
	// at its middle.
	private static float MarkerZ(float size) => Plugin.BackpackMarkerPlace.Value switch
	{
		"Beside" => 0f,
		"Clear" => -size * 0.6f,
		_ => -size * 0.3f,
	};

	// what the panel's look was built with: built again when it changes, to compare
	private static string MarkerKey() => Plugin.BackpackMarkerPlace.Value + "/" + Plugin.BackpackSlotLook.Value + "/" + PanelLayer;
	private static void SpotMarks(Spot spot, float size)
	{
		ReadMarkerSprites();
		float z = MarkerZ(size);
		if (spot.Slot.Quest)
		{
			// bottom right, as in the inventory (the top right has the amount)
			Marker(spot.T, questParts, "!", UiLook.QuestMark, new Vector3(size * 0.45f, -size * 0.35f, z), size * 0.35f);
		}
		if (spot.Slot.Gift)
		{
			Marker(spot.T, giftParts, "♥", UiLook.GiftMark, new Vector3(-size * 0.45f, size * 0.35f, z), size * 0.35f);
		}
	}

	private static void Marker(Transform parent, List<MarkerPart> parts, string fallback, Color color, Vector3 at, float size)
	{
		if (parts != null && parts.Exists(p => Gone(p.Sprite)))
		{
			// the game let go of its inventory's pictures: read again with the next slots
			questParts = giftParts = null;
			markerSpritesRead = false;
			parts = null;
		}
		if (parts == null)
		{
			TextMeshPro t = Text(parent, fallback, 0.16f, new Vector2(size, size), at);
			t.name = "Marker";
			t.color = color;
			MarkerLook(Made.Of(t), MarkerQueue);
			return;
		}
		GameObject g = new GameObject("Marker");
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = at;
		for (int i = 0; i < parts.Count; i++)
		{
			MarkerPart p = parts[i];
			Vector3 b = p.Sprite.bounds.size;
			Vector3 scale = new Vector3(b.x > 1e-5f ? p.Size.x * size / b.x : 1f, b.y > 1e-5f ? p.Size.y * size / b.y : 1f, 1f);
			// later images in front (nearer you: -z)
			Vector3 pos = new Vector3(p.At.x * size, p.At.y * size, -i * 0.0005f);
			MarkerSprite(g.transform, "Part", p.Sprite, p.Color, pos, scale, MarkerQueue + i);
		}
	}

	// after the panel's see-through parts (rings, page dots; up to 3500 after AfterWorld), before the card
	private const int MarkerQueue = 3700;

	private static void MarkerLook(Material m, int queue)
	{
		if (m != null)
		{
			m.renderQueue = queue;
		}
	}

	private static Material MarkerMaterial(int queue) => Made.Add(Util.MakeUnlitMaterial(Color.white, queue));

	private static SpriteRenderer MarkerSprite(Transform parent, string name, Sprite sprite, Color color, Vector3 pos, Vector3 scale, int queue)
	{
		GameObject q = new GameObject(name);
		q.layer = UiPass.Layer;
		q.transform.SetParent(parent, false);
		q.transform.localPosition = pos;
		q.transform.localScale = scale;
		SpriteRenderer r = q.AddComponent<SpriteRenderer>();
		r.sprite = sprite;
		r.color = color;
		Material m = MarkerMaterial(queue);
		if (m != null)
		{
			r.sharedMaterial = m;
		}
		return r;
	}

	// ---- the amount badge ----

	private static Sprite counterSprite;
	private static Color counterColor = UiLook.NumberBack, counterInk = UiLook.Ink;
	private static bool counterRead;

	// the inventory slot's counter look, once its slot has been loaded
	private static void ReadCounter()
	{
		if (counterRead)
		{
			return;
		}
		foreach (BackpackSlotInventoryItem slot in Resources.FindObjectsOfTypeAll<BackpackSlotInventoryItem>())
		{
			RectTransform box = slot != null ? slot._mcInventoryCounterContent : null;
			if (box == null)
			{
				continue;
			}
			counterRead = true;
			foreach (Image im in box.GetComponentsInChildren<Image>(true))
			{
				if (im != null && im.sprite != null)
				{
					counterSprite = im.sprite;
					counterColor = im.color;
					break;
				}
			}
			TMP_Text tx = slot.tf_inventoryCount?.GetComponentInChildren<TMP_Text>(true);
			if (tx != null)
			{
				counterInk = tx.color;
			}
			Plugin.L.LogInfo("Backpack: the inventory's amount badge: " + (counterSprite != null ? counterSprite.name : "no picture") + ", colour " + counterColor
				+ ", text " + counterInk);
			return;
		}
	}

	// a slot's amount: the number at the item's top right on a round badge the size of the markers (the inventory's
	// circle, drawn as is: never stretched), the number shrunk to fit inside it
	private static TextMeshPro CountBadge(Transform parent, float size)
	{
		ReadCounter();
		float d = size * 0.35f;
		TextMeshPro t = CountText(parent, new Vector3(size * 0.45f, size * 0.35f, MarkerZ(size)), d);
		Sprite sprite = counterSprite != null ? counterSprite : Shapes.Circle;
		Vector3 sz = sprite.bounds.size;
		Vector3 scale = new Vector3(d / Mathf.Max(1e-5f, sz.x), d / Mathf.Max(1e-5f, sz.y), 1f);
		// the circle just behind the number, drawn before it
		Vector3 behind = new Vector3(0f, 0f, 0.0005f);
		MarkerSprite(t.transform, "Badge", sprite, counterColor, behind, scale, MarkerQueue + 10).gameObject.SetActive(false);
		return t;
	}

	private static TextMeshPro CountText(Transform parent, Vector3 at, float d)
	{
		TextMeshPro t = Text(parent, "", 0.09f, new Vector2(d * 0.78f, d * 0.6f), at);
		t.color = counterInk;
		t.fontStyle = FontStyles.Bold;
		t.enableAutoSizing = true;
		t.fontSizeMin = 0.02f;
		t.fontSizeMax = 0.09f;
		MarkerLook(Made.Of(t), MarkerQueue + 11);
		return t;
	}

	// the number (none for one or less), its badge shown with it
	private static void SetCount(TextMeshPro t, int n)
	{
		if (t == null || t.WasCollected)
		{
			return;
		}
		string s = n > 1 ? n.ToString() : "";
		t.text = s;
		for (int i = 0; i < t.transform.childCount; i++)
		{
			Transform c = t.transform.GetChild(i);
			if (c.name == "Badge")
			{
				c.gameObject.SetActive(s.Length > 0);
			}
		}
	}

	// once per read of the inventory, when it changed: how many slots got a marker
	private static void LogMarks()
	{
		if (marksLoggedQ != marksQuest || marksLoggedG != marksGift)
		{
			marksLoggedQ = marksQuest;
			marksLoggedG = marksGift;
			Plugin.L.LogInfo("Backpack: markers: " + marksQuest + " quest, " + marksGift + " gift");
		}
		marksQuest = marksGift = 0;
	}

	private static int marksLoggedQ = -1, marksLoggedG = -1;

	// ---- the item card ----

	// the card: a lavender-white frame with a band on top (the item's kind), a navy face with the name, a gold line,
	// the values (with the inventory's own energy and coin icons) and the description
	// a playing card's shape: 0.1 m wide, at least 1.4 times as tall (taller only for a long description)
	private const float CardWidth = UiLook.CardWidth, CardPad = UiLook.CardPad, CardArt = UiLook.CardArt;

	// the inventory's energy and coin icons (from its item info, once it has shown them)
	private static Texture energyIcon, coinIcon;
	private static Rect energyUv, coinUv;
	private static Gameloft.UI.AsyncRawImage coinLoader, energyLoader;
	private static string energyFrom;
	private static bool energyTried, starTried, starsShown;
	private static Texture starIcon;
	private static Rect starUv;
	private static string energyGlyph;
	private static TMP_SpriteAsset energySprites;
	private static bool iconsWhyLogged;
	private static float iconsWhyAt = float.MaxValue;

	// the name, values and description of the item in that slot (kept by item id; the energy and the price depend on
	// the slot's own state, a meal's ingredients, and on your buffs: read each time)
	private static ItemText TextsOf(int slot, int id)
	{
		if (itemTexts.TryGetValue(id, out ItemText t))
		{
			try
			{
				ContainerInventory.Types.Slot s = SlotAt(slot);
				if (s != null && s.Amount > 0 && s.Item.ItemID == id)
				{
					FillValues(t, s.Item, s.State);
				}
			}
			catch (Exception ex)
			{
				Warn("item values " + id, ex);
			}
			return t;
		}
		t = new ItemText();
		try
		{
			ContainerInventory.Types.Slot s = SlotAt(slot);
			IItemData d = s != null && s.Amount > 0 && s.Item.ItemID == id ? ItemDatabase.Instance.GetItemData(s.Item) : null;
			if (d == null)
			{
				return t;
			}
			FillText(t, s.Item, s.State);
			GameInfo(s, t);
		}
		catch (Exception ex)
		{
			Warn("item text " + id, ex);
		}
		itemTexts[id] = t;
		if (itemTexts.Count <= 3)
		{
			Plugin.L.LogInfo("Backpack: item " + id + " card: \"" + t.Name + "\" | energy " + t.Energy + ", stars " + t.Stars + ", sells for " + t.Price
				+ " | \"" + t.Description + "\"");
		}
		return t;
	}

	private static void FillText(ItemText t, Item item, ItemState state)
	{
		IItemData d = ItemDatabase.Instance.GetItemData(item);
		if (d == null)
		{
			return;
		}
		t.Name = Localized(d.DisplayName);
		t.Icon = d.IconAddress;
		t.Description = Localized(d.TryCast<IBackpackItem>()?.Description);
		MealItemData meal = d.TryCast<MealItemData>();
		t.Stars = meal != null ? meal.StarRating : 0;
		FillValues(t, item, state);
	}

	private static void FillValues(ItemText t, Item item, ItemState state)
	{
		t.Energy = ManaRecovered.TryGetManaRecovered(item, state, out int mana) && mana > 0 ? mana : 0;
		// what the inventory shows: the price with your sell buff (thousandths) on top
		t.Price = ItemPriceDatabases.GetSoftCurrencySellPrice(item, state, 1);
		ProfilePlayer pl = BackpackContent.FullProfile?.Player;
		if (pl != null && t.Price > 0)
		{
			t.Price += t.Price * pl.GetBuff(BuffType.SoftCurrencyMultiplier) / 1000;
		}
	}

	// the game's own item info (BackpackContent's, hidden with its menu) filled for an item with energy and a price,
	// so its eat and sell rows load the inventory's icons (they come in a moment later: IconsTick)
	private static void GameInfo(ContainerInventory.Types.Slot s, ItemText t)
	{
		if ((energyIcon != null || t.Energy <= 0) && (coinIcon != null || t.Price <= 0) && (starIcon != null || t.Stars <= 0))
		{
			return;
		}
		Content()?._itemInfo?.Refresh(s.Item, s.State, s.Amount, true, t.Stars, false);
		// filled for a meal: its stars are in the item info's star list now
		if (t.Stars > 0 && starIcon == null)
		{
			starTried = false;
			starsShown = true;
		}
	}

	// while the card shows: the icons once loaded; the card is built again when one comes in. Energy: the picture the
	// inventory's eat row loads of its own (the game gives that row no currency: its image loads the key or asset
	// reference set on it, when shown; the menu is hidden here, so it is loaded again by a loader of ours). Coins: the
	// soft currency's icon (CurrencyItem.SoftCurrencyItem's IconAddress), loaded as the sell row loads it.
	private static void IconsTick()
	{
		if (energyIcon != null && coinIcon != null && (starTried || !starsShown))
		{
			return;
		}
		bool had = energyIcon != null, hadCoin = coinIcon != null;
		BackpackItemInfo info = Content()?._itemInfo;
		if (info != null && starIcon == null && !starTried && starsShown)
		{
			StarFromInfo(info);
			if (starIcon != null)
			{
				infoShown = 0;
			}
		}
		if (info != null && energyIcon == null)
		{
			Icon(info._eatCurrencyItem, ref energyIcon, ref energyUv);
			if (energyIcon == null && !energyTried)
			{
				energyTried = true;
				EnergyFromRow(info._eatInfoItem);
				if (energyIcon == null && energyGlyph == null)
				{
					LoadEnergy(info._eatCurrencyItem?.CurrencyAsset);
				}
			}
			RawImage er = energyLoader != null && !energyLoader.WasCollected && energyLoader.IsReady ? energyLoader._rawImage : null;
			if (er != null && er.texture != null)
			{
				energyIcon = er.texture;
				energyUv = er.uvRect;
			}
		}
		if (coinIcon == null)
		{
			if (coinLoader == null)
			{
				try
				{
					string addr = ItemDatabase.Instance.GetItemData(CurrencyItem.SoftCurrencyItem)?.IconAddress;
					if (!string.IsNullOrEmpty(addr))
					{
						LoadIcon(ref coinLoader, "VR_CoinIconLoader", addr);
					}
				}
				catch (Exception ex)
				{
					Warn("coin icon", ex);
				}
			}
			RawImage cr = coinLoader != null && !coinLoader.WasCollected && coinLoader.IsReady ? coinLoader._rawImage : null;
			if (cr != null && cr.texture != null)
			{
				coinIcon = cr.texture;
				coinUv = cr.uvRect;
			}
		}
		if (!iconsWhyLogged && Time.unscaledTime > iconsWhyAt)
		{
			iconsWhyLogged = true;
			Plugin.L.LogInfo("Backpack: icons after 5 s: energy " + (energyIcon != null ? energyIcon.name : "none (item info " + (info != null) + ", eat row "
				+ (info?._eatCurrencyItem != null) + ", " + (energyFrom ?? "nothing to load") + ")") + ", coins " + (coinIcon != null ? coinIcon.name : "none (loader " + (coinLoader != null) + ")"));
		}
		if (energyIcon != null && !had || coinIcon != null && !hadCoin)
		{
			infoShown = 0;
			Plugin.L.LogInfo("Backpack: the inventory's icons: energy " + (energyIcon != null ? energyIcon.name : "not yet") + ", coins "
				+ (coinIcon != null ? coinIcon.name : "not yet"));
		}
	}

	// the eat row's own pictures: an image of an energy sprite, or a sprite glyph in its texts (TextMeshPro
	// <sprite ...> with the text's sprite asset); everything in the row is logged once, to see what it holds
	private static void EnergyFromRow(GameObject row)
	{
		if (row == null)
		{
			return;
		}
		List<string> seen = new List<string>();
		Image only = null;
		int pics = 0;
		try
		{
			foreach (Image im in row.GetComponentsInChildren<Image>(true))
			{
				if (im == null || im.sprite == null)
				{
					continue;
				}
				string n = im.sprite.name;
				seen.Add("image " + im.name + ": " + n);
				string low = n.ToLowerInvariant();
				if (low.Contains("energy") || low.Contains("mana"))
				{
					UseSprite(im.sprite);
				}
				else if (!low.Contains("bg") && !low.Contains("background") && !low.Contains("frame"))
				{
					only = im;
					pics++;
				}
			}
			foreach (RawImage ri in row.GetComponentsInChildren<RawImage>(true))
			{
				seen.Add("raw image " + ri.name + ": " + (ri.texture != null ? ri.texture.name : "none"));
			}
			foreach (TMP_Text tx in row.GetComponentsInChildren<TMP_Text>(true))
			{
				string s = tx.text ?? "";
				seen.Add("text " + tx.name + ": \"" + s + "\"" + (tx.spriteAsset != null ? " (sprites " + tx.spriteAsset.name + ")" : ""));
				int at = s.IndexOf("<sprite", StringComparison.OrdinalIgnoreCase);
				if (at >= 0 && energyGlyph == null)
				{
					int end = s.IndexOf('>', at);
					if (end > at)
					{
						energyGlyph = s.Substring(at, end - at + 1);
						energySprites = tx.spriteAsset;
					}
				}
			}
			if (energyIcon == null && pics == 1)
			{
				UseSprite(only.sprite);
			}
		}
		catch (Exception ex)
		{
			Warn("energy row", ex);
		}
		Plugin.L.LogInfo("Backpack: the inventory's eat row: " + string.Join("; ", seen) + " -> energy " + (energyIcon != null ? "picture " + energyIcon.name
			: energyGlyph != null ? "glyph " + energyGlyph : "none"));
	}

	private static void UseSprite(Sprite sp)
	{
		if (energyIcon == null)
		{
			FromSprite(sp, ref energyIcon, ref energyUv);
		}
	}

	private static void FromSprite(Sprite sp, ref Texture tex, ref Rect uv)
	{
		if (sp == null || sp.texture == null)
		{
			return;
		}
		Rect r = sp.textureRect;
		tex = sp.texture;
		uv = new Rect(r.x / sp.texture.width, r.y / sp.texture.height, r.width / sp.texture.width, r.height / sp.texture.height);
	}

	// the star the inventory's item info draws a meal's stars with (its StarComponent's images; the list's template
	// too, inactive): a sprite named so, else the first one; logged once
	private static void StarFromInfo(BackpackItemInfo info)
	{
		if (starTried || info?._stars == null)
		{
			return;
		}
		// tried for good once the list has been filled for a meal (before that it may hold no star yet)
		starTried = starsShown;
		List<string> seen = new List<string>();
		Sprite first = null;
		try
		{
			foreach (Image im in info._stars.gameObject.GetComponentsInChildren<Image>(true))
			{
				if (im == null || im.sprite == null)
				{
					continue;
				}
				seen.Add(im.name + ": " + im.sprite.name);
				first ??= im.sprite;
				if (starIcon == null && im.sprite.name.ToLowerInvariant().Contains("star"))
				{
					FromSprite(im.sprite, ref starIcon, ref starUv);
				}
			}
			if (starIcon == null)
			{
				FromSprite(first, ref starIcon, ref starUv);
			}
		}
		catch (Exception ex)
		{
			Warn("star icon", ex);
		}
		if (!starTried && starIcon == null)
		{
			return;
		}
		starTried = true;
		Plugin.L.LogInfo("Backpack: the inventory's stars: " + string.Join("; ", seen) + " -> " + (starIcon != null ? starIcon.name : "none"));
	}

	// the eat row's own picture, by its key or its asset reference
	private static void LoadEnergy(Gameloft.UI.AsyncRawImage row)
	{
		if (row == null)
		{
			return;
		}
		try
		{
			string key = row._key;
			if (!string.IsNullOrEmpty(key))
			{
				energyFrom = "key " + key;
				LoadIcon(ref energyLoader, "VR_EnergyIconLoader", key);
				return;
			}
			UnityEngine.AddressableAssets.AssetReferenceTexture r = row._assetReference;
			if (r != null && r.RuntimeKeyIsValid())
			{
				energyFrom = "asset " + r.AssetGUID;
				LoadIcon(ref energyLoader, "VR_EnergyIconLoader", null);
				energyLoader.SetIconRef(r);
			}
		}
		catch (Exception ex)
		{
			Warn("energy icon", ex);
		}
	}

	private static void Icon(CurrencyItemView v, ref Texture tex, ref Rect uv)
	{
		if (tex != null || v == null)
		{
			return;
		}
		Gameloft.UI.AsyncRawImage a = v.CurrencyAsset;
		RawImage r = a?.RawImage;
		Texture t = r != null && r.texture != null ? r.texture : a?.FallbackTexture;
		if (t != null)
		{
			tex = t;
			uv = r != null ? r.uvRect : new Rect(0f, 0f, 1f, 1f);
		}
	}

	private static string Localized(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return "";
		}
		try
		{
			string s = Mdl.LocalizationManager.FromStringID(id, (Gameloft.Localization.Formatter.IResolver)null, null);
			return string.IsNullOrEmpty(s) ? id : s;
		}
		catch
		{
			return id;
		}
	}

	// just before drawing: the card over the item a hand is at in the bag (not one in your hand), facing you
	// the item card's place, chosen in the headset: over the item in item sizes, towards you and sideways in metres,
	// its most tilt in degrees, its size times its own
	private const float CardHeight = 0.9f, CardToward = 0.035f, CardSide = 0.005f, CardTilt = 6f, CardScale = 0.9f;

	private static void InfoPlace()
	{
		// [UI] BackpackItemCard: over the item, or over the watch's face (when the watch is there)
		bool onWatch = UiLook.ItemCard == "Watch" && Watch.Shown;
		bool cards = UiLook.ItemCard == "AboveItem" || onWatch;
		Spot over = cards && state != State.Away && hovered != null && hovered.Slot.Id != 0 ? hovered : null;
		// or an item out in the world a hand is at or points at (Backpack.Grab.cs)
		CardWish wish = cards && over == null ? cardWish : null;
		Watch.ItemCardUp = (over != null || wish != null) && onWatch;
		if (over == null && wish == null)
		{
			if (infoCard != null && !infoCard.WasCollected && infoCard.gameObject.activeSelf)
			{
				infoCard.gameObject.SetActive(false);
			}
			infoShown = 0;
			return;
		}
		if (infoCard == null || infoCard.WasCollected)
		{
			GameObject g = new GameObject("VR_BackpackCard");
			g.layer = UiPass.Layer;
			infoCard = g.transform;
			infoShown = 0;
		}
		int shows = over != null ? over.Slot.Id : -1;
		if (shows != infoShown || wish != null && wish.Key != infoWish || Plugin.BackpackCardStyle.Value != infoStyle || Plugin.BackpackCardOpacity.Value != infoOpacity)
		{
			infoShown = shows;
			infoWish = wish?.Key;
			infoStyle = Plugin.BackpackCardStyle.Value;
			infoOpacity = Plugin.BackpackCardOpacity.Value;
			if (wish != null)
			{
				BuildCard(wish.Text, "ITEM");
			}
			else
			{
				BuildCard(TextsOf(over.Slot.Index, over.Slot.Id), over.Slot.Quest ? "QUEST ITEM" : over.Slot.Gift ? "LIKED GIFT" : "ITEM");
			}
		}
		ArtTick();
		if (iconsWhyAt == float.MaxValue)
		{
			iconsWhyAt = Time.unscaledTime + 5f;
		}
		IconsTick();
		infoCard.gameObject.SetActive(true);
		float sc = VRRig.S;
		Vector3 head = VRRig.I.Head.position;
		// its bottom just over the item (CardHeight item sizes), a little towards you and to the right
		Vector3 p;
		if (onWatch)
		{
			p = Watch.CardBase;
		}
		else if (wish != null)
		{
			p = wish.At + Vector3.up * (0.02f * sc);
		}
		else
		{
			p = over.T.position + Vector3.up * (Plugin.BackpackItemSize.Value * CardHeight * sc);
			Vector3 toYou = Vector3.ProjectOnPlane(head - p, Vector3.up).normalized;
			p += toYou * (CardToward * sc);
			p += Vector3.Cross(Vector3.up, -toYou).normalized * (CardSide * sc);
		}
		infoCard.position = p;
		// turned to face you, sideways too; tipped towards your eyes by at most CardTilt (down when the bag is high,
		// up when low)
		infoCard.rotation = UiLook.FacingYou(p, head, VRRig.I.Head.forward, CardTilt);
		// (one further off is larger, so it can be read)
		float k = sc * CardScale * (wish != null && !onWatch ? Mathf.Clamp((p - head).magnitude / (0.7f * sc), 1f, 3f) : 1f);
		infoCard.localScale = new Vector3(k, k, k);
	}

	// the card's parts, top down, then lifted so its bottom is at the card's origin
	private static void BuildCard(ItemText t, string kind)
	{
		Made.Destroy(infoBody);
		GameObject g = new GameObject("Body");
		g.layer = UiPass.Layer;
		infoBody = g.transform;
		infoBody.SetParent(infoCard, false);
		float inner = CardWidth - 2f * CardPad;
		float y = 0f;
		float faceTop;
		if (infoStyle == "Art")
		{
			// a window on top with the item's inventory picture
			faceTop = UiLook.Window(infoBody, out _);
			artMat = null;
			GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
			UnityEngine.Object.Destroy(q.GetComponent<Collider>());
			q.name = "Art";
			q.layer = UiPass.Layer;
			q.transform.SetParent(infoBody, false);
			q.transform.localPosition = new Vector3(0f, -CardArt * 0.5f, 0f);
			q.transform.localScale = new Vector3(CardArt * 0.85f, CardArt * 0.85f, 1f);
			artMat = OnTopMaterial(4402, new Color(1f, 1f, 1f, 0f));
			if (artMat != null)
			{
				q.GetComponent<MeshRenderer>().sharedMaterial = artMat;
			}
			LoadArt(t.Icon);
		}
		else
		{
			faceTop = UiLook.Band(infoBody, kind);
		}
		y = faceTop - CardPad;
		// the name
		y = UiLook.Block(infoBody, t.Name, 0.085f, UiLook.Ink, true, inner, y);
		y = UiLook.Line(infoBody, y);
		// the values
		List<(Texture tex, Rect uv, string text, Color color)> vals = new List<(Texture, Rect, string, Color)>();
		if (t.Energy > 0)
		{
			string e = energyIcon != null ? t.Energy.ToString() : energyGlyph != null ? energyGlyph + " " + t.Energy : t.Energy + " energy";
			vals.Add((energyIcon, energyUv, e, UiLook.EnergyInk));
		}
		if (t.Price > 0)
		{
			vals.Add((coinIcon, coinUv, coinIcon != null ? t.Price.ToString() : t.Price + " coins", UiLook.CoinInk));
		}
		if (!string.IsNullOrEmpty(t.Cost))
		{
			vals.Add((null, default, t.Cost, UiLook.CoinInk));
		}
		if (vals.Count > 0)
		{
			y = ValuesRow(vals, y);
		}
		// a meal's stars, a row of their own: the inventory's star picture once each
		if (t.Stars > 0)
		{
			List<(Texture tex, Rect uv, string text, Color color)> stars = new List<(Texture, Rect, string, Color)>();
			Color gold = UiLook.StarInk;
			if (starIcon != null)
			{
				for (int i = 0; i < t.Stars; i++)
				{
					stars.Add((starIcon, starUv, null, gold));
				}
			}
			else
			{
				stars.Add((null, default, t.Stars + (t.Stars == 1 ? " star" : " stars"), gold));
			}
			y = ValuesRow(stars, y);
		}
		// the description
		if (!string.IsNullOrEmpty(t.Description))
		{
			y -= 0.003f;
			y = UiLook.Block(infoBody, t.Description, 0.055f, UiLook.DescInk, false, inner, y);
		}
		// the face (at least a card's height: it grows at the bottom) and the frame, at [UI] BackpackCardOpacity
		UiLook.Finish(infoBody, faceTop, y);
	}

	// icon + amount pairs in one centred row, its top at y, shrunk to fit the card's inner width; a pair without a text is
	// an icon alone (the stars), packed closer
	private static float ValuesRow(List<(Texture tex, Rect uv, string text, Color color)> vals, float y, Transform body = null)
	{
		const float icon = 0.012f, gap = 0.003f, between = 0.012f, size = 0.065f;
		GameObject rg = new GameObject("Row");
		rg.layer = UiPass.Layer;
		Transform row = rg.transform;
		row.SetParent(body != null ? body : infoBody, false);
		List<TextMeshPro> texts = new List<TextMeshPro>();
		float total = 0f;
		bool iconsOnly = true;
		foreach (var v in vals)
		{
			TextMeshPro t = null;
			float w = 0f;
			if (!string.IsNullOrEmpty(v.text))
			{
				iconsOnly = false;
				t = Text(row, v.text, size, new Vector2(0.1f, icon), Vector3.zero);
				if (energySprites != null && v.text.Contains("<sprite"))
				{
					t.spriteAsset = energySprites;
				}
				t.color = v.color;
				t.alignment = TextAlignmentOptions.Left;
				w = t.GetPreferredValues(v.text).x;
				t.rectTransform.sizeDelta = new Vector2(w, icon);
				OnTop(t, 4403);
			}
			texts.Add(t);
			total += w + (v.tex != null ? icon + (t != null ? gap : 0f) : 0f);
		}
		float space = iconsOnly ? gap : between;
		total += space * (vals.Count - 1);
		float x = -total * 0.5f;
		for (int i = 0; i < vals.Count; i++)
		{
			if (vals[i].tex != null)
			{
				GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
				UnityEngine.Object.Destroy(q.GetComponent<Collider>());
				q.layer = UiPass.Layer;
				q.transform.SetParent(row, false);
				q.transform.localPosition = new Vector3(x + icon * 0.5f, 0f, 0f);
				q.transform.localScale = new Vector3(icon, icon, 1f);
				Material m = OnTopMaterial(4402, Color.white);
				if (m != null)
				{
					m.mainTexture = vals[i].tex;
					m.mainTextureScale = vals[i].uv.size;
					m.mainTextureOffset = vals[i].uv.position;
					q.GetComponent<MeshRenderer>().sharedMaterial = m;
				}
				x += icon + (texts[i] != null ? gap : 0f);
			}
			if (texts[i] != null)
			{
				float w = texts[i].rectTransform.sizeDelta.x;
				texts[i].transform.localPosition = new Vector3(x + w * 0.5f, 0f, 0f);
				x += w;
			}
			x += space;
		}
		float k = Mathf.Min(1f, (CardWidth - 2f * CardPad) / Mathf.Max(1e-4f, total));
		row.localScale = new Vector3(k, k, 1f);
		row.localPosition = new Vector3(0f, y - icon * k * 0.5f, 0f);
		return y - icon * k - 0.003f;
	}

	// ---- the art window's picture: the item's inventory icon, loaded as the inventory loads it (an AsyncRawImage on
	// a RawImage of our own, outside any canvas so it draws nothing itself) ----

	private static Material artMat;
	private static Gameloft.UI.AsyncRawImage artLoader;
	private static string artWanted;
	private static bool artLogged;
	private static string infoStyle, infoWish;
	private static float infoOpacity;

	private static void LoadArt(string address)
	{
		artWanted = address;
		if (!string.IsNullOrEmpty(address))
		{
			LoadIcon(ref artLoader, "VR_CardArtLoader", address);
		}
	}

	// a picture by its address, as the game's UI loads one (into the loader's RawImage, read when IsReady)
	private static void LoadIcon(ref Gameloft.UI.AsyncRawImage loader, string name, string address)
	{
		try
		{
			if (loader == null || loader.WasCollected)
			{
				GameObject g = new GameObject(name);
				UnityEngine.Object.DontDestroyOnLoad(g);
				RawImage raw = g.AddComponent<RawImage>();
				loader = g.AddComponent<Gameloft.UI.AsyncRawImage>();
				loader._rawImage = raw;
				loader._canSetWhileInactive = true;
			}
			if (address != null)
			{
				loader.SetIcon(address);
			}
		}
		catch (Exception ex)
		{
			Warn("picture " + address, ex);
		}
	}

	// once the picture has come in, on the window
	private static void ArtTick()
	{
		if (artMat == null || artMat.color.a > 0f || artLoader == null || artLoader.WasCollected)
		{
			return;
		}
		RawImage r = artLoader._rawImage;
		if (r == null || r.texture == null || !artLoader.IsReady)
		{
			return;
		}
		artMat.mainTexture = r.texture;
		artMat.mainTextureScale = r.uvRect.size;
		artMat.mainTextureOffset = r.uvRect.position;
		artMat.color = Color.white;
		if (!artLogged)
		{
			artLogged = true;
			Plugin.L.LogInfo("Backpack: card picture " + artWanted + ": " + r.texture.name + " " + r.texture.width + "x" + r.texture.height);
		}
	}

}
