using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

/// <summary>Materials and meshes made for one thing the mod shows (a card, a notice, a slot's item). Unity doesn't destroy
/// them with the object that wears them: they stay in memory until the next area change. So they are noted here when they
/// are made (Add) and destroyed with their object (Destroy). The game's own, and ours that are kept, are never noted. An
/// object copied with Instantiate wears the same ones as its source: say so (Copied), then neither of the two takes them
/// along, and the next area change clears them.</summary>
internal static class Made
{
	// by instance id (Unity never gives one out twice): is it worn by a copy too
	private static readonly Dictionary<int, bool> shared = new Dictionary<int, bool>();

	public static T Add<T>(T o) where T : Object
	{
		if (o != null)
		{
			shared.TryAdd(o.GetInstanceID(), false);
		}
		return o;
	}

	/// <summary>A text's own material, to be changed for it alone.</summary>
	public static Material Of(TMP_Text t) => t != null ? Add(t.fontMaterial) : null;

	/// <summary>A renderer's materials, to be changed for it alone: those made for it as they are, others copied first (as
	/// Renderer.materials does).</summary>
	public static Il2CppReferenceArray<Material> Of(Renderer r)
	{
		Il2CppReferenceArray<Material> mats = r.sharedMaterials;
		foreach (Material m in mats)
		{
			if (m != null && !shared.ContainsKey(m.GetInstanceID()))
			{
				mats = r.materials;
				foreach (Material own in mats)
				{
					Add(own);
				}
				break;
			}
		}
		return mats;
	}

	/// <summary>Before that object is copied with Instantiate.</summary>
	public static void Copied(Transform of)
	{
		foreach (Object o in WornBy(of))
		{
			shared[o.GetInstanceID()] = true;
		}
	}

	/// <summary>That object with all under it, and what was made for it alone.</summary>
	public static void Destroy(Transform t)
	{
		if (t == null || t.WasCollected)
		{
			return;
		}
		foreach (Object o in WornBy(t))
		{
			if (!shared[o.GetInstanceID()])
			{
				shared.Remove(o.GetInstanceID());
				Object.Destroy(o);
			}
		}
		Object.Destroy(t.gameObject);
	}

	// the noted ones on it and all under it, each once
	private static List<Object> WornBy(Transform t)
	{
		var found = new List<Object>();
		var seen = new HashSet<int>();
		void See(Object o)
		{
			if (o != null && shared.ContainsKey(o.GetInstanceID()) && seen.Add(o.GetInstanceID()))
			{
				found.Add(o);
			}
		}
		foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
		{
			foreach (Material m in r.sharedMaterials)
			{
				See(m);
			}
		}
		foreach (TMP_Text x in t.GetComponentsInChildren<TMP_Text>(true))
		{
			See(x.fontSharedMaterial);
		}
		foreach (MeshFilter f in t.GetComponentsInChildren<MeshFilter>(true))
		{
			See(f.sharedMesh);
		}
		return found;
	}
}
