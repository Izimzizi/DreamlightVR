using System;
using UnityEngine;

namespace DreamlightVR;

// The drawn body's chest, for the phone that hangs in front of it (watch50, ChestPhone): its frame from the clone's
// bones each frame, and how far its front surface (skin, clothes or armour, whatever is outermost) stands out, measured
// on the body as drawn.
internal static partial class FullBody
{
	/// <summary>The drawn torso's frame: at the middle of the collarbones' roots, up from the bottom of the spine to
	/// there, forward the way the drawn body faces; length: bottom of the spine to that point. False without the
	/// body.</summary>
	internal static bool Chest(out Vector3 at, out Quaternion frame, out float length)
	{
		at = Vector3.zero;
		frame = Quaternion.identity;
		length = 0f;
		if (!HandsOn || armL == null || armR == null || armL.Clavicle == null || armR.Clavicle == null || armL.Upper == null || armR.Upper == null
			|| spine.Count == 0 || spine[0] == null || spine[0].WasCollected || player == null)
		{
			return false;
		}
		at = (armL.Clavicle.position + armR.Clavicle.position) * 0.5f;
		Vector3 up = at - spine[0].position;
		length = up.magnitude;
		if (length < 1e-4f)
		{
			return false;
		}
		up /= length;
		Vector3 f = Vector3.ProjectOnPlane(BodyForward(), up);
		if (f.sqrMagnitude < 1e-6f)
		{
			return false;
		}
		frame = Quaternion.LookRotation(f.normalized, up);
		return true;
	}

	/// <summary>
	/// How far the drawn body's front stands out from the torso's middle line (world), in the box in front of the chest
	/// from the torso's frame (Chest): its middle down from the frame's point by down, halfW to each side, halfH up and
	/// down. Only the body's own parts are counted (vertices weighted mostly to the spine, pelvis, neck or collarbones,
	/// where the mesh tells), so an arm across the chest as it is baked doesn't push it out.
	/// </summary>
	internal static bool ChestFront(float down, float halfW, float halfH, out float front, out string what)
	{
		front = 0f;
		what = "no body";
		Transform root = cloneGo != null && !cloneGo.WasCollected ? cloneGo.transform : null;
		if (root == null || !Chest(out Vector3 at, out Quaternion frame, out _))
		{
			return false;
		}
		Vector3 right = frame * Vector3.right, up = frame * Vector3.up, fwd = frame * Vector3.forward;
		Vector3 centre = at - up * down;
		int pieces = 0, counted = 0, weighted = 0;
		float best = float.MinValue;
		try
		{
			foreach (SkinnedMeshRenderer r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
			{
				if (r == null || r.sharedMesh == null || !r.gameObject.activeInHierarchy)
				{
					continue;
				}
				// which of its bones are the torso's
				var bones = r.bones;
				bool[] torso = new bool[bones != null ? bones.Length : 0];
				for (int b = 0; b < torso.Length; b++)
				{
					string n = bones[b] != null ? bones[b].name : "";
					torso[b] = n.Contains("Spine") || n.Contains("Pelvis") || n.Contains("Neck") || n.Contains("Clavicle") || n.EndsWith("Bip001", StringComparison.Ordinal);
				}
				BoneWeight[] w = null;
				try
				{
					w = r.sharedMesh.boneWeights;
				}
				catch
				{
					// not readable: every vertex counts
				}
				Mesh baked = new Mesh();
				try
				{
					r.BakeMesh(baked);
					Vector3[] v = baked.vertices;
					bool useW = w != null && w.Length == v.Length && torso.Length > 0;
					pieces++;
					Matrix4x4 m = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
					for (int i = 0; i < v.Length; i++)
					{
						Vector3 p = m.MultiplyPoint3x4(v[i]) - centre;
						if (Mathf.Abs(Vector3.Dot(p, right)) > halfW || Mathf.Abs(Vector3.Dot(p, up)) > halfH)
						{
							continue;
						}
						if (useW)
						{
							BoneWeight bw = w[i];
							float t = (Torso(torso, bw.boneIndex0) ? bw.weight0 : 0f) + (Torso(torso, bw.boneIndex1) ? bw.weight1 : 0f)
								+ (Torso(torso, bw.boneIndex2) ? bw.weight2 : 0f) + (Torso(torso, bw.boneIndex3) ? bw.weight3 : 0f);
							if (t < 0.5f)
							{
								continue;
							}
							weighted++;
						}
						float d = Vector3.Dot(p, fwd);
						counted++;
						if (d > best)
						{
							best = d;
						}
					}
				}
				finally
				{
					UnityEngine.Object.Destroy(baked);
				}
			}
		}
		catch (Exception ex)
		{
			what = "failed: " + ex.Message;
			return false;
		}
		if (counted == 0)
		{
			what = pieces + " body part(s), no surface in front of the chest there";
			return false;
		}
		front = best;
		what = counted + " surface points in " + pieces + " body part(s)" + (weighted > 0 ? " (the torso's own, by their bone weights)" : " (all of them: no bone weights readable)");
		return true;
	}

	private static bool Torso(bool[] torso, int i) => i >= 0 && i < torso.Length && torso[i];
}
