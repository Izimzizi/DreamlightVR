using System;
using System.Text;
using UnityEngine;

namespace DreamlightVR;

// Record only (watch40): sleeves over the watch. Each time the body is built (a character or an outfit), the worn
// pieces skinned to the left forearm, whether their meshes can be read, and - baked as posed now - how far the
// outermost cloth is from the forearm's axis (forearm bone to hand bone) at the watch's place (near the wrist) and
// at mid forearm, to know how far out a watch would have to sit to show over them.
internal static partial class FullBody
{
	private static void SleeveRecord()
	{
		try
		{
			Transform fore = null, hand = null;
			foreach (Transform t in visualRoot.GetComponentsInChildren<Transform>(true))
			{
				if (t == null)
				{
					continue;
				}
				if (fore == null && t.name.EndsWith("L Forearm", StringComparison.Ordinal))
				{
					fore = t;
				}
				else if (hand == null && t.name.EndsWith("L Hand", StringComparison.Ordinal))
				{
					hand = t;
				}
			}
			if (fore == null || hand == null)
			{
				Plugin.L.LogInfo("Sleeves: no left forearm / hand bone found under " + visualRoot.name);
				return;
			}
			Vector3 a = fore.position, b = hand.position;
			Vector3 axis = b - a;
			float len = axis.magnitude;
			axis /= Mathf.Max(len, 1e-6f);
			StringBuilder sb = new StringBuilder("Sleeves: left forearm " + (len * 100f).ToString("F1") + " cm (" + fore.name + " to " + hand.name + ");");
			foreach (SkinnedMeshRenderer r in visualRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
			{
				if (r == null || r.bones == null)
				{
					continue;
				}
				bool onFore = false;
				foreach (Transform bone in r.bones)
				{
					if (bone != null && (bone == fore || bone.name.Contains("L Forearm") || bone.name.Contains("foreArm_twist_L")))
					{
						onFore = true;
						break;
					}
				}
				if (!onFore)
				{
					continue;
				}
				Mesh src = r.sharedMesh;
				sb.Append(" [").Append(r.name).Append(": mesh ").Append(src != null ? src.name + (src.isReadable ? ", readable" : ", locked") : "none");
				Mesh baked = new Mesh();
				try
				{
					r.BakeMesh(baked);
					Vector3[] v = baked.vertices;
					Matrix4x4 m = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
					float wrist = 0f, mid = 0f;
					int nw = 0, nm = 0;
					for (int i = 0; i < v.Length; i++)
					{
						Vector3 p = m.MultiplyPoint3x4(v[i]) - a;
						float along = Vector3.Dot(p, axis) / Mathf.Max(len, 1e-6f);
						float out_ = (p - axis * Vector3.Dot(p, axis)).magnitude;
						// only the arm's own cloth: the combined body also has the torso and legs in that slice
						// (watch40's first record: 66 cm)
						if (out_ > 0.12f * VRRig.S)
						{
							continue;
						}
						if (Mathf.Abs(along - 0.85f) < 0.06f)
						{
							wrist = Mathf.Max(wrist, out_);
							nw++;
						}
						else if (Mathf.Abs(along - 0.5f) < 0.06f)
						{
							mid = Mathf.Max(mid, out_);
							nm++;
						}
					}
					sb.Append(", baked ").Append(v.Length).Append(" vertices; outermost from the axis: at the watch's place (85 %) ")
						.Append(nw > 0 ? (wrist * 100f).ToString("F1") + " cm" : "no cloth").Append(", mid forearm ").Append(nm > 0 ? (mid * 100f).ToString("F1") + " cm" : "no cloth");
				}
				catch (Exception ex)
				{
					sb.Append(", not baked (").Append(ex.Message).Append(')');
				}
				finally
				{
					UnityEngine.Object.Destroy(baked);
				}
				sb.Append(']');
			}
			Plugin.L.LogInfo(sb.ToString());
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Sleeves: " + ex.Message);
		}
	}

	/// <summary>Counts the body's builds (a character or an outfit): the armband measures again on a new one.</summary>
	internal static int Builds;

	/// <summary>
	/// The armband's lift (Watch): on the drawn body baked as posed now, the outermost surface (skin or cloth) round
	/// the left forearm between from and to (shares of its length from the elbow), in 12 sectors round its line, as
	/// shares of the forearm's length. back: the most in the 70 degree cone round outWorld (the way the armband's face
	/// points); round: the middle sector's (the strap's radius; a sector reaching the body beside the arm doesn't move
	/// it), never under back. Only surface within 0.45 forearm lengths of the line is taken.
	/// </summary>
	internal static bool ArmReach(Vector3 outWorld, float from, float to, out float back, out float round, out string what)
	{
		back = round = 0f;
		what = "no body";
		// the drawn body (the clone): posed where you see it; the game's own hand bones are moved for the fingers
		// (watch41's test run: its forearm measured 57 and 61 cm, forearm bone to hand bone)
		Transform root = cloneGo != null && !cloneGo.WasCollected ? cloneGo.transform : null;
		if (root == null)
		{
			return false;
		}
		try
		{
			Transform fore = null, hand = null;
			foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
			{
				if (t == null)
				{
					continue;
				}
				if (fore == null && t.name.EndsWith("L Forearm", StringComparison.Ordinal))
				{
					fore = t;
				}
				else if (hand == null && t.name.EndsWith("L Hand", StringComparison.Ordinal))
				{
					hand = t;
				}
			}
			if (fore == null || hand == null)
			{
				what = "no left forearm / hand bone";
				return false;
			}
			Vector3 a = fore.position, axis = hand.position - a;
			float len = axis.magnitude;
			if (len < 1e-4f)
			{
				return false;
			}
			axis /= len;
			Vector3 o = Vector3.ProjectOnPlane(outWorld, axis).normalized;
			Vector3 o2 = Vector3.Cross(axis, o);
			float[] sector = new float[12];
			int pieces = 0, count = 0;
			foreach (SkinnedMeshRenderer r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
			{
				if (r == null || r.bones == null)
				{
					continue;
				}
				bool onFore = false;
				foreach (Transform bone in r.bones)
				{
					if (bone != null && (bone == fore || bone.name.Contains("L Forearm") || bone.name.Contains("foreArm_twist_L")))
					{
						onFore = true;
						break;
					}
				}
				if (!onFore)
				{
					continue;
				}
				pieces++;
				Mesh baked = new Mesh();
				try
				{
					r.BakeMesh(baked);
					Vector3[] v = baked.vertices;
					Matrix4x4 m = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
					for (int i = 0; i < v.Length; i++)
					{
						Vector3 p = m.MultiplyPoint3x4(v[i]) - a;
						float along = Vector3.Dot(p, axis) / len;
						if (along < from || along > to)
						{
							continue;
						}
						Vector3 rv = p - axis * (along * len);
						float d = rv.magnitude / len;
						if (d > 0.45f)
						{
							continue;
						}
						count++;
						float ang = Mathf.Atan2(Vector3.Dot(rv, o2), Vector3.Dot(rv, o)) * Mathf.Rad2Deg;
						int k = ((int)Mathf.Floor((ang + 375f) / 30f)) % 12;
						sector[k] = Mathf.Max(sector[k], d);
						if (Mathf.Abs(ang) < 35f)
						{
							back = Mathf.Max(back, d);
						}
					}
				}
				finally
				{
					UnityEngine.Object.Destroy(baked);
				}
			}
			float[] sorted = (float[])sector.Clone();
			Array.Sort(sorted);
			round = Mathf.Max(back, sorted[6]);
			StringBuilder sb = new StringBuilder();
			foreach (float d in sector)
			{
				sb.Append(sb.Length > 0 ? " " : "").Append((d * len * 100f).ToString("F1"));
			}
			what = pieces + " pieces, " + count + " points, forearm " + (len * 100f).ToString("F1") + " cm: in front " + (back * len * 100f).ToString("F1") + " cm, round "
				+ (round * len * 100f).ToString("F1") + " cm (sectors from the front, game units x 100: " + sb + ")";
			return back > 0f;
		}
		catch (Exception ex)
		{
			what = ex.Message;
			return false;
		}
	}

	/// <summary>The game's bone of that name under the character (Watch: the armband's outward way on the game's arm).</summary>
	internal static Transform GameBone(string name)
	{
		if (visualRoot == null || visualRoot.WasCollected)
		{
			return null;
		}
		foreach (Transform t in visualRoot.GetComponentsInChildren<Transform>(true))
		{
			if (t != null && t.name == name)
			{
				return t;
			}
		}
		return null;
	}
}
