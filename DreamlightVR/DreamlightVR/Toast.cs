using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// The VR UI's notices, in the game's own toast look (HudNotificationItem, docs/DESIGN_LANGUAGE.md): the notice band
// (bg_popup_384) as a left half and its mirror image on the right, fading out at the outer ends with a gold line along
// its bottom edge, and the gold deco_line along its top; light text (Lavender) on it. The game's own sprites when they
// are loaded (the HUD loads them), else the same from our rounded shape in the band's blue and the gold lines. It
// fades in over 1 s (the flat toast's _fadeInOutDuration, eased out as its ease 21, out-circ) and out over 1 s.
// Sizes: the band is 2.4 times the text's height and as wide as the text plus 1.2 band heights.
internal sealed class Toast
{
	public const float FadeTime = 1f;

	// the game's sprites, looked up once a game session (null: not loaded, our own look)
	private static Sprite band, line;
	private static bool looked;

	private Transform t;
	private readonly List<SpriteRenderer> parts = new List<SpriteRenderer>();
	private readonly List<Color> colors = new List<Color>();

	/// <summary>A toast behind the texts (their parent's space; +z is further from you), drawn over everything at
	/// that queue; the old one replaced.</summary>
	public static Toast Behind(Toast old, Transform parent, int queue, Rect box)
	{
		old?.Destroy();
		Find();
		var k = new Toast();
		GameObject g = new GameObject("VR_Toast");
		g.layer = UiPass.Layer;
		k.t = g.transform;
		k.t.SetParent(parent, false);
		float h = box.height * 2.4f, w = box.width + h * 1.2f;
		k.t.localPosition = new Vector3(box.center.x, box.center.y, 0.003f);
		if (band != null)
		{
			// the sprite's own units: the flat toast is 4 x 1 of them (400 x 100 canvas units, 200 sprite px a unit),
			// so the child is scaled to the band's height and its halves sized in band heights
			Transform s = new GameObject("Band").transform;
			s.gameObject.layer = UiPass.Layer;
			s.SetParent(k.t, false);
			s.localScale = new Vector3(h, h, 1f);
			float half = w * 0.5f / h;
			k.Part(s, band, new Vector2(half, 1f), new Vector3(-half * 0.5f, 0f, 0f), false, Color.white, queue);
			k.Part(s, band, new Vector2(half, 1f), new Vector3(half * 0.5f, 0f, 0f), true, Color.white, queue);
			if (line != null)
			{
				// TopBorder: 4 canvas units of 100
				k.Part(s, line, new Vector2(half, 0.04f), new Vector3(-half * 0.5f, 0.5f, -0.0001f), false, Color.white, queue + 1);
				k.Part(s, line, new Vector2(half, 0.04f), new Vector3(half * 0.5f, 0.5f, -0.0001f), true, Color.white, queue + 1);
			}
		}
		else
		{
			k.Part(k.t, Shapes.RoundRect, new Vector2(w, h), Vector3.zero, false, UiLook.NoticeBand, queue);
			float lh = Mathf.Max(0.0006f, h * 0.04f);
			k.Part(k.t, Shapes.RoundRect, new Vector2(w * 0.9f, lh), new Vector3(0f, h * 0.5f, -0.0001f), false, UiLook.GoldLine, queue + 1);
			k.Part(k.t, Shapes.RoundRect, new Vector2(w * 0.9f, lh), new Vector3(0f, -h * 0.5f, -0.0001f), false, UiLook.GoldLine, queue + 1);
		}
		return k;
	}

	/// <summary>How visible the toast is now, from when it was shown and when it goes (unscaled time): in over
	/// FadeTime eased out (out-circ), out over FadeTime.</summary>
	public static float Alpha(float shownAt, float until, float now)
	{
		float i = Mathf.Clamp01((now - shownAt) / FadeTime);
		i = Mathf.Sqrt(1f - (1f - i) * (1f - i));
		return Mathf.Min(i, Mathf.Clamp01((until - now) / FadeTime));
	}

	public void Fade(float a)
	{
		for (int i = 0; i < parts.Count; i++)
		{
			if (parts[i] != null && !parts[i].WasCollected)
			{
				Color c = colors[i];
				c.a *= a;
				parts[i].color = c;
			}
		}
	}

	public void Destroy()
	{
		if (t != null && !t.WasCollected)
		{
			Object.Destroy(t.gameObject);
		}
		t = null;
	}

	private void Part(Transform parent, Sprite sprite, Vector2 size, Vector3 at, bool mirror, Color color, int queue)
	{
		GameObject g = new GameObject(sprite != null ? sprite.name : "Part");
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = at;
		SpriteRenderer r = g.AddComponent<SpriteRenderer>();
		r.sprite = sprite;
		r.drawMode = SpriteDrawMode.Sliced;
		r.size = size;
		r.flipX = mirror;
		Material m = UiLook.OnTopMaterial(queue, Color.white);
		if (m != null)
		{
			r.sharedMaterial = m;
		}
		r.color = color;
		parts.Add(r);
		colors.Add(color);
	}

	// the game's toast sprites, from what is loaded (once; again if they went)
	private static void Find()
	{
		if (looked && (band == null || !band.WasCollected) && (line == null || !line.WasCollected))
		{
			return;
		}
		looked = true;
		band = line = null;
		try
		{
			foreach (Sprite s in Resources.FindObjectsOfTypeAll<Sprite>())
			{
				if (s == null)
				{
					continue;
				}
				if (band == null && s.name == "bg_popup_384")
				{
					band = s;
				}
				else if (line == null && s.name == "deco_line")
				{
					line = s;
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Toast: the game's sprites: " + ex.Message);
		}
		Plugin.L.LogInfo("Toast: the game's notice band " + (band != null ? "bg_popup_384 (border " + band.border + ")" : "not loaded: our own")
			+ ", top line " + (line != null ? "deco_line" : "none"));
	}
}
