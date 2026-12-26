using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands: the crate and the cook book float at their places, each on a purple cloud. It is the tool wheel's
// own effect as the backpack's slots have it (Backpack.Cards.cs: MakeCloud, without the bright parts); only where its puffs
// are is ours. Each puff's place and size come from its own random number, so nothing is kept of them: spread
// under the thing and a hand's breadth beyond it, thicker in the middle, drifting slowly.
//
//  - A puff is held under the underside by its whole radius, less a little for the thing to sink in: seen from above it
//    can't cover a page, a tab or the crate's opening.
//  - [UI] PotCloudAmount: how many puffs (0: no cloud). [UI] PotHover: how much both bob (0: still). A hand near one
//    stops it where it is. The crate only goes up and down; what lies in it rolls in the crate's own space, so it
//    doesn't notice.
//  - Its own part of the pot (PotPart): failing, both float without a cloud.
internal static partial class Backpack
{
	private const int CloudPuffs = 40;
	private const float CloudPuffSize = 0.17f, CloudBeyond = 0.03f, CloudGone = 0.9f;

	private sealed class Cushion
	{
		public CloudBack C;
		public Vector3 At;
		// half of the area its puffs' middles are in, how far the thing sinks in, how thick it is under the middle, the
		// thing's lean (degrees)
		public Vector2 Half;
		public float Sink, Thick, Lean;
		public float Born, Speed = -1f, LeftAt = -1f;
		public int Count = -1;
	}

	private static Cushion crateCloud, bookCloud;
	private static readonly List<Cushion> cloudsLeaving = new List<Cushion>();
	private static float cloudNextAt, cloudSaidAt;
	private static int cloudTries, cloudFrames;
	private static double cloudMs, cloudMost;

	// ---- floating

	private static readonly float[] hoverPhase = { 0f, 2f }, hoverRate = { 1f, 1f };

	// -1 to 1 and slowly back; it stops where it is while a hand is near
	private static float Hover(int i, bool near, float period)
	{
		hoverRate[i] = Mathf.MoveTowards(hoverRate[i], near ? 0f : 1f, Time.unscaledDeltaTime / 0.6f);
		hoverPhase[i] += Time.unscaledDeltaTime * hoverRate[i] * 2f * Mathf.PI / period;
		return Mathf.Sin(hoverPhase[i]);
	}

	private static float HoverMuch => Mathf.Clamp(Plugin.PotHover.Value, 0f, 2f);

