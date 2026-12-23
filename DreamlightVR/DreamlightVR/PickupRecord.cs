using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Definitions.Items;
using HarmonyLib;
using Mdl.Buildings;
using Mdl.Navigation;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.SceneManagement;
using Display = Mdl.Buildings.Display;

namespace DreamlightVR;

// Record only, for what docs/PICKUP_COOKING.md (section 3) still lists as open, written to
// BepInEx/dreamlightvr_pickup_record.txt (new each game start, at most MaxBytes). It only reads: nothing in the game is
// called that changes something, and the patches are postfixes on methods taking no structs. The one thing it loads is
// the prefabs of items that could be a spoon (never instantiated, released again). [Diagnostics] PickupRecord; removed
// once its data is in.
//
//  - PickupRecord.cs: the file, the patches, menus on top, the job queues.
//  - PickupRecord.World.cs: the bag's gains and losses, coins, interactions.
//  - PickupRecord.Store.cs: a purchase at a store display (Scrooge's store).
//  - PickupRecord.Cooking.cs: new kinds of stations and pots, a cook from start to result, the player at the stove.
//  - PickupRecord.Spoons.cs: hierarchies and prefab loads, the item database searched for spoons.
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
		{ "STOREMENU", 400000 }, { "POT", 500000 }, { "STATIONTREE", 700000 }, { "SPOON", 500000 }
	};
	private static readonly Dictionary<string, int> used = new Dictionary<string, int>();

	private static bool on, full;
	private static int written;
	private static readonly HashSet<string> failed = new HashSet<string>();

	// jobs run in order; a job yields after each small step
	private static readonly List<(string Name, IEnumerator<bool> Run)> jobs = new List<(string, IEnumerator<bool>)>();
	// prefab loads, one at a time; a load yields true while it waits for the game's loader
	private static readonly List<(string Name, IEnumerator<bool> Run)> loads = new List<(string, IEnumerator<bool>)>();

	private static float quickAt, halfAt;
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
		Plugin.L.LogInfo("Pickup record: store purchases, stoves and spoons go to " + FilePath + " (record only)");
		Post(h, typeof(PlayerTask), "Execute", nameof(TaskPost));
		Post(h, typeof(Assets.Scripts.Requests.Actions.BuyItem), "DoActionAsync", nameof(StoreBuyPost));
		Post(h, typeof(Display), "OnSlotItemBought", nameof(StoreBoughtPost));
		Post(h, typeof(CookingStall), "Start", nameof(StationPost));
		Post(h, typeof(CookingStall), "OnIngredientsChanged", nameof(IngredientsPost));
		Post(h, typeof(CookingStall), "RemoveAllIngredients", nameof(RemoveAllPost));
		Post(h, typeof(CookingStall), "TryCookWithIngredients", nameof(TryCookPost));
		Post(h, typeof(CookingMenu), "OnCookingStarted", nameof(CookStartedPost));
		Post(h, typeof(CookingMenu), "OnCookingCancelled", nameof(CookCancelledPost));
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
			Try("store menu", StoreTick);
			Try("new stations", StationsTick);
			Try("cooking menu", CookTick);
			Try("spoons", SpoonTick);
			Try("cook result", ResultTick);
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

	// ---- menus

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
		StoreMenuTop(top);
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
