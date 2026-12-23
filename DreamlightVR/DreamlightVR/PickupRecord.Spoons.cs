using System;
using System.Collections.Generic;
using System.Text;
using Definitions.Items;
using Mdl.Utils;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace DreamlightVR;

// The pickup record's hierarchies and prefab loads. A prefab is loaded with the game's own loader, as the bag loads its
// items' models (Backpack.Cloud.cs), read without being instantiated, and released. One at a time.
internal static partial class PickupRecord
{
	private const float SlowLoad = 3f;

	// one line per object: place, components, and what its mesh, material and collider are
	private static void WriteNode(StringBuilder sb, Transform t, Transform root, int depth)
	{
		sb.Append(' ', depth * 2).Append(t.name).Append(t.gameObject.activeSelf ? "" : " (off)");
		if (t.Pointer != root.Pointer)
		{
			sb.Append(" @").Append(V(root.InverseTransformPoint(t.position))).Append(" turned ").Append((Quaternion.Inverse(root.rotation) * t.rotation).eulerAngles.ToString("F0"));
			if (t.localScale != Vector3.one)
			{
				sb.Append(" scale ").Append(V(t.localScale));
			}
		}
		foreach (Component c in t.GetComponents<Component>())
		{
			if (c == null)
			{
				sb.Append(" | (missing script)");
				continue;
			}
			string n = c.GetIl2CppType().Name;
			if (n == "Transform")
			{
				continue;
			}
			sb.Append(" | ").Append(n);
			try
			{
				Mesh mesh = c.TryCast<MeshFilter>()?.sharedMesh ?? c.TryCast<SkinnedMeshRenderer>()?.sharedMesh;
				if (mesh != null)
				{
					sb.Append(" mesh ").Append(mesh.name).Append(mesh.isReadable ? " readable" : " not readable").Append(", ").Append(mesh.vertexCount).Append(" vertices, centre ").Append(V(mesh.bounds.center)).Append(" size ").Append(V(mesh.bounds.size));
				}
				Renderer r = c.TryCast<Renderer>();
				if (r != null)
				{
					sb.Append(r.enabled ? "" : " (off)").Append(" materials");
					foreach (Material m in r.sharedMaterials)
					{
						sb.Append(' ').Append(m != null ? m.name.Replace(' ', '_') + "<" + (m.shader != null ? m.shader.name : "?") + ">" : "none");
					}
				}
				Collider k = c.TryCast<Collider>();
				if (k != null)
				{
					sb.Append(k.enabled ? "" : " (off)").Append(k.isTrigger ? " trigger" : "");
					BoxCollider box = k.TryCast<BoxCollider>();
					SphereCollider ball = k.TryCast<SphereCollider>();
					CapsuleCollider cap = k.TryCast<CapsuleCollider>();
					MeshCollider mc = k.TryCast<MeshCollider>();
					sb.Append(box != null ? " centre " + V(box.center) + " size " + V(box.size) : ball != null ? " centre " + V(ball.center) + " radius " + ball.radius.ToString("F3")
						: cap != null ? " centre " + V(cap.center) + " radius " + cap.radius.ToString("F3") + " height " + cap.height.ToString("F3") : mc != null ? " mesh " + (mc.sharedMesh != null ? mc.sharedMesh.name : "none") : "");
				}
				Animator a = c.TryCast<Animator>();
				if (a != null)
				{
					sb.Append(" controller ").Append(a.runtimeAnimatorController != null ? a.runtimeAnimatorController.name : "none");
				}
			}
			catch (Exception ex)
			{
				sb.Append(" (").Append(ex.GetType().Name).Append(')');
			}
		}
		sb.AppendLine();
	}

