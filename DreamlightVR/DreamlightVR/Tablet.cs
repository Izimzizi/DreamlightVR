using System;
using System.Collections.Generic;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// The tablet from the hip ([UI] Tablet...; docs/TABLET_RESEARCH.md, decided 15 December; step 7 of HUD_TO_VR.md).
//
// Reach to your left hip with the off hand and a light buzz says it is there; grip and the tablet comes out into that
// hand, held at its lower left corner, its face turned to your eyes as you take it, then fixed in the hand (tilt and
// offsets in the settings). Let go and it flies straight back to the hip (it never floats); a game menu open on it
// is closed the game's way first.
// Home: large round buttons for the menus the game opens from its main menu bar (map, quests, duties, collection,
// events, shop, community, settings, through HandleMainMenuRedirection / MainMenuBar.RedirectFromType, the calls of
// the game's own tabs) and from the HUD (wardrobe, furniture, mounts), with the bar's own tab icons; a button the
// game doesn't allow now is grey. The main hand's fingertip presses them (a tick). While it is held, the menus it
// opens (and the pop-ups over them) show on its screen instead of the panel at arm's reach: the same screen, placed
// on the tablet, so the finger touch, the sticks and the buttons work as on the panel; our button pictures in them
// are drawn bigger. The button under the screen closes the menu the game's way and shows home again. Menus opened
// otherwise (stations, shops, conversations) stay on the panel; wardrobe and mounts show the game's camera (theater)
// as before. The grab spot is placed from your head, not the floor ([UI] TabletGrabBelow / Left / Forward, turned the
// way the drawn body faces, else your head), so it is in front of the left hip standing and over the left thigh
// seated (watch30 put it at 45 % of your standing eye height below the head: at the seat when seated). A grip there
// with the hand not free, or a low grip outside it, is logged with the hand's place from the head.
internal static partial class Tablet
{
	private const float Bezel = 60f, Chin = 200f, Width = 1920f, Height = 1080f;

	private enum State { Away, Held, Back }

	private sealed class Item
	{
		public string Name, Tab;
		public Func<bool> Allowed;
		public Action Open;
		public Image Disc, Icon;
		public TextMeshProUGUI Label;
		public RectTransform T;
		public bool On;
	}

	private static State state = State.Away;
	private static Canvas canvas;
	private static RectTransform root, home, homeButton;
	private static readonly List<Item> items = new List<Item>();
	private static float backStart;
	private static Vector3 backFrom;
	private static Quaternion backRot;
	private static bool nearBuzzed, closing, ownClose;
	private static ScreenPlace.Spot lastSpot = ScreenPlace.Spot.Off;
	private static float closeUntil;
	private static IntPtr lastPopped;
	private static float iconsAt;
	private static readonly HashSet<string> tabletMenus = new HashSet<string>
	{
		"MapMenu", "QuestLogMenu", "DreamlightMenu", "NewCollectionMenu", "NewEventsMenu", "PremiumShopMenu", "CommunityCenterMenu",
		"SettingsMenu", "WardrobeMenu", "MountsMenu"
	};
	// never the tablet's, whenever they come up: building needs both hands (its table is moved with the grips, and
	// closing its menu ends it), and closing a conversation or a gift from outside would leave the game in the middle of it
	private static readonly HashSet<string> neverMenus = new HashSet<string> { "CatalogMenu", "DialogueMenu", "GiftMenu" };
	private static float openedAt = -10f;
	private static readonly List<RectTransform> bigGlyphs = new List<RectTransform>();
	private static float glyphsAt;

	public static bool Held => state == State.Held;

	/// <summary>The tablet is in your hand and the game's menu on top is one of its (ScreenPlace: on its screen).</summary>
	public static bool ShowsMenu
	{
		get
		{
			string main = ScreenPlace.MainMenuName;
			if (main.Length == 0 || canvas == null || canvas.WasCollected)
			{
				return false;
			}
			// closing (let go, or home): it stays on the tablet (flying back with it) until the game has closed it
			if (closing)
			{
				return tabletMenus.Contains(main);
			}
			if (state != State.Held)
			{
				return false;
			}
			// a menu that came up just after a tap on the tablet is one of its (the game's own class names learnt)
			if (!tabletMenus.Contains(main) && !neverMenus.Contains(main) && Time.unscaledTime - openedAt < 3f && tabletMenus.Add(main))
			{
				Plugin.L.LogInfo("Tablet: " + main + " opened from the tablet");
			}
			return tabletMenus.Contains(main);
		}
	}

