using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

/// <summary>Small helpers shared by many files.</summary>
internal static class Util
{
	private static Shader flatShader;

	/// <summary>Something of ours kept only in a static field: the game's Resources.UnloadUnusedAssets (each area change)
	/// destroys what no object in the scene uses, unless it carries this flag. Test a kept one with == null, never with
	/// ??= (that doesn't see a destroyed Unity object).</summary>
	public static T Keep<T>(T o) where T : UnityEngine.Object
	{
		o.hideFlags = HideFlags.HideAndDontSave;
		return o;
	}

	/// <summary>A field of type int? of a game object. The interop's own getters box a Nullable as its plain value and
	/// read HasValue / Value from the wrong bytes, so it is read where it lies: the flag, then the value 4 bytes on.
	/// False: no such field.</summary>
	public static unsafe bool NullableInt(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase o, string field, out int? value)
	{
		value = null;
		IntPtr f = o == null ? IntPtr.Zero : Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_field_from_name(Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(o.Pointer), field);
		if (f == IntPtr.Zero)
		{
			return false;
		}
		byte* at = (byte*)o.Pointer + Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset(f);
		if (*at != 0)
		{
			value = *(int*)(at + 4);
		}
		return true;
	}

	/// <summary>A camera's URP settings component, added if the camera has none yet.</summary>
	public static UniversalAdditionalCameraData UData(Camera cam)
	{
		var data = cam.GetComponent<UniversalAdditionalCameraData>();
		return data != null ? data : cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
	}

	/// <summary>A material of one colour, unlit, alpha-blended (the sprite shader), drawn in the given render queue.
	/// Null if the game has no such shader.</summary>
	public static Material MakeUnlitMaterial(Color color, int queue)
	{
		try
		{
			if (flatShader == null)
			{
				flatShader = Shader.Find("Sprites/Default");
				if (flatShader == null)
				{
					flatShader = Shader.Find("UI/Default");
				}
			}
			if (flatShader == null)
			{
				return null;
			}
			return new Material(flatShader) { color = color, renderQueue = queue };
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Could not make a plain material: " + ex.Message);
			return null;
		}
	}

	/// <summary>The object's place in the scene, "Root/Child/Grandchild" (for the log).</summary>
	public static string Path(Transform node)
	{
		if (node == null)
		{
			return "<null>";
		}
		string path = node.name;
		for (Transform p = node.parent; p != null; p = p.parent)
		{
			path = p.name + "/" + path;
		}
		return path;
	}
}