	// the crate's height over its place (real metres)
	private static float CrateHover()
	{
		bool near = false;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			near |= RollNear(crateRoot.InverseTransformPoint(HandT(h).position));
		}
		return 0.008f * HoverMuch * Hover(0, near, 7.3f);
	}

	// the book's height over its place, and its turn (degrees)
	private static float BookHover(out float turn)
	{
		bool near = false;
		float k = BookScale;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			Vector3 p = book.Tilt.InverseTransformPoint(Tip(h)) * k;
			near |= bookGrip[(int)h] != null || Mathf.Abs(p.x) < BookShape.Wide * 0.5f * k + 0.15f && Mathf.Abs(p.z) < BookShape.High * 0.5f * k + 0.15f && p.y > -0.1f && p.y < 0.25f;
		}
		float up = 0.007f * HoverMuch * Hover(1, near, 6.1f);
		turn = 1f * HoverMuch * Mathf.Sin(hoverPhase[1] * 0.7f);
		return up;
	}

	// ---- the clouds

	// just before drawing, once both are at their place
	private static void CloudsPlace()
	{
		float much = Mathf.Clamp(Plugin.PotCloudAmount.Value, 0f, 2f);
		var w = Stopwatch.StartNew();
		bool crateOn = much > 0f && CrateReady && !Gone(crateRoot) && crateBoxes.Count > 0;
		bool bookOn = much > 0f && book != null && bookLaid && !Gone(book.Root);
		if (!crateOn)
		{
			CloudLeave(ref crateCloud);
		}
		if (!bookOn)
		{
			CloudLeave(ref bookCloud);
		}
		if (crateOn && CloudThere(ref crateCloud, crateRoot))
		{
			Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
			foreach (CrateBox b in crateBoxes)
			{
				var half = new Vector3(b.W * 0.5f + b.Wall, 0f, b.D * 0.5f + b.Wall);
				Vector3 under = b.Rim - Vector3.up * (b.Deep + CrateUnder(b));
				lo = Vector3.Min(lo, under - half);
				hi = Vector3.Max(hi, under + half);
			}
			Cushion c = crateCloud;
			c.At = new Vector3((lo.x + hi.x) * 0.5f, lo.y, (lo.z + hi.z) * 0.5f);
			c.Half = new Vector2(hi.x - lo.x, hi.z - lo.z) * 0.5f + Vector2.one * CloudBeyond;
			c.Sink = 0.06f;
			c.Thick = 0.08f;
			c.Lean = 0f;
			CloudFrame(c, much);
		}
		if (bookOn && CloudThere(ref bookCloud, book.Root))
		{
			Cushion c = bookCloud;
			c.At = Vector3.zero;
			c.Half = new Vector2(BookShape.Wide, BookShape.High) * (0.5f * BookScale) + Vector2.one * CloudBeyond;
			c.Sink = 0.004f;
			c.Thick = 0.06f;
			c.Lean = Plugin.PotBookTilt.Value;
			CloudFrame(c, much);
		}
		if (crateCloud == null && bookCloud == null)
		{
			return;
		}
		double ms = w.Elapsed.TotalMilliseconds;
		cloudMs += ms;
		cloudMost = Math.Max(cloudMost, ms);
		if (++cloudFrames == 1)
		{
			cloudSaidAt = Time.unscaledTime + 6f;
		}
		if (cloudSaidAt > 0f && Time.unscaledTime >= cloudSaidAt)
		{
			cloudSaidAt = -1f;
			CloudsSay();
		}
	}

	private static void CloudsSay()
	{
		if (cloudFrames > 0)
		{
			Plugin.L.LogInfo("Clouds: crate " + CloudSays(crateCloud) + ", book " + CloudSays(bookCloud) + "; " + (cloudMs / cloudFrames).ToString("F3") + " ms a frame, most " + cloudMost.ToString("F2") + ", over " + cloudFrames + " frames");
		}
	}

	private static string CloudSays(Cushion c)
	{
		if (c == null || Gone(c.C.T))
		{
			return "none";
		}
		// (their numbers must differ, or they would all lie in one place)
		var seeds = new HashSet<uint>();
		int all = 0;
		foreach (ParticleSystem ps in c.C.Particles)
		{
			int n = ps.GetParticles(ringBuf);
			for (int i = 0; i < n; i++)
			{
				seeds.Add(ringBuf[i].m_RandomSeed);
			}
			all += n;
		}
		return all + " puffs of " + c.Count + " (" + seeds.Count + " different, " + c.C.Particles.Length + " system(s))";
	}

	private static bool CloudThere(ref Cushion c, Transform under)
	{
		if (c != null && !Gone(c.C.T))
		{
			return true;
		}
		c = null;
		if (cloudTries >= 3 || Time.unscaledTime < cloudNextAt)
		{
			return false;
		}
		CloudBack made = MakeCloud(under, Vector3.zero, Vector2.zero, 3000, false, 0, CloudPuffSize);
		if (made == null)
		{
			cloudNextAt = Time.unscaledTime + 1f;
			if (++cloudTries == 3)
			{
				Plugin.L.LogInfo("Clouds: the game's tool wheel cloud isn't there: none");
			}
			return false;
		}
		c = new Cushion { C = made, Born = Time.unscaledTime };
		return true;
	}

	private static void CloudFrame(Cushion c, float much)
	{
		// (they come quickly at first, so that the cloud is there with what lies on it)
		CloudSpeed(c, Time.unscaledTime - c.Born < 0.6f ? 2f : Mathf.Clamp(Plugin.BackpackCloudLife.Value, 0.05f, 2f));
		int count = Mathf.Max(1, Mathf.RoundToInt(CloudPuffs * much));
		foreach (ParticleSystem ps in c.C.Particles)
		{
			if (c.Count != count)
			{
				ParticleSystem.MainModule main = ps.main;
				main.maxParticles = count;
				ParticleSystem.EmissionModule em = ps.emission;
				em.rateOverTime = new ParticleSystem.MinMaxCurve(count * 0.7f);
			}
			if (!ps.isPlaying)
			{
				// (switched off meanwhile, by a pop-up of the game)
				ps.Play(true);
			}
		}
		c.Count = count;
		CloudPuffsPlace(c, 1f, 1f);
	}

	private static void CloudSpeed(Cushion c, float speed)
	{
		if (c.Speed == speed)
		{
			return;
		}
		c.Speed = speed;
		foreach (ParticleSystem ps in c.C.Particles)
		{
			ParticleSystem.MainModule main = ps.main;
			main.simulationSpeed = speed;
		}
	}

	// all plain .NET maths, straight in the particles' memory where its layout is as expected (as PlaceRaw does it)
	private static unsafe void CloudPuffsPlace(Cushion c, float wide, float size)
	{
		int most = Mathf.Max(64, c.Count);
		if (ringBuf == null || ringBuf.Length < most)
		{
			ringBuf = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ParticleSystem.Particle>(most);
		}
		bool raw = RawOk();
		float t = Time.unscaledTime, lean = c.Lean * MathF.PI / 180f, sin = MathF.Sin(lean), cos = MathF.Cos(lean);
		float[] grow = c.C.Grow;
		foreach (ParticleSystem ps in c.C.Particles)
		{
			int n = ps.GetParticles(ringBuf);
			byte* b = (byte*)RawStart(ringBuf);
			for (int i = 0; i < n; i++, b += ParticleBytes)
			{
				ParticleSystem.Particle q = default;
				uint seed;
				float left, all;
				if (raw)
				{
					seed = *(uint*)(b + 0x64);
					left = *(float*)(b + 0x6C);
					all = *(float*)(b + 0x70);
				}
				else
				{
					q = ringBuf[i];
					seed = q.m_RandomSeed;
					left = q.remainingLifetime;
					all = q.startLifetime;
				}
				float angle = Part(ref seed) * 2f * MathF.PI, out2 = Part(ref seed), way = Part(ref seed) * 2f - 1f, large = Part(ref seed), deep = Part(ref seed);
				angle += way * 0.06f * (t % 3600f);
				// (more of them towards the rim: the middle is hidden by what lies on it; a rounded rectangle rather than an oval)
				float far = MathF.Pow(out2, 0.35f), cx = MathF.Cos(angle), cz = MathF.Sin(angle);
				float square = far / MathF.Sqrt(MathF.Sqrt(cx * cx * cx * cx + cz * cz * cz * cz));
				out2 = far * far;
				float across = CloudPuffSize * (0.8f + 0.45f * large) * (1f - 0.15f * out2) * size;
				float x = cx * square * c.Half.x * wide, z = cz * square * c.Half.y * wide;
				// down from the underside: by its radius square to it, then straight down, more where the thing leans up high
				float off = c.Sink - across * 0.5f, down = deep * (c.Thick * (1f - out2) + 0.5f * MathF.Max(0f, z + c.Half.y) * sin);
				down += 0.004f * (1f + MathF.Sin(t * 0.5f + angle * 3f));
				var at = new Vector3(c.At.x + x, c.At.y + z * sin + off * cos - down, c.At.z + z * cos - off * sin);
				// (its start size divided by the effect's own growing at its age, as on the rings)
				float start = across;
				if (grow != null && all > 1e-5f)
				{
					float age = Math.Clamp(1f - left / all, 0f, 1f) * GrowSteps;
					int k = Math.Min((int)age, GrowSteps - 1);
					start = Math.Clamp(across / (grow[k] + (grow[k + 1] - grow[k]) * (age - k)), across * 0.1f, across * 3f);
				}
				if (raw)
				{
					float* p = (float*)b;
					p[0] = at.x;
					p[1] = at.y;
					p[2] = at.z;
					p[3] = p[4] = p[5] = 0f;
					p[0x54 / 4] = p[0x58 / 4] = p[0x5C / 4] = start;
				}
				else
				{
					q.position = at;
					q.velocity = Vector3.zero;
					q.startSize = start;
					ringBuf[i] = q;
				}
			}
			ps.SetParticles(ringBuf, n);
		}
	}

	// the next of a puff's own random parts, 0 to 1
	private static float Part(ref uint x)
	{
		unchecked
		{
			x += 0x9E3779B9u;
			uint y = x;
			y = (y ^ (y >> 16)) * 0x85EBCA6Bu;
			y = (y ^ (y >> 13)) * 0xC2B2AE35u;
			return ((y ^ (y >> 16)) >> 8) / 16777216f;
		}
	}

	// ---- away: what lay on it goes, the cloud spreads and thins out

	private static void CloudLeave(ref Cushion c)
	{
		Cushion x = c;
		c = null;
		if (x == null || Gone(x.C.T))
		{
			return;
		}
		if (!x.C.T.gameObject.activeInHierarchy)
		{
			CloudFree(x);
			return;
		}
		x.C.T.SetParent(null, true);
		x.LeftAt = Time.unscaledTime;
		foreach (ParticleSystem ps in x.C.Particles)
		{
			ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
		}
		cloudsLeaving.Add(x);
	}

	// Backpack.PotTick, also after the stove is left
	private static void CloudsLeaveTick()
	{
		for (int i = cloudsLeaving.Count - 1; i >= 0; i--)
		{
			Cushion c = cloudsLeaving[i];
			try
			{
				float t = (Time.unscaledTime - c.LeftAt) / CloudGone;
				if (!Gone(c.C.T) && t < 1f)
				{
					CloudPuffsPlace(c, 1f + 0.5f * t, 1f - t * t);
					continue;
				}
			}
			catch (Exception ex)
			{
				Warn("a cloud going", ex);
			}
			cloudsLeaving.RemoveAt(i);
			CloudFree(c);
		}
	}

	private static void CloudFree(Cushion c)
	{
		if (Gone(c.C.T))
		{
			return;
		}
		foreach (ParticleSystem ps in c.C.Particles)
		{
			// (its own copies, made by MakeCloud)
			ParticleSystemRenderer r = Gone(ps) ? null : ps.GetComponent<ParticleSystemRenderer>();
			if (r == null)
			{
				continue;
			}
			foreach (Material m in r.materials)
			{
				Object.Destroy(m);
			}
		}
		Destroy(c.C.T);
	}

	private static void CloudsClear()
	{
		try
		{
			CloudsSay();
			CloudLeave(ref crateCloud);
			CloudLeave(ref bookCloud);
		}
		catch (Exception ex)
		{
			Warn("the clouds going", ex);
			crateCloud = bookCloud = null;
		}
		cloudTries = cloudFrames = 0;
		cloudNextAt = cloudSaidAt = 0f;
		cloudMs = cloudMost = 0.0;
	}
}
