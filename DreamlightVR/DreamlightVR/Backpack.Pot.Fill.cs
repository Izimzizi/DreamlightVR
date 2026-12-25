using System;
using System.Collections.Generic;
using System.Linq;
using Definitions.Items;
using Mdl.Ui;
using Meta;
using TMPro;
using UnityEngine;

namespace DreamlightVR;

// Cooking with your hands: the pot filled for you, by a held recipe (Backpack.Pot.Book.cs) or by the "Cook again" button.
//
// The game's own Autofill (Mdl.Ui.CookingStation.OnAutofillClickTask) works on its flat page: it switches the page's
// canvas off and on, needs the recipe selected there, and adds through the page's own list. So the same is done here with
// the game's own pieces: which items an ingredient takes is Ingredient.IsIngredientValid, of several it takes the one you
// have most of, then the cheapest, and the dish they make is asked of CookWithIngredients.ChooseRecipe, so that not
// another recipe comes out. Each one then goes in the way one let go over the pot does (CookingStall.AddIngredientImmediately).
internal static partial class Backpack
{
	// one ingredient of a recipe: a certain item, or any that fits
	private sealed class Need
	{
		public int Item;
		public string Key, Icon, Name;
		public RecipeItemData.Types.Ingredient Of;
	}

	private sealed class BookRecipe
	{
		public RecipeItemData Data;
		public int Id, Stars, Type;
		public string Name, Icon;
		public bool Favorite, Quest, Gift, Order, Can;
		public List<Need> Needs;
	}

	// what is still to do for a recipe with what is in the pot now
	private sealed class Plan
	{
		// to put in; in the pot but not of it; not to be had
		public readonly List<int> Add = new List<int>(), Extra = new List<int>();
		public readonly List<string> Missing = new List<string>();
		// all there, but they would cook into something else
		public bool Other;
		public bool Can => Missing.Count == 0 && !Other;
	}

	private const float FillEvery = 0.22f, FillFlight = 0.55f;

	private static readonly Dictionary<string, HashSet<int>> needFits = new Dictionary<string, HashSet<int>>();
	// what there is of each item for this stove (the pot, the hands and all), and the items for a kind of ingredient, best first
	private static readonly Dictionary<int, int> potHave = new Dictionary<int, int>();
	private static readonly Dictionary<string, List<int>> needBest = new Dictionary<string, List<int>>();
	private static bool potHaveKnown;

	private static readonly List<int> fillIds = new List<int>();
	private static float fillAt;
	private static Hand fillHand;
	private static string fillFor = "";

	// the last meal's ingredients
	private static List<int> cookIds, againIds;
	private static string cookIcon, againName, againIcon;
	private static bool againEmpty, againShown;
	private static float againLookAt;
	private static Transform againButton;
	private static readonly bool[] againArmed = new bool[2];

	private static void FillReset()
	{
		fillIds.Clear();
		needFits.Clear();
		potHave.Clear();
		needBest.Clear();
		potHaveKnown = false;
		cookIds = againIds = null;
		againEmpty = againShown = false;
		Destroy(againButton);
		againButton = null;
	}

	// ---- what there is

	private static void HaveCount()
	{
		// (the menu's list of what this stove takes)
		Allowed(0);
		potHave.Clear();
		needBest.Clear();
		ItemState state = pot._mcIngredientsContent.IngredientState;
		foreach (int id in potOffer)
		{
			int n = potStall.GetItemAmount(Item.New(id), state);
			if (n > 0)
			{
				potHave[id] = n;
			}
		}
		potHaveKnown = potOffer.Count > 0;
	}

	private static bool Fits(Need n, int id)
	{
		if (n.Item != 0)
		{
			return n.Item == id;
		}
		if (!needFits.TryGetValue(n.Key, out HashSet<int> fits))
		{
			needFits[n.Key] = fits = new HashSet<int>();
			foreach (int x in potOffer)
			{
				if (n.Of.IsIngredientValid(Item.New(x)))
				{
					fits.Add(x);
				}
			}
		}
		return fits.Contains(id);
	}

