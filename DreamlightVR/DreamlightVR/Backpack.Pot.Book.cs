using System;
using System.Collections.Generic;
using System.Linq;
using Definitions.Items;
using Mdl.Grid;
using Mdl.Ui;
using Mdl.Utils;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands: the cook book by the stove ([UI] PotBook), on a wooden stand on the side of the pot away from
// the crate. A book of our own: BookModel.cs (the thing), BookLayout.cs (what is where on a page), BookPress.cs (print).
//
//  - Every touch does what is printed there. In a chapter's list a touch on a recipe turns to its double page; there a gold
//    button puts what it needs in the pot. Nothing is held, nothing has a second meaning.
//  - The recipe lying open is the one being cooked: its ingredients are ringed in the crate and the open bag, and ticked as
//    they go in. Opening it moves nothing.
//  - Pages turn by a slide of the finger, by the arrow in a page's lower corner, or taken at the outer edge by the grip. The
//    index tabs are the game's own filters.
//  - The recipes and what the game knows of them (favourite, asked for by a quest, an order, a wished gift) are its own
//    list for this visit (RecipesListContent._allRecipes, filled by its UpdateInfo).
//  - Its own part of the pot (PotPart): failing, only the book goes.
internal static partial class Backpack
{
	// real metres: a slide longer than this turns a page and is no touch any more
	private const float BookSlide = 0.02f;

	private sealed class BookTouch
	{
		public bool Above, On, Behind, Slides, OnTab;
		public Vector2 From;
		public float LastX, Speed, Travel;
		public BookModel.Sheet On1;
		public BookLayout.Touch Hit;
		public BookModel.Leaf Leaf;
		public float Reach;
	}

	private sealed class BookTab
	{
		public string Key, Name;
		public Func<BookRecipe, bool> Has;
	}

	// what lies open: a chapter's double page, or a recipe's
	private struct BookView
	{
		public int Page;
		public BookRecipe Recipe;
	}

	private static BookModel book;
	// closing after you left
	private static readonly List<(BookModel Model, List<Mesh> Meshes, float Until)> bookLeaving = new List<(BookModel, List<Mesh>, float)>();
	private static List<Mesh> bookMeshes = new List<Mesh>();
	private static readonly BookTouch[] bookTouch = { new BookTouch(), new BookTouch() };
	private static readonly BookModel.Leaf[] bookGrip = new BookModel.Leaf[2];
	private static readonly bool[] bookNear = new bool[2];
	private static Material bookLight, bookDark;

	private static readonly List<BookRecipe> bookAll = new List<BookRecipe>();
	private static List<BookRecipe> bookList = new List<BookRecipe>();
	private static readonly List<BookTab> bookTabs = new List<BookTab>();
	private static List<(RecipeItemData Data, bool Favorite, bool Quest, bool Gift, bool Order)> bookRead;
	private static int bookReadAt, bookCheckAt, bookTab, bookPer;
	private static bool bookKnown, bookChecked, bookListDirty, bookReread, bookLaid;
	private static float bookReadFrom, bookHaveAt = -1f, bookCanTime, bookLitAt;
	private static BookView bookView;
	private static readonly Queue<BookRecipe> bookVerify = new Queue<BookRecipe>();
	// turns still to start
	private static readonly Queue<Action> bookNext = new Queue<Action>();

	// the page he last had (this session)
	private static string bookLastTab;
	private static int bookLastPage, bookLastRecipe;

	private static readonly Dictionary<string, LoadedIcon> bookIcons = new Dictionary<string, LoadedIcon>();

	// where it stands, for these settings and that crate
	private static (float, float, bool, float, float, float, float) bookSpotFor;
	private static float bookSide, bookAhead;
	private static bool bookSpotKnown;
	private static (float, float, float) bookStandFor;
	private static Transform bookStand;

	// the recipe lying open, and what is still to do for it
	private static BookRecipe markOf;
	private static Plan markPlan;
	private static bool markDirty;
	private static readonly List<SpriteRenderer> markRings = new List<SpriteRenderer>();

	private static float BookScale => BookWide / BookShape.Wide;

	// ---- each frame

