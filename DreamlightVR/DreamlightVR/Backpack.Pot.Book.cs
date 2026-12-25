using System;
using System.Collections.Generic;
using System.Linq;
using Definitions.Items;
using Mdl.Grid;
using Mdl.Ui;
using Mdl.Utils;
using TMPro;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands: the cook book by the stove ([UI] PotBook). The game's open storybook on a wooden stand, on the
// side of the pot away from the crate; its pages list the recipes you know, those you can cook now first.
//
//  - A finger works it: a tap on a recipe marks its ingredients in the crate and the open bag (a gold ring) and the pot's
//    card says what is still to add; again: marks off. Held on a recipe: the pot is filled (Backpack.Pot.Fill.cs). A slide
//    across a page, or its corner buttons, turn the pages; the tabs over the book are the game's own filters.
//  - The recipes and what the game knows of them (favourite, asked for by a quest, an order, a wished gift) are its own
//    list for this visit (RecipesListContent._allRecipes, filled by its UpdateInfo).
//  - Its own part of the pot (PotPart): failing, only the book goes.
internal static partial class Backpack
{
	private const int BookItem = 31500324, BookRows = 4;
	private const string BookMeshName = "Book_opened_low";
	// the book's own space: the model's metres (0.596 wide)
	private const float BookModelWide = 0.596f, PageW = 0.23f, PageH = 0.33f, RowH = 0.071f;
	private const float BookHold = 0.6f, BookTapMove = 0.015f, BookSlide = 0.04f;

	private sealed class BookHit
	{
		public int Panel;
		public Rect At;
		public BookRecipe Recipe;
		public int Row = -1;
		public Action Tap;
	}

	private sealed class BookTouch
	{
		public bool Above, On, Behind, Fired;
		public int Panel;
		public Vector2 From;
		public float Since, Travel;
		public BookHit Hit;
	}

	private sealed class BookTab
	{
		public string Name;
		public Func<BookRecipe, bool> Has;
	}

	private static Transform bookRoot, bookTilt, bookHoldRing;
	// left page, right page, the tabs
	private static readonly Transform[] bookPanels = new Transform[3];
	private static readonly Vector2[] bookHalf = { new Vector2(PageW * 0.5f, PageH * 0.5f), new Vector2(PageW * 0.5f, PageH * 0.5f), new Vector2(0.3f, 0.036f) };
	private static readonly List<Mesh> bookMeshes = new List<Mesh>();
	private static readonly List<BookHit> bookHits = new List<BookHit>();
	private static readonly BookTouch[] bookTouch = { new BookTouch(), new BookTouch() };
	private static readonly bool[] bookNear = new bool[2];
	private static MeshRenderer[] bookRing;
	private static Material bookLight, bookDark, bookNavy, bookCream;

	private static readonly List<BookRecipe> bookAll = new List<BookRecipe>();
	private static List<BookRecipe> bookList = new List<BookRecipe>();
	private static readonly List<BookTab> bookTabs = new List<BookTab>();
	private static List<(RecipeItemData Data, bool Favorite, bool Quest, bool Gift, bool Order)> bookRead;
	private static int bookReadAt, bookCheckAt, bookTab, bookPage;
	private static bool bookKnown, bookChecked, bookListDirty, bookReread;
	private static float bookReadFrom, bookHaveAt = -1f, bookCanTime;
	// the rows on show and what is to be made anew: 0 to 7 the rows, 8 the page's foot, 9 the tabs
	private static readonly Transform[] bookParts = new Transform[10];
	private static readonly bool[] bookDirty = new bool[10];
	private static readonly BookRecipe[] bookShown = new BookRecipe[BookRows * 2];
	private static readonly Queue<BookRecipe> bookVerify = new Queue<BookRecipe>();

	private static readonly Dictionary<string, LoadedIcon> bookIcons = new Dictionary<string, LoadedIcon>();
	private static readonly List<(Transform Card, string Addr)> bookPending = new List<(Transform, string)>();

	// where it stands, for these settings and that crate
	private static (float, float, bool, float, float, float, float) bookSpotFor;
	private static float bookSide, bookAhead;
	private static bool bookSpotKnown;
	private static (float, float, float) bookStandFor;
	private static Transform bookStand;

	private static BookRecipe markOf;
	private static Plan markPlan;
	private static bool markDirty;
	private static readonly List<SpriteRenderer> markRings = new List<SpriteRenderer>();

	// ---- each frame

