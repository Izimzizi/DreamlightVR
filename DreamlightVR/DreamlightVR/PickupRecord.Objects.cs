using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DreamlightVR;

// The pickup record's hierarchies: an object and everything under it, one line each.
internal static partial class PickupRecord
{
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
}
