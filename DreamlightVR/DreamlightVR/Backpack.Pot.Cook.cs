using System;
using Definitions.Activities;
using Definitions.Items;
using Mdl.Ui;
using Meta;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands: the spoon, the start, the meal (Backpack.Pot.cs has the rest).
internal static partial class Backpack
{
	// ---- the spoon

	private static float AngleOf(Vector3 at)
	{
		Vector3 d = at - PotCentre;
		return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
	}

	// The spoon's handle is bent: how far its middle lies beside the straight line through the spoon, from 0.35 of the way up every
	// 0.05, sideways and towards the side the hollow is on; in its lengths, read from the game's mesh
	private static readonly float[] bentSide = { -0.0316f, -0.0438f, -0.0500f, -0.0318f, -0.0134f, -0.0132f, -0.0204f, -0.0284f, -0.0317f, -0.0247f, -0.0146f, -0.0038f, 0.0065f };
	private static readonly float[] bentDeep = { -0.0280f, 0.0094f, 0.0385f, 0.0379f, 0.0371f, 0.0157f, -0.0155f, -0.0477f, -0.0705f, -0.0711f, -0.0620f, -0.0512f, -0.0356f };
	private static bool spoonBent;
	// the mesh's side, and the handle's way where it is held, in the spoon's space
	private static Vector3 spoonSide = Vector3.right, spoonAlong = Vector3.up;

	// the middle of the handle that far up, in the spoon's space (real metres)
	private static Vector3 SpoonLine(float up)
	{
		Vector3 p = Vector3.up * up;
		if (spoonBent)
		{
			float k = Mathf.Clamp((up - 0.35f) / 0.05f, 0f, bentSide.Length - 1.001f);
			int i = (int)k;
			p += spoonSide * Mathf.Lerp(bentSide[i], bentSide[i + 1], k - i) + spoonHollow * Mathf.Lerp(bentDeep[i], bentDeep[i + 1], k - i);
		}
		return p * spoonLength;
	}

	private static Vector3 SpoonPoint(float up) => spoon.position + spoon.rotation * SpoonLine(up) * VRRig.S;

	// how far up the handle is nearest to that place (above the bowl)
	private static float SpoonNearest(Vector3 p)
	{
		Vector3 at = Quaternion.Inverse(spoon.rotation) * (p - spoon.position) / VRRig.S;
		float best = float.MaxValue, up = 0.35f;
		for (int i = 35; i <= 95; i++)
		{
			float d = (SpoonLine(i * 0.01f) - at).sqrMagnitude;
			if (d < best)
			{
				best = d;
				up = i * 0.01f;
			}
		}
		return up;
	}

	private static void SpoonTick()
	{
		float size = Mathf.Clamp(Plugin.PotSpoonSize.Value, 0.1f, 1f);
		if (!spoonBuilt || !Gone(spoon) && Mathf.Abs(size - spoonLength) > 0.001f)
		{
			BuildSpoon(size);
		}
		if (spoonHand < 0)
		{
			circling.Reset();
			spoonSweep = 0f;
			return;
		}
		Hand h = (Hand)spoonHand;
		if (!Controls.Held(h, Btn.Grip))
		{
			SpoonLeave(h);
			spoonHand = -1;
			spoonIn = false;
			return;
		}
		float dt = Time.unscaledDeltaTime;
		SpoonSolve(h, dt);
		SpoonFeel(h, dt);
		// stirring: its bowl in the soup, going round (not with something lying on it)
		spoonIn = spoonHold.Now == SpoonHold.Step.Soup && !scoop.Loaded;
		Vector3 bowl = spoonHold.Bowl;
		circling.Tick(spoonIn && !Cooking, bowl.x, bowl.z, dt);
		// what the pot is being filled with is still on its way: the turns count from when all of it is in (the cook
		// started with the first vegetable that makes a meal, and the rest was dropped)
		if (fillIds.Count > 0 || potDrops.Count > 0)
		{
			circling.Again();
		}
		spoonSweep = circling.Turned * Mathf.Rad2Deg;
		if (!spoonIn || Cooking)
		{
			return;
		}
		if (SweepPart() >= 1f)
		{
			// (it stays in the hand)
			circling.Again();
			spoonSweep = 0f;
			StartCook(h);
		}
	}

	private static float SweepPart() => Mathf.Clamp01(Mathf.Abs(spoonSweep) / (360f * Mathf.Max(0.25f, Plugin.PotStirTurns.Value)));

