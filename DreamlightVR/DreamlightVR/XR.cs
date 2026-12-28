using System;

namespace DreamlightVR;

// The mod's OpenXR calls. They go to OwnXR, the mod's own bridge in managed code against the Khronos OpenXR loader
// (openxr_loader.dll).
internal static class XR
{
	public static void SetD3D11Device(IntPtr texture) => OwnXR.SetDeviceFromTexture(texture);

	/// <summary>Starts OpenXR; true = ready.</summary>
	public static bool Start()
	{
		OwnXR.Initialize();
		return OwnXR.Initialized;
	}

	public static void Cleanup() => OwnXR.Cleanup();

	public static float DisplayRefreshRate => OwnXR.DisplayRefreshRate;

	/// <summary>The runtime shows our frames and paces them (not with the headset off, once it stops the session).</summary>
	public static bool Running => OwnXR.Running;

	/// <summary>True once after the session or the refresh rate changed.</summary>
	public static bool TakePaceChange() => OwnXR.TakePaceChange();

	/// <summary>Poses are measured from the real floor (y = 0 there).</summary>
	public static bool HasFloor => OwnXR.HasFloor;

	public static void GetViewSize(int eye, out uint width, out uint height) => OwnXR.GetViewConfig(eye, out width, out height, out _, out _);

	public static void GetProjectionMatrix(int eye, float[] m, float near, float far) => OwnXR.GetProjectionMatrix(eye, m, near, far);

	/// <summary>Waits for the next frame (xrWaitFrame) and locates the eyes for it. Main thread.</summary>
	public static void WaitFrame() => OwnXR.WaitFrame();

	/// <summary>The display time (XrTime, ns) of the frame being drawn; > 0 = tracking.</summary>
	public static long DisplayTime => OwnXR.DisplayTime;

	public static void GetEyePose(int eye, float[] pos, float[] ori) => OwnXR.GetEyePose(eye, pos, ori);

	public static void GetHandPose(int hand, float[] pos, float[] ori, long time) => OwnXR.GetHandPose(hand, pos, ori, time);

	public static bool GetAimInGrip(int hand, float[] pos, float[] ori) => OwnXR.GetAimInGrip(hand, pos, ori);

	/// <summary>Hands the drawn eye textures to the bridge, which submits them on the render thread.</summary>
	public static void Submit(IntPtr left, IntPtr right) => OwnXR.Submit(left, right);

	public static float Trigger(int hand) => TestRig.Trigger(hand) ?? OwnXR.Trigger(hand);

	public static float Grip(int hand) => TestRig.Grip(hand) ?? OwnXR.Grip(hand);

	public static bool TriggerTouch(int hand, out bool has) => OwnXR.TriggerTouch(hand, out has);

	public static bool ThumbTouch(int hand, out bool has) => OwnXR.ThumbTouch(hand, out has);

	public static bool Primary(int hand) => TestRig.Primary(hand) ?? OwnXR.Primary(hand);

	public static bool Secondary(int hand) => TestRig.Secondary(hand) ?? OwnXR.Secondary(hand);

	public static bool StickClick(int hand) => TestRig.StickClick(hand) ?? OwnXR.StickClick(hand);

	public static void Stick(int hand, out float x, out float y)
	{
		// (the test rig's stick while a test script runs)
		if (!TestRig.Stick(hand, out x, out y))
		{
			OwnXR.Stick(hand, out x, out y);
		}
	}

	public static void Haptic(int hand, float amplitude, float seconds) => OwnXR.Haptic(hand, amplitude, seconds);
}
