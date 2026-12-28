using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// The VR UI's one look, shared by every hand-held and floating UI (the backpack, the tool wheel, the watch and the
// ones after them): the colours, the card (band or picture window, navy face, lavender-white frame) and its parts, the
// texts, and the look settings every UI follows. The colours are the game's own flat UI's (docs/DESIGN_LANGUAGE.md,
// each read from the game's sprites and prefabs). The settings keep the backpack's keys (where they were made) so
// choices carry over: [UI] BackpackCardStyle, BackpackCardOpacity, BackpackItemCard, BackpackHoverMotion,
// BackpackMarkerPlace, BackpackSlotLook2 and the BackpackCloud* sliders.
internal static class UiLook
{
	// ---- the colours: the game's flat UI palette (docs/DESIGN_LANGUAGE.md, its source after each) ----

	// light surfaces, frames and the main text (progressbar_bg, btn_common_text_104; HUD texts)
	public static readonly Color Frame = Hex(0xE8EAFA);
	// panels and dark buttons (btn_common_dark_104)
	public static readonly Color Face = Hex(0x2A344F);
	// the second navy (headers; dark text on gold)
	public static readonly Color Navy2 = Hex(0x3B486D);
	// dark text on light or gold surfaces (the quest label's text)
	public static readonly Color BandInk = Hex(0x2A354F);
	public static readonly Color DescInk = Hex(0xE8EAFA);
	// the tooltip's light blue (bg_tooltip)
	public static readonly Color ArtWindow = Hex(0x97B4FF);
	public static readonly Color Ink = Hex(0xF2F3FF);
	// secondary text on navy
	public static readonly Color SoftInk = Hex(0xA2B3F3);
	// selected: the gold gradient's top and bottom (btn_common_text_104_select); the gold line (deco_line)
	public static readonly Color Gold = Hex(0xF8C060);
	public static readonly Color GoldLight = Hex(0xFFE199);
	public static readonly Color GoldLine = Hex(0xFFE799);
	// the notice band (bg_popup_384)
	public static readonly Color NoticeBand = new Color(0x4C / 255f, 0x5B / 255f, 0x9A / 255f, 0.9f);
	// signal colours: energy (img_hud_stamina_full), well-fed (progressbar_energie_bonus), friendship
	// (img_hud_best_friendship), a new notification (icon_notification)
	public static readonly Color EnergyInk = Hex(0x36C7FE);
	public static readonly Color EnergyBonus = Hex(0xFAFD1A);
	public static readonly Color Friendship = Hex(0xFFC560);
	public static readonly Color Notify = Hex(0xFE7544);
	// coins and stars (deco gold, icon_star_76)
	public static readonly Color CoinInk = Hex(0xFFE799);
	public static readonly Color StarInk = Hex(0xE8C878);
	// the quest mark (the HUD quest tracker's portrait gold) and the gift mark (icon_bg_gift_small)
	public static readonly Color QuestMark = Hex(0xFFE29B);
	public static readonly Color GiftMark = Hex(0x7088D8);
	// the HUD quest tracker's backdrop tint (on its soft-edged bg_hud_quest)
	public static readonly Color QuestBackdrop = new Color(0.011764706f, 0.019607844f, 0.14509805f, 1f);
	public static readonly Color NumberBack = new Color(0x2A / 255f, 0x34 / 255f, 0x4F / 255f, 0.9f);