	// its origin at the bowl's end, its handle along +y
	private static void BuildSpoon(float size)
	{
		GameObject prefab = PotPrefab(PrefabOf(SpoonItem), out bool ready);
		if (!ready)
		{
			return;
		}
		Destroy(spoon);
		spoon = NewPart("VR_PotSpoon", null);
		spoonLength = size;
		spoonBuilt = true;
		Transform m = prefab != null ? ItemModel(prefab, spoon, size, "the pot's spoon") : null;
		Transform mesh = m != null ? m.Find("Meshes") : null;
		if (mesh != null && mesh.childCount > 0)
		{
			// (the mesh lies along its z, the bowl at -z: read from the game's file)
			Vector3 handle = m.InverseTransformDirection(mesh.GetChild(0).TransformDirection(Vector3.forward));
			m.localRotation = Quaternion.FromToRotation(handle, Vector3.up);
			m.localPosition = Vector3.up * (size * 0.5f);
			// (its hollow is open towards the mesh's +y)
			spoonHollow = m.localRotation * m.InverseTransformDirection(mesh.GetChild(0).TransformDirection(Vector3.up));
			spoonSide = m.localRotation * m.InverseTransformDirection(mesh.GetChild(0).TransformDirection(Vector3.right));
			spoonBent = true;
		}
		else
		{
			spoonHollow = Vector3.forward;
			spoonBent = false;
			Material wood = Made.Add(Util.MakeUnlitMaterial(new Color(0.55f, 0.36f, 0.2f), 2450));
			WoodPart(PrimitiveType.Cylinder, new Vector3(0f, size * 0.55f, 0f), new Vector3(0.014f, size * 0.45f, 0.014f), wood);
			WoodPart(PrimitiveType.Sphere, new Vector3(0f, 0.03f, 0f), new Vector3(0.05f, 0.07f, 0.018f), wood);
		}
		// drawn with the world, not with the UI over it: the soup covers what is in it
		InWorld(spoon, m);
		spoonMoveAt = -1f;
		Vector3 head = VRRig.I.Head.position;
		spoonAngle = AngleOf(head) - 35f;
		Plugin.L.LogInfo("Cooking: the spoon stands in the pot, " + size.ToString("F2") + " m" + (mesh != null ? "" : " (a plain one: the game's isn't there)"));
	}

	private static void WoodPart(PrimitiveType type, Vector3 at, Vector3 size, Material mat)
	{
		GameObject g = GameObject.CreatePrimitive(type);
		Object.Destroy(g.GetComponent<Collider>());
		g.transform.SetParent(spoon, false);
		g.transform.localPosition = at;
		g.transform.localScale = size;
		if (mat != null)
		{
			g.GetComponent<MeshRenderer>().sharedMaterial = mat;
		}
	}

	private static void SpoonPlace()
	{
		if (Gone(spoon))
		{
			return;
		}
		float s = VRRig.S;
		Vector3 tip;
		Quaternion turn;
		if (spoonHand >= 0)
		{
			// (the hand as it is now, just before drawing)
			SpoonSolve((Hand)spoonHand, 0f);
			SpoonHeld(out tip, out turn);
			TouchStop.Hold((Hand)spoonHand, spoonHold.Behind * s);
		}
		else
		{
			// its rest: the bowl in the soup, the handle leaning outwards, inside the rim
			Vector3 round = Quaternion.Euler(0f, spoonAngle, 0f) * Vector3.forward;
			turn = Quaternion.AngleAxis(Mathf.Clamp(Plugin.PotSpoonLean.Value, 0f, 27f), Vector3.Cross(Vector3.up, round));
			// (its hollow inwards: with the handle lowered it faces up)
			turn *= Quaternion.AngleAxis(Vector3.SignedAngle(spoonHollow, Vector3.ProjectOnPlane(Quaternion.Inverse(turn) * -round, Vector3.up), Vector3.up) + Plugin.PotSpoonTurn.Value, Vector3.up);
			tip = SoupMid + round * (potStall.CookingDragAndDropSettings.inRadius * 0.45f) + Vector3.down * (SpoonHold.Deep * s) - turn * (Vector3.up * BowlAt - spoonHollow * BowlDeep) * (spoonLength * s);
			if (SpoonFlies(tip, turn))
			{
				spoonAxis = spoon.rotation * Vector3.up;
				spoon.localScale = Vector3.one * s;
				return;
			}
		}
		if (spoonMoveAt >= 0f)
		{
			float t = Mathf.Clamp01((Time.unscaledTime - spoonMoveAt) / 0.3f);
			float e = t * t * (3f - 2f * t);
			tip = Vector3.Lerp(spoonFrom, tip, e);
			turn = Quaternion.Slerp(spoonFromTurn, turn, e);
			spoonMoveAt = t < 1f ? spoonMoveAt : -1f;
		}
		spoonAxis = turn * Vector3.up;
		spoon.SetPositionAndRotation(tip, turn);
		// out of the meal's way while it stands in the pot
		spoonAside = Mathf.MoveTowards(spoonAside, spoonHand < 0 && !Gone(meal) ? 1f : 0f, Time.unscaledDeltaTime / 0.25f);
		spoon.localScale = Vector3.one * (s * Mathf.Max(0.001f, 1f - spoonAside * spoonAside * (3f - 2f * spoonAside)));
	}

