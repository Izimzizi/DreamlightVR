using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// A long sleeve over the watch (watch48), [UI] WatchSleeve:
// - "Worn over the sleeve": the watch made wider round the forearm's line (its model and display meshes copied, each
//   point moved out from the line by the same share; along the line nothing moves), so its band's inside clears the
//   cloth round the arm and the back of its face clears the cloth under it, [UI] WatchSleeveGap mm above it. The pop-up
//   tracker, notes and timer stand on the face's spot, so they rise with it.
// - "Drawn over the sleeve": the watch stays on the skin, but is drawn pulled toward your head by the cloth's height
//   over its face (plus the gap, at most 4 cm), made smaller by the same share round your head: from there it looks
//   just as big and in the same place, and the sleeve, now behind it, can't hide it. What is really nearer than that
//   (the other hand, a tool, the tablet) still covers it. It can't: show the same depth to both eyes (it looks up to
//   that far nearer than the arm), and a finger right on the sleeve is behind it.
// - "Off": as the arm is.
// The cloth is measured on the drawn body as posed (FullBody.ArmReach: the outermost skin or cloth skinned to the left
// forearm, round the forearm's line) at the watch's place, once per body build (a character or an outfit) and on a
// change of the settings. A bare arm measures under the watch, so nothing changes there.
internal static partial class Watch
{
	private static int sleeveBuilds = -1;
	private static string sleeveKey = "";
	private static float sleeveRetryAt;
	// measured, in the watch frame's units: the cloth's height above the line under the face and round the arm, the face's
	// own height and the band's inside
	private static float clothBack, clothRound, faceHigh, bandIn;
	private static bool clothMeasured;
	private static Mesh wideModel, wideFace;
	private static Vector3 wideAt;
	private static float wideBy = 1f;

	/// <summary>Place: the meshes and the face's middle to draw (the watch's own, or widened over a sleeve).</summary>
	private static void SleeveMeshes(Transform hand, Transform lower, Vector3 axis, out Mesh useModel, out Mesh useFace, out Vector3 useAt)
	{
		useModel = model;
		useFace = faceMesh;
		useAt = faceAt;
		if (!placementLogged)
		{
			placementLogged = true;
			Plugin.L.LogInfo("Watch: placement (the watch's own keys, kept through the armband builds): along " + Plugin.WatchAlong.Value.ToString("F1") + " cm (WatchAlong2), out " + Plugin.WatchOut.Value.ToString("F1")
				+ " cm (WatchOut), round " + Plugin.WatchRound.Value.ToString("F1") + " cm (WatchRound), turned round the forearm " + Plugin.WatchRoll.Value.ToString("F0") + " (WatchRoll), tipped "
				+ Plugin.WatchTilt.Value.ToString("F0") + " (WatchTilt2), turned on its face " + Plugin.WatchSpin.Value.ToString("F0") + " (WatchSpin2), twist followed " + Plugin.WatchTwistFollow.Value.ToString("F0") + " %");
		}
		string choice = Plugin.WatchSleeve.Value;
		if (choice == "Off")
		{
			SleeveLog(choice, "off", 1f, 0f);
			return;
		}
		SleeveMeasure(hand, lower, axis);
		if (!clothMeasured || choice != "Worn over the sleeve")
		{
			return;
		}
		float gap = Plugin.WatchSleeveGap.Value * 0.001f * VRRig.S / Mathf.Max(1e-6f, frame.lossyScale.x);
		float by = 1f;
		if (bandIn > 1e-5f && clothRound > 0f)
		{
			by = Mathf.Max(by, (clothRound + gap) / bandIn);
		}
		float faceBack = faceHigh - 0.004f * VRRig.S / Mathf.Max(1e-6f, frame.lossyScale.x);
		if (faceBack > 1e-5f && clothBack > 0f)
		{
			by = Mathf.Max(by, (clothBack + gap) / faceBack);
		}
		by = Mathf.Min(by, 2.5f);
		if (by <= 1.005f)
		{
			SleeveLog(choice, "the cloth under the watch: nothing to widen", 1f, 0f);
			return;
		}
		if (wideModel == null || wideModel.WasCollected || Mathf.Abs(by - wideBy) > 0.004f || wideModelOf != model)
		{
			wideBy = by;
			wideModelOf = model;
			Widen(ref wideModel, model, axis, by);
			Widen(ref wideFace, faceMesh, axis, by);
			Vector3 along = axis * Vector3.Dot(faceAt, axis);
			wideAt = along + (faceAt - along) * by;
		}
		useModel = wideModel;
		useFace = wideFace;
		useAt = wideAt;
		SleeveLog(choice, "widened x" + by.ToString("F2"), by, 0f);
	}

	private static Mesh wideModelOf;
	private static bool placementLogged;

	// a copy of the mesh with every point moved out from the forearm's line (through the frame's middle) by the share
	private static void Widen(ref Mesh into, Mesh from, Vector3 axis, float by)
	{
		if (into != null && !into.WasCollected)
		{
			Object.Destroy(into);
		}
		into = Object.Instantiate(from);
		into.name = from.name + "_OverSleeve";
		Vector3[] v = into.vertices;
		for (int i = 0; i < v.Length; i++)
		{
			Vector3 along = axis * Vector3.Dot(v[i], axis);
			v[i] = along + (v[i] - along) * by;
		}
		into.vertices = v;
		into.RecalculateBounds();
	}

