using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// Record only, with [Diagnostics] Recorders, for the tablet (docs/TABLET_RESEARCH.md): what the game's menus are made of, written to
// BepInEx/dreamlightvr_tablet_record.txt; nothing is changed or activated. Once per menu class per session, a second
// after it is on top of the menu or pop-up stack (its opening animation done): its texts' sizes on the UI texture
// (smallest five, median, and the degrees they would cover on tablets of three sizes at 40 cm), its smallest
// buttons, its scroll views and the parts of it that read phone touches. At HUD start and when the main menu bar
// first appears: the phone layout objects in the PC build (path, active, children, sprites, texts), and whether the
// main menu bar is there for HandleMainMenuRedirection (UiRoot.MainMenuBar).
internal static class TabletRecord
{
	private static readonly string FilePath = Path.Combine(BepInEx.Paths.BepInExRootPath, "dreamlightvr_tablet_record.txt");

	// components that read Input.touchCount / GetTouch on the phone platform (the game's ISIL)
	private static readonly HashSet<string> TouchReaders = new HashSet<string>
	{
		"AncientMachineMenu", "BackpackActionList", "BackpackSlotInventoryItem", "BaseSelectionPopup", "BuffTip", "CatalogMenu",
		"CollectionItem", "CompanionPlayground", "CookingIngredientItem", "CookingMenu", "GuardianTrialsPage", "Highlightable",
		"HudMenu", "InventoryDragAndDrop", "ItemAmountSelector", "ItemSelector", "MobileHoldCommand", "MountsMenu",
		"MountsMenuContentCustomization", "OptionSelector", "RadialMenu", "RecipeContent", "ServiceStatus", "SkinPopup",
		"StallSellInventory", "StoreMenu", "TapWithToggle", "WardrobeAppearanceContent", "WardrobeItemsContent", "WardrobeMenu",
		"MapMenu"
	};

	// tablets (width x height, metres) held at 40 cm
	private static readonly (float W, float H)[] Tablets = { (0.25f, 0.16f), (0.30f, 0.19f), (0.35f, 0.22f) };

	private static readonly HashSet<string> done = new HashSet<string>();
	private static bool started, hudDone, barDone;
	private static Menu pending;
	private static string pendingName;
	private static float pendingAt;

	/// <summary>ScreenPlace.ReadTop: a new menu on top.</summary>
	public static void Top(Menu top, string name)
	{
		if (top == null || !Plugin.Recorders.Value || done.Contains(name))
		{
			pending = null;
			return;
		}
		pending = top;
		pendingName = name;
		pendingAt = Time.unscaledTime + 1f;
	}

	public static void Tick()
	{
		if (!Plugin.Recorders.Value)
		{
			return;
		}
		try
		{
			HudMenu hud = Watch.Hud;
			if (!hudDone && hud != null)
			{
				hudDone = true;
				Write(Phone("HUD start", hud) + Opening("HUD start"));
			}
			if (!barDone && hudDone)
			{
				UiRoot root = BaseUiRoot.Instance?.TryCast<UiRoot>();
				MainMenuBar bar = root?.MainMenuBar;
				if (bar != null && bar.isActiveAndEnabled)
				{
					barDone = true;
					Write(Phone("main menu bar shown", null) + Opening("main menu bar shown"));
				}
			}
			if (pending != null && Time.unscaledTime >= pendingAt)
			{
				Menu m = pending;
				pending = null;
				if (!m.WasCollected && m.isActiveAndEnabled && done.Add(pendingName))
				{
					Write(MenuRecord(m, pendingName));
				}
			}
		}
		catch (Exception ex)
		{
			pending = null;
			Plugin.L.LogInfo("Tablet record: " + ex.Message);
		}
	}