	private static float spoonAside;

	// from where it is drawn now to where it belongs
	private static void Glide()
	{
		spoonFrom = spoon.position;
		spoonFromTurn = spoon.rotation;
		spoonMoveAt = Time.unscaledTime;
	}

	// gripped where the hand is along its (bent) handle: that spot goes into the fist, turned as it was
	private static void TakeSpoon(Hand h)
	{
		float s = VRRig.S;
		Transform hand = HandT(h);
		Vector3 fist = FistSpot0(h);
		float up = SpoonNearest(fist);
		spoonAlong = (SpoonLine(Mathf.Min(0.95f, up + 0.05f)) - SpoonLine(Mathf.Max(0.35f, up - 0.05f))).normalized;
		Quaternion back = Quaternion.Inverse(hand.rotation);
		spoonAt = back * (fist - (SpoonPoint(up) - spoon.position) - hand.position) / s;
		spoonTurn = back * spoon.rotation;
		spoonUp = up;
		spoonFly.Stop();
		spoonMoveAt = -1f;
		spoonHold.Line = SpoonLine;
		spoonHold.BowlSpot = (Vector3.up * BowlAt - spoonHollow * BowlDeep) * spoonLength;
		spoonHold.Take(FromSoup(spoon.position), spoon.rotation, up);
		spoonWas = spoon.rotation;
		spoonSpin = Vector3.zero;
		spoonThrown = null;
		spoonHand = (int)h;
		circling.Reset();
		spoonSweep = 0f;
		spoonIn = false;
	}

	// the middle of the drawn fist
	private static Vector3 FistSpot0(Hand h)
	{
		PalmOut(h, out Vector3 fist);
		return fist;
	}

	// ---- the start

	private static void StartCook(Hand h)
	{
		var ui = pot._mcCookingStation;
		if (!potStall.CanStartCooking)
		{
			string why = WhyNot();
			Plugin.L.LogInfo("Cooking: not started: " + why);
			PotNo(h, why);
			potStir.Rise();
			return;
		}
		if (!Gone(ui._btnStartCooking) && !ui._btnStartCooking.IsInteractable)
		{
			ui.RefreshCookingButton(true);
		}
		RecipeItemData r = potStall.GetChosenRecipeFromIngredients();
		MealItemData m = r?.ResultItemData;
		cookMeal = m != null ? m.ID : 0;
		cookName = m != null ? Localized(m.DisplayName) : "";
		cookPrefab = m?.PrefabAddress;
		cookIcon = m?.IconAddress;
		cookIds = new System.Collections.Generic.List<int>(potIn);
		markDirty = true;
		cookStars = m != null ? m.StarRating : 0;
		cookKnown = KnowsRecipe(r);
		cookHad = CountInBag(cookMeal);
		cookAt = Time.unscaledTime;
		cookLeft = false;
		cookBackAt = -1f;
		cookOverAt = -1f;
		sceneLeftOut = false;
		Controls.Haptic(h, 0.7f, 0.12f);
		SkipOn();
		Plugin.L.LogInfo("Cooking: start: " + potIn.Count + " in the pot -> " + NameOf(cookMeal) + (cookKnown ? "" : " (a new recipe)") + ", " + cookHad + " in the bag before");
		pot.StartCooking();
	}

