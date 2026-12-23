using System;
using System.Collections.Generic;
using System.Text;
using Definitions.Items;
using Mdl.Utils;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace DreamlightVR;

// The pickup record's search for models of the game that could be the crate beside the pot (Backpack.Pot.Crate.cs): the
// item database read once a session in small steps, each find's prefab loaded with the game's own loader, read without
// being instantiated, and released. One at a time.
internal static partial class PickupRecord
{
	private const float SlowLoad = 3f;
	private const int PropsMost = 400;
	private static readonly string[] PropWords = { "crate", "basket", "box", "tray", "barrel", "bowl" };
	private static float propAt = -1f;

	// prefab loads; a load yields true while it waits for the game's loader
	private static readonly List<(string Name, IEnumerator<bool> Run)> loads = new List<(string, IEnumerator<bool>)>();

	// half a minute after the bag is there
	private static void PropTick()
	{
		if (propAt < 0f && bagKnown)
		{
			propAt = Time.unscaledTime + 30f;
		}
		if (propAt > 0f && Time.unscaledTime >= propAt && !Game.InMenu)
		{
			propAt = float.MaxValue;
			loads.Add(("crate search", FindProps()));
		}
	}

	private static IEnumerator<bool> FindProps()
	{
		var found = new List<IItemData>();
		int all = 0;
		Il2CppSystem.Collections.IEnumerator e = ItemDatabase.Instance.AllItemsData.Cast<Il2CppSystem.Collections.IEnumerable>().GetEnumerator();
		while (e.MoveNext())
		{
			all++;
			IItemData d = e.Current?.TryCast<IItemData>();
			string text = d != null ? (d.Name + "|" + d.PrefabAddress).ToLowerInvariant() : "";
			if (Array.Exists(PropWords, w => text.Contains(w)))
			{
				found.Add(d);
			}
			// (a little a frame: it isn't in a hurry)
			yield return all % 50 == 0;
		}
		Line("PROPS", found.Count + " of " + all + " items have " + string.Join(", ", PropWords) + " in their name or prefab address" + (found.Count > PropsMost ? "; the first " + PropsMost + " are loaded" : ""));
		for (int i = 0; i < found.Count && i < PropsMost; i++)
		{
			// (disposed here if this search is: the prefab is released)
			using (IEnumerator<bool> load = LoadProp(found[i]))
			{
				while (load.MoveNext())
				{
					yield return load.Current;
				}
			}
			yield return true;
		}
		Line("PROPS", "done");
		Plugin.L.LogInfo("Pickup record: crate search done, " + found.Count + " items");
	}

	private static IEnumerator<bool> LoadProp(IItemData d)
	{
		string addr = d.PrefabAddress;
		string title = Name(d.ID) + ", type " + Get(() => Item.New(d.ID).Type) + ", prefab " + (string.IsNullOrEmpty(addr) ? "none" : addr);
		if (string.IsNullOrEmpty(addr))
		{
			Line("PROP", title);
			yield break;
		}
		float start = Time.unscaledTime;
		AsyncOperationHandle<GameObject> h = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)addr);
		try
		{
			while (!h.IsDone)
			{
				if (Time.unscaledTime - start > SlowLoad)
				{
					Line("PROP", title + ": not loaded after " + SlowLoad + " s, given up");
					yield break;
				}
				yield return true;
			}
			GameObject prefab = h.Status == AsyncOperationStatus.Succeeded ? h.Result : null;
			if (prefab == null)
			{
				Line("PROP", title + ": did not load (" + h.Status + ")");
				yield break;
			}
			var names = new StringBuilder();
			bool any = false;
			Bounds b = default;
			int n = 0;
			foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
			{
				if (r == null || r.TryCast<ParticleSystemRenderer>() != null || r.name.Contains("Grass Mask"))
				{
					continue;
				}
				if (n++ < 12)
				{
					names.Append(n > 1 ? ", " : "").Append(r.name);
				}
				if (any)
				{
					b.Encapsulate(r.bounds);
				}
				else
				{
					b = r.bounds;
					any = true;
				}
			}
			Line("PROP", title + ": loads, size " + (any ? V(b.size) + ", centre from the root " + V(b.center - prefab.transform.position) : "none") + ", " + n + " renderer(s): " + names);
		}
		finally
		{
			MdlAddressables.Release(h);
		}
	}
}
