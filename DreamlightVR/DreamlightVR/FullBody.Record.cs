using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DreamlightVR;

// Record only (watch24): the arms came out mangled after a garment was put on, twice, and waiting for the game's
// animation to end (watch23) didn't help, so the cause is not known yet. Around every build of the clone this logs
// the arm chains (clavicle, upper arm, forearm, twist bones, hand) of the game's character and of the clone: bone
// names, local rotations and lengths; the clone's measured arm lengths; the bones the drawn body brought that the
// build before didn't have, and where they hang; and what the hands held (an item, a present's gift bag, the watch).
// "before" is the clone being thrown away, "built" the new one as built, "after" the new one 2 s later, posed and
// moved by the IK. [Body] Rebuild body in the VR settings builds it again by hand.
internal static partial class FullBody
{
	private static readonly HashSet<string> bonesBefore = new HashSet<string>();
	private static float recordAfterAt = -1f;
	private static int records;

	/// <summary>The VR settings' "Rebuild body": the clone thrown away, built again at the next check.</summary>
	public static void RebuildByHand()
	{
		Destroy("rebuilt from the VR settings");
		checkAt = 0f;
	}

	private static void RecordArms(string when)
	{
		if (!built || records > 30 || armL == null || armR == null)
		{
			return;
		}
		records++;
		try
		{
			var game = new Dictionary<IntPtr, Transform>();
			foreach ((Transform g, Transform c) in pairs)
			{
				if (g != null && c != null)
				{
					game[c.Pointer] = g;
				}
			}
			foreach (Arm a in new[] { armL, armR })
			{
				var sb = new StringBuilder();
				sb.Append("Full body record (").Append(when).Append(") ").Append(a.Left ? "left" : "right").Append(" arm:");
				var chain = new List<Transform> { a.Clavicle, a.Upper, a.Lower };
				chain.AddRange(a.Twist);
				chain.Add(a.Hand);
				foreach (Transform c in chain)
				{
					if (c == null)
					{
						continue;
					}
					game.TryGetValue(c.Pointer, out Transform g);
					sb.Append(" | ").Append(c.name).Append(" (under ").Append(c.parent != null ? c.parent.name : "-").Append(")");
					sb.Append(" copy ").Append(c.localEulerAngles.ToString("F0")).Append(" len ").Append(c.localPosition.magnitude.ToString("F3"));
					if (g != null && !g.WasCollected)
					{
						sb.Append(", game ").Append(g.localEulerAngles.ToString("F0")).Append(" len ").Append(g.localPosition.magnitude.ToString("F3"));
						if (g.localScale != Vector3.one)
						{
							sb.Append(" scale ").Append(g.localScale.ToString("F2"));
						}
					}
				}
				if (a.Upper != null && a.Lower != null && a.Hand != null)
				{
					sb.Append(" | measured upper ").Append((a.Lower.position - a.Upper.position).magnitude.ToString("F3"))
						.Append(" fore ").Append((a.Hand.position - a.Lower.position).magnitude.ToString("F3"));
				}
				Plugin.L.LogInfo(sb.ToString());
			}
			Plugin.L.LogInfo("Full body record (" + when + "): held item '" + HeldItem.HeldName + "', busy " + HeldItem.PlayerBusy()
				+ ", backpack " + Backpack.RecordHands() + ", menu " + Game.InMenu);
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Full body record (" + when + ") failed: " + ex.Message);
		}
	}

	// the drawn body's bones new since the build before, and where they hang
	private static void RecordNewBones()
	{
		try
		{
			var now = new HashSet<string>();
			var added = new List<string>();
			foreach (Piece p in pieces)
			{
				if (p.Src == null || p.Src.WasCollected)
				{
					continue;
				}
				foreach (Transform b in p.Src.bones)
				{
					if (b == null || !now.Add(b.name))
					{
						continue;
					}
					if (bonesBefore.Count > 0 && !bonesBefore.Contains(b.name))
					{
						added.Add(b.name + " (under " + (b.parent != null ? b.parent.name : "-") + ", mesh " + p.Src.sharedMesh.name + ")");
					}
				}
			}
			Plugin.L.LogInfo("Full body record: the drawn meshes use " + now.Count + " bones" + (bonesBefore.Count == 0 ? " (first build)"
				: "; new since the build before: " + (added.Count == 0 ? "none" : string.Join(", ", added))
				+ "; gone: " + string.Join(", ", new List<string>(bonesBefore).FindAll(n => !now.Contains(n)))));
			bonesBefore.Clear();
			bonesBefore.UnionWith(now);
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Full body record: bones failed: " + ex.Message);
		}
	}

	private static void RecordBuilt()
	{
		RecordNewBones();
		RecordArms("built");
		recordAfterAt = Time.unscaledTime + 2f;
	}

	// Tick: the new clone 2 s after its build, as the IK moves it
	private static void RecordTick()
	{
		if (recordAfterAt > 0f && Time.unscaledTime >= recordAfterAt)
		{
			recordAfterAt = -1f;
			RecordArms("after");
		}
	}
}