	// the game's cookbook has it
	private static bool KnowsRecipe(RecipeItemData r)
	{
		var book = r != null ? BackpackContent.PlayerProfile?.Cookbook : null;
		return book != null && book.IsRecipeUnlocked(r.Item);
	}

	// the game's own check, in words
	private static string WhyNot()
	{
		if (potIn.Count == 0)
		{
			return "The pot is empty";
		}
		var r = potStall.TryCookWithIngredients();
		var why = r != null ? r.Result : CookWithIngredients.Types.Result.InvalidIngredients;
		Plugin.L.LogInfo("Cooking: the game's check says " + why);
		if (why == CookWithIngredients.Types.Result.NotEnoughCombustible)
		{
			return Localized("menu.error_not_enough_cooking_combustible").Replace("{cookingCombustible}", NameOf(CookingData.Instance.CombustibleItemID));
		}
		return why switch
		{
			CookWithIngredients.Types.Result.InventoryFull => "Backpack is full",
			CookWithIngredients.Types.Result.NotEnoughIngredients => "Not enough ingredients",
			CookWithIngredients.Types.Result.InvalidIngredients => "These don't make a meal",
			_ => "Can't cook now",
		};
	}

	// The game's "skip the cooking result" setting, on for one cook: then a known recipe has no camera scene (a new one
	// always has it). The stored value is set and put back directly, so the game doesn't save it as your choice.
	private static void SkipOn()
	{
		var data = Mdl.Systems.GameSettingsSystem.Settings?.Data;
		if (data == null)
		{
			Plugin.L.LogInfo("Cooking: the game's skip setting isn't there: its scene is shown");
			return;
		}
		if (!skipSet)
		{
			skipWas = data.skipCookingResults_;
			skipSet = true;
		}
		data.skipCookingResults_ = true;
		skipBackAt = Time.unscaledTime + CookWait;
	}

	private static void SkipBack()
	{
		if (!skipSet)
		{
			return;
		}
		skipSet = false;
		skipBackAt = -1f;
		try
		{
			var data = Mdl.Systems.GameSettingsSystem.Settings?.Data;
			if (data != null)
			{
				data.skipCookingResults_ = skipWas;
			}
		}
		catch (Exception ex)
		{
			Warn("the skip setting", ex);
		}
	}

	private static void SkipTick()
	{
		if (skipSet && skipBackAt > 0f && Time.unscaledTime >= skipBackAt)
		{
			SkipBack();
		}
	}

	// since when the game's cooking is over with everything still in the pot, and how long until that counts
	private static float cookOverAt = -1f;
	private const float CookOverWait = 0.6f;

	// the answer: the meal is in the bag
	private static void CookTick()
	{
		// the game's skip setting stays until the cook is over, however long its pop-up is open
		skipBackAt = Time.unscaledTime + CookWait;
		if (!PotActive)
		{
			cookAt += Time.unscaledDeltaTime;
			cookBackAt = -1f;
		}
		else if (cookLeft && cookBackAt < 0f)
		{
			cookBackAt = Time.unscaledTime;
		}
		// the game's cooking is over, refused or cancelled in the full-bag menu, with everything still in the pot (its
		// StartCookingTask clears this flag on every way out): the pot works again at once
		if (!PotActive || potIn.Count == 0 || pot._mcCookingStation.IsInCookingAnimation)
		{
			cookOverAt = -1f;
		}
		else if (cookOverAt < 0f)
		{
			cookOverAt = Time.unscaledTime;
		}
		float since = Time.unscaledTime - cookAt;
		if (cookMeal != 0 && CountInBag(cookMeal) > cookHad)
		{
			int n = CountInBag(cookMeal) - cookHad;
			cookAt = -1f;
			skipBackAt = Time.unscaledTime + 1.5f;
			potCardAt = 0f;
			AgainCooked();
			Plugin.L.LogInfo("Cooking: cooked " + n + " x " + NameOf(cookMeal) + ", " + since.ToString("F2") + " s after the start" + (cookKnown ? "" : ", a new recipe"));
			// (one still waiting from the cook before goes into the bag)
			MealHome();
			mealId = cookMeal;
			mealPrefab = cookPrefab;
			mealSlot = -1;
			mealAt = -1f;
			// (a new recipe: once the game's scene and pop-up, about a second after the start, are over, if they come: MealTick)
			mealNew = !cookKnown;
			mealGotAt = Time.unscaledTime;
			mealTold = CardWorks;
			mealWait = Time.unscaledTime + (cookKnown ? 0.3f : 2f);
			mealSpot = potStall.EndFlowMealPosition;
			string text = cookName + (cookStars > 0 ? "\n" + cookStars + (cookStars == 1 ? " star" : " stars") : "") + (cookKnown ? "" : "\nNew recipe");
			mealNote = text;
			return;
		}
		// a full bag: the game asks what to throw away and then sends the same cook again (its InventoryFullInterceptor),
		// so the meal comes after that menu is closed; or you cancelled it, and the ingredients are still in
		bool back = cookBackAt > 0f && Time.unscaledTime - cookBackAt > 5f, kept = !cookLeft && since > 5f && potIn.Count > 0 && PotActive;
		bool over = cookOverAt > 0f && Time.unscaledTime - cookOverAt > CookOverWait;
		if (back || kept || over || since > CookWait)
		{
			cookAt = -1f;
			potCardAt = 0f;
			SkipBack();
			Plugin.L.LogInfo("Cooking: no new meal in the bag, " + since.ToString("F1") + " s after the start: " + (over ? "the game ended it, the ingredients are still in the pot" : back ? "the game's pop-up came and went" : kept ? "the ingredients are still in the pot" : "no answer seen"));
		}
	}

