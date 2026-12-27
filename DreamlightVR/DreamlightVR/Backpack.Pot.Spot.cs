using System;
using System.Collections.Generic;
using System.Text;
using Definitions.Grid;
using Mdl.Avatar;
using Mdl.Grid;
using UnityEngine;
using UnityEngine.AI;

namespace DreamlightVR;

// Where you stand at the pot, and where the crate is.
//
// The game opens the cooking menu while it still walks you round to the front of the stove (PlayerTask.MoveAvatar ->
// PlayerAvatar.GoToPosition, counted in AvatarGoingSomewhere). Nothing of ours starts from that spot, or walks, before
// that walk is over.
//
// The crate's spot ([UI] PotCrateFree): the one from the settings if it is free, else the same on the other side, then
// closer to you. Free is what the game's own furniture grid says, the way it judges a piece of furniture you put down
// (GridExtensions.VerifyConflicts): the cell belongs to the grid, its floor isn't Void (outside the room, a wall), and
// nothing standing (layers Low, Medium, High) is on it but the stove. Rugs and paths don't count.
internal static partial class Backpack
{
	private static bool potStood;
	private static float potStandAt, potStillAt;
	private static Vector3 potStandFrom, potStandLast;
	// the spot taken, for these settings (real metres to the left of the way to the pot, and along it)
	private static (float Side, float Ahead, bool Free, float Wide) spotFor;
	private static float spotSide, spotAhead;
	private static bool spotKnown, spotRecorded;
	private const GridLayers Standing = GridLayers.Low | GridLayers.Medium | GridLayers.High;

	private static void StandReset()
	{
		potStood = spotKnown = spotRecorded = false;
		potStandAt = -1f;
	}

	// the game has walked you to the stove (or didn't need to)
	private static bool PotStands()
	{
		if (potStood)
		{
			return true;
		}
		PlayerAvatar me = Game.LocalPlayer;
		if (me == null || me.WasCollected)
		{
			return potStood = true;
		}
		Vector3 at = me.transform.position;
		float now = Time.unscaledTime;
		if (potStandAt < 0f)
		{
			potStandAt = potStillAt = now;
			potStandFrom = potStandLast = at;
		}
		bool going = me.AvatarGoingSomewhere;
		if (going || (at - potStandLast).sqrMagnitude > 1e-6f)
		{
			potStillAt = now;
		}
		potStandLast = at;
		// (with its walking still on it may be about to start)
		if (now - potStillAt < (me.MovementEnabled ? 0.8f : 0.2f) && now - potStandAt < 5f)
		{
			return false;
		}
		potStood = true;
		Plugin.L.LogInfo("Cooking: you stand at the stove " + (now - potStandAt).ToString("F1") + " s after the menu, the game walked you " + (at - potStandFrom).magnitude.ToString("F2") + " m" + (going ? "; still walking, waited long enough" : ""));
		return true;
	}

	private static Vector3 SpotAt(float side, float ahead)
	{
		float s = VRRig.S;
		return crateFrom + crateWay * (ahead * s) - Vector3.Cross(Vector3.up, crateWay) * (side * s);
	}

	// the crate's spot; its height is the caller's
	private static Vector3 CrateSpot()
	{
		var want = (Plugin.PotCrateSide.Value, Plugin.PotCrateForward.Value, Plugin.PotCrateFree.Value, crateAs.Wide);
		if (!spotKnown || !spotFor.Equals(want))
		{
			spotFor = want;
			spotKnown = true;
			spotSide = want.Item1;
			spotAhead = want.Item2;
			try
			{
				FindSpot();
			}
			catch (Exception ex)
			{
				spotSide = want.Item1;
				spotAhead = want.Item2;
				Plugin.L.LogWarning("Crate: looking for a free spot failed, it stands where the settings say: " + ex);
			}
		}
		return SpotAt(spotSide, spotAhead);
	}

	private static void FindSpot()
	{
		if (crateBoxes.Count == 0)
		{
			spotKnown = false;
			return;
		}
		CrateBox box = crateBoxes[0];
		var half = new Vector2(box.W * 0.5f + box.Wall, box.D * 0.5f + box.Wall);
		GridScript grid = potStall.GetComponentInParent<GridObjectScript>()?.GridScript;
		float side = spotFor.Side, ahead = spotFor.Ahead, out1 = side >= 0f ? 1f : -1f;
		var spots = new List<Vector2> { new Vector2(side, ahead), new Vector2(-side, ahead) };
		// (its middle at least so far from you that you don't stand in it)
		float beside = half.x + 0.3f;
		foreach (float a in new[] { ahead * 0.5f, 0f, -0.3f })
		{
			spots.Add(new Vector2(out1 * Mathf.Max(beside, Mathf.Abs(side)), a));
			spots.Add(new Vector2(-out1 * Mathf.Max(beside, Mathf.Abs(side)), a));
			spots.Add(new Vector2(out1 * beside, a));
			spots.Add(new Vector2(-out1 * beside, a));
		}
		spots.Add(new Vector2(0f, -half.y - 0.3f));
		int best = 0;
		float least = float.MaxValue;
		var say = new StringBuilder();
		for (int i = 0; i < spots.Count; i++)
		{
			float full = grid == null ? 0f : Taken(grid, SpotAt(spots[i].x, spots[i].y), half, out _);
			// (a corner over the edge of a cell isn't in the way)
			full = full <= 0.1f ? 0f : full;
			say.Append(i == 0 ? "" : ", ").Append(spots[i].x.ToString("F2")).Append('/').Append(spots[i].y.ToString("F2")).Append(' ').Append((full * 100f).ToString("F0")).Append('%');
			if (full < least - 0.001f)
			{
				least = full;
				best = i;
			}
		}
		bool look = spotFor.Free && grid != null;
		if (look)
		{
			spotSide = spots[best].x;
			spotAhead = spots[best].y;
		}
		Plugin.L.LogInfo("Crate: spot " + spotSide.ToString("F2") + " m left, " + spotAhead.ToString("F2") + " ahead" + (!spotFor.Free ? " (as set, not looked for)" : grid == null ? " (as set: this stove is on no grid)" : best == 0 ? " (as set, free)" : least > 0f ? " (none is free, the least taken)" : " (the one set isn't free)")
			+ "; you at " + crateFrom.ToString("F2") + ", the pot " + PotCentre.ToString("F2") + ", grid " + (grid == null ? "none" : grid.name + " of cells " + grid.TileSize.ToString("F2")) + "; left/ahead taken: " + say);
		if (Plugin.PickupRecord.Value && !spotRecorded)
		{
			spotRecorded = true;
			for (int i = 0; i < Mathf.Min(spots.Count, 6); i++)
			{
				RecordSpot(i, grid, SpotAt(spots[i].x, spots[i].y), half);
			}
		}
	}

