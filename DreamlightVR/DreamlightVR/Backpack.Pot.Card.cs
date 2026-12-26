using System.Collections.Generic;
using System.Linq;
using Definitions.Activities;
using Definitions.Items;
using Mdl.Ui;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands: the card by the pot, a small thing of paper like the cook book's pages (BookLayout.cs,
// BookPress.cs). It tells only of the pot: what is still to go in, what stirring makes, the coal, the meal that came out.
// Its one button, "Cook again", is there after a meal while you have everything for another (Backpack.Pot.Fill.cs).
internal static partial class Backpack
{
	// real metres
	private const float CardWide = 0.17f, CardDeep = 0.008f;

	private static RenderTexture cardPaper;
	private static GameObject cardLight;
	private static readonly List<Object> cardMine = new List<Object>();
	private static string cardPrint;
	private static bool cardWaits, cardLit;
	private static float cardLitAt;
	private static Material cardGlow;
	private static BookLayout.Touch cardButton;
	private static readonly bool[] cardArmed = new bool[2];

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
		cardLight = null;
		cardPrint = null;
		cardButton = null;
		cardWaits = false;
		cardArmed[0] = cardArmed[1] = false;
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
		var face = new BookShape.Shape();
		BookShape.Plaque(CardWide, CardWide, CardDeep, 0.009f, body, face);
		foreach (Transform old in new[] { potCard.Find("Body"), potCard.Find("Front"), potCard.Find("Light") })
		{
			Destroy(old);
		}
		CardPiece("Body", body, navy);
		CardPiece("Front", face, front);
		cardLight = CardPiece("Light", face, cardGlow);
		cardLight.transform.localPosition = new Vector3(0f, 0f, -0.0006f);
		cardLight.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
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
			l.CardDone(againName, againIcon, mealWait > 0f || !Gone(meal), againShown);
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

	// a finger on its button
	private static void CardTick()
	{
		if (cardButton == null || !againShown || Gone(potCard))
		{
			cardArmed[0] = cardArmed[1] = false;
			return;
		}
		const float unit = CardWide / BookLayout.CardSize;
		Rect at = cardButton.At;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			Vector3 p = potCard.InverseTransformPoint(Tip(h));
			var on = new Vector2(p.x / unit + BookLayout.CardSize * 0.5f, BookLayout.CardSize * 0.5f - p.y / unit);
			// (from the front, through its face)
			bool over = at.Contains(on), touch = over && p.z > -0.004f && p.z < 0.03f;
			if (touch && cardArmed[(int)h] && spoonHand != (int)h && PotFree(h) && crateHeld[(int)h] == null)
			{
				cardArmed[(int)h] = false;
				Controls.Haptic(h, 0.4f, 0.04f);
				AgainDo(h);
				return;
			}
			cardArmed[(int)h] = !touch && (cardArmed[(int)h] || p.z < -0.004f);
		}
	}
}
