using System;
using System.Collections.Generic;
using Definitions.Items;
using Mdl.Ui;
using Meta;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// The watch's third page, the wallet: every currency you have, read from your profile as the HUD's currency list
// reads it (HudMenu.OnCurrencyItemDataHandler: ProfilePlayer.GetCurrencyAmount of the item), so it needs nothing
// of the HUD drawn. Which: the game's currency items (CurrencyItem's SoftCurrencyItem .. StoryBookMagicItem); star
// coins always (the HUD's own, CurrencyItem.SoftCurrencyItem), any other while you have some. Each a row: the
// currency's own icon (its IItemData.IconAddress, loaded as the HUD's FreemiumCurrencyItem loads it, an
// AsyncRawImage) and the amount in the HUD's format (TextUtilities.FormatNumber, as FreemiumCurrencyItem.RefreshLabel),
// light text (DESIGN_LANGUAGE.md: Lavender on the HUD's dark quest backdrop look).
internal static partial class Watch
{
	private const float WalletRow = 86f, WalletIcon = 72f;

	private static RectTransform walletHolder;
	private static Image walletBack;
	private static float walletReadAt;
	private static bool walletLogged;
	private static readonly List<WalletRowUi> walletRows = new List<WalletRowUi>();

	private sealed class WalletRowUi
	{
		public RectTransform T;
		public Gameloft.UI.AsyncRawImage Icon;
		public TextMeshProUGUI Amount;
		public int Id;
	}

	// the currencies in the HUD's order of importance: star coins, moonstones, then the rest as the game lists them.
	// Not Pixel Dust (CurrencyItem.PixelDustCurrencyItem): it isn't spent, it is the Dreamsnaps designer level's points
	// (ProfilePlayer.GetDesignerLevelForPixelDust), which the game shows only as that level
	private static Item[] Currencies() => new[]
	{
		CurrencyItem.SoftCurrencyItem, CurrencyItem.HardCurrencyItem, CurrencyItem.DustCurrencyItem, CurrencyItem.DreamDustCurrencyItem,
		CurrencyItem.MistCurrencyItem, CurrencyItem.DaisyCoinItem, CurrencyItem.StoryBookMagicItem,
		CurrencyItem.WishTokenCurrencyItem, CurrencyItem.TicketCurrencyItem, CurrencyItem.SocialCurrencyItem,
	};

	private static void BuildWallet()
	{
		walletHolder = Child("Wallet", pagesRoot, new Vector2(0f, 40f), new Vector2(PageWidth * 0.7f, PageWidth * 0.8f));
		walletBack = walletHolder.gameObject.AddComponent<Image>();
		Sprite back = UiLook.GameSprite("bg_hud_quest");
		walletBack.sprite = back;
		walletBack.type = back != null ? Image.Type.Sliced : Image.Type.Simple;
		walletBack.color = back != null ? UiLook.QuestBackdrop : UiLook.Faded(UiLook.Face, 0.85f);
		walletBack.raycastTarget = false;
		walletHolder.gameObject.SetActive(false);
	}