	// the cloth round the forearm at the watch's place, measured again on a new body build or a change of the model
	private static void SleeveMeasure(Transform hand, Transform lower, Vector3 axis)
	{
		string key = FullBody.Builds + "/" + (model != null ? model.GetInstanceID() : 0);
		if (key == sleeveKey || Time.unscaledTime < sleeveRetryAt)
		{
			return;
		}
		sleeveRetryAt = Time.unscaledTime + 2f;
		float unit = Mathf.Max(1e-6f, frame.lossyScale.x);
		// the face's height above the forearm's line and the band's inside (the least height of the model's points)
		Vector3 along = axis * Vector3.Dot(faceAt, axis);
		faceHigh = (faceAt - along).magnitude;
		bandIn = float.MaxValue;
		foreach (Vector3 p in model.vertices)
		{
			bandIn = Mathf.Min(bandIn, (p - axis * Vector3.Dot(p, axis)).magnitude);
		}
		// where the watch is along the forearm (a share from the forearm bone to the hand bone)
		Vector3 a = lower.position, h = hand.position;
		float len = (h - a).magnitude;
		Vector3 faceW = frame.TransformPoint(faceAt);
		float share = len > 1e-5f ? Vector3.Dot(faceW - a, (h - a) / len) / len : 0.85f;
		Vector3 outW = frame.TransformDirection(faceOut);
		clothMeasured = FullBody.ArmReach(outW, Mathf.Clamp(share - 0.06f, 0f, 1f), Mathf.Clamp(share + 0.06f, 0f, 1f), out float back, out float round, out string what);
		if (!clothMeasured)
		{
			Plugin.L.LogInfo("Watch: under a sleeve: the cloth not measured yet (" + what + ")");
			return;
		}
		sleeveKey = key;
		// ArmReach gives shares of the drawn forearm's length; the drawn body is the game's character's size
		clothBack = back * len / unit;
		clothRound = round * len / unit;
		float cm = unit * 100f / VRRig.S;
		Plugin.L.LogInfo("Watch: under a sleeve: measured at " + (share * 100f).ToString("F0") + " % of the forearm from the elbow: " + what + "; the cloth (or skin) " + (clothBack * cm).ToString("F1")
			+ " cm above the forearm's line under the face, " + (clothRound * cm).ToString("F1") + " cm round it; the watch's face " + (faceHigh * cm).ToString("F1") + " cm above it, its band's inside "
			+ (bandIn * cm).ToString("F1") + " cm; the face " + ((faceHigh - clothBack) * cm).ToString("F1") + " cm above the cloth as worn");
		sleeveLogKey = "";
	}

	private static string sleeveLogKey = "";

	private static void SleeveLog(string choice, string what, float by, float pulled)
	{
		string key = choice + "/" + what + "/" + (int)(by * 50f) + "/" + (int)(pulled * 500f);
		if (key == sleeveLogKey)
		{
			return;
		}
		sleeveLogKey = key;
		float cm = Mathf.Max(1e-6f, frame != null ? frame.lossyScale.x : 1f) * 100f / VRRig.S;
		float faceNow = faceHigh * by;
		Plugin.L.LogInfo("Watch: under a sleeve: " + choice + ", " + what + (clothMeasured ? "; the cloth " + (clothBack * cm).ToString("F1") + " cm above the forearm's line under the face, the face "
			+ (faceNow * cm).ToString("F1") + " cm, so " + ((faceNow - clothBack) * cm).ToString("F1") + " cm above the cloth" : "; the cloth not measured")
			+ (pulled > 0f ? "; drawn " + (pulled * 100f / VRRig.S).ToString("F1") + " cm toward your head" : ""));
	}

	/// <summary>Place, last: "Drawn over the sleeve" pulls the drawn watch toward the head, scaled round it.</summary>
	private static void SleevePull()
	{
		if (Plugin.WatchSleeve.Value != "Drawn over the sleeve" || !clothMeasured || drawn == null || VRRig.I == null || VRRig.I.Head == null)
		{
			return;
		}
		float unit = Mathf.Max(1e-6f, frame.lossyScale.x);
		float over = (clothBack - faceHigh) * unit;
		if (over <= 0f)
		{
			SleeveLog(Plugin.WatchSleeve.Value, "the face already above the cloth", 1f, 0f);
			return;
		}
		Vector3 eye = VRRig.I.Head.position;
		Vector3 p = drawn.position;
		float dist = (p - eye).magnitude;
		float pull = Mathf.Min(over + Plugin.WatchSleeveGap.Value * 0.001f * VRRig.S, 0.04f * VRRig.S);
		if (dist < pull * 2f)
		{
			return;
		}
		float k = 1f - pull / dist;
		drawn.position = eye + (p - eye) * k;
		drawn.localScale = Vector3.one * k;
		SleeveLog(Plugin.WatchSleeve.Value, "pulled", 1f, pull);
	}
}