	private static void BookTick()
	{
		if (!Plugin.PotBook.Value)
		{
			if (book != null)
			{
				BookClear();
			}
			return;
		}
		if (!PotStands() || !BookSpot())
		{
			return;
		}
		if (book != null && Gone(book.Root))
		{
			throw new Exception("the book is gone");
		}
		if (book != null && !book.Lit && Time.unscaledTime >= bookLitAt)
		{
			// (the lit shader comes in a while after the world: then once more)
			bookLitAt = Time.unscaledTime + 2f;
			if (Tablet.LitShader() != null)
			{
				Plugin.L.LogInfo("Cook book: the lit shader is there now, made again");
				BookModelFree(book, bookMeshes);
				book = null;
			}
		}
		if (book == null)
		{
			BookMake();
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
		int per = Mathf.Clamp(Mathf.RoundToInt(Plugin.PotBookPer.Value), 1, 4);
		if (per != bookPer && bookPer != 0)
		{
			// (the same recipes stay in view)
			bookView.Page = bookView.Page * bookPer / per;
			bookListDirty = bookKnown;
		}
		bookPer = per;
		if (bookListDirty && book.Leaves.Count == 0 && bookNext.Count == 0 && !bookTouch[0].On && !bookTouch[1].On)
		{
			BookSort();
		}
		if (markDirty && potHaveKnown)
		{
			markDirty = false;
			markPlan = markOf != null ? PlanFor(markOf, false, 60) : null;
			potCardAt = 0f;
			book.Stale();
		}
		if (markOf != null)
		{
			IconsAsk();
		}
		BookVerify();
		if (bookNext.Count > 0 && bookLaid)
		{
			bookNext.Peek()();
		}
		book.Tick(true);
		if (bookLaid && book.Leaves.Count == 0)
		{
			BookAhead();
		}
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			BookGripTick(h);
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
			r.Asked = false;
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
		bookTabs.Add(new BookTab { Key = "can", Name = Label("menu.cooking_category_cookable", "Can cook"), Has = r => r.Can });
		bookTabs.Add(new BookTab { Key = "all", Name = Label("menu.cooking_category_all", "All"), Has = _ => true });
		bookTabs.Add(new BookTab { Key = "favorite", Name = Label("menu.cooking_category_favorite", "Favorites"), Has = r => r.Favorite });
		var types = new List<(int Order, BookTab Tab)>();
		foreach (int type in bookAll.Select(r => r.Type).Where(t => t != 0).Distinct())
		{
			MealTypeTagItemData d = ItemDatabase.Instance.GetItemData(Item.New(type))?.TryCast<MealTypeTagItemData>();
			if (d != null)
			{
				int t = type;
				types.Add((d.SortPriority, new BookTab { Key = "type " + type, Name = Localized(d.DisplayName), Has = r => r.Type == t }));
			}
		}
		bookTabs.AddRange(types.OrderBy(t => t.Order).Select(t => t.Tab).Take(4));
		bookTabs.Add(new BookTab { Key = "quest", Name = Label("menu.cooking_category_quest", "Quest"), Has = r => r.Quest });
		bookTabs.Add(new BookTab { Key = "gift", Name = Label("menu.cooking_category_gift", "Gift"), Has = r => r.Gift });
		bookTabs.Add(new BookTab { Key = "order", Name = Label("menu.cooking_category_order", "Order"), Has = r => r.Order });
		for (int i = bookTabs.Count - 1; i > 2; i--)
		{
			if (!bookAll.Exists(r => bookTabs[i].Has(r)))
			{
				bookTabs.RemoveAt(i);
			}
		}
		bookTab = Mathf.Max(0, bookTabs.FindIndex(t => t.Key == bookLastTab));
		BookTabsInk(null);
	}

	private static void BookTabsInk(string pressed)
	{
		book?.Tabs(bookTabs.Select(t => t.Name).ToList(), bookTab, pressed);
	}

	// ---- the pages: "list 3" is the open chapter's fourth double page, "recipe 5" that recipe's, "blank" paper only

	private static int BookSpreads => Mathf.Max(1, (bookList.Count + bookPer * 2 - 1) / (bookPer * 2));

	private static string BookKey(BookView v) => v.Recipe != null ? "recipe " + v.Recipe.Id : "list " + v.Page;

	// how far in the book that is: the chapters one after the other, in each its lists and then its recipes
	private static float BookPlaceOf(BookView v)
	{
		int lists = BookSpreads;
		float n = v.Recipe != null ? lists + Mathf.Max(0, bookList.IndexOf(v.Recipe)) : v.Page;
		return Mathf.Lerp(0.03f, 0.97f, (bookTab + n / (lists + bookList.Count)) / Mathf.Max(1, bookTabs.Count));
	}

	private static BookView? BookBeside(bool forward)
	{
		if (!bookKnown)
		{
			return null;
		}
		if (bookView.Recipe != null)
		{
			int i = bookList.IndexOf(bookView.Recipe) + (forward ? 1 : -1);
			if (i >= 0 && i < bookList.Count && bookList.Contains(bookView.Recipe))
			{
				return new BookView { Page = i / (bookPer * 2), Recipe = bookList[i] };
			}
			// (before the first recipe: the list)
			return forward ? null : new BookView { Page = bookView.Page };
		}
		int to = bookView.Page + (forward ? 1 : -1);
		return to >= 0 && to < BookSpreads ? new BookView { Page = to } : null;
	}

	private static void BookSort()
	{
		bookListDirty = false;
		if (bookTabs.Count == 0)
		{
			return;
		}
		bookList = bookAll.Where(bookTabs[bookTab].Has).OrderBy(r => r.Can ? 0 : 1).ThenBy(r => r.Name, StringComparer.CurrentCulture).ToList();
		bookVerify.Clear();
		foreach (BookRecipe r in bookList.Where(r => r.Can))
		{
			bookVerify.Enqueue(r);
		}
		if (bookLaid)
		{
			BookView was = bookView;
			if (bookView.Recipe != null)
			{
				// (read anew: the same one of the new list; it stays open although its chapter may not have it now)
				bookView.Recipe = bookAll.Find(r => r.Id == was.Recipe.Id);
			}
			bookView.Page = Mathf.Clamp(bookView.Page, 0, BookSpreads - 1);
			if (BookKey(was) != BookKey(bookView))
			{
				book.Lie(BookKey(bookView), BookPlaceOf(bookView));
			}
			BookOpened();
			book.Stale();
			return;
		}
		// the first time: at the page he last had
		bookLaid = true;
		BookRecipe last = bookLastRecipe != 0 ? bookAll.Find(r => r.Id == bookLastRecipe) : null;
		bookView = new BookView { Page = Mathf.Clamp(bookLastPage, 0, BookSpreads - 1), Recipe = last };
		book.Lie(BookKey(bookView), BookPlaceOf(bookView));
		book.Open(true);
		BookOpened();
	}

	// what lies open now is what is cooked
	private static void BookOpened()
	{
		bookLastTab = bookTabs.Count > 0 ? bookTabs[bookTab].Key : null;
		bookLastPage = bookView.Page;
		bookLastRecipe = bookView.Recipe != null ? bookView.Recipe.Id : 0;
		if (markOf != bookView.Recipe)
		{
			markOf = bookView.Recipe;
			markPlan = null;
			markDirty = true;
			AgainOver();
			potCardAt = 0f;
		}
	}

	// the game itself is asked: with what you have, is it that dish that comes out? One at a time
	private static void BookVerify()
	{
		if (bookVerify.Count == 0 || Cooking || !bookChecked || book.Leaves.Count > 0)
		{
			return;
		}
		BookRecipe r = bookVerify.Dequeue();
		if (!r.Can || r.Asked)
		{
			return;
		}
		r.Asked = true;
		Plan p = PlanFor(r, false, 12);
		if (!p.Can)
		{
			r.Can = false;
			bookListDirty = true;
			Plugin.L.LogInfo("Cook book: " + r.Name + " can't be cooked after all: " + (p.Other ? "it would become another dish" : "missing " + string.Join(", ", p.Missing)));
		}
	}

	private static BookLayout.Entry EntryOf(BookRecipe r)
	{
		var e = new BookLayout.Entry { Name = r.Name, Icon = r.Icon, Stars = r.Stars };
		int[] have = Match(r.Needs, potHave);
		for (int i = 0; i < r.Needs.Count; i++)
		{
			e.Foods.Add(new BookLayout.Food { Name = r.Needs[i].Name, Icon = r.Needs[i].Icon, None = have[i] == 0 });
		}
		return e;
	}

	// BookModel: what is printed on that page
	private static BookLayout BookPaint(string page, bool right, string pressed)
	{
		var l = new BookLayout(BookPress.Measure, pressed);
		string[] what = page.Split(' ');
		if (what[0] == "recipe")
		{
			int id = int.Parse(what[1]);
			// (while the list is read anew: the one that lies open)
			BookRecipe r = bookAll.Find(x => x.Id == id) ?? (markOf != null && markOf.Id == id ? markOf : null);
			if (r == null)
			{
				l.Blank(right);
			}
			else if (right)
			{
				BookRight(l, r);
			}
			else
			{
				ItemText t = TextsFor(r.Data.ResultItemData.ID);
				l.RecipeLeft(EntryOf(r), t.Energy, energyIcon != null ? "*energy" : null, t.Price, coinIcon != null ? "*coin" : null);
			}
		}
		else if (what[0] == "list")
		{
			int spread = int.Parse(what[1]), first = (spread * 2 + (right ? 1 : 0)) * bookPer;
			var on = new List<BookLayout.Entry>();
			for (int i = first; i < first + bookPer && i < bookList.Count; i++)
			{
				on.Add(EntryOf(bookList[i]));
			}
			bool turn = right ? spread < BookSpreads - 1 : spread > 0;
			string empty = right || bookList.Count > 0 ? null : bookTabs[bookTab].Key == "can" ? "With what you have, none of your recipes can be cooked now" : "No recipes here";
			l.ListPage(right, bookTabs[bookTab].Name, on, bookPer, first, bookList.Count > 0 ? spread * 2 + (right ? 2 : 1) : 0, turn, empty);
		}
		else
		{
			l.Blank(right);
		}
		return l;
	}

	private static void BookRight(BookLayout l, BookRecipe r)
	{
		Plan p = r == markOf && markPlan != null ? markPlan : PlanFor(r, false, 12);
		Dictionary<int, int> left = LeftOver(false);
		var e = new BookLayout.Entry { Name = r.Name };
		for (int i = 0; i < r.Needs.Count; i++)
		{
			Need n = r.Needs[i];
			int id = p.Use[i];
			left.TryGetValue(id, out int have);
			// (one lying in the pot for nothing counts as there)
			have += p.Extra.Count(x => x == id);
			e.Foods.Add(new BookLayout.Food { Name = n.Name, Icon = n.Icon, In = p.In[i], None = id == 0, Note = p.In[i] ? "in the pot" : id == 0 ? "you have none" : "you have " + have + (n.Item == 0 ? " " + TextsFor(id).Name : "") });
		}
		string fill = null, say = null;
		bool stir = false;
		if (Cooking)
		{
			say = "Cooking...";
		}
		else if (p.Missing.Count > 0)
		{
			say = "You still need: " + string.Join(", ", p.Missing);
		}
		else if (p.Other)
		{
			say = "What you have makes another meal";
		}
		else if (p.Add.Count > 0)
		{
			fill = p.In.Any(x => x) ? "Put the rest in the pot" : "Put in the pot";
		}
		else if (p.Extra.Count > 0)
		{
			fill = "Take out what doesn't belong";
		}
		else
		{
			stir = true;
		}
		int at = bookList.IndexOf(r);
		l.RecipeRight(e, fill, stir, SpoonIcon, say, at >= 0 && at < bookList.Count - 1);
	}

	private static string SpoonIcon => ItemDatabase.Instance.GetItemData(Item.New(SpoonItem))?.IconAddress;

	private static float iconsAskAt;

	// the energy and coin pictures come in by themselves a moment after they are asked for
	private static void IconsAsk()
	{
		if (energyIcon != null && coinIcon != null || Time.unscaledTime < iconsAskAt)
		{
			return;
		}
		iconsAskAt = Time.unscaledTime + 0.5f;
		bool energy = energyIcon != null, coin = coinIcon != null;
		try
		{
			IconsTick();
			if (energy != (energyIcon != null) || coin != (coinIcon != null))
			{
				book.Stale();
			}
		}
		catch (Exception ex)
		{
			iconsAskAt = float.MaxValue;
			Warn("the book's energy and coin pictures", ex);
		}
	}

	// BookPress.Pictures: the game's own icons, let go of when the pot is
	private static bool BookPicture(string address, out Texture tex, out Rect uv)
	{
		tex = null;
		uv = new Rect(0f, 0f, 1f, 1f);
		if (address[0] == '*')
		{
			(tex, uv) = address == "*energy" ? (energyIcon, energyUv) : address == "*coin" ? (coinIcon, coinUv) : (coalIcon, coalUv);
			return true;
		}
		if (!bookIcons.TryGetValue(address, out LoadedIcon l))
		{
			bookIcons[address] = l = new LoadedIcon { Handle = MdlAddressables.LoadAssetAsync<Sprite>((Il2CppSystem.Object)(Il2CppSystem.String)address) };
		}
		if (!l.Done)
		{
			if (!l.Handle.IsDone)
			{
				return false;
			}
			l.Done = true;
			l.Sprite = l.Handle.Status == AsyncOperationStatus.Succeeded ? l.Handle.Result : null;
		}
		Sprite sp = l.Sprite;
		if (sp != null && sp.texture != null)
		{
			Rect r = sp.textureRect;
			float w = sp.texture.width, h = sp.texture.height;
			tex = sp.texture;
			uv = new Rect(r.x / w, r.y / h, r.width / w, r.height / h);
		}
		return true;
	}

	private static void PicturesFree()
	{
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

	// the pages next to the open ones, printed before they are turned to
	private static void BookAhead()
	{
		foreach (bool forward in new[] { true, false })
		{
			BookView? v = BookBeside(forward);
			if (v != null)
			{
				book.Of(BookKey(v.Value), true, false);
				book.Of(BookKey(v.Value), false, false);
			}
		}
	}

	// ---- turning

	// a leaf to that view; held: 0 by itself, 1 by a finger, 2 by the grip. Null: not now
	private static BookModel.Leaf BookLeaf(BookView to, bool forward, int held, string how)
	{
		if (!book.MayTurn(forward))
		{
			return null;
		}
		BookView was = bookView;
		BookModel.Leaf l = book.Turn(BookKey(to), forward, held);
		void Now()
		{
			bookView = to;
			book.Place(BookPlaceOf(to));
			BookOpened();
			Plugin.L.LogInfo("Cook book: " + (to.Recipe != null ? to.Recipe.Name : bookTabs[bookTab].Name + ", pages " + (to.Page * 2 + 1) + " and " + (to.Page * 2 + 2) + " of " + BookSpreads * 2) + " (" + how + ")");
		}
		if (held == 0)
		{
			Now();
		}
		else
		{
			l.Landed = Now;
			l.Undone = () => Plugin.L.LogInfo("Cook book: the leaf fell back (" + how + ")");
		}
		return l;
	}

	// as soon as a leaf may start; up to three wait
	private static void BookGo(Func<BookView?> to, bool forward, string how)
	{
		if (bookNext.Count >= 3)
		{
			return;
		}
		bookNext.Enqueue(() =>
		{
			BookView? v = to();
			if (v == null || BookLeaf(v.Value, forward, 0, how) != null)
			{
				bookNext.Dequeue();
			}
		});
	}

	// to another chapter: a few leaves at once
	private static void BookChapter(int tab)
	{
		if (tab == bookTab && bookView.Recipe == null && bookView.Page == 0 || bookNext.Count > 0 || book.Leaves.Count > 0)
		{
			return;
		}
		bool forward = tab > bookTab;
		bookTab = tab;
		bookList = bookAll.Where(bookTabs[tab].Has).OrderBy(r => r.Can ? 0 : 1).ThenBy(r => r.Name, StringComparer.CurrentCulture).ToList();
		bookVerify.Clear();
		foreach (BookRecipe r in bookList.Where(r => r.Can))
		{
			bookVerify.Enqueue(r);
		}
		var to = new BookView();
		// (what lies open keeps its print; the pages of the lists are others now)
		book.Forget();
		for (int i = 0; i < 2; i++)
		{
			bookNext.Enqueue(() =>
			{
				if (book.MayTurn(forward))
				{
					book.Turn("blank", forward, 0);
					bookNext.Dequeue();
				}
			});
		}
		BookGo(() => to, forward, "its tab");
		BookTabsInk(null);
	}

	private static void BookDo(Hand h, BookLayout.Touch t)
	{
		switch (t.Do.Split(' ')[0])
		{
			case "open":
				if (t.N < bookList.Count)
				{
					BookRecipe r = bookList[t.N];
					BookGo(() => new BookView { Page = t.N / (bookPer * 2), Recipe = r }, true, "touched in the list");
				}
				break;
			case "next":
				BookGo(() => BookBeside(true), true, "the arrow");
				break;
			case "back":
				BookGo(() => BookBeside(false), false, "the arrow");
				break;
			case "list":
				int at = Mathf.Max(0, bookList.IndexOf(bookView.Recipe));
				BookGo(() => new BookView { Page = Mathf.Clamp(at / (bookPer * 2), 0, BookSpreads - 1) }, false, "back to the list");
				break;
			case "fill":
				if (bookView.Recipe != null)
				{
					BookFill(h, bookView.Recipe);
				}
				break;
		}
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

	// ---- the finger

	/// <summary>CrateAt: that hand is at the book, it doesn't point past it into the crate.</summary>
	private static bool BookHas(Hand h) => bookNear[(int)h] && BookShows;

	private static bool BookShows => book != null && !Gone(book.Root) && book.Root.gameObject.activeSelf;

	// a point in the book's space: over which page (or tab), how far along the paper, how high above it (real metres)
	private static float BookOver(Vector3 p, out float along, out bool tabs)
	{
		float x = Mathf.Abs(p.x);
		Vector2[] rest = p.x >= 0f ? book.RestRight : book.RestLeft;
		BookShape.Under(rest, x, out along, out float high);
		tabs = p.x > rest[BookShape.Steps].x + 0.002f;
		return (p.y - (tabs ? book.TabsY : high)) * BookScale;
	}

	private static void BookFinger(Hand h)
	{
		BookTouch f = bookTouch[(int)h];
		bookNear[(int)h] = false;
		if (!BookShows || !bookLaid || !book.IsOpen || !PotFree(h) || crateHeld[(int)h] != null || bookGrip[(int)h] != null || Stirs(h) || !TouchStop.Tip(h, out Vector3 tip))
		{
			BookFingerOff(f);
			return;
		}
		float s = VRRig.S, k = BookScale;
		Vector3 p = book.Tilt.InverseTransformPoint(tip);
		float off = BookOver(p, out float along, out bool tabs), past = (f.On ? 0.03f : 0.004f) / k, right = tabs || p.x > BookShape.W ? BookShape.W + BookShape.TabOut : BookShape.W;
		if (p.x > right + past || p.x < -BookShape.W - past || Mathf.Abs(p.z) > BookShape.H * 0.5f + past || off > 0.12f || off < -0.1f)
		{
			BookFingerOff(f);
			return;
		}
		bookNear[(int)h] = true;
		TouchStop.Near(h);
		Vector3 normal = book.Tilt.up, onPage = tip - normal * (off * s);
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
			BookTouched(f, p, along, tabs);
			TouchStop.Contact(h, onPage, normal);
			if (f.Hit != null)
			{
				Controls.Haptic(h, 0.2f, 0.02f);
			}
			return;
		}
		var here = new Vector2(p.x, p.z);
		f.Travel = Mathf.Max(f.Travel, (here - f.From).magnitude * k);
		f.Speed = Mathf.Lerp(f.Speed, (p.x - f.LastX) * k / Mathf.Max(0.001f, Time.unscaledDeltaTime), 0.4f);
		f.LastX = p.x;
		if (f.Leaf != null)
		{
			// (its spot on the leaf stays under the finger; the leaf rises, so may the finger)
			f.Leaf.Want = Mathf.Acos(Mathf.Clamp(p.x / f.Reach, -1f, 1f)) / Mathf.PI;
			if (off > 0.05f || off < -TouchStop.MaxDepth)
			{
				BookFingerOff(f);
			}
			else if (off < 0f)
			{
				TouchStop.Want(h, normal * (-off * s));
			}
			return;
		}
		if (off > 0.004f)
		{
			BookLayout.Touch hit = f.Slides ? null : f.Hit;
			BookFingerOff(f);
			f.Above = true;
			if (hit != null)
			{
				TouchStop.Fired(h);
				if (hit.Do.StartsWith("tab "))
				{
					BookChapter(hit.N);
				}
				else
				{
					BookDo(h, hit);
				}
			}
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
		if (f.Slides || f.Travel <= BookSlide)
		{
			return;
		}
		// a slide: a page turn, never a touch
		f.Slides = true;
		BookUnpress(f);
		Vector2 way = here - f.From;
		if (f.OnTab || Mathf.Abs(way.x) <= Mathf.Abs(way.y))
		{
			return;
		}
		bool forward = way.x < 0f, under = forward == f.From.x > 0f && Mathf.Abs(f.From.x) > 0.05f;
		BookView? to = BookBeside(forward);
		if (to == null)
		{
			return;
		}
		if (under && book.Leaves.Count == 0 && bookNext.Count == 0)
		{
			f.Reach = Mathf.Abs(f.From.x);
			f.Leaf = BookLeaf(to.Value, forward, 1, "a slide");
		}
		if (f.Leaf == null)
		{
			BookGo(() => BookBeside(forward), forward, "a slide");
		}
	}

	private static void BookTouched(BookTouch f, Vector3 p, float along, bool tabs)
	{
		f.On = true;
		f.Slides = false;
		f.OnTab = tabs;
		f.From = new Vector2(p.x, p.z);
		f.LastX = p.x;
		f.Travel = f.Speed = 0f;
		f.Hit = null;
		f.On1 = null;
		if (book.Leaves.Count > 0 || bookNext.Count > 0)
		{
			// (the pages are on their way: only a slide counts)
			return;
		}
		if (tabs)
		{
			int i = book.TabAt(p.z);
			if (i >= 0)
			{
				f.Hit = new BookLayout.Touch { Do = "tab " + i, N = i };
				BookTabsInk(f.Hit.Do);
			}
			return;
		}
		bool right = p.x >= 0f;
		float x = Mathf.Clamp01(along / BookShape.W);
		var at = new Vector2((right ? x : 1f - x) * BookLayout.PageW, (0.5f - p.z / BookShape.H) * BookLayout.PageH);
		f.On1 = book.Lying(right);
		// (the arrow in the corner lies on top)
		f.Hit = f.On1.Touches.FindLast(t => t.At.Contains(at));
		if (f.Hit != null)
		{
			book.Press(f.On1, f.Hit.Do);
			BookRecipe r = f.Hit.Do.StartsWith("open") && f.Hit.N < bookList.Count ? bookList[f.Hit.N] : null;
			if (r != null)
			{
				// (its pages, while the finger is still down)
				book.Of("recipe " + r.Id, true, false);
				book.Of("recipe " + r.Id, false, false);
			}
		}
	}

	private static void BookUnpress(BookTouch f)
	{
		if (f.Hit != null && book != null)
		{
			if (f.OnTab)
			{
				BookTabsInk(null);
			}
			else
			{
				book.Press(f.On1, null);
			}
		}
		f.Hit = null;
	}

	private static void BookFingerOff(BookTouch f)
	{
		if (f.On)
		{
			BookUnpress(f);
			if (f.Leaf != null && book != null)
			{
				bool quick = Mathf.Abs(f.Speed) > 0.25f;
				book.LetGo(f.Leaf, quick ? f.Leaf.Forward == f.Speed < 0f : f.Leaf.Forward ? f.Leaf.T > 0.5f : f.Leaf.T < 0.5f);
			}
		}
		f.Leaf = null;
		f.On = f.Above = f.Behind = f.Slides = false;
	}

	// ---- the grip at a page's outer edge

	/// <summary>PotAt: that hand is at the outer edge of a page that can be turned (1 the right one, -1 the left one, 0 no).</summary>
	private static int BookEdge(Hand h)
	{
		if (!BookShows || !bookLaid || !book.IsOpen || book.Leaves.Count > 0 || bookNext.Count > 0 || crateHeld[(int)h] != null)
		{
			return 0;
		}
		foreach (Vector3 at in new[] { FingerPoint.Of(h), HandT(h).position })
		{
			Vector3 p = book.Tilt.InverseTransformPoint(at);
			float k = BookScale;
			if (Mathf.Abs(Mathf.Abs(p.x) - BookShape.W) * k < 0.035f && Mathf.Abs(p.z) < BookShape.H * 0.5f + 0.01f && Mathf.Abs(p.y - BookShape.Board) * k < 0.05f)
			{
				return BookBeside(p.x > 0f) != null ? p.x > 0f ? 1 : -1 : 0;
			}
		}
		return 0;
	}

	private static void BookGripTake(Hand h)
	{
		int edge = BookEdge(h);
		BookView? to = edge != 0 ? BookBeside(edge > 0) : null;
		if (to == null)
		{
			return;
		}
		BookFingerOff(bookTouch[(int)h]);
		bookGrip[(int)h] = BookLeaf(to.Value, edge > 0, 2, "by its edge");
		Controls.Haptic(h, 0.3f, 0.03f);
	}

	private static void BookGripTick(Hand h)
	{
		BookModel.Leaf l = bookGrip[(int)h];
		if (l == null)
		{
			return;
		}
		if (!Controls.Held(h, Btn.Grip))
		{
			bookGrip[(int)h] = null;
			book.LetGo(l, l.Forward ? l.T > 0.5f : l.T < 0.5f);
			return;
		}
		// round the spine, as the hand goes
		Vector3 p = book.Tilt.InverseTransformPoint(FingerPoint.Of(h));
		float y = Mathf.Max(0f, p.y - BookShape.Gutter);
		l.Want = Mathf.Atan2(y, p.x) / Mathf.PI;
	}

	// one gold ring for each ingredient still to go in: on one of it in the crate, and on its slot in the open bag
	private static void MarksPlace(bool on)
	{
		int n = 0;
		if (on && !Cooking && markOf != null && markPlan != null)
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
		var half = new Vector2(BookWide * 0.6f, BookWide * 0.36f);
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

	private static void BookMake()
	{
		var made = new BookModel { Layout = BookPaint, Pictures = BookPicture };
		book = made;
		bookLitAt = Time.unscaledTime + 2f;
		bookLight = Tablet.PlainLit(new Color(0.62f, 0.43f, 0.26f), "VR_BookWood");
		bookDark = Tablet.PlainLit(new Color(0.45f, 0.29f, 0.16f), "VR_BookPost");
		bookStandFor = default;
		bookLaid = false;
		bookView = default;
		bookNext.Clear();
		if (bookKnown)
		{
			BookTabsInk(null);
			bookListDirty = bookChecked;
		}
		Plugin.L.LogInfo("Cook book: modelled, " + (made.Lit ? "lit" : "unlit until the game's shader is loaded"));
	}

	// a board under it, a ledge at its foot (left and right of the ribbon), a post down to the ground
	private static void BookStand(float up)
	{
		float tilt = Plugin.PotBookTilt.Value, k = BookScale;
		var want = (up, tilt, k);
		if (!Gone(bookStand) && bookStandFor.Equals(want))
		{
			return;
		}
		bookStandFor = want;
		Destroy(bookStand);
		foreach (Mesh m in bookMeshes)
		{
			if (!Gone(m))
			{
				Object.Destroy(m);
			}
		}
		bookMeshes.Clear();
		bookStand = NewPart("Stand", book.Root);
		bookStand.gameObject.layer = 0;
		var board = new Boards();
		board.Add(new Vector3(0f, -0.0085f, 0f) * k, new Vector3(BookShape.Wide * 0.9f, 0.014f, BookShape.High * 1.02f) * k);
		foreach (float side in new[] { -0.13f, 0.13f })
		{
			board.Add(new Vector3(side, 0f, -BookShape.High * 0.5f - 0.0075f) * k, new Vector3(0.15f, 0.031f, 0.012f) * k);
		}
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
		if (book == null || !BookSpot())
		{
			MarksPlace(false);
			return;
		}
		float s = VRRig.S;
		Vector3 at = SpotAt(bookSide, bookAhead);
		at.y = PotCentre.y + Plugin.PotBookUp.Value * s;
		// turned to where you stand
		Vector3 way = Vector3.ProjectOnPlane(at - crateFrom, Vector3.up);
		book.Root.SetPositionAndRotation(at, Quaternion.LookRotation(way.sqrMagnitude > 1e-4f ? way : crateWay, Vector3.up));
		book.Root.localScale = Vector3.one * s;
		book.Tilt.localRotation = Quaternion.Euler(-Plugin.PotBookTilt.Value, 0f, 0f);
		book.Tilt.localScale = Vector3.one * BookScale;
		book.Glow(Plugin.PotBookGlow.Value);
		BookStand(Mathf.Max(0.2f, (at.y - crateFrom.y) / s));
		// (nothing on its pages yet: not shown before they are)
		Shown(book.Root, bookLaid);
		MarksPlace(PotActive && !SettingsMenu.Open);
	}

	private static void BookHide()
	{
		if (book != null)
		{
			Shown(book.Root, false);
		}
		MarksPlace(false);
		BookHandsOff();
	}

	private static void BookHandsOff()
	{
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			BookFingerOff(bookTouch[(int)h]);
			if (bookGrip[(int)h] != null)
			{
				book?.LetGo(bookGrip[(int)h], false);
				bookGrip[(int)h] = null;
			}
			bookNear[(int)h] = false;
		}
	}

	// ---- away

	private static void BookModelFree(BookModel m, List<Mesh> meshes)
	{
		m.Free();
		foreach (Mesh x in meshes)
		{
			if (!Gone(x))
			{
				Object.Destroy(x);
			}
		}
		meshes.Clear();
	}

	// the ones you left close, then they are gone
	private static void BookLeaveTick()
	{
		for (int i = bookLeaving.Count - 1; i >= 0; i--)
		{
			var (m, meshes, until) = bookLeaving[i];
			try
			{
				if (!Gone(m.Root) && Time.unscaledTime < until)
				{
					m.Tick(false);
					continue;
				}
			}
			catch (Exception ex)
			{
				Warn("the cook book closing", ex);
			}
			bookLeaving.RemoveAt(i);
			BookModelFree(m, meshes);
			if (book == null)
			{
				BookPress.Rest();
			}
		}
	}

	private static void BookClear()
	{
		MarksPlace(false);
		if (book != null)
		{
			BookHandsOff();
			if (!Gone(book.Root) && book.Root.gameObject.activeInHierarchy && !potBroken.Contains("book"))
			{
				book.Open(false);
				bookLeaving.Add((book, bookMeshes, Time.unscaledTime + 0.75f));
				bookMeshes = new List<Mesh>();
			}
			else
			{
				BookModelFree(book, bookMeshes);
			}
		}
		book = null;
		bookStand = null;
		bookLight = bookDark = null;
		bookVerify.Clear();
		bookNext.Clear();
		bookAll.Clear();
		bookList = new List<BookRecipe>();
		bookTabs.Clear();
		bookRead = null;
		bookKnown = bookChecked = bookListDirty = bookSpotKnown = bookReread = bookLaid = false;
		bookTab = 0;
		bookView = default;
		bookHaveAt = -1f;
		iconsAskAt = 0f;
		markOf = null;
		markPlan = null;
		markDirty = false;
	}
}