	/// <summary>The screen's pose on the tablet (ScreenPlace places the VR screen there).</summary>
	public static void ScreenPose(out Vector3 pos, out Quaternion rot, out float width)
	{
		float k = root.lossyScale.x;
		rot = root.rotation;
		pos = root.TransformPoint(new Vector3(0f, (Chin - Bezel) * 0.5f, 0f)) - rot * Vector3.forward * (0.002f * VRRig.S);
		width = Width * k;
	}

	public static void Tick()
	{
		try
		{
			Step();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Tablet: " + ex);
			state = State.Away;
			LetGoTouch();
			Show(false);
		}
	}

	private static void Step()
	{
		VRRig rig = VRRig.I;
		bool on = Plugin.Tablet.Value && VRRig.Ready && rig != null && rig.TrackingValid && Game.InWorld && !MenuTheater.Active;
		if (!on)
		{
			if (state == State.Held)
			{
				Plugin.L.LogInfo("Tablet: put away (" + (Plugin.Tablet.Value ? "not in play" : "switched off") + ")");
			}
			state = State.Away;
			LetGoTouch();
			Show(false);
			ShowModel(false);
			Glyphs(false);
			return;
		}
		Close();
		Vector3 hip = Hip(rig, out Quaternion yaw);
		Transform hand = rig.OffHand;
		float reach = Mathf.Max(0.05f, Plugin.TabletGrabSize.Value) * VRRig.S;
		bool near = (hand.position - hip).sqrMagnitude < reach * reach;
		Zone(hip, yaw, reach, near && state == State.Away);
		switch (state)
		{
		case State.Away:
			AtHip(hip, yaw);
			Show(false);
			if (near && Free())
			{
				if (!nearBuzzed)
				{
					nearBuzzed = true;
					Controls.Haptic(Hand.Off, 0.12f, 0.02f);
				}
				if (Controls.Pressed(Hand.Off, Btn.Grip))
				{
					Plugin.L.LogInfo("Tablet: grip in the grab spot, " + FromHead(rig, hand.position, hip, yaw));
					Make();
					lastSpot = ScreenPlace.Spot.Off;
					state = State.Held;
					Controls.Haptic(Hand.Off, 0.35f, 0.04f);
					Plugin.L.LogInfo("Tablet: taken from the hip");
				}
			}
			else
			{
				nearBuzzed = false;
				if (Controls.Pressed(Hand.Off, Btn.Grip))
				{
					// a grip that takes nothing: where the hand was (low grips only, not the backpack's over the shoulder)
					Vector3 d = Quaternion.Inverse(yaw) * (hand.position - rig.Head.position) / VRRig.S;
					if (near || d.y < -0.3f)
					{
						Plugin.L.LogInfo("Tablet: grip with nothing taken (" + (near ? "the hand not free" : "outside the grab spot") + "), " + FromHead(rig, hand.position, hip, yaw));
					}
				}
			}
			break;
		case State.Held:
			Place(rig, hand);
			Show(true);
			ShowModel(true);
			bool menu = ScreenPlace.Current == ScreenPlace.Spot.Tablet;
			// over the VR screen, except when the screen is on it: the screen elsewhere (the flat HUD 1.6 m away, a
			// panel) was drawn over the home page in watch32 (a renderer's sorting order counts before distance, and
			// neither writes depth), which looked like the HUD on the tablet after Home
			int order = menu ? -10 : 210;
			if (canvas.sortingOrder != order)
			{
				canvas.sortingOrder = order;
			}
			if (ScreenPlace.Current != lastSpot)
			{
				lastSpot = ScreenPlace.Current;
				Plugin.L.LogInfo("Tablet: held, the VR screen " + (menu ? "on it (a menu of the tablet: " + ScreenPlace.MainMenuName + ")" : "elsewhere (" + lastSpot + "), the home page shown over it"));
			}
			if (home.gameObject.activeSelf == menu)
			{
				home.gameObject.SetActive(!menu);
			}
			Glyphs(menu);
			if (!menu)
			{
				Home();
			}
			ActionBar(menu);
			HomeButton(menu);
			BodySolid();
			if (!Controls.Held(Hand.Off, Btn.Grip))
			{
				Plugin.L.LogInfo("Tablet: let go, back to the hip" + (ScreenPlace.Current == ScreenPlace.Spot.Tablet ? " (its menu closed)" : ""));
				ReleaseBar();
				down = false;
				if (ScreenPlace.Current == ScreenPlace.Spot.Tablet)
				{
					StartClose();
				}
				state = State.Back;
				backStart = Time.unscaledTime;
				backFrom = root.position;
				backRot = root.rotation;
				Glyphs(false);
			}
			break;
		case State.Back:
			// a short fly back to the hip: into its place there (or shrinking into the grab spot, not shown at the hip)
			float e = Mathf.Clamp01((Time.unscaledTime - backStart) / 0.18f);
			if (Plugin.TabletAtHip.Value)
			{
				HipPose(hip, yaw, out Vector3 hp, out Quaternion hr);
				root.SetPositionAndRotation(Vector3.Lerp(backFrom, hp, e * e), Quaternion.Slerp(backRot, hr, e));
			}
			else
			{
				root.SetPositionAndRotation(Vector3.Lerp(backFrom, hip, e * e), backRot);
				root.localScale = Vector3.one * Scale() * (1f - e * 0.9f);
				ShowModel(false);
			}
			PlaceModel();
			if (e >= 1f)
			{
				state = State.Away;
				Show(false);
			}
			break;
		}
	}