	public static Color Hex(int rgb) => new Color((rgb >> 16 & 0xFF) / 255f, (rgb >> 8 & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);

	// ---- the look settings ----

	/// <summary>Collectible (a band with the kind) or Art (a picture window).</summary>
	public static string CardStyle => Plugin.BackpackCardStyle.Value;

	/// <summary>How solid cards are (their texts and pictures stay solid).</summary>
	public static float CardOpacity => Mathf.Clamp01(Plugin.BackpackCardOpacity.Value);

	/// <summary>Where an item's card shows: AboveItem, Watch (over the watch's face) or Off.</summary>
	public static string ItemCard => Plugin.BackpackItemCard.Value;

	// ---- the card ----

	// card sizes (card space, metres before the card's scale)
	public const float CardWidth = 0.1f, CardAspect = 1.4f, CardPad = 0.007f, CardBand = 0.013f, CardFrame = 0.003f, CardArt = 0.055f;

	public static Color Faded(Color c, float a) => new Color(c.r, c.g, c.b, c.a * a);

	private static Shader uiShader;
	private static Material discMat;

	/// <summary>How often the kept disc material was made (more than once: the game had destroyed it).</summary>
	public static int DiscsMade { get; private set; }

	/// <summary>The white disc every slot, dot and button is a copy of.</summary>
	public static Material Disc
	{
		get
		{
			if (discMat == null || discMat.WasCollected)
			{
				if (DiscsMade++ > 0)
				{
					Plugin.L.LogInfo("UI: the kept disc material was gone, made again (" + DiscsMade + ")");
				}
				discMat = Util.Keep(new Material(Canvas.GetDefaultCanvasMaterial()) { mainTexture = Shapes.Circle.texture });
			}
			return discMat;
		}
	}

	private static TMP_FontAsset font;

	/// <summary>A UI/Default material drawn over everything (no depth test) at that queue, for one object (Made.cs).</summary>
	public static Material OnTopMaterial(int queue, Color color)
	{
		if (uiShader == null)
		{
			uiShader = Shader.Find("UI/Default");
		}
		if (uiShader == null)
		{
			return null;
		}
		Material m = Made.Add(new Material(uiShader) { renderQueue = queue, color = color });
		m.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
		return m;
	}

	/// <summary>A text drawn over everything (TextMeshPro reads unity_GUIZTestMode).</summary>
	public static void OnTop(TextMeshPro t, int queue)
	{
		Material tm = Made.Of(t);
		tm.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
		tm.renderQueue = queue;
	}

	/// <summary>A text in the game's own font, on the VR UI's layer, centred in that box.</summary>
	public static TextMeshPro Text(Transform parent, string s, float fontSize, Vector2 box, Vector3 at)
	{
		GameObject g = new GameObject("Text");
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = at;
		TextMeshPro t = g.AddComponent<TextMeshPro>();
		t.rectTransform.sizeDelta = box;
		t.text = s;
		t.fontSize = fontSize;
		t.alignment = TextAlignmentOptions.Center;
		t.color = Color.white;
		t.enableWordWrapping = false;
		t.overflowMode = TextOverflowModes.Overflow;
		TMP_FontAsset f = Font();
		if (f != null)
		{
			t.font = f;
		}
		return t;
	}

	/// <summary>A text in the game's own font (a new text has none).</summary>
	public static void UseGameFont(TMP_Text t)
	{
		TMP_FontAsset f = Font();
		if (f != null)
		{
			t.font = f;
		}
	}

	private static readonly Dictionary<string, Sprite> gameSprites = new Dictionary<string, Sprite>();

	/// <summary>One of the game's UI sprites by name, from what is loaded (the HUD loads its own); null if it isn't.
	/// Looked up again when not found before or gone.</summary>
	public static Sprite GameSprite(string name)
	{
		if (gameSprites.TryGetValue(name, out Sprite s) && s != null && !s.WasCollected)
		{
			return s;
		}
		s = null;
		try
		{
			foreach (Sprite x in Resources.FindObjectsOfTypeAll<Sprite>())
			{
				if (x != null && x.name == name)
				{
					s = x;
					break;
				}
			}
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("UI: the game's sprite " + name + ": " + ex.Message);
		}
		gameSprites[name] = s;
		Plugin.L.LogInfo("UI: the game's sprite " + name + (s != null ? " (border " + s.border + ")" : ": not loaded"));
		return s;
	}

	// the game's own font (a new text has none)
	private static TMP_FontAsset Font()
	{
		if (font != null && !font.WasCollected)
		{
			return font;
		}
		foreach (TMP_Text t in Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
		{
			if (t != null && t.font != null)
			{
				font = t.font;
				break;
			}
		}
		return font;
	}

	/// <summary>One rounded part of a card, of that size and colour, its middle at "at" (sliced: the corners keep
	/// their shape at any size).</summary>
	public static void CardPart(Transform parent, string name, Vector2 size, Vector3 at, Color color, int queue)
	{
		GameObject g = new GameObject(name);
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = at;
		SpriteRenderer r = g.AddComponent<SpriteRenderer>();
		r.sprite = Shapes.RoundRect;
		r.drawMode = SpriteDrawMode.Sliced;
		r.size = size;
		Material m = OnTopMaterial(queue, Color.white);
		if (m != null)
		{
			r.sharedMaterial = m;
		}
		r.color = color;
	}

	/// <summary>A wrapped text block of the card's inner width, its top at y; the new y under it.</summary>
	public static float Block(Transform body, string s, float size, Color color, bool bold, float width, float y)
	{
		TextMeshPro t = Text(body, s, size, new Vector2(width, 0.01f), Vector3.zero);
		t.enableWordWrapping = true;
		t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
		t.color = color;
		float h = t.GetPreferredValues(s, width, 0f).y;
		t.rectTransform.sizeDelta = new Vector2(width, h);
		t.transform.localPosition = new Vector3(0f, y - h * 0.5f, 0f);
		OnTop(t, 4403);
		return y - h;
	}

	/// <summary>The card's thin line under its title, at y; the new y.</summary>
	public static float Line(Transform body, float y)
	{
		y -= 0.004f;
		CardPart(body, "Line", new Vector2(0.05f, 0.0007f), new Vector3(0f, y, 0f), GoldLine, 4403);
		return y - 0.005f;
	}

	/// <summary>The card's top in the Collectible look: the band with its kind; the face's top (card space).</summary>
	public static float Band(Transform body, string kind)
	{
		TextMeshPro band = Text(body, kind, 0.045f, new Vector2(CardWidth, CardBand), new Vector3(0f, -CardBand * 0.5f, 0f));
		band.fontStyle = FontStyles.Bold;
		band.characterSpacing = 8f;
		band.color = BandInk;
		OnTop(band, 4403);
		return -CardBand;
	}

	/// <summary>The card's top in the Art look: a window (its picture is the caller's, at its middle); the face's top.</summary>
	public static float Window(Transform body, out Vector3 middle)
	{
		middle = new Vector3(0f, -CardArt * 0.5f, 0f);
		CardPart(body, "Window", new Vector2(CardWidth, CardArt), middle + new Vector3(0f, 0f, 0.001f), Faded(ArtWindow, CardOpacity), 4401);
		return -CardArt - 0.003f;
	}

	/// <summary>The card's face from faceTop down to its content's end y (at least a card's height) and the frame
	/// around all of it; the body lifted so the card's bottom is at its parent's origin. Returns the height.</summary>
	public static float Finish(Transform body, float faceTop, float y)
	{
		y -= CardPad;
		y = Mathf.Min(y, -CardWidth * CardAspect);
		float height = -y;
		float op = CardOpacity;
		CardPart(body, "Face", new Vector2(CardWidth, faceTop - y), new Vector3(0f, (faceTop + y) * 0.5f, 0.001f), Faded(Face, op), 4401);
		CardPart(body, "Frame", new Vector2(CardWidth + 2f * CardFrame, height + 2f * CardFrame), new Vector3(0f, -height * 0.5f, 0.002f), Faded(Frame, op), 4400);
		body.localPosition = new Vector3(0f, height + CardFrame, 0f);
		return height;
	}

	/// <summary>A card's turn at p: facing you, sideways too, tipped towards your eyes by at most maxTilt degrees.</summary>
	public static Quaternion FacingYou(Vector3 p, Vector3 head, Vector3 headForward, float maxTilt)
	{
		Vector3 flat = Vector3.ProjectOnPlane(p - head, Vector3.up);
		Quaternion yaw = Quaternion.LookRotation(flat.sqrMagnitude > 1e-6f ? flat : headForward, Vector3.up);
		float pitch = Mathf.Clamp(Mathf.Atan2(head.y - p.y, Mathf.Max(1e-4f, flat.magnitude)) * Mathf.Rad2Deg, -maxTilt, maxTilt);
		return yaw * Quaternion.Euler(pitch, 0f, 0f);
	}
}
