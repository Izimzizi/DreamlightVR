using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Definitions.Items;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Mdl.Buildings;
using Mdl.Navigation;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace DreamlightVR;

// Record only, for picking things up and cooking by hand (docs/PICKUP_COOKING.md, section 3): what the game's floor
// items, shelves and cooking stations are made of and what happens in which order, written to
// BepInEx/dreamlightvr_pickup_record.txt (new each game start, at most MaxBytes). It only reads: nothing in the game is
// called that changes something, and the patches are postfixes on methods taking no structs. The one thing it loads is
// item prefabs (never instantiated, released again): the floor items' own and, once, the cooking stations'
// (PickupRecord.Survey.cs). [Diagnostics] PickupRecord; removed once its data is in.
//
//  - PickupRecord.cs: the file, the patches, scenes, menus on top, the job queues.
//  - PickupRecord.World.cs: floor items, the bag's gains and losses, interactions.
//  - PickupRecord.Shops.cs: shelves (ShoppingStall) and store displays (Display), the buying panel.
//  - PickupRecord.Cooking.cs: stations, the cooking menu, a cook from start to result.
//  - PickupRecord.Survey.cs: hierarchies and prefab loads.
//
// Cost: work that walks many objects is a job (an iterator) that runs for at most JobMs a frame; loads go one at a time.
internal static partial class PickupRecord
{
	private const int MaxBytes = 4000000;
	private const double JobMs = 1.5;

	private static readonly string FilePath = Path.Combine(BepInEx.Paths.BepInExRootPath, "dreamlightvr_pickup_record.txt");

	// the big blocks' parts of the file, so none of them takes the room of what comes later on the route
	private static readonly Dictionary<string, int> Shares = new Dictionary<string, int>
	{
		{ "FLOOR", 500000 }, { "FLOORMODEL", 300000 }, { "SHOP", 500000 }, { "DISPLAY", 300000 }, { "STATIONTREE", 700000 }, { "SURVEYMODEL", 900000 }
	};
	private static readonly Dictionary<string, int> used = new Dictionary<string, int>();

	private static bool on, full;
	private static int written;
	private static readonly HashSet<string> failed = new HashSet<string>();

	// jobs run in order; a job yields after each small step
	private static readonly List<(string Name, IEnumerator<bool> Run)> jobs = new List<(string, IEnumerator<bool>)>();
	// prefab loads, one at a time; a load yields true while it waits for the game's loader
	private static readonly List<(string Name, IEnumerator<bool> Run)> loads = new List<(string, IEnumerator<bool>)>();

	private static UnityAction<Scene, LoadSceneMode> sceneLoaded;
	private static UnityAction<Scene> sceneUnloaded;
	private static float listStallsAt = -1f, listDisplaysAt = -1f, bagSnapshotAt = -1f;
	private static float quickAt, halfAt, sceneChangedAt = -1000f, listAskedAt, listedAt = -1000f;
	private static bool searchSlow;
	private static string lastTop = "", lastMain = "";

	public static void ApplyPatches(Harmony h)
	{
		if (!Plugin.PickupRecord.Value)
		{
			return;
		}
		try
		{
			File.WriteAllText(FilePath, "DreamlightVR pickup and cooking record, " + Plugin.Version + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\n");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Pickup record: off, the file can't be written: " + ex.Message);
			return;
		}
		on = true;
		Plugin.L.LogInfo("Pickup record: floor items, shelves and cooking go to " + FilePath + " (record only)");
		Post(h, typeof(PickUpAction), "CanQueueTask", nameof(CanQueuePost));
		Post(h, typeof(PlayerTask), "Execute", nameof(TaskPost));
		Post(h, typeof(ShoppingStall), "OnShelfClicked", nameof(ShelfClickedPost));
		Post(h, typeof(RemiShopMenu), "OnStallShelfInteraction", nameof(ShelfEventPost));
		Post(h, typeof(RemiShopMenu), "OnStallShelfHover", nameof(ShelfHoverPost));
		Post(h, typeof(GardeningStallMenu), "OnStallShelfInteraction", nameof(ShelfEventPost));
		Post(h, typeof(GardeningStallMenu), "OnStallShelfHover", nameof(ShelfHoverPost));
		Post(h, typeof(CookingStall), "OnIngredientsChanged", nameof(IngredientsPost));
		Post(h, typeof(CookingMenu), "OnCookingStarted", nameof(CookStartedPost));
		Post(h, typeof(CookingMenu), "OnCookingCancelled", nameof(CookCancelledPost));
		Try("scene events", () =>
		{
			sceneLoaded = DelegateSupport.ConvertDelegate<UnityAction<Scene, LoadSceneMode>>(new Action<Scene, LoadSceneMode>((s, m) => SceneChange("loaded", s)));
			sceneUnloaded = DelegateSupport.ConvertDelegate<UnityAction<Scene>>(new Action<Scene>(s => SceneChange("unloaded", s)));
			SceneManager.add_sceneLoaded(sceneLoaded);
			SceneManager.add_sceneUnloaded(sceneUnloaded);
		});
	}