	// the items you have for it, the ones there are most of first, then the cheapest
	private static List<int> BestFor(Need n)
	{
		if (!needBest.TryGetValue(n.Key, out List<int> best))
		{
			needBest[n.Key] = best = n.Item != 0
				? (potHave.ContainsKey(n.Item) ? new List<int> { n.Item } : new List<int>())
				: potHave.Keys.Where(id => Fits(n, id)).OrderByDescending(id => potHave[id]).ThenBy(id => TextsFor(id).Price).ToList();
		}
		return best;
	}

	// what is left of it outside the pot (hands: what they hold isn't)
	private static Dictionary<int, int> LeftOver(bool hands)
	{
		var left = new Dictionary<int, int>(potHave);
		void Less(int id, int n)
		{
			if (left.TryGetValue(id, out int have))
			{
				left[id] = have - n;
			}
		}
		potIn.ForEach(id => Less(id, 1));
		potDrops.ForEach(d => Less(d.Id, 1));
		if (hands)
		{
			foreach (CrateHold c in crateHeld)
			{
				if (c != null)
				{
					Less(c.Of.Id, 1);
				}
			}
			foreach (Held hd in held)
			{
				if (hd != null)
				{
					Less(hd.Id, hd.Amount);
				}
			}
		}
		return left;
	}

	// ---- which item for which ingredient

	// each ingredient its own item out of "have", as many as can be: the item for each, 0 none
	private static int[] Match(List<Need> needs, Dictionary<int, int> have)
	{
		var got = new int[needs.Count];
		var used = new Dictionary<int, int>();
		foreach (int i in Enumerable.Range(0, needs.Count).OrderBy(i => needs[i].Item != 0 ? 0 : 1))
		{
			Give(i, needs, have, got, used, new HashSet<int>());
		}
		return got;
	}

	private static bool Give(int i, List<Need> needs, Dictionary<int, int> have, int[] got, Dictionary<int, int> used, HashSet<int> seen)
	{
		foreach (int id in BestFor(needs[i]))
		{
			if (!have.TryGetValue(id, out int n) || n <= 0 || !seen.Add(id))
			{
				continue;
			}
			used.TryGetValue(id, out int u);
			if (u < n)
			{
				got[i] = id;
				used[id] = u + 1;
				return true;
			}
			// (all of it given away: one of those ingredients may take something else)
			for (int k = 0; k < got.Length; k++)
			{
				if (k != i && got[k] == id && Give(k, needs, have, got, used, seen))
				{
					got[i] = id;
					return true;
				}
			}
		}
		return false;
	}

	// the first items for the ingredients "open" with which it is that very recipe; tries: how many mixtures are asked for
	private static bool Search(BookRecipe r, List<Need> open, int at, int[] got, Dictionary<int, int> have, List<int> with, ref int tries)
	{
		if (at == open.Count)
		{
			tries--;
			return Makes(r, with.Concat(got));
		}
		foreach (int id in BestFor(open[at]))
		{
			if (tries <= 0)
			{
				return false;
			}
			if (!have.TryGetValue(id, out int n) || n <= 0)
			{
				continue;
			}
			have[id] = n - 1;
			got[at] = id;
			bool ok = Search(r, open, at + 1, got, have, with, ref tries);
			have[id] = n;
			if (ok)
			{
				return true;
			}
		}
		return false;
	}

	private static bool makesBroken;

	// the game's own answer to what these cook into
	private static bool Makes(BookRecipe r, IEnumerable<int> ids)
	{
		if (makesBroken || r.Data == null)
		{
			return true;
		}
		try
		{
			var list = new Il2CppSystem.Collections.Generic.List<Item>();
			foreach (int id in ids)
			{
				list.Add(Item.New(id));
			}
			RecipeItemData made = CookWithIngredients.ChooseRecipe(BackpackContent.FullProfile?.World, list.Cast<Il2CppSystem.Collections.Generic.IEnumerable<Item>>());
			return made != null && made.ID == r.Id;
		}
		catch (Exception ex)
		{
			makesBroken = true;
			Plugin.L.LogWarning("Cooking: the game can't be asked what a mixture makes, not checked: " + ex);
			return true;
		}
	}