	// how much of the crate's place is taken (0 to 1); 1 when a wall is between you and it
	private static float Taken(GridScript grid, Vector3 at, Vector2 half, out string why)
	{
		var seen = new List<string>();
		int full = 0;
		float s = VRRig.S;
		Vector3 right = Vector3.Cross(Vector3.up, crateWay);
		for (int i = 0; i < 25; i++)
		{
			Vector3 p = at + right * ((i % 5 - 2) * 0.42f * half.x * s) + crateWay * ((i / 5 - 2) * 0.42f * half.y * s);
			if (CellTaken(grid, p, false, out string w))
			{
				full++;
				if (!seen.Contains(w))
				{
					seen.Add(w);
				}
			}
		}
		why = string.Join(" + ", seen);
		float far = (at - crateFrom).magnitude;
		for (float d = 0.2f; d < far; d += 0.2f)
		{
			if (CellTaken(grid, Vector3.Lerp(crateFrom, at, d / far), true, out string w))
			{
				why = "on the way there: " + w;
				return 1f;
			}
		}
		return full / 25f;
	}

	private static bool CellTaken(GridScript grid, Vector3 p, bool floorOnly, out string why)
	{
		why = null;
		if (!grid.IsOnGrid(p, out GridPosition cell))
		{
			why = "off the grid";
			return true;
		}
		if (grid.GetFloorType(cell) == GridFloorType.Void)
		{
			why = "no floor";
			return true;
		}
		GridLayers l = floorOnly ? GridLayers.None : grid.GetLayersForPosition(ref cell);
		if ((l & Standing) != 0 && !OnlyStove(grid, cell))
		{
			why = "layers " + (int)l;
			return true;
		}
		return false;
	}

	// (how close to the stove itself is yours to set: its cells reach further than it does)
	private static bool OnlyStove(GridScript grid, GridPosition cell)
	{
		uint? stove = potStall.GetComponentInParent<GridObjectScript>()?.GridObject?.ID;
		var there = grid.Grid?.GetGridObjectsForPosition(ref cell);
		if (stove == null || there == null || there.Count == 0)
		{
			return false;
		}
		foreach (var o in there)
		{
			if (o.ID != stove)
			{
				return false;
			}
		}
		return true;
	}

	// only for the log, with [Diagnostics] PickupRecord: what the colliders and the walkable ground say of the same spot, once per visit
	private static void RecordSpot(int i, GridScript grid, Vector3 at, Vector2 half)
	{
		try
		{
			float s = VRRig.S;
			string why = "";
			float full = grid == null ? 0f : Taken(grid, at, half, out why);
			at.y = crateFrom.y;
			var hit = new StringBuilder();
			int n = 0;
			foreach (Collider c in Physics.OverlapBox(at + Vector3.up * (0.6f * s), new Vector3(half.x * s, 0.45f * s, half.y * s), Quaternion.LookRotation(crateWay, Vector3.up), -1, QueryTriggerInteraction.Ignore))
			{
				if (c != null && !c.transform.IsChildOf(Game.PlayerRoot) && n++ < 5)
				{
					hit.Append(n == 1 ? "" : ", ").Append(c.name).Append(" (").Append(LayerMask.LayerToName(c.gameObject.layer)).Append(')');
				}
			}
			bool near = NavMesh.SamplePosition(at, out NavMeshHit ground, 1f, NavMesh.AllAreas);
			bool wall = NavMesh.Raycast(crateFrom, at, out NavMeshHit edge, NavMesh.AllAreas);
			Plugin.L.LogInfo("Crate: record, spot " + i + " at " + at.ToString("F2") + ": grid " + (full * 100f).ToString("F0") + "% " + why + "; colliders " + n + ": " + hit + "; walkable ground " + (near ? (ground.position - at).magnitude.ToString("F2") + " m off" : "none") + ", way there " + (wall ? "ends after " + edge.distance.ToString("F2") : "clear"));
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Crate: record, spot " + i + " failed: " + ex.Message);
		}
	}
}
