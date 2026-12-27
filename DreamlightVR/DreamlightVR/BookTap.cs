using System;

namespace DreamlightVR;

/// <summary>
/// One finger on the cook book, as plain numbers (real metres and seconds, in the book's own space, so its floating doesn't count).
/// A touch is the finger's way from one frame to the next going through the paper from above, however fast. What a slide can start on
/// counts when the finger leaves, or after a short stay without a sideways way; going deep or off the page loses nothing.
/// </summary>
internal sealed class BookTap
{
	/// <summary>Off again this high; a stay counts after Wait; a slide is at least Long, twice as far sideways as up and down, and
	/// farther than it went deep (a slanted poke), within Quick where something was touched.</summary>
	public const float LetGo = 0.004f, Wait = 0.15f, Long = 0.03f, Quick = 0.3f;
	// down again this soon without having been this high: the hand trembles, no second touch
	private const float Again = 0.15f, High = 0.01f;

	public enum Event { None, Contact, Bounce, Count, Slide, Off }

	/// <summary>Down; it turns a page; it has counted (or never will).</summary>
	public bool On, Slides, Done;
	/// <summary>Contact: there is nothing under it, only a slide can come of it.</summary>
	public bool Nothing;
	/// <summary>Where it went through, for how long, how deep and far at most.</summary>
	public float X, Z, Down, Deep, Moved;
	private float lastX, lastZ, up, upFor;
	private bool seen;

	/// <summary>The finger isn't known any more.</summary>
	public void Lost()
	{
		On = Slides = Done = Nothing = seen = false;
		upFor = 1f;
	}

	/// <summary>off: over the paper; offWas: that of the frame before over the same piece of it; beside: how far outside the book.</summary>
	public Event Tick(float x, float z, float off, float offWas, float beside, float dt)
	{
		bool was = seen;
		float fromX = lastX, fromZ = lastZ;
		lastX = x;
		lastZ = z;
		seen = true;
		if (!On)
		{
			upFor += dt;
			up = MathF.Max(up, MathF.Max(off, offWas));
			if (!was || offWas <= 0f || off > 0f)
			{
				return Event.None;
			}
			float f = offWas / (offWas - off);
			X = fromX + (x - fromX) * f;
			Z = fromZ + (z - fromZ) * f;
			On = true;
			Slides = Nothing = false;
			Down = Moved = 0f;
			Deep = -off;
			Done = upFor < Again && up < High;
			return Done ? Event.Bounce : Event.Contact;
		}
		Down += dt;
		Deep = MathF.Max(Deep, -off);
		float mx = MathF.Abs(x - X), mz = MathF.Abs(z - Z);
		Moved = MathF.Max(Moved, MathF.Sqrt(mx * mx + mz * mz));
		bool sideways = mx > 2f * mz && mx > 1.2f * Deep, leaves = off > LetGo || beside > 0.03f, slide = !Slides && !Done && mx > Long && sideways && (Nothing || Down <= Quick);
		if (leaves)
		{
			On = false;
			up = off;
			upFor = 0f;
			return slide ? Event.Slide : !Slides && !Done && !Nothing ? Event.Count : Event.Off;
		}
		if (slide)
		{
			Slides = true;
			return Event.Slide;
		}
		if (!Slides && !Done && !Nothing && Down >= Wait && (mx < 0.008f || !sideways || Down > Quick))
		{
			Done = true;
			return Event.Count;
		}
		return Event.None;
	}
}