	// ---- the meal

	private static float mealWait = -1f;
	// cooked for the first time: it stays a little longer
	private static bool mealNew;
	private const float MealNewStay = 3f;
	private static float MealStay => Plugin.PotMealDelay.Value + (mealNew ? MealNewStay : 0f);
	private static Transform mealSpot;
	// its name and stars as a note before your eyes: only when the card can't tell them
	private static string mealNote;
	private static float mealGotAt = -100f;
	private static bool mealTold;

	// the card over the pot is there to be read
	private static bool CardWorks => PotActive && potTurned && !Gone(potCard) && !potBroken.Contains("card");

	/// <summary>The meal just cooked, which the pot's card tells of and which comes out of the pot: no note and no
	/// flight from your hand for it as well (Backpack.Gains.cs).</summary>
	private static bool MealShownAtPot(int id) =>
		Cooking && id == cookMeal && CardWorks || id == mealId && mealTold && Time.unscaledTime - mealGotAt < 3f;

	/// <summary>The game's own picture of the meal it gives you (GiveTaskInfo: only an icon and an amount) isn't worth
	/// bringing the flat screen before you for (WorldPrompts.cs). It runs and ends by itself.</summary>
	internal static bool MealPictureUp => Cooking && CardWorks || mealTold && Time.unscaledTime - mealGotAt < 8f;