	// everything under root, a step per object
	private static IEnumerator<bool> Walk(StringBuilder sb, Transform root, int most)
	{
		var todo = new Stack<(Transform T, int Depth)>();
		todo.Push((root, 1));
		int n = 0;
		while (todo.Count > 0)
		{
			(Transform t, int depth) = todo.Pop();
			if (t == null || t.WasCollected || root == null)
			{
				continue;
			}
			if (++n > most)
			{
				sb.AppendLine("  ... more than " + most + " objects, the rest left out");
				yield break;
			}
			WriteNode(sb, t, root, depth);
			for (int i = t.childCount - 1; i >= 0; i--)
			{
				todo.Push((t.GetChild(i), depth + 1));
			}
			yield return false;
		}
	}

	// ---- what could be the stirring spoon: asked of the item database once a session, in small steps

	private static readonly string[] SpoonWords = { "spoon", "ladle", "spatula", "whisk", "stir" };
	private static float spoonAt = -1f;

	// half a minute after the bag is there
	private static void SpoonTick()
	{
		if (spoonAt < 0f && bagKnown)
		{
			spoonAt = Time.unscaledTime + 30f;
		}
		if (spoonAt > 0f && Time.unscaledTime >= spoonAt && !Game.InMenu)
		{
			spoonAt = float.MaxValue;
			loads.Add(("spoon search", FindSpoons()));
		}
	}

	private static IEnumerator<bool> FindSpoons()
	{
		var found = new List<IItemData>();
		int all = 0;
		Il2CppSystem.Collections.IEnumerator e = ItemDatabase.Instance.AllItemsData.Cast<Il2CppSystem.Collections.IEnumerable>().GetEnumerator();
		while (e.MoveNext())
		{
			all++;
			IItemData d = e.Current?.TryCast<IItemData>();
			string text = d != null ? (d.Name + "|" + d.PrefabAddress).ToLowerInvariant() : "";
			if (Array.Exists(SpoonWords, w => text.Contains(w)))
			{
				found.Add(d);
			}
			// (a little a frame: it isn't in a hurry)
			yield return all % 50 == 0;
		}
		Line("SPOONS", found.Count + " of " + all + " items have " + string.Join(", ", SpoonWords) + " in their name or prefab address");
		foreach (IItemData d in found)
		{
			// (disposed here if this search is: the prefab is released)
			using (IEnumerator<bool> load = LoadSpoon(d))
			{
				while (load.MoveNext())
				{
					yield return load.Current;
				}
			}
			yield return true;
		}
		Line("SPOONS", "done");
		Plugin.L.LogInfo("Pickup record: spoon search done, " + found.Count + " items");
	}

	private static IEnumerator<bool> LoadSpoon(IItemData d)
	{
		string addr = d.PrefabAddress;
		string title = Name(d.ID) + ", type " + Get(() => Item.New(d.ID).Type) + " (" + Get(() => d.Cast<Il2CppSystem.Object>().GetIl2CppType().Name) + "), prefab " + (string.IsNullOrEmpty(addr) ? "none" : addr);
		if (string.IsNullOrEmpty(addr))
		{
			Line("SPOON", title);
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
					Line("SPOON", title + ": not loaded after " + SlowLoad + " s, given up");
					yield break;
				}
				yield return true;
			}
			GameObject prefab = h.Status == AsyncOperationStatus.Succeeded ? h.Result : null;
			if (prefab == null)
			{
				Line("SPOON", title + ": did not load (" + h.Status + ")");
				yield break;
			}
			var sb = new StringBuilder();
			Try("spoon size", () =>
			{
				bool any = false;
				Bounds b = default;
				foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
				{
					if (r == null || r.TryCast<ParticleSystemRenderer>() != null || r.name.Contains("Grass Mask"))
					{
						continue;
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
				sb.AppendLine("  size " + (any ? V(b.size) + ", centre from the root " + V(b.center - prefab.transform.position) : "no renderers"));
			});
			IEnumerator<bool> walk = Walk(sb, prefab.transform, 40);
			while (walk.MoveNext())
			{
				yield return false;
			}
			Block("SPOON", title + ", loaded in " + (Time.unscaledTime - start).ToString("F2") + " s", sb);
		}
		finally
		{
			MdlAddressables.Release(h);
		}
	}
}
