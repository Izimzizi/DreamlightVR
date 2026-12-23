using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The alpha fill of an item (Backpack.Cloud.cs, AlphaFill) for materials with cut-out parts (petals, leaves).
//
// With the VR UI drawn apart from the world ([Camera] UiAntiAliasing Off) each item's model gets a second drawing that
// makes the UI picture solid where the model is. It drew the whole mesh: where the game's shader cuts a petal out,
// nothing had been drawn, and the solid alpha over it showed black. The game's shaders (PBR, PBR Clothing, PBR Wind,
// read in .decomp) all cut out where the maps texture's green is under 0.5, so the fill takes its alpha from that.
//
// "PBR Wind" also bends petals and leaves in the wind, which the fill doesn't: it lay beside them, black. An item in
// the hand or the bag has no wind: its materials are copies with the wind's keywords off (the shader has that version).
internal static partial class Backpack
{
	private const int MaskSize = 1024;

	// per maps texture: its cut-out shape as a texture; per material of an item: its fill
	private static readonly Dictionary<IntPtr, Texture2D> masks = new Dictionary<IntPtr, Texture2D>();
	private static readonly Dictionary<int, Material> maskFills = new Dictionary<int, Material>();
	// per material that the wind bends: its copy without wind
	private static readonly Dictionary<int, Material> stills = new Dictionary<int, Material>();
	private static readonly string[] windWords = { "_USEWINDHIERARCHY_ON", "_USESIMPLEWIND_ON" };
	private static readonly HashSet<string> cutLogged = new HashSet<string>();

	// an item's materials, the ones the wind bends as copies without it
	private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material> Still(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material> of)
	{
		if (of == null || !of.Any(m => !Gone(m) && windWords.Any(w => m.IsKeywordEnabled(w))))
		{
			return of;
		}
		var to = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(of.Length);
		for (int i = 0; i < of.Length; i++)
		{
			Material m = of[i];
			to[i] = m;
			if (Gone(m) || !windWords.Any(w => m.IsKeywordEnabled(w)))
			{
				continue;
			}
			int id = m.GetInstanceID();
			if (!stills.TryGetValue(id, out Material still) || Gone(still))
			{
				stills[id] = still = Util.Keep(new Material(m) { name = m.name + " (no wind)" });
				foreach (string w in windWords)
				{
					still.DisableKeyword(w);
				}
				Plugin.L.LogInfo("Backpack: material " + m.name + " (" + m.shader.name + ") without wind for items; left on: " + string.Join(" ", still.shaderKeywords.Select(x => x)));
			}
			to[i] = still;
		}
		return to;
	}

	private static Material NewFill()
	{
		Shader ui = Shader.Find("UI/Default");
		if (ui == null)
		{
			return null;
		}
		Material m = Util.Keep(new Material(ui) { color = Color.white, renderQueue = 2460 });
		m.SetFloat("_ColorMask", (float)ColorWriteMask.Alpha);
		m.SetFloat("unity_GUIZTestMode", (float)CompareFunction.LessEqual);
		return m;
	}

	// the fill for one material of an item
	private static Material FillFor(Material of)
	{
		if (Gone(of) || !(of.IsKeywordEnabled("_ALPHACUTOUT_ON") || of.IsKeywordEnabled("_ALPHATEST_ON")))
		{
			return alphaFillMat;
		}
		if (maskFills.TryGetValue(of.GetInstanceID(), out Material fill) && !Gone(fill))
		{
			return fill;
		}
		string how;
		fill = alphaFillMat;
		try
		{
			Texture maps = of.HasProperty("_MapsTex") ? of.GetTexture("_MapsTex") : null;
			if (Gone(maps))
			{
				how = "no maps texture: filled whole";
			}
			else
			{
				if (!masks.TryGetValue(maps.Pointer, out Texture2D mask) || Gone(mask))
				{
					masks[maps.Pointer] = mask = MaskOf(maps);
				}
				fill = NewFill();
				fill.mainTexture = mask;
				if (of.HasProperty("_MainTex"))
				{
					fill.mainTextureScale = of.GetTextureScale("_MainTex");
					fill.mainTextureOffset = of.GetTextureOffset("_MainTex");
				}
				how = "filled where " + maps.name + "'s green is at least 0.5";
			}
		}
		catch (Exception ex)
		{
			fill = alphaFillMat;
			how = "its shape can't be read, filled whole: " + ex.Message;
		}
		maskFills[of.GetInstanceID()] = fill;
		if (cutLogged.Add(of.name))
		{
			Plugin.L.LogInfo("Backpack: cut-out material " + of.name + " (" + of.shader.name + "; " + string.Join(" ", of.shaderKeywords.Select(x => x)) + "; queue " + of.renderQueue + "): " + how);
		}
		return fill;
	}

	// White, solid where the maps texture's green is at least 0.5 (read back once), with its smaller copies made the
	// way the game's texture has them: small items (the bag's) are drawn from those. The edge fades out on the solid
	// side, so what is off by a part of a texel is a little see-through there and never black.
	private static Texture2D MaskOf(Texture maps)
	{
		int w = Mathf.Min(MaskSize, maps.width), h = Mathf.Min(MaskSize, maps.height);
		RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
		RenderTexture was = RenderTexture.active;
		Texture2D t = Util.Keep(new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "VR_CutoutOf_" + maps.name, wrapMode = maps.wrapMode });
		try
		{
			Graphics.Blit(maps, rt);
			RenderTexture.active = rt;
			t.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
			Color32[] px = t.GetPixels32();
			var green = new float[px.Length];
			for (int i = 0; i < px.Length; i++)
			{
				green[i] = px[i].g / 255f;
			}
			for (int level = 0; level < t.mipmapCount; level++)
			{
				if (level > 0)
				{
					int nw = Mathf.Max(1, w / 2), nh = Mathf.Max(1, h / 2);
					var half = new float[nw * nh];
					for (int y = 0; y < nh; y++)
					{
						int y0 = Mathf.Min(y * 2, h - 1) * w, y1 = Mathf.Min(y * 2 + 1, h - 1) * w;
						for (int x = 0; x < nw; x++)
						{
							int x0 = Mathf.Min(x * 2, w - 1), x1 = Mathf.Min(x * 2 + 1, w - 1);
							half[y * nw + x] = (green[y0 + x0] + green[y0 + x1] + green[y1 + x0] + green[y1 + x1]) * 0.25f;
						}
					}
					green = half;
					w = nw;
					h = nh;
				}
				var to = new Color32[green.Length];
				for (int i = 0; i < to.Length; i++)
				{
					to[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01((green[i] - 0.5f) * 8f) * 255f));
				}
				t.SetPixels32(to, level);
			}
			t.Apply(false, true);
			return t;
		}
		catch
		{
			Object.Destroy(t);
			throw;
		}
		finally
		{
			RenderTexture.active = was;
			RenderTexture.ReleaseTemporary(rt);
		}
	}
}
