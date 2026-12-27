using System;
using UnityEngine;

namespace DreamlightVR;

// Cooking with your hands: where its short messages (why something was refused, that the cooking ended) stand. Never
// before your eyes as you turn, but still in the world, turned to where your head was when they came: just over the pot's
// card, or over the cook book when you are looking at that; "too far" some way ahead of you, as you have left the pot. If
// that fails, the message is where the backpack's are (NoSpot).
internal static partial class Backpack
{
	// the message shown now stands in a place of its own
	private static bool noStands, noteOverCard;
	private static Vector3 noteFoot;
	private static Quaternion noteTurn;
	private static float noteScale;

	private static void NoteStands(bool ahead)
	{
		try
		{
			float s = VRRig.S;
			Transform head = VRRig.I.Head;
			noteOverCard = false;
			if (ahead)
			{
				Vector3 way = Vector3.ProjectOnPlane(head.forward, Vector3.up);
				way = way.sqrMagnitude > 1e-4f ? way.normalized : potWay;
				noteFoot = head.position + (way * 2f + Vector3.down * 0.15f) * s;
			}
			else if (!CardWorks)
			{
				return;
			}
			else if (LooksAtBook(head))
			{
				float tilt = Plugin.PotBookTilt.Value * Mathf.Deg2Rad, half = BookShape.High * 0.5f * BookScale;
				noteFoot = book.Root.position + (Vector3.up * (half * Mathf.Sin(tilt) + 0.03f) + book.Root.forward * (half * Mathf.Cos(tilt))) * s;
			}
			else
			{
				noteOverCard = true;
				noteFoot = OverCard();
			}
			Vector3 to = noteFoot - head.position;
			// (as large to the eye as the backpack's, which are 0.6 m away)
			noteScale = s * Mathf.Clamp(to.magnitude / (0.6f * s), 1f, 3.5f);
			to.y = 0f;
			noteTurn = Quaternion.LookRotation(to.sqrMagnitude > 1e-4f ? to : potWay, Vector3.up);
			noStands = true;
			NotePlace();
		}
		catch (Exception ex)
		{
			noStands = false;
			Warn("a message at the stove", ex);
		}
	}

	private static Vector3 OverCard() => PotCentre + Vector3.up * ((cardHigh + CardWide * 0.5f + 0.02f) * VRRig.S);

	private static bool LooksAtBook(Transform head) =>
		book != null && !Gone(book.Root) && book.Root.gameObject.activeInHierarchy && !potBroken.Contains("book")
		&& Vector3.Angle(head.forward, book.Root.position - head.position) < Vector3.Angle(head.forward, potCard.position - head.position);

	private static void NotePlace()
	{
		if (noteOverCard && CardWorks)
		{
			// (the card goes up when the meal comes)
			noteFoot = OverCard();
		}
		// its lower edge there: the band is 2.4 times as high as its text (Toast.cs)
		Rect box = NoticeBox(noText);
		noLabel.localScale = Vector3.one * noteScale;
		noLabel.SetPositionAndRotation(noteFoot + Vector3.up * ((box.height * 1.2f - box.center.y) * noteScale), noteTurn);
	}
}
