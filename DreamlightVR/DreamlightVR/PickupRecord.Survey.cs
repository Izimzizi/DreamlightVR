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
	private const float SlowLoad = 3f, SlowFrame = 0.05f;

	private static bool surveyed;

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

	// how the last load went
	private static float loadTime;
	private static int slowFrames;
	private static bool loadTooSlow;

	/// <summary>An item's prefab by its address: loaded, its hierarchy written, released.</summary>
	private static IEnumerator<bool> LoadModel(int item, string tag)
	{
		loadTooSlow = false;
		slowFrames = 0;
		loadTime = 0f;
		string addr = Data(item)?.PrefabAddress;
		if (string.IsNullOrEmpty(addr))
		{
			Line(tag, Name(item) + ": ItemDatabase gives no prefab address");
			yield break;
		}
		float start = Time.unscaledTime;
		AsyncOperationHandle<GameObject> h = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)addr);
		try
		{
			while (!h.IsDone)
			{
				loadTime = Time.unscaledTime - start;
				if (loadTime > SlowLoad)
				{
					loadTooSlow = true;
					Line(tag, Name(item) + ": " + addr + " not loaded after " + SlowLoad + " s, given up");
					yield break;
				}
				yield return true;
				if (Time.unscaledDeltaTime > SlowFrame)
				{
					slowFrames++;
				}
			}
			loadTime = Time.unscaledTime - start;
			GameObject prefab = h.Status == AsyncOperationStatus.Succeeded ? h.Result : null;
			if (prefab == null)
			{
				Line(tag, Name(item) + ": " + addr + " did not load (" + h.Status + ")");
				yield break;
			}
			var sb = new StringBuilder();
			IEnumerator<bool> walk = Walk(sb, prefab.transform, tag == "FLOORMODEL" ? 40 : 300);
			while (walk.MoveNext())
			{
				yield return false;
			}
			Block(tag, Name(item) + ": " + addr + " loaded in " + loadTime.ToString("F2") + " s, " + slowFrames + " slow frames", sb);
		}
		finally
		{
			MdlAddressables.Release(h);
		}
	}

	private static void StartSurvey()
	{
		if (surveyed)
		{
			return;
		}
		surveyed = true;
		// (first in line once a running load is done)
		loads.Insert(Math.Min(1, loads.Count), ("cooking station survey", Survey()));
	}

	// Every cooking station among the furniture, once a session, while the first cooking menu is open. It waits while a
	// cook runs, and stops for good when the menu closes, a load takes over 3 s or loading has cost 3 slow frames.
	private static IEnumerator<bool> Survey()
	{
		var ids = new List<int>();
		int all = 0;
		Il2CppSystem.Collections.IEnumerator e = ItemDatabase.Instance.GetAllByType(ItemType.Furniture).Cast<Il2CppSystem.Collections.IEnumerable>().GetEnumerator();
		while (e.MoveNext())
		{
			all++;
			FurnitureItemData d = e.Current?.TryCast<FurnitureItemData>();
			if (d != null && d.InteractionsCase == FurnitureItemData.InteractionsOneofCase.CookingStation)
			{
				ids.Add(d.ID);
			}
			yield return false;
		}
		Line("SURVEY", ids.Count + " cooking stations among " + all + " furniture items");
		int done = 0, slow = 0;
		string stop = null;
		foreach (int id in ids)
		{
			while (cookOpen && Time.unscaledTime - cookStartedAt < 20f)
			{
				yield return true;
			}
			if (!cookOpen)
			{
				stop = "the cooking menu closed";
				break;
			}
			// (disposed here if this survey is: the prefab is released)
			using (IEnumerator<bool> load = LoadModel(id, "SURVEYMODEL"))
			{
				while (load.MoveNext())
				{
					yield return load.Current;
				}
			}
			done++;
			slow += slowFrames;
			if (loadTooSlow || slow >= 3 || ShareUsed("SURVEYMODEL"))
			{
				stop = ShareUsed("SURVEYMODEL") ? "its part of the file is used" : loadTooSlow ? "a load took over " + SlowLoad + " s" : "loading cost " + slow + " frames over " + (SlowFrame * 1000f).ToString("F0") + " ms";
				break;
			}
			yield return true;
		}
		var left = new StringBuilder();
		for (int i = done; i < ids.Count; i++)
		{
			left.AppendLine("  skipped " + Name(ids[i]) + ", " + Get(() => Data(ids[i])?.PrefabAddress));
			yield return false;
		}
		Block("SURVEYEND", done + " of " + ids.Count + " written" + (stop != null ? ", stopped: " + stop : ""), left);
		Plugin.L.LogInfo("Pickup record: cooking station survey: " + done + " of " + ids.Count + " written" + (stop != null ? ", stopped: " + stop : ""));
	}
}
