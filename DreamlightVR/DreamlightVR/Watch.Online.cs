using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// Online: a small dot at the display's top left corner while the game's online icon shows (HudMenu._onlineIconCG,
// its canvas group's alpha; the dot takes the icon's own colour). The player selector and the report button stay
// menus.
internal static partial class Watch
{
	private static Transform onlineDot;
	private static Color onlineColour = UiLook.SoftInk;
	private static bool onlineWas;

	private static void OnlineTick()
	{
		bool online = false;
		try
		{
			CanvasGroup cg = hud != null && !hud.WasCollected ? hud._onlineIconCG : null;
			online = cg != null && cg.gameObject.activeInHierarchy && cg.alpha > 0.5f;
			if (online && !onlineWas)
			{
				Image ico = cg.GetComponentInChildren<Image>(false);
				if (ico != null && ico.color.a > 0.1f)
				{
					onlineColour = ico.color;
				}
			}
		}
		catch
		{
		}
		if (online != onlineWas)
		{
			onlineWas = online;
			Plugin.L.LogInfo("Watch: " + (online ? "online: the dot on the display" : "offline"));
		}
		if (!online || spot == null || spot.WasCollected)
		{
			if (onlineDot != null && !onlineDot.WasCollected && onlineDot.gameObject.activeSelf)
			{
				onlineDot.gameObject.SetActive(false);
			}
			return;
		}
		if (onlineDot == null || onlineDot.WasCollected)
		{
			GameObject g = new GameObject("VR_WatchOnline");
			g.layer = UiPass.Layer;
			onlineDot = g.transform;
			Dot(onlineDot, "Ring", 1f, UiLook.Frame, 3060);
			Dot(onlineDot, "Dot", 0.7f, onlineColour, 3061);
		}
		if (onlineDot.parent == null || onlineDot.parent.Pointer != spot.Pointer)
		{
			onlineDot.SetParent(spot, false);
		}
		onlineDot.gameObject.SetActive(true);
		float d = faceHalfW * 0.45f;
		onlineDot.localPosition = new Vector3(-faceHalfW * 0.6f, faceHalfH - faceHalfW * 0.45f, -0.0005f);
		onlineDot.localRotation = Quaternion.identity;
		onlineDot.localScale = new Vector3(d, d, d);
	}
}
