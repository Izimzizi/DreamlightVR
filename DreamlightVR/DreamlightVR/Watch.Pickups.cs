using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// The pick-up list on the watch ([UI] WatchPickupList): what came into the backpack (Backpack.Gains.cs) gathers while
// the wrist is down, one row per item (the same item again adds to its row and moves it up): its icon (an
// AsyncRawImage, as the wallet's), its name and "+n" on the HUD's quest backdrop like the wallet; nothing shows
// while you pick things up. When you raise the wrist and the watch is bright, after any missed notes have played,
// the list shows above the watch in the pages' place, newest first, PickupRows rows then "+N more". It is cleared
// once it has shown for a second and the wrist goes down again, or by a tap on the display (which then does
// nothing else). It is not counted on the badge (that is the game's notifications').
internal static partial class Watch
{
	private const int PickupRows = 6;
	private const float PickupRow = 72f, PickupIcon = 60f;

	private sealed class Picked
	{
		public int Id, Amount;
		public string Name, Icon;
		public float At;
	}

	private sealed class PickupRowUi
	{
		public RectTransform T;
		public Gameloft.UI.AsyncRawImage Icon;
		public TextMeshProUGUI Name, Amount;
		public string IconAddr;
	}

	private static readonly List<Picked> picked = new List<Picked>();
	private static readonly List<PickupRowUi> pickupRows = new List<PickupRowUi>();
	private static RectTransform pickupHolder;
	private static TextMeshProUGUI pickupMore;
	private static bool pickupsDirty = true, listUp;
	private static float listAt;

	/// <summary>Backpack.Gains: an item came into the bag.</summary>
	public static void PickedUp(int id, string name, int amount, string icon)
	{
		if (!Plugin.WatchPickupList.Value)
		{
			return;
		}
		Picked p = picked.Find(x => x.Id == id);
		if (p == null)
		{
			p = new Picked { Id = id };
		}
		else
		{
			picked.Remove(p);
		}
		p.Amount += amount;
		p.Name = name;
		p.Icon = icon;
		p.At = Time.unscaledTime;
		picked.Insert(0, p);
		pickupsDirty = true;
	}

	/// <summary>Each frame (Pages): whether the list shows now. A tap on the display while it does clears it.</summary>
	private static bool PickupList()
	{
		if (!Plugin.WatchPickupList.Value || picked.Count == 0)
		{
			listUp = false;
			picked.Clear();
			return false;
		}
		bool awake = Gestures.WristLook && bright > 0.9f;
		if (!listUp)
		{
			// after the missed notes, never over one
			if (awake && noteView.Now == null && notes.Count == 0)
			{
				listUp = true;
				listAt = Time.unscaledTime;
				pickupsDirty = true;
			}
		}
		else if (!Gestures.WristLook && Time.unscaledTime - listAt >= 1f)
		{
			ClearPickups();
		}
		return listUp;
	}

	private static void ClearPickups()
	{
		listUp = false;
		picked.Clear();
		pickupsDirty = true;
	}

	private static void BuildPickups()
	{
		pickupHolder = Child("PickedUp", pagesRoot, new Vector2(0f, 40f), new Vector2(PageWidth * 0.8f, PageWidth * 0.8f));
		Image back = pickupHolder.gameObject.AddComponent<Image>();
		Sprite s = UiLook.GameSprite("bg_hud_quest");
		back.sprite = s;
		back.type = s != null ? Image.Type.Sliced : Image.Type.Simple;
		back.color = s != null ? UiLook.QuestBackdrop : UiLook.Faded(UiLook.Face, 0.85f);
		back.raycastTarget = false;
		pickupHolder.gameObject.SetActive(false);
		pickupMore = Child("More", pickupHolder, Vector2.zero, new Vector2(PageWidth * 0.8f, PickupRow * 0.7f)).gameObject.AddComponent<TextMeshProUGUI>();
		pickupMore.alignment = TextAlignmentOptions.Center;
		pickupMore.fontSize = 30f;
		pickupMore.color = UiLook.DescInk;
		pickupMore.raycastTarget = false;
		UiLook.UseGameFont(pickupMore);
		pickupsDirty = true;
	}

