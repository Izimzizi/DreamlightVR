using TMPro;
using UnityEngine;

namespace DreamlightVR;

// Every notice the mod shows (the backpack's "no", the notes from the watch) goes through here, so all follow
// [UI] NoticeLook: Toast (the game's notice band, Toast.cs; light text; in over a second, 2 s, out over a second) or
// Cloud (the tool wheel's purple cloud behind the text, Backpack.CoverTexts; white text; 2 s, out over the last
// 0.4 s). The look is taken when a notice is made.
internal sealed class Notice
{
	private Toast toast;
	private object cloud;
	private float shownAt, until;

	/// <summary>The look for a notice made now; its text, a TextMeshPro in parent, is covered (+z is further away).
	/// The old one (if any) is replaced; shownAt is kept when keep is set (the same notice shown again).</summary>
	public static Notice Behind(Notice old, Transform parent, int queue, TextMeshPro text, bool keep)
	{
		float now = Time.unscaledTime;
		float at = keep && old != null ? old.shownAt : now;
		old?.Destroy();
		var n = new Notice { shownAt = at };
		if (Plugin.NoticeLook.Value == "Cloud")
		{
			n.cloud = Backpack.NoticeCloud(parent, queue + 1, text);
			n.until = now + 2f;
		}
		else
		{
			n.toast = Toast.Behind(null, parent, queue, Backpack.NoticeBox(text));
			n.until = now + 2f + 2f * Toast.FadeTime;
		}
		return n;
	}

	public bool Done => Time.unscaledTime >= until;

	/// <summary>Each frame: its text and back faded as the look fades them; how visible it is.</summary>
	public float Tick(TextMeshPro text)
	{
		float now = Time.unscaledTime;
		float a = cloud != null ? Mathf.Clamp01((until - now) / 0.4f) : Toast.Alpha(shownAt, until, now);
		if (text != null)
		{
			text.color = UiLook.Faded(cloud != null ? Color.white : UiLook.Frame, a);
		}
		toast?.Fade(a);
		Backpack.NoticeCloudFade(cloud, a);
		return a;
	}

	public void Destroy()
	{
		toast?.Destroy();
		toast = null;
		Backpack.NoticeCloudDestroy(cloud);
		cloud = null;
	}
}
