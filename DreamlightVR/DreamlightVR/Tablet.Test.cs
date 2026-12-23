using System;
using UnityEngine;

namespace DreamlightVR;

// The test rig's view of the tablet: whether it is held and where its fingers are, its touch targets, its state.
internal static partial class Tablet
{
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

	/// <summary>The test rig's targets on the tablet: a home button by its label, a button of the strip under the
	/// screen by its name (Back, Home, a hint, "Zoom ... +"), or "screen:x,y" (cm from the screen's middle): its
	/// middle in the world and the front's outward way. Names lists what there is.</summary>
	internal static bool TestTarget(string name, out Vector3 at, out Vector3 normal, out string names)
	{
		at = normal = Vector3.zero;
		var all = new System.Text.StringBuilder();
		if (canvas == null || canvas.WasCollected || state != State.Held)
		{
			names = "the tablet isn't held";
			return false;
		}
		normal = -root.forward;
		RectTransform hit = null;
		if (name.StartsWith("screen:", StringComparison.OrdinalIgnoreCase))
		{
			string[] xy = name.Substring(7).Split(',');
			float s = VRRig.S * 0.01f;
			at = root.position + root.right * (float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture) * s)
				+ root.up * (float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture) * s);
			names = name;
			return true;
		}
		foreach (Item it in items)
		{
			all.Append(it.Name).Append(", ");
			if (it.T != null && it.T.gameObject.activeInHierarchy && string.Equals(it.Name, name, StringComparison.OrdinalIgnoreCase))
			{
				hit = it.Disc != null ? it.Disc.rectTransform : it.T;
			}
		}
		foreach (BarButton b in bar)
		{
			all.Append('[').Append(b.Name).Append("], ");
			if (hit == null && b.T != null && b.T.gameObject.activeInHierarchy && b.Name != null && (b.Name.Replace(" ", "").Equals(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)
				|| ((name == "zoom+" || name == "zoom-") && b.Name.IndexOf("Zoom", StringComparison.OrdinalIgnoreCase) >= 0 && b.Name.EndsWith(name.Substring(4), StringComparison.Ordinal))))
			{
				hit = b.T;
			}
		}
		all.Append("Home (under the screen), Back");
		if (hit == null && name.Equals("Back", StringComparison.OrdinalIgnoreCase) && backButton != null && backButton.T != null && backButton.T.gameObject.activeInHierarchy)
		{
			hit = backButton.T;
		}
		if (hit == null && name.Equals("Home", StringComparison.OrdinalIgnoreCase) && homeButton != null && !homeButton.WasCollected)
		{
			hit = homeButton;
		}
		names = all.ToString();
		if (hit == null)
		{
			return false;
		}
		at = hit.TransformPoint(hit.rect.center);
		return true;
	}

	/// <summary>The test rig: the tablet shows its home page now.</summary>
	internal static bool TestHome => home != null && !home.WasCollected && home.gameObject.activeInHierarchy;

	internal static string TestState => "tablet " + state + (TestHome ? ", home page" : "") + ", strip [" + (backButton != null && backButton.T != null && backButton.T.gameObject.activeInHierarchy ? "Back, " : "") + string.Join(", ", bar.ConvertAll(b => b.Name)) + "]";
}
