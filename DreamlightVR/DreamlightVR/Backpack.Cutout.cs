using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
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

	// per maps texture (by name and size: the game lets go of it and loads it again, as another object, and each time
	// left another shape of up to 5.6 MB in video memory): its cut-out shape as a texture; per material of an item: its fill
	private static readonly Dictionary<string, Texture2D> masks = new Dictionary<string, Texture2D>();
	private static string MaskKey(Texture maps) => maps.name + " " + maps.width + "x" + maps.height;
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
				fill = NewFill();
				if (masks.TryGetValue(MaskKey(maps), out Texture2D mask) && !Gone(mask))
				{
					fill.mainTexture = mask;
				}
				else
				{
					fill.mainTexture = MaskNone();
					MaskJob job = maskJobs.Find(j => !Gone(j.Maps) && MaskKey(j.Maps) == MaskKey(maps));
					if (job == null)
					{
						maskJobs.Add(job = new MaskJob { Maps = maps });
					}
					job.Fills.Add(fill);
				}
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
	// Made over some frames, the counting on another thread: it took up to 0.3 s in one frame before (Mathf and Color32
	// are calls into the game, one for each of a million pixels). Until it is there the item has no fill.
	private sealed class MaskJob
	{
		public Texture Maps;
		public Texture2D T;
		public readonly List<Material> Fills = new List<Material>();
		public Color32[][] Levels;
		public Task Work;
		public int Stage, Frames, W, H;
		public double Most;
	}

	private static readonly List<MaskJob> maskJobs = new List<MaskJob>();
	private static Texture2D maskNone;

	private static Texture2D MaskNone()
	{
		if (Gone(maskNone))
		{
			maskNone = Util.Keep(new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { name = "VR_NoCutout" });
			maskNone.SetPixel(0, 0, new Color(1f, 1f, 1f, 0f));
			maskNone.Apply();
		}
		return maskNone;
	}

	// Backpack.Tick: one step of the first waiting one
	private static void MaskTick()
	{
		if (maskJobs.Count == 0)
		{
			return;
		}
		MaskJob j = maskJobs[0];
		var w = System.Diagnostics.Stopwatch.StartNew();
		string name = "?";
		try
		{
			j.Frames++;
			if (Gone(j.Maps))
			{
				throw new InvalidOperationException("its texture is gone");
			}
			name = j.Maps.name;
			if (!MaskStep(j))
			{
				j.Most = Math.Max(j.Most, w.Elapsed.TotalMilliseconds);
				return;
			}
			masks[MaskKey(j.Maps)] = j.T;
			foreach (Material m in j.Fills)
			{
				if (!Gone(m))
				{
					m.mainTexture = j.T;
				}
			}
			j.Most = Math.Max(j.Most, w.Elapsed.TotalMilliseconds);
			Plugin.L.LogInfo("Backpack: cut-out shape of " + name + " ready after " + j.Frames + " frames, the longest step " + j.Most.ToString("F1") + " ms");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Backpack: cut-out shape of " + name + " can't be read, filled whole: " + ex.Message);
			foreach (Material m in j.Fills)
			{
				if (!Gone(m))
				{
					m.mainTexture = null;
				}
			}
			if (!Gone(j.T))
			{
				Object.Destroy(j.T);
			}
		}
		maskJobs.RemoveAt(0);
	}

	private static bool MaskStep(MaskJob j)
	{
		switch (j.Stage)
		{
			case 0:
				j.W = Mathf.Min(MaskSize, j.Maps.width);
				j.H = Mathf.Min(MaskSize, j.Maps.height);
				j.T = Util.Keep(new Texture2D(j.W, j.H, TextureFormat.RGBA32, true, true) { name = "VR_CutoutOf_" + j.Maps.name, wrapMode = j.Maps.wrapMode });
				RenderTexture rt = RenderTexture.GetTemporary(j.W, j.H, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
				RenderTexture was = RenderTexture.active;
				try
				{
					Graphics.Blit(j.Maps, rt);
					RenderTexture.active = rt;
					j.T.ReadPixels(new Rect(0, 0, j.W, j.H), 0, 0, false);
				}
				finally
				{
					RenderTexture.active = was;
					RenderTexture.ReleaseTemporary(rt);
				}
				break;
			case 1:
				Color32[] px = j.T.GetPixels32().AsSpan().ToArray();
				int w = j.W, h = j.H, levels = j.T.mipmapCount;
				j.Work = Task.Run(() => j.Levels = MaskLevels(px, w, h, levels));
				break;
			case 2:
				if (!j.Work.IsCompleted)
				{
					return false;
				}
				if (j.Work.IsFaulted)
				{
					throw j.Work.Exception.InnerException ?? j.Work.Exception;
				}
				j.T.SetPixels32(Il2(j.Levels[0]), 0);
				break;
			case 3:
				for (int level = 1; level < j.Levels.Length; level++)
				{
					j.T.SetPixels32(Il2(j.Levels[level]), level);
				}
				break;
			default:
				j.T.Apply(false, true);
				return true;
		}
		j.Stage++;
		return false;
	}

	private static Il2CppStructArray<Color32> Il2(Color32[] from)
	{
		var to = new Il2CppStructArray<Color32>(from.Length);
		from.AsSpan().CopyTo(to.AsSpan());
		return to;
	}

	// On another thread: only plain arithmetic here, nothing of Unity's (not even Mathf or a Color32's constructor).
	private static Color32[][] MaskLevels(Color32[] px, int w, int h, int levels)
	{
		var green = new float[px.Length];
		for (int i = 0; i < px.Length; i++)
		{
			green[i] = px[i].g / 255f;
		}
		var to = new Color32[levels][];
		for (int level = 0; level < levels; level++)
		{
			if (level > 0)
			{
				int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
				var half = new float[nw * nh];
				for (int y = 0; y < nh; y++)
				{
					int y0 = Math.Min(y * 2, h - 1) * w, y1 = Math.Min(y * 2 + 1, h - 1) * w;
					for (int x = 0; x < nw; x++)
					{
						int x0 = Math.Min(x * 2, w - 1), x1 = Math.Min(x * 2 + 1, w - 1);
						half[y * nw + x] = (green[y0 + x0] + green[y0 + x1] + green[y1 + x0] + green[y1 + x1]) * 0.25f;
					}
				}
				green = half;
				w = nw;
				h = nh;
			}
			var one = to[level] = new Color32[green.Length];
			for (int i = 0; i < one.Length; i++)
			{
				float a = (green[i] - 0.5f) * 8f;
				one[i].r = one[i].g = one[i].b = 255;
				one[i].a = a <= 0f ? (byte)0 : a >= 1f ? (byte)255 : (byte)(a * 255f + 0.5f);
			}
		}
		return to;
	}
}
