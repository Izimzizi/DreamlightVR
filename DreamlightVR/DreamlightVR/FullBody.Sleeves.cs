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
}