	private static Plan PlanFor(BookRecipe r, bool hands, int tries)
	{
		var plan = new Plan();
		var inPot = new Dictionary<int, int>();
		foreach (int id in potIn.Concat(potDrops.Select(d => d.Id)))
		{
			inPot.TryGetValue(id, out int n);
			inPot[id] = n + 1;
		}
		int[] there = Match(r.Needs, inPot);
		var with = there.Where(id => id != 0).ToList();
		with.ForEach(id => inPot[id]--);
		foreach (var p in inPot)
		{
			plan.Extra.AddRange(Enumerable.Repeat(p.Key, p.Value));
		}
		var open = r.Needs.Where((_, i) => there[i] == 0).ToList();
		Dictionary<int, int> have = LeftOver(hands);
		foreach (int id in plan.Extra)
		{
			have.TryGetValue(id, out int n);
			have[id] = n + 1;
		}
		int[] got = Match(open, have);
		for (int i = 0; i < open.Count; i++)
		{
			if (got[i] == 0)
			{
				plan.Missing.Add(open[i].Name);
			}
		}
		if (plan.Missing.Count == 0 && tries > 0 && !Makes(r, with.Concat(got)))
		{
			var other = new int[open.Count];
			if (Search(r, open, 0, other, have, with, ref tries))
			{
				got = other;
			}
			else
			{
				plan.Other = true;
			}
		}
		plan.Add.AddRange(got.Where(id => id != 0));
		return plan;
	}

	// ---- into the pot, one after the other

	private static void Fill(Hand h, Plan plan, string name)
	{
		foreach (int id in plan.Extra)
		{
			PotSpot s = potSpots.Find(x => x.Id == id && !Gone(x.T));
			if (!TakeOut(id))
			{
				PotNo(h, "Can't be taken out");
				return;
			}
			FillBack(h, id, s);
		}
		fillIds.Clear();
		fillIds.AddRange(plan.Add);
		fillAt = Time.unscaledTime + (plan.Extra.Count > 0 ? 0.35f : 0f);
		fillHand = h;
		fillFor = name;
		Controls.Haptic(h, 0.5f, 0.08f);
		Plugin.L.LogInfo("Cooking: the pot is filled for " + name + ": in go " + (plan.Add.Count == 0 ? "none" : string.Join(", ", plan.Add.Select(NameOf))) + (plan.Extra.Count > 0 ? "; out came " + string.Join(", ", plan.Extra.Select(NameOf)) : ""));
	}

	// one that was taken out flies back to the crate
	private static void FillBack(Hand h, int id, PotSpot from)
	{
		CrateItem home = CrateReady ? crate.Find(c => c.Id == id) : null;
		CrateBody b = home != null && from != null ? CrateNew(home, Vector3.zero, Quaternion.identity) : null;
		if (b != null)
		{
			crateBodies.Remove(b);
			b.T.SetParent(null, true);
			b.T.SetPositionAndRotation(from.T.position, from.T.rotation);
			b.T.localScale = Vector3.one * VRRig.S;
			b.T.gameObject.SetActive(true);
			CrateFlyBack(new CrateHold { Of = home, H = h, T = b.T, At = Time.unscaledTime });
		}
		if (Floats && from != null)
		{
			potSpots.Remove(from);
			Destroy(from.T);
		}
		CrateCount();
	}

	private static void FillTick()
	{
		if (fillIds.Count == 0)
		{
			return;
		}
		if (Cooking)
		{
			Plugin.L.LogInfo("Cooking: filling for " + fillFor + " stopped: a cook started");
			fillIds.Clear();
			return;
		}
		if (Time.unscaledTime < fillAt)
		{
			return;
		}
		int id = fillIds[0];
		fillIds.RemoveAt(0);
		fillAt = Time.unscaledTime + FillEvery;
		if (potIn.Count + potDrops.Count >= PotMost || CrateLeft(id) <= 0)
		{
			fillIds.Clear();
			PotNo(fillHand, potIn.Count + potDrops.Count >= PotMost ? Localized("cooking.cooking_ingredient_number_exeeded_title") : "None of it left for this stove");
			return;
		}
		CrateBody b = null;
		if (CrateReady && !Gone(crateRoot))
		{
			b = crateBodies.Find(x => x.Of.Id == id && !Gone(x.T));
			CrateItem c = b == null ? crate.Find(x => x.Id == id) : null;
			b ??= c != null ? CrateNew(c, c.Home, c.Lies) : null;
		}
		var d = new PotDrop { From = PotCentre, At = Time.unscaledTime, Time = 0.05f, Id = id, Slot = -1, Item = Item.New(id), H = fillHand };
		if (b != null)
		{
			CrateGone(b);
			d.T = b.T;
			d.T.SetParent(null, true);
			d.T.localScale = Vector3.one * VRRig.S;
			d.T.gameObject.SetActive(true);
			d.From = d.T.position;
			d.Time = FillFlight;
			Vector3 to = Floats ? FloatLand(PotCentre) : PotCentre;
			d.Velocity = (to - d.From) / FillFlight + Vector3.up * (0.5f * 9.81f * FillFlight);
		}
		potDrops.Add(d);
		CrateCount();
	}