	// the tablet is gone with a finger on it: nothing stays pressed for the game
	private static void LetGoTouch()
	{
		down = above = false;
		ReleaseBar();
	}

	// a hand that holds something (an item from the backpack, the bag, a present, a tool) can't take it
	private static bool Free()
	{
		if (Backpack.OwnsHand(Hand.Off) || Backpack.HandHolds(Hand.Off) || ToolRing.WheelOpen || SettingsMenu.Open || ChestPhone.OwnsHand(Hand.Off))
		{
			return false;
		}
		// (its grip on a tool, alone or as the second hand, or on the reel; without floating tools the tool is in the
		// tools hand all the time, so there only a tool at work counts)
		if (ToolReel.Held || Plugin.FloatTools.Value && HeldItem.HandHoldsTool(Hand.Off))
		{
			return false;
		}
		return !(HeldItem.ToolsLeftNow && HeldItem.ToolAction);
	}

	/// <summary>ChestPhone: the off hand is in the tablet's grab spot at the hip, nearer to it than d (world) is to the
	/// phone.</summary>
	internal static bool SpotNearer(float d)
	{
		VRRig rig = VRRig.I;
		if (!Plugin.Tablet.Value || state != State.Away || rig == null || rig.OffHand == null)
		{
			return false;
		}
		float to = (rig.OffHand.position - Hip(rig, out _)).magnitude;
		return to < Mathf.Max(0.05f, Plugin.TabletGrabSize.Value) * VRRig.S && to < d;
	}

	// the grab spot: from your head, below, left and forward, turned the way the drawn body faces (your head's way
	// without the body)
	private static Vector3 Hip(VRRig rig, out Quaternion yaw)
	{
		Transform head = rig.Head;
		if (!FullBody.Facing(out Vector3 f))
		{
			f = head.forward;
			f.y = 0f;
		}
		yaw = Quaternion.LookRotation(f.sqrMagnitude > 1e-6f ? f : Vector3.forward, Vector3.up);
		float s = VRRig.S;
		return head.position + yaw * new Vector3(-Plugin.TabletGrabLeft.Value, -Plugin.TabletGrabBelow.Value, Plugin.TabletGrabForward.Value) * s;
	}

	private static string FromHead(VRRig rig, Vector3 at, Vector3 spot, Quaternion yaw)
	{
		Vector3 d = Quaternion.Inverse(yaw) * (at - rig.Head.position) / VRRig.S;
		return "the hand " + (-d.y).ToString("F2") + " m below the head, " + (-d.x).ToString("F2") + " m left, " + d.z.ToString("F2") + " m forward; "
			+ ((at - spot).magnitude / VRRig.S).ToString("F2") + " m from the grab spot (its size " + Plugin.TabletGrabSize.Value.ToString("F2") + " m)";
	}

	// [UI] ShowTabletZone: a ring round the grab spot, facing your eyes, gold with your hand in it
	private static Transform zone;
	private static SpriteRenderer zoneR;