	private static void BookTick()
	{
		if (!Plugin.PotBook.Value)
		{
			if (!Gone(bookRoot))
			{
				BookClear();
			}
			return;
		}
		if (!PotStands() || !BookSpot())
		{
			return;
		}
		if (Gone(bookRoot))
		{
			if (!BookMake())
			{
				return;
			}
		}
		if (bookHaveAt > 0f && Time.unscaledTime >= bookHaveAt)
		{
			bookHaveAt = -1f;
			if (Cooking)
			{
				bookHaveAt = Time.unscaledTime + 0.5f;
			}
			else
			{
				HaveCount();
				if (bookReread)
				{
					// (a recipe found: the game has it in its list by now)
					bookReread = bookKnown = false;
					bookRead = null;
					bookAll.Clear();
				}
				bookCheckAt = 0;
				bookChecked = false;
				markDirty = true;
			}
		}
		if (!bookKnown)
		{
			BookRead();
		}
		else if (!bookChecked)
		{
			BookCheck();
		}
		if (bookListDirty)
		{
			BookSort();
		}
		if (markDirty && potHaveKnown)
		{
			markDirty = false;
			markPlan = markOf != null ? PlanFor(markOf, false, 60) : null;
			potCardAt = 0f;
		}
		BookBuild();
		PicturesTick();
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			BookFinger(h);
		}
	}

	// what is in the bag or the pot has changed
	private static void BookCounts(float after)
	{
		bookHaveAt = Time.unscaledTime + after;
	}

	// ---- the recipes you know

	private static void BookRead()
	{
		if (!potHaveKnown)
		{
			// (the menu's list isn't there yet the first frames)
			HaveCount();
			return;
		}
		if (bookRead == null)
		{
			bookReadFrom = Time.unscaledTime;
			bookReadAt = 0;
			bookRead = BookSource();
			return;
		}
		for (int n = 0; n < 6 && bookReadAt < bookRead.Count; n++)
		{
			var x = bookRead[bookReadAt++];
			try
			{
				BookAdd(x.Data, x.Favorite, x.Quest, x.Gift, x.Order);
			}
			catch (Exception ex)
			{
				Warn("a recipe of the cook book", ex);
			}
		}
		if (bookReadAt < bookRead.Count)
		{
			return;
		}
		bookRead = null;
		bookKnown = true;
		bookCheckAt = 0;
		bookChecked = false;
		BookTabs();
		Plugin.L.LogInfo("Cook book: " + bookAll.Count + " recipes known, " + bookTabs.Count + " tabs, read in " + (Time.unscaledTime - bookReadFrom).ToString("F1") + " s");
	}

	private static List<(RecipeItemData, bool, bool, bool, bool)> BookSource()
	{
		var list = new List<(RecipeItemData, bool, bool, bool, bool)>();
		try
		{
			RecipesListContent c = pot._recipeContent._mcRecipesListContent;
			bool there = c._allRecipes != null && c._allRecipes.Length > 0;
			if (!there)
			{
				c.UpdateInfo();
			}
			int hidden = 0, unknown = 0;
			foreach (RecipesListContent.RecipeInfo r in c._allRecipes)
			{
				if (r?.RecipeData == null || r.ResultItemData == null)
				{
					continue;
				}
				if (!r.IsVisible || !r.IsUnlocked)
				{
					hidden += r.IsVisible ? 0 : 1;
					unknown += r.IsVisible ? 1 : 0;
					continue;
				}
				list.Add((r.RecipeData, r.IsFavorite, r.IsQuest, r.IsGift, r.IsOrder));
			}
			Plugin.L.LogInfo("Cook book: the game's list" + (there ? "" : " (asked for)") + ": " + list.Count + " known, " + unknown + " not yet, " + hidden + " it never shows");
		}
		catch (Exception ex)
		{
			list.Clear();
			Plugin.L.LogWarning("Cook book: the game's recipe list can't be read, the known ones alone: " + ex);
		}
		if (list.Count == 0)
		{
			var known = BackpackContent.PlayerProfile?.Cookbook?.Recipes;
			for (int i = 0; known != null && i < known.Count; i++)
			{
				RecipeItemData r = ItemDatabase.Instance.GetItemData(Item.New(known[i]))?.TryCast<RecipeItemData>();
				if (r?.ResultItemData != null)
				{
					list.Add((r, false, false, false, false));
				}
			}
		}
		return list;
	}

	private static void BookAdd(RecipeItemData r, bool favorite, bool quest, bool gift, bool order)
	{
		MealItemData m = r.ResultItemData;
		var b = new BookRecipe { Data = r, Id = r.ID, Name = Localized(m.DisplayName), Icon = m.IconAddress, Stars = m.StarRating, Type = m.MealType, Favorite = favorite, Quest = quest, Gift = gift, Order = order, Needs = new List<Need>() };
		var all = r.Ingredients;
		for (int i = 0; i < all.Count; i++)
		{
			var x = all[i];
			IItemData d = x.CookingIngredientData;
			var n = new Need { Of = x, Icon = d?.IconAddress, Name = d != null ? Localized(d.DisplayName) : "?" };
			switch (x.IngredientCase)
			{
				case RecipeItemData.Types.Ingredient.IngredientOneofCase.ItemID:
					n.Item = x.ItemID;
					n.Key = "item " + x.ItemID;
					break;
				case RecipeItemData.Types.Ingredient.IngredientOneofCase.Any:
					n.Key = "any " + x.Any;
					break;
				default:
					n.Key = x.IngredientCase + " " + BookIds(x);
					break;
			}
			b.Needs.Add(n);
		}
		if (b.Needs.Count > 0)
		{
			bookAll.Add(b);
		}
	}

	private static string BookIds(RecipeItemData.Types.Ingredient x)
	{
		var items = x.IngredientCase == RecipeItemData.Types.Ingredient.IngredientOneofCase.TagsList ? x.Tags : x.ItemsList;
		var ids = new List<int>();
		for (int i = 0; items != null && i < items.Length; i++)
		{
			ids.Add(items[i].ItemID);
		}
		return string.Join(",", ids);
	}

	// which can be cooked with what you have, a little a frame
	private static void BookCheck()
	{
		long from = System.Diagnostics.Stopwatch.GetTimestamp();
		do
		{
			if (bookCheckAt >= bookAll.Count)
			{
				bookChecked = true;
				bookListDirty = true;
				Plugin.L.LogInfo("Cook book: " + bookAll.Count(r => r.Can) + " of " + bookAll.Count + " can be cooked now (" + potHave.Count + " kinds of ingredient at hand); " + (bookCanTime * 1000f).ToString("F1") + " ms in all");
				bookCanTime = 0f;
				return;
			}
			BookRecipe r = bookAll[bookCheckAt++];
			r.Can = Array.IndexOf(Match(r.Needs, potHave), 0) < 0;
		}
		while (System.Diagnostics.Stopwatch.GetTimestamp() - from < System.Diagnostics.Stopwatch.Frequency / 2000);
		bookCanTime += (System.Diagnostics.Stopwatch.GetTimestamp() - from) / (float)System.Diagnostics.Stopwatch.Frequency;
	}

	// ---- the tabs: the game's own filters, those with something in them

	private static void BookTabs()
	{
		string Label(string key, string plain)
		{
			string s = Localized(key);
			return string.IsNullOrEmpty(s) || s == key ? plain : s;
		}
		bookTabs.Clear();
		bookTabs.Add(new BookTab { Name = Label("menu.cooking_category_all", "All"), Has = _ => true });
		bookTabs.Add(new BookTab { Name = Label("menu.cooking_category_cookable", "Can cook"), Has = r => r.Can });
		bookTabs.Add(new BookTab { Name = Label("menu.cooking_category_favorite", "Favorites"), Has = r => r.Favorite });
		var types = new List<(int Order, BookTab Tab)>();
		foreach (int type in bookAll.Select(r => r.Type).Where(t => t != 0).Distinct())
		{
			MealTypeTagItemData d = ItemDatabase.Instance.GetItemData(Item.New(type))?.TryCast<MealTypeTagItemData>();
			if (d != null)
			{
				int t = type;
				types.Add((d.SortPriority, new BookTab { Name = Localized(d.DisplayName), Has = r => r.Type == t }));
			}
		}
		bookTabs.AddRange(types.OrderBy(t => t.Order).Select(t => t.Tab).Take(4));
		bookTabs.Add(new BookTab { Name = Label("menu.cooking_category_quest", "Quest"), Has = r => r.Quest });
		bookTabs.Add(new BookTab { Name = Label("menu.cooking_category_gift", "Gift"), Has = r => r.Gift });
		bookTabs.Add(new BookTab { Name = Label("menu.cooking_category_order", "Order"), Has = r => r.Order });
		for (int i = bookTabs.Count - 1; i > 2; i--)
		{
			if (!bookAll.Exists(r => bookTabs[i].Has(r)))
			{
				bookTabs.RemoveAt(i);
			}
		}
		bookTab = 0;
		bookDirty[9] = true;
	}

	private static int BookPages => Mathf.Max(1, (bookList.Count + BookRows * 2 - 1) / (BookRows * 2));

	private static void BookSort()
	{
		bookListDirty = false;
		if (bookTabs.Count == 0)
		{
			return;
		}
		bookList = bookAll.Where(bookTabs[bookTab].Has).OrderBy(r => r.Can ? 0 : 1).ThenBy(r => r.Name, StringComparer.CurrentCulture).ToList();
		bookPage = Mathf.Clamp(bookPage, 0, BookPages - 1);
		BookPageDirty();
	}

	private static void BookPageDirty()
	{
		bookVerify.Clear();
		for (int i = 0; i < bookShown.Length; i++)
		{
			int at = bookPage * BookRows * 2 + i;
			bookShown[i] = at < bookList.Count ? bookList[at] : null;
			bookDirty[i] = true;
			if (bookShown[i] != null && bookShown[i].Can)
			{
				bookVerify.Enqueue(bookShown[i]);
			}
		}
		bookDirty[8] = true;
	}

	private static void BookTurn(int by, string how)
	{
		int to = Mathf.Clamp(bookPage + by, 0, BookPages - 1);
		if (to == bookPage)
		{
			return;
		}
		bookPage = to;
		BookPageDirty();
		Plugin.L.LogInfo("Cook book: page " + (bookPage + 1) + " of " + BookPages + " (" + how + ")");
	}

	// ---- what is on the pages, one part a frame

	private static void BookBuild()
	{
		int i = Array.IndexOf(bookDirty, true);
		if (i < 0)
		{
			// the ones on show asked of the game itself: with what you have, is it that dish that comes out?
			if (bookVerify.Count > 0 && !Cooking)
			{
				BookRecipe r = bookVerify.Dequeue();
				Plan p = PlanFor(r, false, 12);
				if (!p.Can && r.Can)
				{
					r.Can = false;
					int row = Array.IndexOf(bookShown, r);
					if (row >= 0)
					{
						bookDirty[row] = true;
					}
					Plugin.L.LogInfo("Cook book: " + r.Name + " can't be cooked after all: " + (p.Other ? "it would become another dish" : "missing " + string.Join(", ", p.Missing)));
				}
			}
			return;
		}
		bookDirty[i] = false;
		int panel = i == 9 ? 2 : i == 8 ? 0 : i / BookRows;
		bookHits.RemoveAll(x => x.Row == i);
		if (!Gone(bookParts[i]))
		{
			// (each has its own)
			foreach (Renderer r in bookParts[i].GetComponentsInChildren<Renderer>(true))
			{
				if (r.GetComponent<TextMeshPro>() == null && !Gone(r.sharedMaterial))
				{
					Object.Destroy(r.sharedMaterial);
				}
			}
			Destroy(bookParts[i]);
		}
		Transform t = bookParts[i] = NewPart("Part " + i, bookPanels[panel]);
		if (i == 9)
		{
			BookTabsDraw(t);
		}
		else if (i == 8)
		{
			BookFoot(t);
		}
		else if (bookShown[i] != null)
		{
			BookRow(t, i, bookShown[i]);
		}
		ToPanelLayer(t);
	}

	private static TextMeshPro BookText(Transform parent, string s, float size, Vector2 box, Vector3 at, Color color, TextAlignmentOptions align)
	{
		TextMeshPro t = Text(parent, s, size, box, at);
		t.color = color;
		t.alignment = align;
		t.enableAutoSizing = true;
		t.fontSizeMax = size;
		t.fontSizeMin = size * 0.65f;
		t.overflowMode = TextOverflowModes.Ellipsis;
		OnTop(t, 4406);
		return t;
	}

	private static void BookRow(Transform t, int i, BookRecipe r)
	{
		float y = PageH * 0.5f - 0.007f - RowH * (i % BookRows + 0.5f);
		t.localPosition = new Vector3(0f, y, 0f);
		bool marked = r == markOf;
		// (what can't be used is an outline on the clear face, as everywhere: docs/DESIGN_LANGUAGE.md)
		var size = new Vector2(PageW - 0.012f, RowH - 0.005f);
		UiLook.CardPart(t, "RowFrame", size, new Vector3(0f, 0f, -0.0004f), marked ? UiLook.Gold : r.Can ? UiLook.Frame : UiLook.Hex(0x8090C8), 4402);
		float line = marked ? 0.005f : r.Can ? 0.002f : 0.0015f;
		UiLook.CardPart(t, "RowFace", size - Vector2.one * line, new Vector3(0f, 0f, -0.0006f), r.Can ? UiLook.Navy2 : UiLook.Face, 4403);
		float dim = r.Can ? 1f : 0.45f, left = -size.x * 0.5f;
		BookPicture(t, r.Icon, 0.054f, new Vector3(left + 0.032f, 0f, -0.001f), dim);
		float x0 = left + 0.063f, wide = size.x - 0.067f;
		BookText(t, r.Name, 0.125f, new Vector2(wide, 0.02f), new Vector3(x0 + wide * 0.5f, 0.02f, -0.001f), r.Can ? UiLook.Ink : UiLook.SoftInk, TextAlignmentOptions.Left);
		if (starIcon != null)
		{
			for (int k = 0; k < r.Stars; k++)
			{
				BookTexture(t, starIcon, starUv, 0.011f, new Vector3(x0 + 0.006f + k * 0.0125f, 0.0035f, -0.001f), UiLook.Faded(UiLook.StarInk, dim));
			}
		}
		else if (r.Stars > 0)
		{
			BookText(t, r.Stars + (r.Stars == 1 ? " star" : " stars"), 0.075f, new Vector2(0.08f, 0.012f), new Vector3(x0 + 0.04f, 0.0035f, -0.001f), UiLook.StarInk, TextAlignmentOptions.Left);
		}
		int[] have = Match(r.Needs, potHave);
		for (int k = 0; k < r.Needs.Count && k < PotMost; k++)
		{
			BookPicture(t, r.Needs[k].Icon, 0.026f, new Vector3(x0 + 0.013f + k * 0.029f, -0.0175f, -0.001f), have[k] != 0 ? 1f : 0.3f);
		}
		bookHits.Add(new BookHit { Panel = i / BookRows, Row = i, Recipe = r, At = new Rect(-size.x * 0.5f, y - size.y * 0.5f, size.x, size.y), Tap = () => BookMark(r) });
	}

	private static void BookButton(Transform t, int row, int panel, string text, Vector2 at, Vector2 size, bool on, bool lit, Action tap)
	{
		UiLook.CardPart(t, "ButtonFrame", size, new Vector3(at.x, at.y, -0.0004f), lit ? UiLook.Gold : on ? UiLook.Frame : UiLook.Hex(0x8090C8), 4402);
		UiLook.CardPart(t, "ButtonFace", size - Vector2.one * (lit ? 0.004f : 0.002f), new Vector3(at.x, at.y, -0.0006f), lit || !on ? UiLook.Face : UiLook.Navy2, 4403);
		BookText(t, text, 0.11f, size - new Vector2(0.008f, 0.004f), new Vector3(at.x, at.y, -0.001f), on ? UiLook.Ink : UiLook.SoftInk, TextAlignmentOptions.Center);
		if (on)
		{
			bookHits.Add(new BookHit { Panel = panel, Row = row, At = new Rect(at - size * 0.5f, size), Tap = tap });
		}
	}

	// the foot of both pages (the right one's hangs on the right panel)
	private static void BookFoot(Transform t)
	{
		float y = -PageH * 0.5f + 0.02f;
		var size = new Vector2(0.072f, 0.027f);
		float x = PageW * 0.5f - size.x * 0.5f - 0.006f;
		BookButton(t, 8, 0, "Back", new Vector2(-x, y), size, bookPage > 0, false, () => BookTurn(-1, "its button"));
		BookText(t, bookList.Count == 0 ? "" : (bookPage + 1) + " / " + BookPages, 0.1f, new Vector2(0.12f, 0.02f), new Vector3(0.045f, y, -0.001f), UiLook.SoftInk, TextAlignmentOptions.Center);
		if (bookList.Count == 0)
		{
			BookText(t, bookKnown ? "No recipes here" : "Reading...", 0.13f, new Vector2(PageW - 0.03f, 0.03f), new Vector3(0f, 0.05f, -0.001f), UiLook.Ink, TextAlignmentOptions.Center);
		}
		Transform right = NewPart("Right", t);
		right.SetPositionAndRotation(bookPanels[1].position, bookPanels[1].rotation);
		BookButton(right, 8, 1, "Next", new Vector2(x, y), size, bookPage < BookPages - 1, false, () => BookTurn(1, "its button"));
		BookText(right, "Tap: show what goes in\nHold: fill the pot", 0.075f, new Vector2(0.13f, 0.024f), new Vector3(-0.043f, y, -0.001f), UiLook.SoftInk, TextAlignmentOptions.Center);
	}

	private static void BookTabsDraw(Transform t)
	{
		int cols = bookTabs.Count > 5 ? (bookTabs.Count + 1) / 2 : Mathf.Max(1, bookTabs.Count);
		float wide = Mathf.Min(0.14f, 0.6f / cols);
		for (int i = 0; i < bookTabs.Count; i++)
		{
			int n = i, row = i / cols, inRow = Mathf.Min(cols, bookTabs.Count - row * cols);
			var at = new Vector2((i % cols - (inRow - 1) * 0.5f) * wide, bookTabs.Count > cols ? 0.018f - row * 0.036f : 0f);
			BookButton(t, 9, 2, bookTabs[i].Name, at, new Vector2(wide - 0.006f, 0.03f), true, i == bookTab, () =>
			{
				bookTab = n;
				bookPage = 0;
				bookListDirty = true;
				bookDirty[9] = true;
				Plugin.L.LogInfo("Cook book: tab " + bookTabs[n].Name);
			});
		}
	}

	// ---- pictures: its own, let go of when the pot is

	private static Transform BookTexture(Transform parent, Texture tex, Rect uv, float size, Vector3 at, Color color)
	{
		Transform c = Card(parent, "Picture", size);
		c.localPosition = at;
		Material m = c.GetComponent<MeshRenderer>().material;
		m.renderQueue = 4405;
		m.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
		m.color = color;
		if (tex != null)
		{
			m.mainTexture = tex;
			m.mainTextureScale = uv.size;
			m.mainTextureOffset = uv.position;
		}
		return c;
	}

	private static void BookPicture(Transform parent, string addr, float size, Vector3 at, float alpha)
	{
		if (string.IsNullOrEmpty(addr))
		{
			return;
		}
		Transform c = BookTexture(parent, null, default, size, at, new Color(1f, 1f, 1f, alpha));
		if (!bookIcons.ContainsKey(addr))
		{
			bookIcons[addr] = new LoadedIcon { Handle = MdlAddressables.LoadAssetAsync<Sprite>((Il2CppSystem.Object)(Il2CppSystem.String)addr) };
		}
		// (an empty card would be a white square)
		c.gameObject.SetActive(false);
		bookPending.Add((c, addr));
	}

	private static void PicturesTick()
	{
		for (int i = bookPending.Count - 1; i >= 0; i--)
		{
			var (card, addr) = bookPending[i];
			if (Gone(card) || !bookIcons.TryGetValue(addr, out LoadedIcon l))
			{
				bookPending.RemoveAt(i);
				continue;
			}
			if (!l.Done)
			{
				if (!l.Handle.IsDone)
				{
					continue;
				}
				l.Done = true;
				l.Sprite = l.Handle.Status == AsyncOperationStatus.Succeeded ? l.Handle.Result : null;
			}
			bookPending.RemoveAt(i);
			Sprite sp = l.Sprite;
			if (sp == null || sp.texture == null)
			{
				continue;
			}
			Material m = card.GetComponent<MeshRenderer>().material;
			Rect r = sp.textureRect;
			float w = sp.texture.width, h = sp.texture.height;
			m.mainTexture = sp.texture;
			m.mainTextureScale = new Vector2(r.width / w, r.height / h);
			m.mainTextureOffset = new Vector2(r.x / w, r.y / h);
			card.gameObject.SetActive(true);
		}
	}

	private static void PicturesFree()
	{
		bookPending.Clear();
		foreach (LoadedIcon l in bookIcons.Values)
		{
			try
			{
				MdlAddressables.Release(l.Handle);
			}
			catch
			{
			}
		}
		bookIcons.Clear();
	}

	// ---- the finger

	/// <summary>CrateAt: that hand is at the book, it doesn't point past it into the crate.</summary>
	private static bool BookHas(Hand h) => bookNear[(int)h] && !Gone(bookRoot) && bookRoot.gameObject.activeSelf;

	private static void BookFinger(Hand h)
	{
		BookTouch f = bookTouch[(int)h];
		bookNear[(int)h] = false;
		if (!bookRoot.gameObject.activeSelf || !PotFree(h) || crateHeld[(int)h] != null || Stirs(h) || !TouchStop.Tip(h, out Vector3 tip))
		{
			BookFingerOff(f);
			return;
		}
		float s = VRRig.S;
		// (real metres for one of the book's)
		float m = bookPanels[0].lossyScale.x / s;
		int panel = -1;
		Vector3 at = default;
		for (int i = 0; i < 3; i++)
		{
			if (f.On && i != f.Panel)
			{
				continue;
			}
			Vector3 p = bookPanels[i].InverseTransformPoint(tip);
			float past = f.On ? 0.03f : 0.004f;
			if (Mathf.Abs(p.x) < bookHalf[i].x + past && Mathf.Abs(p.y) < bookHalf[i].y + past && -p.z * m < 0.12f && -p.z * m > -0.1f)
			{
				panel = i;
				at = p;
				break;
			}
		}
		if (panel < 0)
		{
			BookFingerOff(f);
			return;
		}
		bookNear[(int)h] = true;
		TouchStop.Near(h);
		if (panel != f.Panel && !f.On)
		{
			f.Above = f.Behind = false;
		}
		f.Panel = panel;
		Vector3 normal = -bookPanels[panel].forward, onPage = tip + bookPanels[panel].forward * (-at.z * m * s);
		float off = -at.z * m;
		var here = new Vector2(at.x, at.y);
		if (!f.On)
		{
			if (off > 0f)
			{
				f.Above = true;
				f.Behind = false;
				if (off < 0.02f)
				{
					TouchStop.Ring(h, onPage, normal, off);
				}
				return;
			}
			if (!f.Above || f.Behind || off < -0.03f)
			{
				// (up through the book from under it: never a touch)
				f.Behind = true;
				return;
			}
			f.On = true;
			f.Fired = false;
			f.From = here;
			f.Since = Time.unscaledTime;
			f.Travel = 0f;
			f.Hit = bookHits.Find(x => x.Panel == panel && x.At.Contains(here));
			TouchStop.Contact(h, onPage, normal);
			return;
		}
		Vector2 moved = (here - f.From) * m;
		f.Travel = Mathf.Max(f.Travel, moved.magnitude);
		float held = Time.unscaledTime - f.Since;
		if (off > 0.004f)
		{
			if (!f.Fired && f.Travel < BookTapMove && f.Hit != null)
			{
				TouchStop.Fired(h);
				f.Hit.Tap();
			}
			BookFingerOff(f);
			f.Above = true;
			return;
		}
		if (off < -TouchStop.MaxDepth)
		{
			BookFingerOff(f);
			f.Behind = true;
			return;
		}
		if (off < 0f)
		{
			TouchStop.Want(h, normal * (-off * s));
		}
		if (f.Fired)
		{
			return;
		}
		if (panel < 2 && Mathf.Abs(moved.x) >= BookSlide && Mathf.Abs(moved.x) > Mathf.Abs(moved.y))
		{
			f.Fired = true;
			BookRing(f, 0f);
			TouchStop.Fired(h);
			BookTurn(moved.x < 0f ? 1 : -1, "a slide");
			return;
		}
		if (f.Hit?.Recipe == null || f.Travel >= BookTapMove)
		{
			BookRing(f, 0f);
			return;
		}
		// (a tap shows no ring yet)
		BookRing(f, Mathf.Clamp01((held - 0.15f) / (BookHold - 0.15f)));
		if (held >= BookHold)
		{
			f.Fired = true;
			BookRing(f, 0f);
			TouchStop.Fired(h);
			BookFill(h, f.Hit.Recipe);
		}
	}

	private static void BookFingerOff(BookTouch f)
	{
		if (f.On)
		{
			BookRing(f, 0f);
		}
		f.On = f.Above = f.Behind = f.Fired = false;
		f.Hit = null;
	}

	// the ring of dots round the recipe's picture, filling while it is held
	private static void BookRing(BookTouch f, float p)
	{
		if (p <= 0f && bookRing == null || Gone(bookHoldRing))
		{
			return;
		}
		if (p > 0f && f.Hit != null)
		{
			bookHoldRing.SetParent(bookPanels[f.Panel], false);
			bookHoldRing.localPosition = new Vector3(f.Hit.At.xMin + 0.032f, f.Hit.At.center.y, -0.002f);
		}
		bool made = bookRing == null;
		DotRing(ref bookRing, bookHoldRing, p, 0.04f);
		if (made && bookRing != null)
		{
			foreach (MeshRenderer r in bookRing)
			{
				r.material.renderQueue = 4407;
			}
		}
	}

	// ---- a tap: its ingredients marked

	private static void BookMark(BookRecipe r)
	{
		BookRecipe was = markOf;
		markOf = markOf == r ? null : r;
		markPlan = null;
		markDirty = true;
		potCardAt = 0f;
		for (int i = 0; i < bookShown.Length; i++)
		{
			bookDirty[i] |= bookShown[i] != null && (bookShown[i] == was || bookShown[i] == markOf);
		}
		Plugin.L.LogInfo("Cook book: " + (markOf != null ? "marked " : "no longer marked ") + r.Name);
	}

	private static void BookFill(Hand h, BookRecipe r)
	{
		if (Cooking || fillIds.Count > 0 || potDrops.Count > 0)
		{
			PotNo(h, "One moment");
			return;
		}
		HaveCount();
		Plan p = PlanFor(r, true, 60);
		if (!p.Can)
		{
			PotNo(h, p.Missing.Count > 0 ? "Missing: " + string.Join(", ", p.Missing) : "What you have makes another dish");
			return;
		}
		if (p.Add.Count == 0 && p.Extra.Count == 0)
		{
			PotNo(h, "All of it is in the pot");
			return;
		}
		Fill(h, p, r.Name);
	}

	// the pot's card: what is still to do for the recipe marked
	private static string MarkSays()
	{
		if (markOf == null || markPlan == null || Cooking)
		{
			return "";
		}
		var say = new List<string>();
		if (markPlan.Add.Count > 0)
		{
			say.Add("Still to add: " + string.Join(", ", markPlan.Add.Select(id => TextsFor(id).Name)));
		}
		if (markPlan.Missing.Count > 0)
		{
			say.Add("You have no: " + string.Join(", ", markPlan.Missing));
		}
		if (markPlan.Extra.Count > 0)
		{
			say.Add("Doesn't belong: " + string.Join(", ", markPlan.Extra.Select(id => TextsFor(id).Name)));
		}
		return markOf.Name + "\n" + (say.Count > 0 ? string.Join("\n", say) : "All in the pot");
	}

	// one gold ring for each ingredient still to go in: on one of it in the crate, and on its slot in the open bag
	private static void MarksPlace(bool on)
	{
		int n = 0;
		if (on && markOf != null && markPlan != null)
		{
			foreach (int id in markPlan.Add.Distinct())
			{
				CrateBody b = crateBodies.Find(x => x.Of.Id == id && !Gone(x.T) && x.T.gameObject.activeInHierarchy);
				if (b != null)
				{
					MarkRing(n++, b.T.position, crateItemSize * 1.3f);
				}
				if (state != State.Away)
				{
					Spot sp = spots.Find(x => x.Slot != null && x.Slot.Id == id && !Gone(x.T) && x.T.gameObject.activeInHierarchy);
					if (sp != null)
					{
						MarkRing(n++, sp.T.position, Plugin.BackpackItemSize.Value * 1.3f);
					}
				}
			}
		}
		for (int i = n; i < markRings.Count; i++)
		{
			if (!Gone(markRings[i]))
			{
				Shown(markRings[i].transform, false);
			}
		}
	}

	private static void MarkRing(int i, Vector3 at, float size)
	{
		while (markRings.Count <= i)
		{
			markRings.Add(null);
		}
		if (Gone(markRings[i]))
		{
			markRings[i] = ThinRing("VR_BookMark");
			markRings[i].color = UiLook.Gold;
		}
		Transform t = markRings[i].transform;
		Shown(t, true);
		Vector3 look = at - VRRig.I.Head.position;
		t.SetPositionAndRotation(at, Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : Vector3.forward, Vector3.up));
		t.localScale = Vector3.one * (size * VRRig.S / RingUnits);
	}

	// ---- where it stands

	private static float BookWide => Mathf.Clamp(Plugin.PotBookSize.Value, 0.3f, 1f);

	// false: the crate's spot isn't known yet
	private static bool BookSpot()
	{
		bool noCrate = potBroken.Contains("crate");
		if (noCrate && crateWay == Vector3.zero)
		{
			PlayerSpot();
		}
		if (!noCrate && (Gone(crateRoot) || crateBoxes.Count == 0 || !spotKnown))
		{
			return bookSpotKnown;
		}
		float cSide = noCrate ? Plugin.PotCrateSide.Value : spotSide, cAhead = noCrate ? 100f : spotAhead;
		var want = (Plugin.PotBookSide.Value, Plugin.PotBookForward.Value, Plugin.PotCrateFree.Value, cSide, cAhead, BookWide, crateAs.Wide);
		if (bookSpotKnown && bookSpotFor.Equals(want))
		{
			return true;
		}
		bookSpotFor = want;
		bookSpotKnown = true;
		// the side away from the crate
		float to = cSide >= 0f ? -1f : 1f, side = Plugin.PotBookSide.Value * to, ahead = Plugin.PotBookForward.Value;
		bookSide = side;
		bookAhead = ahead;
		GridScript grid = potStall.GetComponentInParent<GridObjectScript>()?.GridScript;
		if (!Plugin.PotCrateFree.Value || grid == null)
		{
			Plugin.L.LogInfo("Cook book: stands as set, " + side.ToString("F2") + " m left, " + ahead.ToString("F2") + " ahead");
			return true;
		}
		var half = new Vector2(BookWide * 0.53f, BookWide * 0.32f);
		float crateHalf = crateAs.Wide * 0.5f + 0.04f, near = half.x + 0.25f;
		var tries = new List<Vector2> { new Vector2(side, ahead) };
		foreach (float a in new[] { ahead, ahead * 0.5f, 0f, -0.3f })
		{
			tries.Add(new Vector2(to * near, a));
			tries.Add(new Vector2(side, a));
			tries.Add(new Vector2(-to * near, a));
			tries.Add(new Vector2(-side, a));
		}
		float least = float.MaxValue;
		foreach (Vector2 v in tries)
		{
			if (Mathf.Abs(v.x - cSide) < half.x + crateHalf && Mathf.Abs(v.y - cAhead) < half.y + crateHalf)
			{
				continue;
			}
			float full = Taken(grid, SpotAt(v.x, v.y), half, out _);
			full = full <= 0.1f ? 0f : full;
			if (full < least - 0.001f)
			{
				least = full;
				bookSide = v.x;
				bookAhead = v.y;
			}
		}
		Plugin.L.LogInfo("Cook book: stands " + bookSide.ToString("F2") + " m left, " + bookAhead.ToString("F2") + " ahead (set: " + side.ToString("F2") + " / " + ahead.ToString("F2") + "), " + (least <= 0f ? "free" : least > 1f ? "nothing free of the crate, as set" : (least * 100f).ToString("F0") + "% taken"));
		return true;
	}

	// ---- the book itself

	// false: its model is still loading
	private static bool BookMake()
	{
		GameObject prefab = PotPrefab(PrefabOf(BookItem), out bool ready);
		if (!ready)
		{
			return false;
		}
		bookRoot = NewPart("VR_CookBook", null);
		bookRoot.gameObject.layer = 0;
		// (until it is in its place)
		bookRoot.gameObject.SetActive(false);
		bookTilt = NewPart("Tilt", bookRoot);
		bookTilt.gameObject.layer = 0;
		bookLight = Tablet.PlainLit(new Color(0.62f, 0.43f, 0.26f), "VR_BookWood");
		bookDark = Tablet.PlainLit(new Color(0.45f, 0.29f, 0.16f), "VR_BookPost");
		MeshFilter of = null;
		if (prefab != null)
		{
			foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
			{
				if (mf.sharedMesh != null && mf.sharedMesh.name == BookMeshName && mf.GetComponent<MeshRenderer>() != null)
				{
					of = mf;
					break;
				}
			}
		}
		// (lying open, its pages up: as measured in the game's file)
		Vector3 box = of != null ? of.sharedMesh.bounds.size : default;
		if (of != null && Mathf.Abs(box.x - BookModelWide) < 0.02f && box.y < 0.12f)
		{
			GameObject g = new GameObject("Book");
			g.transform.SetParent(bookTilt, false);
			g.AddComponent<MeshFilter>().sharedMesh = of.sharedMesh;
			g.AddComponent<MeshRenderer>().sharedMaterials = Still(of.GetComponent<MeshRenderer>().sharedMaterials);
		}
		else
		{
			bookNavy = Tablet.PlainLit(new Color(0.16f, 0.2f, 0.33f), "VR_BookCover");
			bookCream = Tablet.PlainLit(new Color(0.9f, 0.84f, 0.7f), "VR_BookPages");
			var cover = new Boards();
			cover.Add(new Vector3(0f, 0.006f, 0.006f), new Vector3(BookModelWide, 0.012f, 0.38f));
			cover.Make("Cover", bookTilt, Vector3.zero, bookNavy, bookMeshes);
			var pages = new Boards();
			pages.Add(new Vector3(-0.142f, 0.043f, 0.006f), new Vector3(0.27f, 0.062f, 0.355f));
			pages.Add(new Vector3(0.142f, 0.043f, 0.006f), new Vector3(0.27f, 0.062f, 0.355f));
			pages.Make("Pages", bookTilt, Vector3.zero, bookCream, bookMeshes);
		}
		for (int i = 0; i < 3; i++)
		{
			Transform p = bookPanels[i] = NewPart(i == 0 ? "Left" : i == 1 ? "Right" : "Tabs", bookTilt);
			Quaternion up = Quaternion.LookRotation(Vector3.down, Vector3.forward);
			if (i < 2)
			{
				float side = i == 0 ? -1f : 1f;
				// (a page falls off towards its outer edge)
				p.localPosition = new Vector3(side * 0.16f, 0.096f, 0.006f);
				p.localRotation = Quaternion.AngleAxis(-side * 5.7f, Vector3.forward) * up;
				UiLook.CardPart(p, "Frame", new Vector2(PageW + 0.003f, PageH + 0.003f), new Vector3(0f, 0f, 0.0004f), UiLook.Frame, 4400);
				UiLook.CardPart(p, "Face", new Vector2(PageW, PageH), Vector3.zero, UiLook.Face, 4401);
			}
			else
			{
				p.localPosition = new Vector3(0f, 0.045f, 0.24f);
				p.localRotation = up;
			}
			ToPanelLayer(p);
		}
		bookHoldRing = NewPart("Hold", bookPanels[0]);
		bookStandFor = default;
		bookDirty[8] = true;
		bookDirty[9] = bookTabs.Count > 0;
		if (bookKnown)
		{
			bookListDirty = true;
		}
		Plugin.L.LogInfo("Cook book: " + (of != null ? "the game's book, box " + box.ToString("F3") : "the game's book isn't there: a built one"));
		return true;
	}

	// a board under it, a ledge at its foot, a post down to the ground
	private static void BookStand(float up)
	{
		float tilt = Plugin.PotBookTilt.Value, k = BookWide / BookModelWide;
		var want = (up, tilt, k);
		if (!Gone(bookStand) && bookStandFor.Equals(want))
		{
			return;
		}
		bookStandFor = want;
		Destroy(bookStand);
		bookMeshes.RemoveAll(m => Gone(m));
		bookStand = NewPart("Stand", bookRoot);
		bookStand.gameObject.layer = 0;
		var board = new Boards();
		board.Add(new Vector3(0f, -0.009f, 0.045f) * k, new Vector3(0.63f * k, 0.016f, 0.48f * k));
		// (the tabs' ledge)
		board.Add(new Vector3(0f, 0.018f, 0.24f) * k, new Vector3(0.63f, 0.04f, 0.085f) * k);
		board.Add(new Vector3(0f, 0.012f * k, -0.2f * k), new Vector3(0.63f * k, 0.05f * k, 0.016f));
		Transform lean = NewPart("Lean", bookStand);
		lean.localRotation = Quaternion.Euler(-tilt, 0f, 0f);
		board.Make("Board", lean, Vector3.zero, bookLight, bookMeshes);
		var post = new Boards();
		post.Add(new Vector3(0f, -up * 0.5f - 0.02f, 0.03f), new Vector3(0.05f, up - 0.04f, 0.05f));
		post.Add(new Vector3(0f, -up + 0.015f, 0.03f), new Vector3(0.34f, 0.03f, 0.3f));
		post.Make("Post", bookStand, Vector3.zero, bookDark, bookMeshes);
	}

	// just before drawing
	private static void BookPlace()
	{
		if (Gone(bookRoot) || !BookSpot())
		{
			MarksPlace(false);
			return;
		}
		float s = VRRig.S;
		Vector3 at = SpotAt(bookSide, bookAhead);
		at.y = PotCentre.y + Plugin.PotBookUp.Value * s;
		// turned to where you stand
		Vector3 way = Vector3.ProjectOnPlane(at - crateFrom, Vector3.up);
		bookRoot.SetPositionAndRotation(at, Quaternion.LookRotation(way.sqrMagnitude > 1e-4f ? way : crateWay, Vector3.up));
		bookRoot.localScale = Vector3.one * s;
		bookTilt.localRotation = Quaternion.Euler(-Plugin.PotBookTilt.Value, 0f, 0f);
		bookTilt.localScale = Vector3.one * (BookWide / BookModelWide);
		BookStand(Mathf.Max(0.2f, (at.y - crateFrom.y) / s));
		Shown(bookRoot, true);
		MarksPlace(PotActive && !SettingsMenu.Open);
	}

	private static void BookHide()
	{
		Shown(bookRoot, false);
		MarksPlace(false);
		foreach (BookTouch f in bookTouch)
		{
			BookFingerOff(f);
		}
	}

	// ---- away

	private static void BookClear()
	{
		MarksPlace(false);
		Destroy(bookRoot);
		bookRoot = bookTilt = bookHoldRing = bookStand = null;
		Array.Clear(bookPanels, 0, bookPanels.Length);
		Array.Clear(bookParts, 0, bookParts.Length);
		Array.Clear(bookDirty, 0, bookDirty.Length);
		Array.Clear(bookShown, 0, bookShown.Length);
		foreach (Mesh m in bookMeshes)
		{
			if (!Gone(m))
			{
				Object.Destroy(m);
			}
		}
		bookMeshes.Clear();
		foreach (Material m in new[] { bookLight, bookDark, bookNavy, bookCream })
		{
			if (!Gone(m))
			{
				Object.Destroy(m);
			}
		}
		bookLight = bookDark = bookNavy = bookCream = null;
		bookRing = null;
		bookHits.Clear();
		bookVerify.Clear();
		bookAll.Clear();
		bookList = new List<BookRecipe>();
		bookTabs.Clear();
		bookRead = null;
		bookKnown = bookChecked = bookListDirty = bookSpotKnown = bookReread = false;
		bookTab = bookPage = 0;
		bookHaveAt = -1f;
		markOf = null;
		markPlan = null;
		markDirty = false;
		foreach (BookTouch f in bookTouch)
		{
			f.On = f.Above = f.Behind = f.Fired = false;
			f.Hit = null;
		}
		bookNear[0] = bookNear[1] = false;
	}
}