	private static void Write(string text)
	{
		if (!started)
		{
			started = true;
			File.WriteAllText(FilePath, "DreamlightVR tablet record " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\n");
			Plugin.L.LogInfo("Tablet record: menus' text and button sizes and the phone layouts go to " + FilePath);
		}
		File.AppendAllText(FilePath, "\n" + text);
	}

	// pixels on the UI texture per unit of t (its root canvas's scale counted)
	private static float PxPerUnit(Transform t, out Canvas root)
	{
		Canvas c = t.GetComponentInParent<Canvas>();
		root = c != null ? c.rootCanvas : null;
		if (root == null)
		{
			return 1f;
		}
		float rs = Mathf.Abs(root.transform.lossyScale.y);
		return Mathf.Abs(t.lossyScale.y) / Mathf.Max(1e-6f, rs) * root.scaleFactor;
	}

	private static string PathOf(Transform t, Transform upTo)
	{
		var parts = new List<string>();
		for (Transform p = t; p != null; p = p.parent)
		{
			parts.Add(p.name);
			if (upTo != null && p.Pointer == upTo.Pointer)
			{
				break;
			}
		}
		parts.Reverse();
		return string.Join("/", parts);
	}

	private static string Clip(string s, int n)
	{
		s = (s ?? "").Replace("\n", " ").Replace("\r", " ");
		return s.Length > n ? s.Substring(0, n) : s;
	}

	private static string MenuRecord(Menu m, string name)
	{
		var sb = new StringBuilder();
		int sh = Mathf.Max(1, Screen.height);
		sb.AppendLine("== menu " + name + " (" + PathOf(m.transform, null) + ")");
		RectTransform rt = m.GetComponent<RectTransform>();
		PxPerUnit(m.transform, out Canvas root);
		CanvasScaler cs = root != null ? root.GetComponent<CanvasScaler>() : null;
		sb.AppendLine("  root rect " + (rt != null ? rt.rect.size.ToString("F0") : "none") + ", canvas " + (root != null ? root.name + " scale " + root.scaleFactor.ToString("F3") : "none")
			+ ", scaler " + (cs != null ? cs.uiScaleMode + " ref " + cs.referenceResolution.ToString("F0") + " match " + cs.matchWidthOrHeight.ToString("F2") : "none")
			+ ", screen " + Screen.width + "x" + Screen.height + ", UI texture " + VrScreen.Width + "x" + VrScreen.Height);

		// texts: glyph height = the font size on the texture
		var texts = new List<(float Px, string Text, string Path)>();
		foreach (TMP_Text t in m.GetComponentsInChildren<TMP_Text>(false))
		{
			if (t == null || !t.isActiveAndEnabled || string.IsNullOrWhiteSpace(t.text) || t.color.a < 0.05f)
			{
				continue;
			}
			texts.Add((t.fontSize * PxPerUnit(t.transform, out _), Clip(t.text, 30), PathOf(t.transform, m.transform)));
		}
		texts.Sort((a, b) => a.Px.CompareTo(b.Px));
		if (texts.Count == 0)
		{
			sb.AppendLine("  texts: none active");
		}
		else
		{
			float median = texts[texts.Count / 2].Px;
			sb.AppendLine("  texts: " + texts.Count + " active, font size on the texture (px, % of screen height): median " + median.ToString("F1") + " (" + (median / sh * 100f).ToString("F2") + " %)");
			foreach (var x in texts.Take(5))
			{
				sb.AppendLine("    " + x.Px.ToString("F1") + " px (" + (x.Px / sh * 100f).ToString("F2") + " %) \"" + x.Text + "\" " + x.Path);
			}
			float small = texts[0].Px / sh, mid = median / sh;
			foreach (var tab in Tablets)
			{
				// the texture over the tablet's height (width cut by the aspect when the texture is wider)
				float aspect = (float)Mathf.Max(1, VrScreen.Width) / Mathf.Max(1, VrScreen.Height);
				float h = Mathf.Min(tab.H, tab.W / aspect);
				float deg = 2f * Mathf.Atan(h * 0.5f / 0.4f) * Mathf.Rad2Deg;
				sb.AppendLine("    tablet " + (tab.W * 100f).ToString("F0") + "x" + (tab.H * 100f).ToString("F0") + " cm at 40 cm (picture " + (h * 100f).ToString("F1") + " cm high, " + deg.ToString("F1")
					+ " deg): smallest text " + (small * deg).ToString("F2") + " deg, median " + (mid * deg).ToString("F2") + " deg");
			}
		}

		// touch targets
		var hits = new List<(float Min, Vector2 Size, string Path)>();
		foreach (Selectable s in m.GetComponentsInChildren<Selectable>(false))
		{
			RectTransform r = s != null && s.isActiveAndEnabled ? s.GetComponent<RectTransform>() : null;
			if (r == null)
			{
				continue;
			}
			Vector2 size = r.rect.size * PxPerUnit(r, out _);
			hits.Add((Mathf.Min(size.x, size.y), size, s.GetIl2CppType().Name + " " + PathOf(r, m.transform)));
		}
		hits.Sort((a, b) => a.Min.CompareTo(b.Min));
		sb.AppendLine("  buttons: " + hits.Count + " active, smallest (px, smaller side as % of screen height):");
		foreach (var x in hits.Take(10))
		{
			sb.AppendLine("    " + x.Size.ToString("F0") + " (" + (x.Min / sh * 100f).ToString("F2") + " %) " + x.Path);
		}
		int scrolls = m.GetComponentsInChildren<ScrollRect>(false).Count;
		var readers = new SortedDictionary<string, int>();
		foreach (MonoBehaviour b in m.GetComponentsInChildren<MonoBehaviour>(false))
		{
			string n = b != null ? b.GetIl2CppType().Name : null;
			if (n != null && TouchReaders.Contains(n))
			{
				readers[n] = readers.TryGetValue(n, out int k) ? k + 1 : 1;
			}
		}
		sb.AppendLine("  scroll views: " + scrolls + "; parts that read phone touches: " + (readers.Count == 0 ? "none" : string.Join(", ", readers.Select(kv => kv.Key + " x" + kv.Value))));
		return sb.ToString();
	}

	// the phone layout objects that are in the PC build (nothing activated)
	private static string Phone(string when, HudMenu hud)
	{
		var sb = new StringBuilder();
		sb.AppendLine("== phone layouts (" + when + ")");
		var objs = new List<(string Label, GameObject G)>();
		if (hud != null)
		{
			HudMobile hm = hud._mobileElements;
			objs.Add(("HudMenu._mobileElements (HudMobile)", hm != null ? hm.gameObject : null));
		}
		UiRoot root = BaseUiRoot.Instance?.TryCast<UiRoot>();
		MainMenuBar bar = root?.MainMenuBar;
		if (bar != null)
		{
			objs.Add(("MainMenuBar._mobileButtons", bar._mobileButtons));
			objs.Add(("MainMenuBar._closeBtnMobile", bar._closeBtnMobile != null ? bar._closeBtnMobile.gameObject : null));
			MainMenuShortcutBar sbar = bar.ShortcutBar;
			if (sbar != null)
			{
				objs.Add(("MainMenuShortcutBar._mobileResetSettingsButton", sbar._mobileResetSettingsButton));
			}
		}
		foreach (MobileMainMenuBar mb in UnityEngine.Object.FindObjectsByType<MobileMainMenuBar>(FindObjectsInactive.Include, FindObjectsSortMode.None))
		{
			objs.Add(("MobileMainMenuBar", mb != null ? mb.gameObject : null));
		}
		foreach (HudMobile hm in UnityEngine.Object.FindObjectsByType<HudMobile>(FindObjectsInactive.Include, FindObjectsSortMode.None))
		{
			objs.Add(("HudMobile (found)", hm != null ? hm.gameObject : null));
		}
		foreach (var (label, g) in objs)
		{
			if (g == null)
			{
				sb.AppendLine("  " + label + ": none");
				continue;
			}
			Transform t = g.transform;
			sb.AppendLine("  " + label + ": " + PathOf(t, null) + ", active " + g.activeSelf + " (in hierarchy " + g.activeInHierarchy + "), " + t.childCount + " children");
			int n = 0;
			foreach (Image i in g.GetComponentsInChildren<Image>(true))
			{
				if (++n > 40)
				{
					sb.AppendLine("    ... more images");
					break;
				}
				sb.AppendLine("    image " + PathOf(i.transform, t) + ": " + (i.sprite != null ? i.sprite.name : "none") + " " + i.rectTransform.rect.size.ToString("F0") + (i.gameObject.activeInHierarchy ? "" : " (inactive)"));
			}
			n = 0;
			foreach (TMP_Text x in g.GetComponentsInChildren<TMP_Text>(true))
			{
				if (++n > 20)
				{
					break;
				}
				sb.AppendLine("    text " + PathOf(x.transform, t) + ": \"" + Clip(x.text, 40) + "\"");
			}
		}
		return sb.ToString();
	}

	// what Menu.HandleMainMenuRedirection needs: UiRoot.Instance and its MainMenuBar (it maps only the
	// MainMenuGoTo* types: quest list, achievements, collection, map, events, in-game shop; read from the ISIL)
	private static string Opening(string when)
	{
		UiRoot root = BaseUiRoot.Instance?.TryCast<UiRoot>();
		MainMenuBar bar = root?.MainMenuBar;
		var sb = new StringBuilder();
		sb.AppendLine("== opening menus by code (" + when + ")");
		sb.AppendLine("  UiRoot.Instance " + (root != null ? "there" : "null") + ", UiRoot.MainMenuBar " + (bar != null ? PathOf(bar.transform, null) + ", active " + bar.gameObject.activeSelf + " (in hierarchy " + bar.gameObject.activeInHierarchy + ")" : "null"));
		if (bar != null)
		{
			sb.AppendLine("  bar fields: tabs holder " + (bar._tabsHolder != null ? bar._tabsHolder.childCount + " children" : "null") + ", map button " + (bar._mapButton != null ? "there" : "null")
				+ ", events button " + (bar._eventButton != null ? "there" : "null") + ", shop " + (bar._inGameShop != null ? "there" : "null") + ", shortcut bar " + (bar.ShortcutBar != null ? "there" : "null")
				+ "; IsEventsMenuAllowed " + Safe(() => MainMenuBar.IsEventsMenuAllowed) + ", IsInGameShopAllowed " + Safe(() => MainMenuBar.IsInGameShopAllowed));
		}
		return sb.ToString();
	}

	private static string Safe(Func<bool> f)
	{
		try
		{
			return f().ToString();
		}
		catch (Exception ex)
		{
			return "(" + ex.GetType().Name + ")";
		}
	}
}