	private static void Post(Harmony h, Type t, string method, string post)
	{
		Try("patch " + t.Name + "." + method, () => h.Patch(AccessTools.Method(t, method), postfix: new HarmonyMethod(typeof(PickupRecord), post)));
	}

	// one block: an error is logged once per block name, and written to the file, and never leaves it
	private static void Try(string what, Action a)
	{
		try
		{
			a();
		}
		catch (Exception ex)
		{
			Failed(what, ex);
		}
	}

	private static void Failed(string what, Exception ex)
	{
		if (failed.Add(what))
		{
			Plugin.L.LogWarning("Pickup record: " + what + ": " + ex.GetType().Name + ": " + Clip(ex.Message, 300));
			Line("ERROR", what + ": " + ex.GetType().Name + ": " + Clip(ex.Message, 300));
		}
	}

	// a value for a line, or what went wrong reading it
	private static string Get(Func<object> f)
	{
		try
		{
			return f()?.ToString() ?? "null";
		}
		catch (Exception ex)
		{
			return "(" + ex.GetType().Name + ")";
		}
	}

	public static void Tick()
	{
		if (!on || full)
		{
			// what is still loaded is let go (here, not in Append: a load may be the one writing)
			foreach (var l in loads)
			{
				Try(l.Name + " end", l.Run.Dispose);
			}
			loads.Clear();
			jobs.Clear();
			return;
		}
		float now = Time.unscaledTime;
		Try("menu on top", MenuTop);
		if (now >= quickAt)
		{
			quickAt = now + 0.25f;
			Try("bag", BagTick);
		}
		if (now >= halfAt)
		{
			halfAt = now + 0.5f;
			Try("floor items", FloorTick);
			Try("shop panel", ShopTick);
			Try("cooking menu", CookTick);
			Try("cook result", ResultTick);
		}
		if (bagSnapshotAt > 0f && now >= bagSnapshotAt)
		{
			bagSnapshotAt = -1f;
			Try("bag snapshot", () => BagSnapshot("after a scene change"));
		}
		// (never both searches in one frame)
		if (listStallsAt > 0f && now >= listStallsAt)
		{
			listStallsAt = -1f;
			listedAt = now;
			Try("stalls", ListStalls);
		}
		else if (listDisplaysAt > 0f && now >= listDisplaysAt)
		{
			listDisplaysAt = -1f;
			Try("store displays", ListDisplays);
		}
		RunQueue(jobs, JobMs);
		RunQueue(loads, JobMs);
	}

	private static void RunQueue(List<(string Name, IEnumerator<bool> Run)> queue, double ms)
	{
		if (queue.Count == 0)
		{
			return;
		}
		long until = Stopwatch.GetTimestamp() + (long)(ms * Stopwatch.Frequency / 1000.0);
		(string name, IEnumerator<bool> run) = queue[0];
		bool more = false;
		try
		{
			do
			{
				more = run.MoveNext();
			}
			while (more && !run.Current && Stopwatch.GetTimestamp() < until);
		}
		catch (Exception ex)
		{
			more = false;
			Failed(name, ex);
		}
		if (!more)
		{
			// (after an error too: Dispose runs the job's finally, which releases what it loaded)
			Try(name + " end", run.Dispose);
			queue.RemoveAt(0);
		}
	}

	// ---- the file

	private static string Stamp()
	{
		string scene = "?";
		try
		{
			scene = SceneManager.GetActiveScene().name;
		}
		catch
		{
		}
		return DateTime.Now.ToString("HH:mm:ss.ff") + " t=" + Time.unscaledTime.ToString("F2") + " [" + scene + "]";
	}

	/// <summary>One event: "TAG time [scene] text".</summary>
	private static void Line(string tag, string text)
	{
		Append(tag + " " + Stamp() + " " + text + "\n");
	}

