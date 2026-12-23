using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// The game's own open boxes the crate can be ([UI] PotCrateLook), and how one is made to measure: as wide inside as
// asked, with boards as thin as asked. The game's boxes are toys with thick boards (the wooden box is 58 cm wide inside
// with boards of 6 to 9 cm); everything outside of the hollow is pressed together towards it, the hollow stays.
internal static partial class Backpack
{
	private sealed class BoxModel
	{
		// its prefab: of an item, or by its own address
		public int Item;
		public string Address, Mesh;
		// as the mesh is made: the hollow's middle, size, floor and rim; its boards at the ends (x) and sides (z)
		public float X, Z, W, D, Floor, Rim, WallX, WallZ;
		// the crate made of it, for its width inside
		public float DeepFor, SideFor;
	}

	private static readonly BoxModel woodenBox = new BoxModel
	{
		Item = 31500497, Mesh = "WoodenBox", X = -0.5f, Z = -0.5f, W = 0.577f, D = 0.577f, Floor = 0.06f, Rim = 0.365f, WallX = 0.061f, WallZ = 0.061f, DeepFor = 0.529f, SideFor = 1f
	};
	// (furniture "WoodenBox01", 40001246: the model alone, the furniture loads it from here)
	private static readonly BoxModel plankBox = new BoxModel
	{
		Address = "c2fa699cc2f373047ae4bee52abd7f7b", Mesh = "FlowerBox_Empty", W = 0.408f, D = 0.278f, Floor = 0.01f, Rim = 0.154f, WallX = 0.04f, WallZ = 0.014f, DeepFor = 0.44f, SideFor = 0.8f
	};

	private static BoxModel BoxOf(string look) => look == "Game" ? woodenBox : look == "Planks" ? plankBox : null;

	private static GameObject BoxPrefab(string look, out bool ready)
	{
		BoxModel m = BoxOf(look);
		ready = true;
		return m == null ? null : PotPrefab(m.Address ?? PrefabOf(m.Item), out ready);
	}

	private static Mesh BoxMesh(out MeshRenderer of)
	{
		of = null;
		BoxModel m = BoxOf(crateAs.Look);
		GameObject prefab = BoxPrefab(crateAs.Look, out _);
		if (prefab == null)
		{
			return null;
		}
		foreach (MeshRenderer r in prefab.GetComponentsInChildren<MeshRenderer>(true))
		{
			Mesh mesh = r == null ? null : r.GetComponent<MeshFilter>()?.sharedMesh;
			if (mesh != null && (mesh.name.Contains(m.Mesh) || r.name.Contains(m.Mesh)))
			{
				of = r;
				return mesh;
			}
		}
		return null;
	}

	// one crate, always the same size: this wide inside (real metres)
	private static CrateBox CrateOne()
	{
		BoxModel m = BoxOf(crateAs.Look);
		float w = crateAs.Wide;
		if (m == null || Gone(BoxMesh(out _)))
		{
			return new CrateBox { W = w, D = w, Deep = w * woodenBox.DeepFor, Wall = Board, Under = Board };
		}
		var b = new CrateBox { W = w, D = w * m.SideFor, Deep = w * m.DeepFor };
		Vector3 k = BoxScale(m, b);
		b.Wall = Mathf.Min(crateAs.Thick, Mathf.Max(m.WallX * k.x, m.WallZ * k.z));
		b.Under = Mathf.Min(crateAs.Thick, m.Floor * k.y);
		return b;
	}

	private static Vector3 BoxScale(BoxModel m, CrateBox b) => new Vector3(b.W / m.W, b.Deep / (m.Rim - m.Floor), b.D / m.D);