	private static void Zone(Vector3 at, Quaternion yaw, float radius, bool inside)
	{
		bool on = Plugin.ShowTabletZone.Value;
		if (!on)
		{
			if (zone != null && !zone.WasCollected && zone.gameObject.activeSelf)
			{
				zone.gameObject.SetActive(false);
			}
			return;
		}
		if (zone == null || zone.WasCollected)
		{
			GameObject g = new GameObject("VR_TabletGrabSpot");
			g.layer = UiPass.Layer;
			KeepOnReset.Keep(g);
			zoneR = g.AddComponent<SpriteRenderer>();
			zoneR.sprite = TouchStop.RingSprite;
			Material m = UiLook.OnTopMaterial(3110, Color.white);
			if (m != null)
			{
				zoneR.sharedMaterial = m;
			}
			zone = g.transform;
		}
		if (!zone.gameObject.activeSelf)
		{
			zone.gameObject.SetActive(true);
		}
		Vector3 look = at - VRRig.I.Head.position;
		zone.SetPositionAndRotation(at, Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : yaw * Vector3.forward, Vector3.up));
		float d = radius * 2f / 1.28f;
		zone.localScale = new Vector3(d, d, 1f);
		zoneR.color = inside ? UiLook.Gold : new Color(1f, 1f, 1f, 0.5f);
	}

	private static float Scale() => Mathf.Clamp(Plugin.TabletWidth.Value, 0.2f, 0.6f) * VRRig.S / (Width + 2f * Bezel);

	// Held by its edge (Tablet.Model.cs): its pose in the hand is fixed, from the hand's grip frame, so it turns only with
	// the hand (watch33 turned it to your eyes every frame). Placed in the frame's pose update (FollowHand, from
	// ScreenPlace), after the hands are read, so it doesn't trail the hand; the VR screen on it takes the same pose.

	/// <summary>ScreenPlace, in the frame's pose update: the held tablet put in the hand where it is now.</summary>
	public static void FollowHand()
	{
		VRRig rig = VRRig.I;
		if (state == State.Held && root != null && !root.WasCollected && rig != null)
		{
			Place(rig, rig.OffHand);
		}
	}

	// [UI] TabletAtHip: the model at the hip while it isn't in your hand
	private static void AtHip(Vector3 hip, Quaternion yaw)
	{
		if (!Plugin.TabletAtHip.Value)
		{
			ShowModel(false);
			return;
		}
		Make();
		float k = Scale();
		root.localScale = new Vector3(k, k, k);
		BuildModel();
		HipPose(hip, yaw, out Vector3 p, out Quaternion r);
		root.SetPositionAndRotation(p, r);
		PlaceModel();
		ShowModel(true);
	}

	private static void Show(bool on)
	{
		if (canvas != null && !canvas.WasCollected && canvas.gameObject.activeSelf != on)
		{
			canvas.gameObject.SetActive(on);
		}
	}

	// ---- the slab and its home ----

	private static void Make()
	{
		if (canvas != null && !canvas.WasCollected)
		{
			return;
		}
		GameObject go = new GameObject("VR_Tablet");
		KeepOnReset.Keep(go);
		go.layer = 5;
		canvas = go.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.WorldSpace;
		// under the VR screen's quad (sorting order 0) while a menu is on it, over it otherwise (Step): a renderer's
		// sorting order counts before its render queue, so at 210 the tablet's dark screen was drawn over the menu on
		// it (watch31: the map black the whole time)
		canvas.sortingOrder = 210;
		root = go.GetComponent<RectTransform>();
		root.sizeDelta = new Vector2(Width + 2f * Bezel, Height + Bezel + Chin);
		VrScreen.Own(canvas);
		CanvasGroup g = go.AddComponent<CanvasGroup>();
		g.interactable = false;
		g.blocksRaycasts = false;
		// a thin gold line round a navy body (the notices' band look)
		// the body is the model (Tablet.Model.cs): the canvas holds the screen and the strip
		Slab("Screen", root, new Vector2(0f, (Chin - Bezel) * 0.5f), new Vector2(Width, Height), UiLook.QuestBackdrop);
		home = Rect("Home", root, new Vector2(0f, (Chin - Bezel) * 0.5f), new Vector2(Width, Height));
		homeButton = Rect("HomeButton", root, new Vector2(0f, -(Height + Bezel + Chin) * 0.5f + Chin * 0.5f), new Vector2(110f, 110f));
		Disc(homeButton, 110f, UiLook.Navy2);
		Disc(homeButton, 70f, UiLook.Frame).gameObject.name = "Mark";
		MakeBar();
		Items();
		Plugin.L.LogInfo("Tablet: made, " + (Plugin.TabletWidth.Value * 100f).ToString("F0") + " cm wide, " + items.Count + " buttons");
	}

	private static Image Slab(string name, RectTransform parent, Vector2 pos, Vector2 size, Color c)
	{
		Image i = Rect(name, parent, pos, size).gameObject.AddComponent<Image>();
		i.sprite = Shapes.RoundRect;
		i.type = Image.Type.Sliced;
		// corners of 44 units (the sprite: 44 px border at 4000 px per unit)
		i.pixelsPerUnitMultiplier = 0.025f;
		i.color = c;
		i.raycastTarget = false;
		return i;
	}

	private static Image Disc(RectTransform parent, float size, Color c)
	{
		Image i = Rect("Disc", parent, Vector2.zero, new Vector2(size, size)).gameObject.AddComponent<Image>();
		i.sprite = Shapes.Circle;
		i.color = c;
		i.raycastTarget = false;
		return i;
	}

	private static RectTransform Rect(string name, RectTransform parent, Vector2 pos, Vector2 size)
	{
		GameObject g = new GameObject(name);
		g.layer = 5;
		RectTransform t = g.AddComponent<RectTransform>();
		t.SetParent(parent, false);
		t.anchorMin = t.anchorMax = t.pivot = new Vector2(0.5f, 0.5f);
		t.anchoredPosition = pos;
		t.sizeDelta = size;
		return t;
	}

	private static HudMenu Hud => Watch.Hud;

	private static MainMenuBar Bar => BaseUiRoot.Instance?.TryCast<UiRoot>()?.MainMenuBar;

	private static void Items()
	{
		items.Clear();
		Add("Map", "Map", () => Bar == null || Bar._mapButton == null || Bar._mapButton.activeSelf, () => Hud?.HandleMainMenuRedirection(RedirectionType.MainMenuGoToMap));
		Add("Quests", "QuestLog", null, () => Hud?.HandleMainMenuRedirection(RedirectionType.MainMenuGoToQuestList));
		Add("Dreamlight", "Dreamlight", null, () => Hud?.HandleMainMenuRedirection(RedirectionType.MainMenuGoToAchievement));
		Add("Collection", "Collection", null, () => Hud?.HandleMainMenuRedirection(RedirectionType.MainMenuGoToCollection));
		Add("Events", "Event", () => MainMenuBar.IsEventsMenuAllowed, () => Hud?.HandleMainMenuRedirection(RedirectionType.MainMenuGoToEvents));
		Add("Shop", "PremiumShop", () => MainMenuBar.IsInGameShopAllowed, () => Hud?.HandleMainMenuRedirection(RedirectionType.MainMenuGoToInGameShop));
		Add("Community", "CommunityCenter", () => MainMenuBar.IsCommunityCenterMenuAllowed, () => Bar?.RedirectFromType(RedirectionType.MenuCommunityCenter, null));
		Add("Wardrobe", null, null, () => Hud?.WardrobeRedirect());
		Add("Furniture", null, null, () => Hud?.CatalogRedirect());
		Add("Mounts", null, null, () => Hud?.MountsRedirect());
		Add("Settings", "Setting", null, () => Bar?.RedirectFromType(RedirectionType.MenuSettings, null));
		const int cols = 4;
		for (int i = 0; i < items.Count; i++)
		{
			int r = i / cols, c = i % cols;
			int inRow = Mathf.Min(cols, items.Count - r * cols);
			Item it = items[i];
			it.T = Rect(it.Name, home, new Vector2((c - (inRow - 1) * 0.5f) * 420f, 340f - r * 340f), new Vector2(300f, 300f));
			it.Disc = Disc(it.T, 220f, UiLook.Navy2);
			it.Disc.rectTransform.anchoredPosition = new Vector2(0f, 30f);
			Image ring = Disc(it.T, 236f, UiLook.GoldLine);
			ring.rectTransform.anchoredPosition = new Vector2(0f, 30f);
			ring.transform.SetAsFirstSibling();
			it.Icon = Rect("Icon", it.T, new Vector2(0f, 30f), new Vector2(150f, 150f)).gameObject.AddComponent<Image>();
			it.Icon.preserveAspect = true;
			it.Icon.raycastTarget = false;
			it.Label = Rect("Label", it.T, new Vector2(0f, -120f), new Vector2(400f, 60f)).gameObject.AddComponent<TextMeshProUGUI>();
			it.Label.alignment = TextAlignmentOptions.Center;
			it.Label.fontSize = 44f;
			it.Label.fontStyle = FontStyles.Bold;
			it.Label.color = UiLook.Ink;
			it.Label.text = it.Name;
			it.Label.raycastTarget = false;
		}
		iconsAt = 0f;
	}

	private static void Add(string name, string tab, Func<bool> allowed, Action open)
	{
		items.Add(new Item { Name = name, Tab = tab, Allowed = allowed, Open = open });
	}

	// the main menu bar's own tab icons and names (once they are there), the HUD's for the rest; grey when not allowed
	private static void Home()
	{
		if (Time.unscaledTime < iconsAt)
		{
			return;
		}
		iconsAt = Time.unscaledTime + 1f;
		MainMenuBar bar = Bar;
		Transform tabs = bar != null && bar._tabsHolder != null ? bar._tabsHolder : null;
		foreach (Item it in items)
		{
			bool allowed = true;
			try
			{
				allowed = it.Allowed == null || it.Allowed();
			}
			catch
			{
			}
			it.On = allowed;
			it.Disc.color = allowed ? UiLook.Navy2 : UiLook.Faded(UiLook.Navy2, 0.45f);
			it.Label.color = allowed ? UiLook.Ink : UiLook.Faded(UiLook.SoftInk, 0.6f);
			it.Icon.color = allowed ? Color.white : new Color(1f, 1f, 1f, 0.35f);
			if (it.Icon.sprite == null)
			{
				Sprite s = null;
				string label = null;
				if (tabs != null && it.Tab != null)
				{
					Transform t = tabs.Find(it.Tab);
					if (t != null)
					{
						s = TabIcon(t);
						foreach (TMP_Text x in t.GetComponentsInChildren<TMP_Text>(true))
						{
							if (x != null && !string.IsNullOrWhiteSpace(x.text))
							{
								label = x.text.Trim();
								break;
							}
						}
					}
				}
				if (s == null)
				{
					s = NamedIcon(it.Name);
				}
				if (s != null)
				{
					it.Icon.sprite = s;
					Plugin.L.LogInfo("Tablet: " + it.Name + " button: the game's icon " + s.name + (label != null ? ", name \"" + label + "\"" : ""));
				}
				if (label != null)
				{
					it.Label.text = label;
				}
				if (it.Label.font == null || it.Label.font.name.Contains("Liberation"))
				{
					TMP_Text any = tabs != null ? tabs.GetComponentInChildren<TMP_Text>(true) : null;
					if (any != null && any.font != null)
					{
						it.Label.font = any.font;
					}
				}
			}
		}
	}

	// the tab's icon: an image named like an icon, else the smallest one with a sprite
	private static Sprite TabIcon(Transform tab)
	{
		Sprite best = null;
		float bestArea = float.MaxValue;
		foreach (Image i in tab.GetComponentsInChildren<Image>(true))
		{
			if (i == null || i.sprite == null)
			{
				continue;
			}
			string n = i.sprite.name.ToLowerInvariant();
			if (n.StartsWith("icon") || n.Contains("_icon"))
			{
				return i.sprite;
			}
			float a = i.rectTransform.rect.width * i.rectTransform.rect.height;
			if (!n.StartsWith("btn") && !n.StartsWith("bg") && a > 1f && a < bestArea)
			{
				best = i.sprite;
				bestArea = a;
			}
		}
		return best;
	}

	private static readonly Dictionary<string, string[]> iconWords = new Dictionary<string, string[]>
	{
		["Wardrobe"] = new[] { "wardrobe" },
		["Furniture"] = new[] { "furniture", "catalog" },
		["Mounts"] = new[] { "mount" }
	};

	// for the HUD's menus: a loaded sprite named icon..word (the first found)
	private static Sprite NamedIcon(string name)
	{
		if (!iconWords.TryGetValue(name, out string[] words))
		{
			return null;
		}
		foreach (Sprite s in Resources.FindObjectsOfTypeAll<Sprite>())
		{
			string n = s != null ? s.name.ToLowerInvariant() : null;
			if (n == null || !n.Contains("icon"))
			{
				continue;
			}
			foreach (string w in words)
			{
				if (n.Contains(w))
				{
					return s;
				}
			}
		}
		return null;
	}

	// ---- the finger on the home screen and the home button ----

	// The same touch as the menus (TouchStop, FingerTouch): the slab is solid for the drawn finger, a ring shows where
	// it will land, meeting the surface from in front presses (a tick, a flash), and letting go there is the click (a
	// second tick); sliding 1.5 cm off it, or going 6 cm deep, is none.
	private static bool above, down;
	private static Item downOn;
	private static bool downHome;
	private static BarButton downBar;
	private static Vector3 downAt;

	private static Item ItemAt(Vector2 local)
	{
		foreach (Item it in items)
		{
			if (it.T != null && (local - (it.T.anchoredPosition + home.anchoredPosition)).magnitude < 140f)
			{
				return it;
			}
		}
		return null;
	}

	private static void HomeTap(Item it)
	{
		if (!it.On)
		{
			Controls.Haptic(Hand.Main, 0.05f, 0.01f);
			Plugin.L.LogInfo("Tablet: " + it.Name + " isn't available now");
			return;
		}
		// (the game opens the wardrobe, building and the mounts from here without asking whether something else is up:
		// a conversation, a shop or a station would be closed under it)
		if (ScreenPlace.MainMenuName.Length > 0 || ScreenPlace.TopMenuRef != null || Game.CutsceneOn || Backpack.PotActive)
		{
			Controls.Haptic(Hand.Main, 0.05f, 0.01f);
			Plugin.L.LogInfo("Tablet: " + it.Name + " not opened: " + (ScreenPlace.MainMenuName.Length > 0 ? ScreenPlace.MainMenuName : "something else") + " is up");
			return;
		}
		TouchStop.Fired(Hand.Main);
		openedAt = Time.unscaledTime;
		try
		{
			it.Open();
			Plugin.L.LogInfo("Tablet: " + it.Name + " pressed, opening");
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Tablet: " + it.Name + " didn't open: " + ex.Message);
		}
	}

	// each frame while held: the main hand's finger on the slab (the home buttons, or the home button under a menu;
	// the menu itself is the VR screen's, FingerTouch)
	private static void HomeButton(bool menu)
	{
		float s = VRRig.S;
		bool ready = TouchStop.Tip(Hand.Main, out Vector3 tip);
		Vector3 local = root.InverseTransformPoint(tip);
		Vector3 normal = -root.forward;
		float front = Vector3.Dot(tip - root.position, normal) / s;
		Vector2 half = root.sizeDelta * 0.5f;
		bool inside = ready && Mathf.Abs(local.x) < half.x && Mathf.Abs(local.y) < half.y;
		// the home button under a menu; the whole slab otherwise
		Vector2 hb = homeButton.anchoredPosition;
		bool onHomeButton = inside && (new Vector2(local.x, local.y) - hb).magnitude < 80f;
		BarButton onBar = menu && inside && !onHomeButton ? BarAt(new Vector2(local.x, local.y)) : null;
		bool mine = menu ? onHomeButton || onBar != null : inside;
		if (ready)
		{
			TouchStop.Near(Hand.Main, Mathf.Max(0f, Mathf.Max((Mathf.Abs(local.x) - half.x) * root.lossyScale.x, (Mathf.Abs(local.y) - half.y) * root.lossyScale.y)) / s, front);
		}
		Vector3 surface = tip - normal * front * s;
		if (!down)
		{
			if (!mine || front > 0.12f)
			{
				above = false;
				return;
			}
			if (front > 0f)
			{
				above = true;
				if (front < 0.02f)
				{
					TouchStop.Ring(Hand.Main, surface, normal, front);
				}
				return;
			}
			if (!above || front < -0.03f)
			{
				return;
			}
			down = true;
			downAt = surface;
			downHome = menu;
			downBar = onBar;
			downOn = menu ? null : ItemAt(new Vector2(local.x, local.y));
			TouchStop.Contact(Hand.Main, surface, normal);
			Plugin.L.LogInfo("Tablet: contact on " + (onBar != null ? "the bar's " + onBar.Name : menu ? "the home button" : downOn != null ? downOn.Name : "the home screen") + "; " + TouchStop.Where(Hand.Main, FingerPoint.Of(Hand.Main)));
			if (onBar != null)
			{
				BarPress(onBar);
			}
			return;
		}
		float slid = (surface - downAt).magnitude / s;
		if (!ready || front < -TouchStop.MaxDepth || slid > 0.015f || downHome != menu)
		{
			down = above = false;
			ReleaseBar();
			Plugin.L.LogInfo("Tablet: touch cancelled (" + (!ready ? "the hand lost" : front < -TouchStop.MaxDepth ? "too deep" : slid > 0.015f ? "slid off" : "the screen changed") + ")");
			return;
		}
		if (front < 0f)
		{
			TouchStop.Want(Hand.Main, normal * (-front) * s);
		}
		if (front >= 0.004f)
		{
			down = false;
			above = true;
			if (downBar != null)
			{
				TouchStop.Fired(Hand.Main);
				BarLift(downBar);
			}
			else if (downHome)
			{
				TouchStop.Fired(Hand.Main);
				Plugin.L.LogInfo("Tablet: home pressed, closing " + ScreenPlace.MainMenuName);
				StartClose();
			}
			else if (downOn != null)
			{
				HomeTap(downOn);
			}
		}
	}

	// ---- closing the game's menu: its own pop, until play shows again (the wardrobe and the mounts: their own Close,
	// which saves the outfit and asks what it has to ask; a pop alone kept the outfit unsaved until the next area) ----

	private static void StartClose()
	{
		closing = true;
		ownClose = false;
		closeUntil = Time.unscaledTime + 3f;
		lastPopped = IntPtr.Zero;
	}

	private static void Close()
	{
		if (!closing)
		{
			return;
		}
		Menu top = ScreenPlace.TopMenuRef;
		if (top == null || top.WasCollected || Time.unscaledTime > closeUntil)
		{
			closing = false;
			return;
		}
		// an alert of the game (yes / no) is answered, not closed; nor is a menu closed that isn't the tablet's
		if (ScreenPlace.PopupOnTop ? ownClose || top.TryCast<GenericAlert>() != null : !tabletMenus.Contains(ScreenPlace.MainMenuName))
		{
			closing = false;
			return;
		}
		if (top.Pointer == lastPopped)
		{
			return;
		}
		lastPopped = top.Pointer;
		try
		{
			MainMenuBar bar = Bar;
			string name = top.GetIl2CppType().Name;
			WardrobeMenu wardrobe = top.TryCast<WardrobeMenu>();
			MountsMenu mounts = top.TryCast<MountsMenu>();
			ownClose = wardrobe != null || mounts != null;
			if (ownClose)
			{
				// (it saves and fades first)
				closeUntil = Time.unscaledTime + 8f;
				if (wardrobe != null)
				{
					wardrobe.OnCloseClicked();
				}
				else
				{
					mounts.OnClose();
				}
				Plugin.L.LogInfo("Tablet: closed " + name + " (its own Close)");
			}
			else if (bar != null && bar.isActiveAndEnabled && name == ScreenPlace.MainMenuName)
			{
				bar.OnClickExit();
				Plugin.L.LogInfo("Tablet: closed " + name + " (the menu bar's exit)");
			}
			else
			{
				top.PopSelf();
				Plugin.L.LogInfo("Tablet: closed " + name + " (its own pop)");
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Tablet: closing: " + ex.Message);
			closing = false;
		}
	}

	// ---- our button pictures bigger on the tablet ----

	private static void Glyphs(bool on)
	{
		float scale = Mathf.Clamp(Plugin.TabletButtonPictures.Value, 1f, 3f);
		if (!on)
		{
			foreach (RectTransform t in bigGlyphs)
			{
				if (t != null && !t.WasCollected)
				{
					t.localScale = Vector3.one;
				}
			}
			bigGlyphs.Clear();
			return;
		}
		if (Time.unscaledTime < glyphsAt)
		{
			return;
		}
		glyphsAt = Time.unscaledTime + 0.5f;
		Menu top = ScreenPlace.TopMenuRef;
		if (top == null || top.WasCollected)
		{
			return;
		}
		foreach (RectTransform t in top.GetComponentsInChildren<RectTransform>(false))
		{
			if (t != null && t.name == "VR_Glyph" && t.localScale.x < scale - 0.01f)
			{
				t.localScale = new Vector3(scale, scale, 1f);
				bigGlyphs.Add(t);
			}
		}
	}
}
