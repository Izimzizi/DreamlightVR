using System;
using UnityEngine;

namespace DreamlightVR;

// The armband slate's body (watch41; drawn by Watch on the left forearm): the tablet's small sibling, built the same
// way with the same swatches and material. A rounded slab (x along the arm, y round it, its front at -z facing out),
// a thin gold line round the front and the screen set into it; under it, if wanted, a strap: a band round the
// forearm's line (at z = +rc from the slab's middle) with gold edge lines.
internal static partial class Tablet
{
	/// <summary>Watch: the armband's mesh in the slab's own space, then through toTwist into the twist bone's.</summary>
	internal static Mesh ArmbandMesh(float cm, float mm, Vector2 size, Vector2 screen, float thick, float rc, float rs, float strapW, bool strap, Matrix4x4 toTwist,
		out float frontZ)
	{
		MeshBuild m = new MeshBuild();
		Rect body = new Rect(-size.x * 0.5f, -size.y * 0.5f, size.x, size.y);
		Rect rec = new Rect(-screen.x * 0.5f, -screen.y * 0.5f, screen.x, screen.y);
		float r = 1f * cm, bev = 1.2f * mm;
		float zf = -thick * 0.5f, zb = thick * 0.5f, zr = zf + 0.3f * mm;
		Loop recess = Loop.Round(rec, 3f * mm, 0f);
		m.Ring(Loop.Round(body, r, bev), recess, zf, Vector3.back, Swatch.Navy);
		m.Edge(body, r, bev, zf, zb, Swatch.Navy);
		m.Cap(Loop.Round(body, r, bev), zb, Vector3.forward, Swatch.Navy);
		m.Wall(recess, zf, zr, true, Swatch.Navy);
		m.Cap(recess, zr, Vector3.back, Swatch.Navy);
		m.Ring(Loop.Round(body, r, 1.6f * mm), Loop.Round(body, r, 2.4f * mm), zf - 0.15f * mm, Vector3.back, Swatch.Gold);
		if (strap)
		{
			float t = 2f * mm;
			m.Band(-strapW * 0.5f, strapW * 0.5f, rc, rs, t, Swatch.Navy);
			m.Band(-strapW * 0.5f - 0.2f * mm, -strapW * 0.5f + 0.8f * mm, rc, rs + 0.2f * mm, t, Swatch.Gold);
			m.Band(strapW * 0.5f - 0.8f * mm, strapW * 0.5f + 0.2f * mm, rc, rs + 0.2f * mm, t, Swatch.Gold);
		}
		frontZ = zf;
		Mesh mesh = m.Make("VR_ArmbandSlate");
		Vector3[] v = mesh.vertices;
		Vector3[] n = mesh.normals;
		for (int i = 0; i < v.Length; i++)
		{
			v[i] = toTwist.MultiplyPoint3x4(v[i]);
			n[i] = toTwist.MultiplyVector(n[i]).normalized;
		}
		mesh.vertices = v;
		mesh.normals = n;
		mesh.RecalculateTangents();
		mesh.RecalculateBounds();
		return mesh;
	}

	/// <summary>Watch: the tablet's body material (the game's lit clothing shader once it is loaded, tried every 2 s
	/// until then), shared with the armband.</summary>
	internal static Material SharedBody()
	{
		if (!modelLit && Time.unscaledTime >= litTryAt)
		{
			litTryAt = Time.unscaledTime + 2f;
			if (LitShader() != null)
			{
				modelMat = null;
			}
		}
		return BodyMaterial();
	}


	/// <summary>The test rig's tablet check: held or not, its pose in the hand, where the fingers are.</summary>
	internal static System.Collections.Generic.List<string> TestHeld()
	{
		var r = new System.Collections.Generic.List<string>();
		Transform bone = HeldItem.BoneOn(true);
		bool held = model != null && !model.WasCollected && model.gameObject.activeInHierarchy;
		r.Add((held ? "PASS" : "FAIL") + " tablet model shown" + (held ? " at " + model.position.ToString("F2") : ""));
		if (!held || bone == null)
		{
			return r;
		}
		if (FingerGrip(bone, out Vector3 fa, out Vector3 fo, out Vector3 ba, out Vector3 bo))
		{
			r.Add("INFO tablet in the hand: the faces measured from the drawn hand (front " + fa.ToString("F2") + ", back " + ba.ToString("F2") + ")");
		}
		else
		{
			r.Add("INFO tablet: not in the left hand now");
		}
		return r;
	}

	/// <summary>The test rig's targets on the tablet: a home button by its label, a button of the strip under the
	/// screen by its name (Back, Home, a hint, "Zoom ... +"), or "screen:x,y" (cm from the screen's middle): its
	/// middle in the world and the front's outward way. Names lists what there is.</summary>
	internal static bool TestTarget(string name, out Vector3 at, out Vector3 normal, out string names)
	{
		at = normal = Vector3.zero;
		var all = new System.Text.StringBuilder();
		if (canvas == null || canvas.WasCollected || state != State.Held)
		{
			names = "the tablet isn't held";
			return false;
		}
		normal = -root.forward;
		RectTransform hit = null;
		if (name.StartsWith("screen:", StringComparison.OrdinalIgnoreCase))
		{
			string[] xy = name.Substring(7).Split(',');
			float s = VRRig.S * 0.01f;
			at = root.position + root.right * (float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture) * s)
				+ root.up * (float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture) * s);
			names = name;
			return true;
		}
		foreach (Item it in items)
		{
			all.Append(it.Name).Append(", ");
			if (it.T != null && it.T.gameObject.activeInHierarchy && string.Equals(it.Name, name, StringComparison.OrdinalIgnoreCase))
			{
				hit = it.Disc != null ? it.Disc.rectTransform : it.T;
			}
		}
		foreach (BarButton b in bar)
		{
			all.Append('[').Append(b.Name).Append("], ");
			if (hit == null && b.T != null && b.T.gameObject.activeInHierarchy && b.Name != null && (b.Name.Replace(" ", "").Equals(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)
				|| ((name == "zoom+" || name == "zoom-") && b.Name.IndexOf("Zoom", StringComparison.OrdinalIgnoreCase) >= 0 && b.Name.EndsWith(name.Substring(4), StringComparison.Ordinal))))
			{
				hit = b.T;
			}
		}
		all.Append("Home (under the screen), Back");
		if (hit == null && name.Equals("Back", StringComparison.OrdinalIgnoreCase) && backButton != null && backButton.T != null && backButton.T.gameObject.activeInHierarchy)
		{
			hit = backButton.T;
		}
		if (hit == null && name.Equals("Home", StringComparison.OrdinalIgnoreCase) && homeButton != null && !homeButton.WasCollected)
		{
			hit = homeButton;
		}
		names = all.ToString();
		if (hit == null)
		{
			return false;
		}
		at = hit.TransformPoint(hit.rect.center);
		return true;
	}

	/// <summary>The test rig: the tablet shows its home page now.</summary>
	internal static bool TestHome => home != null && !home.WasCollected && home.gameObject.activeInHierarchy;

	internal static string TestState => "tablet " + state + (TestHome ? ", home page" : "") + ", strip [" + (backButton != null && backButton.T != null && backButton.T.gameObject.activeInHierarchy ? "Back, " : "") + string.Join(", ", bar.ConvertAll(b => b.Name)) + "]";
}
