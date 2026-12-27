using System.Text;
using UnityEngine;

namespace DreamlightVR;

// Touch records (TouchStop): how far the touch point is from the drawn index finger's real tip, the skin as drawn now.
internal static partial class FullBody
{
	private static readonly SkinnedMeshRenderer[] tipSkin = new SkinnedMeshRenderer[2];
	private static Mesh gapMesh;

	/// <summary>The drawn body's facing (level), false without the body.</summary>
	public static bool Facing(out Vector3 f)
	{
		f = Vector3.forward;
		if (!HandsOn || armL == null || armR == null || armL.Upper == null || armR.Upper == null || player == null)
		{
			return false;
		}
		f = BodyForward();
		return true;
	}

	/// <summary>The gap between the touch point and the drawn index finger's furthest skin point (its skin baked now):
	/// a line for the log.</summary>
	public static string TipGap(bool left, Vector3 tip)
	{
		int side = left ? 0 : 1;
		Transform bone = tipBone[side];
		SkinnedMeshRenderer r = tipSkin[side];
		if (bone == null || bone.WasCollected || r == null || r.WasCollected)
		{
			return "no measured fingertip";
		}
		try
		{
			if (gapMesh == null)
			{
				gapMesh = Util.Keep(new Mesh());
			}
			r.BakeMesh(gapMesh, true);
			Vector3[] v = gapMesh.vertices;
			Transform rt = r.transform;
			Vector3 joint = bone.position;
			Vector3 dir = tip - joint;
			float len = dir.magnitude;
			if (len < 1e-4f)
			{
				return "touch point on the joint";
			}
			dir /= len;
			float best = float.MinValue;
			Vector3 far = tip;
			float reach = len + 0.03f * VRRig.S;
			foreach (Vector3 lv in v)
			{
				Vector3 w = rt.position + rt.rotation * lv;
				Vector3 d = w - joint;
				float along = Vector3.Dot(d, dir);
				if (d.sqrMagnitude > reach * reach || along < len * 0.4f || (d - dir * along).magnitude > 0.012f * VRRig.S)
				{
					continue;
				}
				if (along > best)
				{
					best = along;
					far = w;
				}
			}
			if (best == float.MinValue)
			{
				return "no skin along the finger";
			}
			float s = VRRig.S;
			var sb = new StringBuilder();
			sb.Append("touch point to the skin's furthest tip ").Append(((far - tip).magnitude * 100f / s).ToString("F1")).Append(" cm (")
				.Append(((best - len) * 100f / s).ToString("F1")).Append(" cm along the finger), on ").Append(bone.name)
				.Append(", joint to touch point ").Append((len * 100f / s).ToString("F1")).Append(" cm, the skin's scale ").Append(rt.lossyScale.x.ToString("F2"));
			return sb.ToString();
		}
		catch (System.Exception ex)
		{
			return "skin not read: " + ex.Message;
		}
	}
}
