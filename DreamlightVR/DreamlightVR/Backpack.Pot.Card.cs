using System.Collections.Generic;
using System.Linq;
using Definitions.Activities;
using Definitions.Items;
using Mdl.Ui;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands: the card over the pot, holding its place in the air, a small thing of paper like the cook book's pages (BookLayout.cs,
// BookPress.cs). It tells only of the pot: what is still to go in, what stirring makes, the coal, the meal that came out.
// Its one button, "Cook again", is there after a meal while you have everything for another (Backpack.Pot.Fill.cs).
internal static partial class Backpack
{
	// real metres
	private const float CardWide = 0.17f, CardDeep = 0.008f;

	private static RenderTexture cardPaper;
	private static readonly List<Object> cardMine = new List<Object>();
	private static string cardPrint;
	private static bool cardWaits, cardLit;
	private static float cardLitAt;
	private static Material cardGlow;
	private static BookLayout.Touch cardButton;
	// each finger's depth in the card the frame before
	private static readonly float[] cardLast = { float.NaN, float.NaN };
	private static float cardSway = 1f, cardHigh;

	private static Texture coalIcon;
	private static Rect coalUv = new Rect(0f, 0f, 1f, 1f);

	private static void CardClear()
	{
		foreach (Object o in cardMine)
		{
			if (!Gone(o))
			{
				o.TryCast<RenderTexture>()?.Release();
				Object.Destroy(o);
			}
		}
		cardMine.Clear();
		cardPaper = null;
		cardGlow = null;
		cardPrint = null;
		cardButton = null;
		cardWaits = false;
		cardHigh = 0f;
		cardLast[0] = cardLast[1] = float.NaN;
		coalIcon = null;
	}

	private static void CardMake()
	{
		CardClear();
		cardLit = Tablet.LitShader() != null;
		cardLitAt = Time.unscaledTime + 2f;
		cardPaper = BookPress.NewPaper(640, 640);
		cardMine.Add(cardPaper);
		Material navy = Tablet.PlainLit(BookLayout.Ink2, "VR_CardBody"), front = Tablet.PlainLit(Color.white, "VR_CardFront");
		front.mainTexture = cardPaper;
		if (front.HasProperty("_MainTex"))
		{
			front.SetTexture("_MainTex", cardPaper);
		}
		cardGlow = new Material(Shader.Find("UI/Default"));
		cardGlow.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
		cardGlow.SetFloat("_ColorMask", 14f);
		cardGlow.mainTexture = cardPaper;
		cardMine.Add(navy);
		cardMine.Add(front);
		cardMine.Add(cardGlow);
		var body = new BookShape.Shape();
		var faces = new BookShape.Shape();
		var lights = new BookShape.Shape();
		BookShape.Plaque(CardWide, CardWide, CardDeep, 0.009f, body);
		BookShape.PlaqueFaces(CardWide, CardWide, CardDeep, 0.0003f, faces);
		BookShape.PlaqueFaces(CardWide, CardWide, CardDeep, 0.0009f, lights);
		foreach (Transform old in new[] { potCard.Find("Body"), potCard.Find("Faces"), potCard.Find("Light") })
		{
			Destroy(old);
		}
		CardPiece("Body", body, navy);
		CardPiece("Faces", faces, front);
		CardPiece("Light", lights, cardGlow).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
	}

	private static GameObject CardPiece(string name, BookShape.Shape s, Material mat)
	{
		GameObject g = new GameObject(name);
		g.transform.SetParent(potCard, false);
		Mesh m = new Mesh { name = "VR_Card" + name };
		m.vertices = s.V.ToArray();
		m.normals = s.N.ToArray();
		m.uv = s.UV.ToArray();
		m.colors = Enumerable.Repeat(Color.white, s.V.Count).ToArray();
		m.triangles = s.T.ToArray();
		m.RecalculateTangents();
		m.RecalculateBounds();
		cardMine.Add(m);
		g.AddComponent<MeshFilter>().sharedMesh = m;
		g.AddComponent<MeshRenderer>().sharedMaterial = mat;
		return g;
	}

	// ReadPot: four times a second, and when something has changed
	private static void PotCard()
	{
		if (Gone(cardPaper) || !cardLit && Time.unscaledTime >= cardLitAt && Tablet.LitShader() != null)
		{
			CardMake();
		}
		var l = new BookLayout(BookPress.Measure);
		CardSays(l);
		cardButton = l.Touches.Count > 0 ? l.Touches[0] : null;
		cardGlow.color = new Color(1f, 1f, 1f, Mathf.Clamp01(Plugin.PotBookGlow.Value));
		string print = l.Key();
		if (print == cardPrint && !cardWaits)
		{
			return;
		}
		cardPrint = print;
		cardWaits = !BookPress.Print(l, BookLayout.CardSize, BookLayout.CardSize, cardPaper, BookPicture);
	}

