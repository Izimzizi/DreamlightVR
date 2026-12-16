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
}