	// ---- cook again: the last meal's ingredients once more

	private static void AgainCooked()
	{
		againIds = cookIds;
		againName = cookName;
		againIcon = cookIcon;
		againEmpty = againShown = false;
		againLookAt = 0f;
		cookIds = null;
		bookReread |= !cookKnown;
	}

	private static void AgainTick()
	{
		if (againIds != null)
		{
			int n = potIn.Count + potDrops.Count;
			againEmpty |= n == 0;
			if (againEmpty && n > 0)
			{
				// (something new is being made)
				againIds = null;
			}
		}
		bool may = Plugin.PotAgain.Value && againIds != null && againEmpty && !Cooking && fillIds.Count == 0 && Gone(meal) && mealWait < 0f;
		if (!may)
		{
			againShown = false;
		}
		else if (Time.unscaledTime >= againLookAt)
		{
			againLookAt = Time.unscaledTime + 0.5f;
			againShown = againIds.GroupBy(id => id).All(g => CrateLeft(g.Key) >= g.Count());
		}
		if (againShown && Gone(againButton))
		{
			MakeAgain();
		}
		Shown(againButton, againShown);
		if (!againShown)
		{
			againArmed[0] = againArmed[1] = false;
			return;
		}
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			Vector3 at = againButton.InverseTransformPoint(Tip(h));
			bool on = Mathf.Abs(at.x) < 0.075f && Mathf.Abs(at.y) < 0.026f && Mathf.Abs(at.z) < 0.015f;
			if (on && againArmed[(int)h] && spoonHand != (int)h && PotFree(h) && crateHeld[(int)h] == null)
			{
				var plan = new Plan();
				plan.Add.AddRange(againIds);
				againIds = null;
				againShown = false;
				Shown(againButton, false);
				Fill(h, plan, againName + " again");
				return;
			}
			againArmed[(int)h] = !on;
		}
	}

	private static void MakeAgain()
	{
		againButton = NewPart("CookAgain", potRoot);
		UiLook.CardPart(againButton, "Frame", new Vector2(0.156f, 0.054f), new Vector3(0f, 0f, 0.002f), UiLook.Faded(UiLook.Frame, UiLook.CardOpacity), 4400);
		UiLook.CardPart(againButton, "Face", new Vector2(0.15f, 0.048f), new Vector3(0f, 0f, 0.001f), UiLook.Faded(UiLook.Face, UiLook.CardOpacity), 4401);
		BookPicture(againButton, againIcon, 0.042f, new Vector3(-0.05f, 0f, 0f), 1f);
		TextMeshPro t = Text(againButton, "Cook again", 0.13f, new Vector2(0.095f, 0.04f), new Vector3(0.022f, 0f, 0f));
		t.color = UiLook.Ink;
		OnTop(t, 4403);
		againArmed[0] = againArmed[1] = false;
		Plugin.L.LogInfo("Cooking: \"Cook again\" shown for " + againName);
	}

	// under the meal's card
	private static void AgainPlace()
	{
		if (Gone(againButton) || !againShown)
		{
			return;
		}
		againButton.localPosition = new Vector3(-Plugin.PotCardSide.Value, Plugin.PotCardUp.Value - 0.04f, 0f);
		againButton.rotation = UiLook.FacingYou(againButton.position, VRRig.I.Head.position, VRRig.I.Head.forward, CardTilt);
	}
}