	// the game's box as this crate, its rim at the crate's own zero
	private static void BoxBuild(CrateBox b, Mesh box, MeshRenderer of)
	{
		BoxModel m = BoxOf(crateAs.Look);
		Vector3 k = BoxScale(m, b);
		// how much of each board is left
		var thin = new Vector3(Mathf.Min(1f, crateAs.Thick / (m.WallX * k.x)), Mathf.Min(1f, crateAs.Thick / (m.Floor * k.y)), Mathf.Min(1f, crateAs.Thick / (m.WallZ * k.z)));
		Mesh made = box;
		if (thin != Vector3.one)
		{
			try
			{
				made = Thinner(box, m, thin);
				crateMeshes.Add(made);
			}
			catch (Exception ex)
			{
				made = box;
				Plugin.L.LogInfo("Crate: its boards can't be made thinner (" + ex.Message + "): as the game has them");
			}
		}
		GameObject g = new GameObject("Box");
		g.layer = 0;
		g.transform.SetParent(crateBoards, false);
		g.transform.localScale = k;
		g.transform.localPosition = b.Rim - Vector3.Scale(new Vector3(m.X, m.Rim, m.Z), k);
		g.AddComponent<MeshFilter>().sharedMesh = made;
		g.AddComponent<MeshRenderer>().sharedMaterials = Still(of.sharedMaterials);
		Plugin.L.LogInfo("Crate: the game's " + box.name + ": the model " + box.bounds.size.ToString("F2") + " m, inside " + m.W.ToString("F2") + " x " + m.D.ToString("F2") + " x " + (m.Rim - m.Floor).ToString("F2") + ", boards " + m.WallX.ToString("F3") + " / " + m.WallZ.ToString("F3")
			+ "; drawn x" + k.ToString("F2") + ", boards then " + (m.WallX * k.x).ToString("F3") + " / " + (m.WallZ * k.z).ToString("F3") + (made == box ? ", as they are" : ", made x" + thin.ToString("F2")));
	}

	private static Mesh Thinner(Mesh box, BoxModel m, Vector3 thin)
	{
		if (box.subMeshCount != 1)
		{
			throw new NotSupportedException(box.subMeshCount + " parts");
		}
		MeshShape s = ShapeOf(box);
		if (s.V == null || s.V.Length != box.vertexCount)
		{
			throw new NotSupportedException(s.How);
		}
		var v = new Vector3[s.V.Length];
		for (int i = 0; i < v.Length; i++)
		{
			Vector3 p = s.V[i];
			p.x = m.X + Press(p.x - m.X, m.W * 0.5f, thin.x);
			p.z = m.Z + Press(p.z - m.Z, m.D * 0.5f, thin.z);
			p.y = p.y < m.Floor ? m.Floor - (m.Floor - p.y) * thin.y : p.y;
			v[i] = p;
		}
		Mesh made = new Mesh { name = "VR_" + box.name };
		made.vertices = v;
		// (what else a corner carries, as it is: the game's models keep their normals in the tangents)
		Vector4[] a = Corners(box, VertexAttribute.Normal);
		if (a != null)
		{
			made.normals = Array.ConvertAll(a, q => new Vector3(q.x, q.y, q.z));
		}
		a = Corners(box, VertexAttribute.Tangent);
		if (a != null)
		{
			made.tangents = a;
		}
		a = Corners(box, VertexAttribute.Color);
		if (a != null)
		{
			made.colors = Array.ConvertAll(a, q => new Color(q.x, q.y, q.z, q.w));
		}
		a = Corners(box, VertexAttribute.TexCoord0);
		if (a != null)
		{
			made.uv = Array.ConvertAll(a, q => new Vector2(q.x, q.y));
		}
		made.triangles = s.T;
		made.RecalculateBounds();
		return made;
	}

	private static float Press(float d, float half, float by) => Mathf.Abs(d) <= half ? d : Mathf.Sign(d) * (half + (Mathf.Abs(d) - half) * by);

	private static Vector4[] Corners(Mesh m, VertexAttribute what)
	{
		if (!m.HasVertexAttribute(what))
		{
			return null;
		}
		VertexAttributeFormat f = m.GetVertexAttributeFormat(what);
		int size = f == VertexAttributeFormat.Float32 ? 4 : f == VertexAttributeFormat.Float16 ? 2 : f == VertexAttributeFormat.SNorm8 || f == VertexAttributeFormat.UNorm8 ? 1 : throw new NotSupportedException(what + " as " + f);
		int stream = m.GetVertexAttributeStream(what), at = m.GetVertexAttributeOffset(what), stride = m.GetVertexBufferStride(stream), dim = Mathf.Min(4, m.GetVertexAttributeDimension(what));
		byte[] b = BytesOf(m.GetVertexBuffer(stream));
		var r = new Vector4[m.vertexCount];
		var q = new float[4];
		for (int i = 0; i < r.Length; i++)
		{
			q[0] = q[1] = q[2] = 0f;
			q[3] = what == VertexAttribute.Color ? 1f : 0f;
			for (int k = 0; k < dim; k++)
			{
				int o = i * stride + at + k * size;
				q[k] = f == VertexAttributeFormat.Float32 ? BitConverter.ToSingle(b, o) : f == VertexAttributeFormat.Float16 ? (float)BitConverter.ToHalf(b, o) : f == VertexAttributeFormat.UNorm8 ? b[o] / 255f : Math.Max(-1f, (sbyte)b[o] / 127f);
			}
			r[i] = new Vector4(q[0], q[1], q[2], q[3]);
		}
		return r;
	}
}