	// while the list shows: its rows (built again when something came in)
	private static void Pickups()
	{
		if (!pickupsDirty)
		{
			return;
		}
		pickupsDirty = false;
		int rows = Mathf.Min(PickupRows, picked.Count), more = picked.Count - rows;
		while (pickupRows.Count < rows)
		{
			pickupRows.Add(PickupRowMake(pickupRows.Count));
		}
		float h = rows * PickupRow + (more > 0 ? PickupRow * 0.7f : 0f);
		float top = h * 0.5f;
		for (int i = 0; i < pickupRows.Count; i++)
		{
			PickupRowUi r = pickupRows[i];
			bool on = i < rows;
			r.T.gameObject.SetActive(on);
			if (!on)
			{
				continue;
			}
			Picked p = picked[i];
			r.T.anchoredPosition = new Vector2(0f, top - (i + 0.5f) * PickupRow);
			r.Name.text = p.Name;
			r.Amount.text = "+" + Amount(p.Amount);
			if (r.IconAddr != p.Icon && !string.IsNullOrEmpty(p.Icon))
			{
				r.IconAddr = p.Icon;
				try
				{
					r.Icon.SetIcon(p.Icon);
				}
				catch (Exception ex)
				{
					Plugin.L.LogWarning("Watch: picked-up icon " + p.Id + ": " + ex.Message);
				}
			}
		}
		pickupMore.gameObject.SetActive(more > 0);
		pickupMore.text = "+" + more + " more";
		pickupMore.rectTransform.anchoredPosition = new Vector2(0f, top - rows * PickupRow - PickupRow * 0.35f);
		pickupHolder.sizeDelta = new Vector2(PageWidth * 0.8f, h + 40f);
	}

	private static PickupRowUi PickupRowMake(int i)
	{
		float w = PageWidth * 0.8f;
		var r = new PickupRowUi { T = Child("Row" + i, pickupHolder, Vector2.zero, new Vector2(w, PickupRow)) };
		RectTransform icon = Child("Icon", r.T, new Vector2(-w * 0.5f + 24f + PickupIcon * 0.5f, 0f), new Vector2(PickupIcon, PickupIcon));
		RawImage raw = icon.gameObject.AddComponent<RawImage>();
		raw.raycastTarget = false;
		r.Icon = icon.gameObject.AddComponent<Gameloft.UI.AsyncRawImage>();
		r.Icon._rawImage = raw;
		r.Icon._canSetWhileInactive = true;
		float nameW = w - PickupIcon - 150f;
		r.Name = Child("Name", r.T, new Vector2(-w * 0.5f + 34f + PickupIcon + nameW * 0.5f, 0f), new Vector2(nameW, PickupRow))
			.gameObject.AddComponent<TextMeshProUGUI>();
		r.Name.alignment = TextAlignmentOptions.Left;
		r.Name.fontSize = 34f;
		r.Name.enableAutoSizing = true;
		r.Name.fontSizeMin = 20f;
		r.Name.fontSizeMax = 34f;
		r.Name.color = UiLook.Frame;
		r.Name.raycastTarget = false;
		UiLook.UseGameFont(r.Name);
		r.Amount = Child("Amount", r.T, new Vector2(w * 0.5f - 24f - 50f, 0f), new Vector2(100f, PickupRow)).gameObject.AddComponent<TextMeshProUGUI>();
		r.Amount.alignment = TextAlignmentOptions.Right;
		r.Amount.fontSize = 40f;
		r.Amount.color = UiLook.GoldLight;
		r.Amount.raycastTarget = false;
		UiLook.UseGameFont(r.Amount);
		return r;
	}
}