	// each 0.5 s while the wallet shows: the rows of what you have
	private static void Wallet()
	{
		if (walletHolder == null || walletHolder.WasCollected || Time.unscaledTime < walletReadAt)
		{
			return;
		}
		walletReadAt = Time.unscaledTime + 0.5f;
		ProfilePlayer pp = BackpackContent.PlayerProfile;
		var have = new List<(Item item, int amount)>();
		if (pp != null)
		{
			foreach (Item it in Currencies())
			{
				int n = 0;
				try
				{
					n = pp.GetCurrencyAmount(it, false);
				}
				catch
				{
				}
				if (n > 0 || it.ItemID == CurrencyItem.SoftCurrencyItem.ItemID)
				{
					have.Add((it, n));
				}
				if (!walletLogged)
				{
					string name = "?";
					try
					{
						name = ItemDatabase.Instance.GetItemData(it)?.DisplayName ?? "?";
					}
					catch
					{
					}
					Plugin.L.LogInfo("Watch: wallet: currency " + it.ItemID + " (" + name + "): " + n);
				}
			}
			walletLogged = true;
		}
		while (walletRows.Count < have.Count)
		{
			walletRows.Add(WalletRowMake(walletRows.Count));
		}
		float top = (have.Count * WalletRow) * 0.5f;
		// on the armband: cells of an icon and its amount, as many to a row as fit with the amounts at 4 mm (watch44
		// shrank three rows to 3.2 mm)
		int cols = 1;
		float cellW = PageWidth * 0.7f;
		if (PagesOnScreen)
		{
			float least = MinText / (50f * 0.7f * mmPerPx);
			cellW = WalletIcon + 16f + 50f * 0.56f * 6f;
			cols = Mathf.Max(1, Mathf.FloorToInt((ArmPageWidth - 24f) / least / cellW));
			cols = Mathf.Min(cols, Mathf.Max(1, have.Count));
			top = Mathf.CeilToInt(have.Count / (float)cols) * WalletRow * 0.5f;
		}
		for (int i = 0; i < walletRows.Count; i++)
		{
			WalletRowUi r = walletRows[i];
			bool on = i < have.Count;
			r.T.gameObject.SetActive(on);
			if (!on)
			{
				continue;
			}
			if (PagesOnScreen)
			{
				int c = i % cols, row = i / cols;
				r.T.sizeDelta = new Vector2(cellW, WalletRow);
				r.T.anchoredPosition = new Vector2((c - (cols - 1) * 0.5f) * cellW, top - (row + 0.5f) * WalletRow);
				r.Icon.GetComponent<RectTransform>().anchoredPosition = new Vector2(-cellW * 0.5f + WalletIcon * 0.5f, 0f);
				r.Amount.rectTransform.anchoredPosition = new Vector2(WalletIcon * 0.5f + 8f, 0f);
				r.Amount.rectTransform.sizeDelta = new Vector2(cellW - WalletIcon - 16f, WalletRow);
				r.Amount.alignment = TextAlignmentOptions.Left;
			}
			else
			{
				r.T.anchoredPosition = new Vector2(0f, top - (i + 0.5f) * WalletRow);
			}
			int id = have[i].item.ItemID;
			if (r.Id != id)
			{
				r.Id = id;
				try
				{
					string addr = ItemDatabase.Instance.GetItemData(have[i].item)?.IconAddress;
					if (!string.IsNullOrEmpty(addr))
					{
						r.Icon.SetIcon(addr);
					}
				}
				catch (Exception ex)
				{
					Plugin.L.LogWarning("Watch: wallet icon " + id + ": " + ex.Message);
				}
			}
			r.Amount.text = Amount(have[i].amount);
		}
		walletHolder.sizeDelta = PagesOnScreen ? new Vector2(cols * cellW + 30f, Mathf.Max(1, Mathf.CeilToInt(have.Count / (float)cols)) * WalletRow + 30f)
			: new Vector2(PageWidth * 0.7f, Mathf.Max(1, have.Count) * WalletRow + 40f);
	}

	private static string Amount(int n)
	{
		try
		{
			return TextUtilities.FormatNumber(n, 4, 2, 1, true);
		}
		catch
		{
			return n.ToString("N0");
		}
	}

	private static WalletRowUi WalletRowMake(int i)
	{
		var r = new WalletRowUi { T = Child("Row" + i, walletHolder, Vector2.zero, new Vector2(PageWidth * 0.7f, WalletRow)) };
		RectTransform icon = Child("Icon", r.T, new Vector2(-PageWidth * 0.35f + 30f + WalletIcon * 0.5f, 0f), new Vector2(WalletIcon, WalletIcon));
		RawImage raw = icon.gameObject.AddComponent<RawImage>();
		raw.raycastTarget = false;
		r.Icon = icon.gameObject.AddComponent<Gameloft.UI.AsyncRawImage>();
		r.Icon._rawImage = raw;
		r.Icon._canSetWhileInactive = true;
		r.Amount = Child("Amount", r.T, new Vector2(WalletIcon * 0.5f + 10f, 0f), new Vector2(PageWidth * 0.7f - WalletIcon - 80f, WalletRow))
			.gameObject.AddComponent<TextMeshProUGUI>();
		r.Amount.alignment = TextAlignmentOptions.Right;
		r.Amount.fontSize = 50f;
		r.Amount.color = UiLook.Frame;
		r.Amount.raycastTarget = false;
		UiLook.UseGameFont(r.Amount);
		r.Id = -1;
		return r;
	}
}