	private static void MealTick()
	{
		float now = Time.unscaledTime;
		if (mealNew && sceneLeftOut && mealWait > now + 0.3f)
		{
			mealWait = now + 0.3f;
		}
		if (mealWait > 0f && now >= mealWait && PotActive)
		{
			GameObject prefab = PotPrefab(mealPrefab, out bool ready);
			if (!ready)
			{
				return;
			}
			mealWait = -1f;
			if (mealNote != null)
			{
				if (!CardWorks)
				{
					Plugin.L.LogInfo("Cooking: the card isn't there: the meal's name and stars as a note");
					NoLabel(Hand.Main, mealNote);
					noAway = true;
				}
				mealNote = null;
			}
			mealSlot = SlotWith(mealId);
			if (potDrops.Count > 0 || fillIds.Count > 0)
			{
				Plugin.L.LogInfo("Cooking: the meal isn't shown, the next ingredients are on their way; it is in the bag");
				return;
			}
			if (prefab == null || Gone(potStall) || mealSlot < 0)
			{
				Plugin.L.LogInfo("Cooking: the meal isn't shown (" + (prefab == null ? "no model" : mealSlot < 0 ? "not in the bag any more" : "no place") + "); it is in the bag");
				return;
			}
			MakeMeal(prefab);
			mealAt = now;
			if (mealNew && sceneLeftOut)
			{
				TuneOn();
			}
			Plugin.L.LogInfo("Cooking: the meal " + NameOf(mealId) + " of slot " + mealSlot + " comes out of the pot at " + mealFrom.ToString("F2") + ", " + mealTall.ToString("F2") + " m high, into the bag in " + MealStay.ToString("F1") + " s");
		}
		if (Gone(meal))
		{
			meal = null;
			return;
		}
		if (SettingsMenu.Open)
		{
			mealAt += Time.unscaledDeltaTime;
			MealFloat(now - mealAt);
			return;
		}
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			if (!Controls.Pressed(h, Btn.Grip) || PotAt(h, out _) != 3)
			{
				continue;
			}
			GameObject prefab = PotPrefab(mealPrefab, out _);
			Transform look = prefab != null ? ItemModel(prefab, meal, Plugin.BackpackItemSize.Value, "the meal in the hand") : null;
			if (Peek(mealSlot).Id == mealId)
			{
				HoldFromStove(h, mealSlot, mealId, look);
				Controls.Haptic(h, 0.3f, 0.03f);
				Plugin.L.LogInfo("Cooking: the meal taken in the hand");
			}
			Destroy(meal);
			meal = null;
			return;
		}
		if (potDrops.Count > 0 || fillIds.Count > 0)
		{
			Plugin.L.LogInfo("Cooking: the meal makes room for the next ingredients");
			MealHome();
			return;
		}
		MealFloat(now - mealAt);
		if (now - mealAt > MealRise + MealStay)
		{
			Plugin.L.LogInfo("Cooking: the meal flies into the bag");
			MealHome();
		}
	}

	// where it came out (world), its height (real metres), how far it is up
	private static Vector3 mealFrom;
	private static float mealTall, mealUp;
	private static Vector3 mealHalf;
	private const float MealRise = 1.1f;

	/// <summary>How far the meal is up, 0 to 1 (0: none).</summary>
	private static float MealShare => Gone(meal) ? 0f : mealUp;

	// out of the soup, growing to its size, then floating there
	private static void MealFloat(float since)
	{
		float t = Mathf.Clamp01(since / MealRise), s = VRRig.S;
		mealUp = t * t * (3f - 2f * t);
		float high = Mathf.Clamp(Plugin.PotMealHigh.Value, 0.05f, 0.6f) + mealTall * 0.5f, sway = 0.007f * HoverMuch * Mathf.Sin(since * 2f * Mathf.PI / 5.3f) * t;
		meal.position = mealFrom + Vector3.up * ((high * mealUp + sway) * s);
		// (a plate is wider than the pot: it is full size once it is out)
		meal.localScale = Vector3.one * (s * Mathf.Lerp(0.25f, 1f, Mathf.Clamp01(mealUp * 1.25f)));
	}

	// how far a place is from the meal (real metres)
	private static float MealFrom(Vector3 p)
	{
		Vector3 l = Quaternion.Inverse(meal.rotation) * (p - meal.position) / VRRig.S;
		return new Vector3(Mathf.Max(0f, Mathf.Abs(l.x) - mealHalf.x), Mathf.Max(0f, Mathf.Abs(l.y) - mealHalf.y), Mathf.Max(0f, Mathf.Abs(l.z) - mealHalf.z)).magnitude;
	}

	// at its real size, in the middle of the soup
	private static void MakeMeal(GameObject prefab)
	{
		meal = NewPart("VR_PotMeal", null);
		Transform m = ItemModel(prefab, meal, 1f, "the meal by the stove");
		if (m == null)
		{
			Destroy(meal);
			meal = null;
			throw new Exception("the meal " + mealId + " has no mesh");
		}
		float s = VRRig.S;
		Bounds b = modelBox;
		m.localScale = Vector3.one * (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) / s);
		meal.localScale = Vector3.one * s;
		mealFrom = soupKnown && soupThere ? soupAt : PotCentre;
		mealHalf = b.size * (0.5f / s);
		mealTall = b.size.y / s;
		Vector3 way = Gone(mealSpot) ? potWay : Vector3.ProjectOnPlane(mealSpot.forward, Vector3.up);
		meal.rotation = Quaternion.LookRotation(way.sqrMagnitude > 1e-4f ? way : Vector3.forward, Vector3.up);
		MealFloat(0f);
		try
		{
			// the game's own splash, as when something falls in
			potStall.CookingDragAndDropSettings.Success(null);
		}
		catch (Exception ex)
		{
			Warn("the meal's splash", ex);
		}
		// (with the world: the soup covers what is still in it)
		InWorld(meal, m);
	}

	// into the bag (it is there already: only what you see)
	private static void MealHome()
	{
		if (!Gone(meal))
		{
			flying.Add(new Flying { T = meal, From = meal.position, Slot = mealSlot, At = Time.unscaledTime });
		}
		meal = null;
		mealWait = -1f;
	}
}
