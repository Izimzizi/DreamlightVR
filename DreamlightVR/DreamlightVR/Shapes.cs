using System;
using UnityEngine;

namespace DreamlightVR;

/// <summary>Plain shapes for the mod's own UI, made once.</summary>
internal static class Shapes
{
	private static Sprite circle, roundRect;

	public static Sprite Circle => circle ??= Make(128, (u, v) => 64f - new Vector2(u - 0.5f, v - 0.5f).magnitude * 128f);

	/// <summary>A rounded rectangle, 0.064 m square with 0.01 m corners (smooth edges), with a border for sliced drawing
	/// (SpriteDrawMode.Sliced): any size keeps those corners.</summary>
	public static Sprite RoundRect
	{
		get
		{
			if (roundRect == null)
			{
				// 256 px at 4000 per unit; corners of 40 px with an edge 2 px soft, mipmapped so it stays smooth from afar
				const int res = 256;
				Texture2D tex = new Texture2D(res, res, TextureFormat.RGBA32, true);
				tex.wrapMode = TextureWrapMode.Clamp;
				tex.filterMode = FilterMode.Trilinear;
				tex.anisoLevel = 4;
				Color[] px = new Color[res * res];
				for (int y = 0; y < res; y++)
				{
					for (int x = 0; x < res; x++)
					{
						float dx = Mathf.Max(Mathf.Abs(x + 0.5f - res * 0.5f) - (res * 0.5f - 40f), 0f);
						float dy = Mathf.Max(Mathf.Abs(y + 0.5f - res * 0.5f) - (res * 0.5f - 40f), 0f);
						px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01((40f - new Vector2(dx, dy).magnitude) / 2f + 0.5f));
					}
				}
				tex.SetPixels(px);
				tex.Apply(true, true);
				tex.hideFlags = HideFlags.HideAndDontSave;
				roundRect = Sprite.Create(tex, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f), 4000f, 0, SpriteMeshType.FullRect, new Vector4(44, 44, 44, 44));
			}
			return roundRect;
		}
	}

	public static Sprite Make(int res, Func<float, float, float> alpha)
	{
		Texture2D tex = new Texture2D(res, res, TextureFormat.RGBA32, false);
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		Color[] px = new Color[res * res];
		for (int y = 0; y < res; y++)
		{
			for (int x = 0; x < res; x++)
			{
				px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha((x + 0.5f) / res, (y + 0.5f) / res)));
			}
		}
		tex.SetPixels(px);
		tex.Apply(false, true);
		tex.hideFlags = HideFlags.HideAndDontSave;
		Sprite sp = Sprite.Create(tex, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f), 100f);
		sp.hideFlags = HideFlags.HideAndDontSave;
		return sp;
	}
}
