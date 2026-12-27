using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace DreamlightVR;

// A recorder, only for tuning: the held spoon's way in the pot, 30 times a second, into dreamlightvr_spoon_record.txt. It changes
// nothing.
internal static partial class Backpack
{
	private const int PathMost = 4000000;

	private static readonly StringBuilder path = new StringBuilder();
	private static string pathFile;
	private static float pathAt;
	private static int pathWritten;
	private static Task pathTask = Task.CompletedTask;

	private static void PathNote(Hand h, Vector3 drawn, Quaternion drawnTurn, ScoopRule.Event what)
	{
		if (pathWritten > PathMost || Time.unscaledTime < pathAt && what is ScoopRule.Event.None or ScoopRule.Event.Catch)
		{
			return;
		}
		pathAt = Time.unscaledTime + 0.032f;
		SpoonFree(h, out Vector3 tip, out Quaternion turn);
		// (the hand's, as before; at the end what the pot made of it)
		Vector3 bowl = FromSoup(tip) + turn * spoonHold.BowlSpot, drawnAxis = drawnTurn * Vector3.up, late = spoonHold.Behind;
		Vector3 up = turn * spoonHollow, axis = turn * Vector3.up;
		path.Append(FormattableString.Invariant($"{Time.unscaledTime:F3} bowl {bowl.x:F3} {bowl.y:F3} {bowl.z:F3} hollow {up.x:F2} {up.y:F2} {up.z:F2} handle {axis.x:F2} {axis.y:F2} {axis.z:F2} turned {spoonSweep:F0} speed {circling.Speed:F2} round {circling.Roundness:F2} {(potStir.Round ? "stirs" : potStir.Free ? "free" : "back")} near {(scoopNear != null ? ScoopGap(scoopNear) : -1f):F3} {(scoop.Loaded ? scoop.Away ? "out" : "on" : "empty")} {what} drawn {drawn.x:F3} {drawn.y:F3} {drawn.z:F3} axis {drawnAxis.x:F2} {drawnAxis.y:F2} {drawnAxis.z:F2} {spoonHold.Now} behind {late.magnitude:F3} {(spoonHold.Touches ? "wall" : "-")}\n"));
		if (path.Length > 100000)
		{
			PathEnd();
		}
	}

	// (written on another thread)
	private static void PathEnd()
	{
		if (path.Length == 0)
		{
			return;
		}
		string text = path.Append("--\n").ToString();
		path.Clear();
		bool first = pathFile == null;
		string file = pathFile ??= Path.Combine(BepInEx.Paths.BepInExRootPath, "dreamlightvr_spoon_record.txt");
		pathWritten += text.Length;
		Task before = pathTask;
		pathTask = Task.Run(() =>
		{
			before.Wait();
			try
			{
				if (first)
				{
					File.WriteAllText(file, text);
				}
				else
				{
					File.AppendAllText(file, text);
				}
			}
			catch (Exception)
			{
			}
		});
	}
}