	private static void CardSays(BookLayout l)
	{
		if (Cooking)
		{
			l.CardWords("Cooking...", cookKnown ? cookName : "A new recipe");
			return;
		}
		// the meal just made, until something new goes in or another recipe is opened
		if (againIds != null && (!againEmpty || potIn.Count == 0 && potDrops.Count == 0 && fillIds.Count == 0))
		{
			l.CardDone(againName, againIcon, mealWait > 0f || !Gone(meal), againShown, againNew ? againStars : -1);
			return;
		}
		// (named only when you know the recipe, as in the flat menu)
		RecipeItemData r = potIn.Count > 0 ? potStall.GetChosenRecipeFromIngredients() : null;
		MealItemData m = r?.ResultItemData;
		bool known = m != null && KnowsRecipe(r);
		if (markOf != null && markPlan != null && markPlan.In != null && !(r != null && r.ID == markOf.Id && markPlan.Extra.Count == 0 && markPlan.In.All(x => x)))
		{
			var spots = new List<BookLayout.Food>();
			for (int i = 0; i < markOf.Needs.Count; i++)
			{
				int id = markPlan.Use[i];
				spots.Add(new BookLayout.Food { In = markPlan.In[i], Icon = markPlan.In[i] && id != 0 ? TextsFor(id).Icon ?? markOf.Needs[i].Icon : markOf.Needs[i].Icon });
			}
			foreach (int id in markPlan.Extra)
			{
				spots.Add(new BookLayout.Food { Wrong = true, Icon = TextsFor(id).Icon });
			}
			l.CardRecipe(markOf.Name, markPlan.In.Count(x => !x), spots, m == null ? null : "Stirring now makes " + (known ? Localized(m.DisplayName) : "a new recipe"));
			return;
		}
		if (potIn.Count == 0)
		{
			if (book != null)
			{
				l.CardEmpty();
			}
			else
			{
				l.CardWords("The pot is empty", "Add ingredients");
			}
			return;
		}
		if (m == null)
		{
			l.CardWords("No meal from this yet", "Add something or take something out");
			return;
		}
		CookingStation ui = pot._mcCookingStation;
		string coal = null;
		bool none = false;
		if (!Gone(ui._coalCost) && ui._coalCost.activeSelf)
		{
			int cost = CookingData.Instance.CombustileAmount, have = CoalHeld();
			none = have < cost;
			var raw = !Gone(ui._cookButtonIcon) ? ui._cookButtonIcon.RawImage : null;
			if (!Gone(raw) && raw.texture != null)
			{
				coalIcon = raw.texture;
				coalUv = raw.uvRect;
			}
			string name = coalIcon != null ? "" : " " + NameOf(CookingData.Instance.CombustibleItemID);
			coal = none ? have == 0 ? "no coal" : "only " + have + " of " + cost + name : "uses " + cost + " of " + have + name;
		}
		l.CardMeal(known ? Localized(m.DisplayName) : "New recipe", known ? m.IconAddress : null, known ? m.StarRating : 0, SpoonIcon, "Stir to cook", coalIcon != null ? "*coal" : null, coal, none);
	}

	// ---- where it hangs: over the middle of the pot, facing the spot you cook from, swaying a little

	private static void CardPlace()
	{
		float s = VRRig.S, high = Plugin.PotCardHigh.Value;
		if (potForm == 0)
		{
			// (the slots are over the pot too: above them)
			high = Mathf.Max(high, Plugin.PotSlotsUp.Value + 0.16f);
		}
		// (over the meal while that floats there)
		high = Mathf.Lerp(high, Mathf.Max(high, Mathf.Clamp(Plugin.PotMealHigh.Value, 0.05f, 0.6f) + mealTall + 0.04f + CardWide * 0.5f), MealShare);
		cardHigh = Mathf.Lerp(cardHigh <= 0f ? high : cardHigh, high, 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime));
		high = cardHigh;
		// with a hand near it, it comes to rest
		bool near = false;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			foreach (Vector3 at in new[] { Tip(h), HandT(h).position })
			{
				Vector3 p = potCard.InverseTransformPoint(at);
				near |= new Vector3(Mathf.Max(0f, Mathf.Abs(p.x) - CardWide * 0.5f), Mathf.Max(0f, Mathf.Abs(p.y) - CardWide * 0.5f), p.z).magnitude < 0.15f;
			}
		}
		cardSway = Mathf.MoveTowards(cardSway, near ? 0f : 1f, Time.unscaledDeltaTime / 0.8f);
		float k = cardSway * cardSway * (3f - 2f * cardSway) * Mathf.Clamp(Plugin.PotCardSway.Value, 0f, 2f), t = Time.unscaledTime * 2f * Mathf.PI;
		Vector3 over = PotCentre + Vector3.up * ((high + 0.01f * k * Mathf.Sin(t / 4.4f)) * s);
		potCard.SetPositionAndRotation(over, Quaternion.LookRotation(potWay, Vector3.up) * Quaternion.Euler(0f, 3f * k * Mathf.Sin(t / 5f + 1f), 0.8f * k * Mathf.Sin(t / 4.7f + 2f)));
		potCard.localScale = Vector3.one * s;
	}

	// a finger through its button, from the side it is on
	private static void CardTick()
	{
		if (cardButton == null || !againShown || !potTurned || Gone(potCard))
		{
			cardLast[0] = cardLast[1] = float.NaN;
			return;
		}
		const float unit = CardWide / BookLayout.CardSize;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			Vector3 p = potCard.InverseTransformPoint(Tip(h));
			float was = cardLast[(int)h];
			cardLast[(int)h] = p.z;
			// (nothing is less or more than "not known")
			bool front = was < 0f && p.z >= 0f, back = was > CardDeep && p.z <= CardDeep;
			if (!front && !back || spoonHand == (int)h || !PotFree(h) || crateHeld[(int)h] != null)
			{
				continue;
			}
			var on = new Vector2((front ? p.x : -p.x) / unit + BookLayout.CardSize * 0.5f, BookLayout.CardSize * 0.5f - p.y / unit);
			if (cardButton.At.Contains(on))
			{
				cardLast[0] = cardLast[1] = float.NaN;
				Controls.Haptic(h, 0.4f, 0.04f);
				AgainDo(h);
				return;
			}
		}
	}
}
