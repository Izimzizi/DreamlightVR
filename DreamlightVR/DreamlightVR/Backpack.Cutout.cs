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
internal static partial class Backpack
{
	private const int MaskSize = 1024;

	// per maps texture: its cut-out shape as a texture; per material of an item: its fill
	private static readonly Dictionary<IntPtr, Texture2D> masks = new Dictionary<IntPtr, Texture2D>();
	private static readonly Dictionary<IntPtr, Material> maskFills = new Dictionary<IntPtr, Material>();
	private static readonly HashSet<string> cutLogged = new HashSet<string>();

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
		if (maskFills.TryGetValue(of.Pointer, out Material fill) && !Gone(fill))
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
		maskFills[of.Pointer] = fill;
		if (cutLogged.Add(of.name))
		{
			Plugin.L.LogInfo("Backpack: cut-out material " + of.name + " (" + of.shader.name + "; " + string.Join(" ", of.shaderKeywords.Select(x => x)) + "; queue " + of.renderQueue + "): " + how);
		}
		return fill;
	}

	// white, its alpha 1 where the maps texture's green is at least 0.5 (read back once)
	private static Texture2D MaskOf(Texture maps)
	{
		int w = Mathf.Min(MaskSize, maps.width), h = Mathf.Min(MaskSize, maps.height);
		RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
		RenderTexture was = RenderTexture.active;
		Texture2D t = Util.Keep(new Texture2D(w, h, TextureFormat.RGBA32, false, true) { name = "VR_CutoutOf_" + maps.name, wrapMode = maps.wrapMode });
		try
		{
			Graphics.Blit(maps, rt);
			RenderTexture.active = rt;
			t.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
			Color32[] px = t.GetPixels32();
			for (int i = 0; i < px.Length; i++)
			{
				px[i] = new Color32(255, 255, 255, px[i].g >= 128 ? (byte)255 : (byte)0);
			}
			t.SetPixels32(px);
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
