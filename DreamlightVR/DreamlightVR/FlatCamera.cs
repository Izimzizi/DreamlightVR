using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

/// <summary>
/// The game's flat camera (the one that draws to the window) must not draw the scene a third time: the VR eyes do.
/// The game camera is made a URP Overlay camera, which draws nothing outside a camera stack (so neither do cameras the
/// game stacks on it; asking an overlay camera for its stack only makes URP log a warning, each time). The layers it drew
/// are remembered: what the eyes draw (SceneMask).
/// </summary>
internal static class FlatCamera
{
	// every silenced camera and the layers it drew
	private static readonly Dictionary<IntPtr, (Camera cam, int mask)> silenced = new Dictionary<IntPtr, (Camera, int)>();

	// the game camera's own post-processing flag, before anything of ours changed it
	private static readonly Dictionary<IntPtr, bool> gamePost = new Dictionary<IntPtr, bool>();

	private static bool logged;

	/// <summary>Before the eyes draw, every frame (the game may put things back).</summary>
	public static void Silence(Camera game)
	{
		if (game == null || game.WasCollected)
		{
			return;
		}
		try
		{
			UniversalAdditionalCameraData data = Util.UData(game);
			OriginalPostProcessing(game, data);
			// the game camera keeps its mask (the game changes it) but draws nothing as an overlay
			silenced[game.Pointer] = (game, game.cullingMask);
			if (data.renderType != CameraRenderType.Overlay)
			{
				data.renderType = CameraRenderType.Overlay;
				if (!logged)
				{
					logged = true;
					Plugin.L.LogInfo("Flat game camera switched off (the VR eyes draw the scene)");
				}
			}
		}
		catch (Exception ex)
		{
			if (!logged)
			{
				logged = true;
				Plugin.L.LogWarning("Could not switch the flat camera off: " + ex.Message);
			}
		}
	}

	/// <summary>The game camera's post-processing flag as the game set it (first value seen).</summary>
	public static bool OriginalPostProcessing(Camera game, UniversalAdditionalCameraData data)
	{
		if (game == null)
		{
			return true;
		}
		if (!gamePost.TryGetValue(game.Pointer, out bool post))
		{
			post = data == null || data.renderPostProcessing;
			gamePost[game.Pointer] = post;
		}
		return post;
	}

	/// <summary>A camera the mod stopped drawing to the window (or the game camera itself).</summary>
	public static bool IsFlat(Camera c)
	{
		return c != null && (silenced.ContainsKey(c.Pointer) || (Game.GameCam != null && c.Pointer == Game.GameCam.Pointer));
	}

	/// <summary>The layers the eyes draw: everything the silenced cameras drew (layer 0 always). [UI] HudOnScreen
	/// leaves the UI layer (5) to the VR screen unless world prompts take it.</summary>
	public static int SceneMask()
	{
		int mask = 0;
		foreach (var entry in silenced.Values)
		{
			if (entry.cam != null && !entry.cam.WasCollected)
			{
				mask |= entry.mask;
			}
		}
		if (Game.GameCam != null && !Game.GameCam.WasCollected)
		{
			mask |= Game.GameCam.cullingMask;
		}
		if (Plugin.HudOnScreen.Value && !WorldPrompts.Active)
		{
			mask &= ~(1 << 5);
		}
		return mask == 0 ? -1 : mask | 1;
	}
}