	/// <summary>A block: "== TAG time [scene] title", then its lines.</summary>
	private static void Block(string tag, string title, StringBuilder body)
	{
		if (Shares.TryGetValue(tag, out int share))
		{
			used.TryGetValue(tag, out int n);
			if (n + body.Length > share)
			{
				if (n < share)
				{
					Line("SHARE", tag + " blocks have used their part of the file, no more are written (first left out: " + title + ")");
					Plugin.L.LogInfo("Pickup record: " + tag + " blocks have used their part of the file");
					used[tag] = share;
				}
				return;
			}
			used[tag] = n + body.Length;
		}
		Append("\n== " + tag + " " + Stamp() + " " + title + "\n" + body + "\n");
	}

	private static bool ShareUsed(string tag) => used.TryGetValue(tag, out int n) && n >= Shares[tag];

	private static void Append(string text)
	{
		if (!on || full)
		{
			return;
		}
		try
		{
			int n = Encoding.UTF8.GetByteCount(text);
			if (written + n > MaxBytes)
			{
				full = true;
				File.AppendAllText(FilePath, "\n== FULL " + Stamp() + " the record has reached its size limit\n");
				Plugin.L.LogWarning("Pickup record: the file has reached " + MaxBytes / 1000000 + " MB, recording stops");
				return;
			}
			written += n;
			File.AppendAllText(FilePath, text);
		}
		catch (Exception ex)
		{
			on = false;
			Plugin.L.LogWarning("Pickup record: off, writing failed: " + ex.Message);
		}
	}

	// ---- scenes and menus

	private static void SceneChange(string what, Scene s)
	{
		if (!on || full)
		{
			return;
		}
		Try("scene change", () =>
		{
			sceneChangedAt = Time.unscaledTime;
			var names = new List<string>();
			for (int i = 0; i < SceneManager.sceneCount; i++)
			{
				names.Add(SceneManager.GetSceneAt(i).name);
			}
			Line("SCENE", what + " " + s.name + "; loaded now: " + string.Join(", ", names));
			// once the game has streamed its scenes in (each load moves the search on, for at most 15 s); not again within
			// 20 s, and only at interactions once a search has been slow
			if (listStallsAt < 0f)
			{
				listAskedAt = sceneChangedAt;
			}
			if (!searchSlow && sceneChangedAt - listAskedAt < 15f)
			{
				listStallsAt = Mathf.Max(sceneChangedAt + 5f, listedAt + 20f);
				listDisplaysAt = listStallsAt + 0.5f;
			}
			bagSnapshotAt = sceneChangedAt + 3f;
		});
	}

	// ScreenPlace reads the menus on top every frame; here only the changes are written
	private static void MenuTop()
	{
		string top = ScreenPlace.TopMenu, main = ScreenPlace.MainMenuName;
		if (top == lastTop && main == lastMain)
		{
			return;
		}
		Line("MENU", "on top: " + (top == "" ? "none" : top) + ", main stack: " + (main == "" ? "HUD" : main) + " (was " + (lastTop == "" ? "none" : lastTop) + ")");
		string before = lastMain;
		lastTop = top;
		lastMain = main;
		ShopMenuTop(top);
		CookMenuTop(before, main);
	}

	// ---- helpers

	private static string Clip(string s, int n)
	{
		s = (s ?? "").Replace("\n", " ").Replace("\r", " ");
		return s.Length > n ? s.Substring(0, n) + "..." : s;
	}

	private static string PathOf(Transform t, int levels = 12)
	{
		if (t == null)
		{
			return "none";
		}
		var parts = new List<string>();
		for (Transform p = t; p != null && parts.Count < levels; p = p.parent)
		{
			parts.Add(p.name);
		}
		parts.Reverse();
		return string.Join("/", parts);
	}

	private static string V(Vector3 v) => v.ToString("F3");

	private static IItemData Data(int id) => id != 0 ? ItemDatabase.Instance?.GetItemData(Item.New(id)) : null;

	/// <summary>"id name" of an item.</summary>
	private static string Name(int id)
	{
		if (id == 0)
		{
			return "0 (none)";
		}
		return id + " " + Get(() => Data(id)?.Name);
	}

	// a label's text as it shows
	private static string Label(Component c)
	{
		TMPro.TMP_Text t = c != null ? c.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
		return t != null ? "\"" + Clip(t.text, 60) + "\"" + (t.gameObject.activeInHierarchy ? "" : " (hidden)") : "none";
	}

	private static string Components(GameObject g)
	{
		var names = new List<string>();
		foreach (Component c in g.GetComponents<Component>())
		{
			names.Add(c != null ? c.GetIl2CppType().Name : "(missing script)");
		}
		return string.Join(", ", names);
	}
}
