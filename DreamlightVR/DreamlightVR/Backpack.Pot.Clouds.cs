using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands: the crate and the cook book float at their places, each on one big soft purple cloud of our own
// (CloudShape.cs: its puffs, their picture and their colours, after the tool wheel's cloud). A cloud is one mesh under its
// thing: it turns and bobs with it, and its puffs drift. Nothing in it comes or goes while it is there.
//
//  - Drawn with the tool wheel cloud's shader and our picture: it fades softly where something solid is right behind. Else with
//    a plain one, which cuts there. Each draws one test puff first and is only used when that is right.
//  - No puff is between you, where the game stands you, and the pages, the tabs or the crate's opening; none is at the pot.
//  - As bright as white paper is at that place (never below CloudGlow: it is a magic cloud), times [UI] PotCloudBright.
//  - [UI] PotCloudAmount: how far out and how thick it is (0: none); PotCloudParts: how few and large its
//    parts are, the whole as large as before. [UI] PotHover: how much both bob (0: still). A hand near
//    one stops it where it is, the cloud goes on drifting. The crate only goes up and down; what lies in it rolls in the
//    crate's own space, so it doesn't notice.
//  - Its own part of the pot (PotPart): failing, both float without a cloud.
internal static partial class Backpack
{
	// how long it grows and shrinks, how near something solid it fades (real metres), its light in the dark
	private const float CloudGrow = 0.5f, CloudSoft = 0.08f, CloudGlow = 0.4f;

	private sealed class Cushion
	{
		public Transform T;
		public Mesh M;
		public CloudShape Shape;
		public CloudShape.Plan Plan;
		public Task<CloudShape> Making;
		public CloudShape.Plan Asked;
		public Il2CppStructArray<Vector3> V;
		public Il2CppStructArray<Color> C;
		public Il2CppStructArray<int> Tri;
		public Color[] Tint;
		public float[] Near;
		// grown 0 to 1, the height it grows from, over the underside of its thing
		public float Grown, Middle;
	}

	private static Cushion crateCloud, bookCloud;
	private static readonly List<Cushion> cloudsLeaving = new List<Cushion>();
	private static Task<byte[]> cloudPicture;
	private static Texture2D cloudLit, cloudForm;
	// drawn with: 0 the game's shader, 1 the plain one; which of them isn't good here
	private static readonly bool[] cloudBad = new bool[2];
	private static Material cloudMat;
	private static int cloudWay;
	private static float cloudSaidAt, cloudLightAt, cloudLight = -1f;
	private static int cloudFrames;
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
		float part = Mathf.Clamp(Plugin.PotCloudParts.Value, 1f, 3f);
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
		if (!crateOn && !bookOn || !CloudMaterial())
		{
			return;
		}
		CloudBright();
		if (crateOn)
		{
			// (it grows out from under it: from its middle it would show among what lies in it)
			Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
			foreach (CrateBox b in crateBoxes)
			{
				var half = new Vector3(b.W * 0.5f + b.Wall, 0f, b.D * 0.5f + b.Wall);
				lo = Vector3.Min(lo, b.Rim - Vector3.up * (b.Deep + CrateUnder(b)) - half);
				hi = Vector3.Max(hi, b.Rim + half);
			}
			Vector3 size = hi - lo;
			var o = new CloudShape.Plan { Wide = size.x + 0.01f, Deep = size.z + 0.01f, Lift = Mathf.Min(0.17f, size.y * 0.65f), Much = much, Part = part, Box = new Vector3(size.x * 0.5f, size.y, size.z * 0.5f), Seed = 5 };
			CloudFrame(ref crateCloud, crateRoot, new Vector3((lo.x + hi.x) * 0.5f, lo.y, (lo.z + hi.z) * 0.5f), -0.1f, o,
				new Vector4(-size.x * 0.5f, size.x * 0.5f, -size.z * 0.5f, size.z * 0.5f), size.y);
		}
		if (bookOn)
		{
			float k = BookScale, lean = Mathf.Clamp(Plugin.PotBookTilt.Value, 0f, 85f) * Mathf.Deg2Rad, x = BookShape.Wide * 0.5f * k, z = BookShape.High * 0.5f * k;
			var o = new CloudShape.Plan { Wide = 2f * x + 0.02f, Deep = Mathf.Max(0.05f, 2f * z * Mathf.Cos(lean)), Lift = 0.09f, Front = 0.07f, Lean = lean, Much = much, Part = part, Seed = 8 };
			// (a little more than the pages: their edges are where a hand takes them)
			CloudFrame(ref bookCloud, book.Root, Vector3.zero, 0f, o, new Vector4(-x - 0.025f, x + BookShape.TabOut * k + 0.015f, -z - 0.02f, z + 0.01f), 0.024f * k);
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
		if (cloudFrames == 0)
		{
			return;
		}
		// (without the depth picture nothing fades near something solid)
		Texture depth = Shader.GetGlobalTexture("_CameraDepthTexture");
		Plugin.L.LogInfo("Clouds: crate " + CloudSays(crateCloud) + ", book " + CloudSays(bookCloud) + "; " + (cloudMs / cloudFrames).ToString("F3") + " ms a frame, most " + cloudMost.ToString("F2") + ", over " + cloudFrames
			+ " frames; light " + cloudLight.ToString("F2") + "; " + (cloudWay == 0 ? "the game's soft shader" : "the plain shader") + ", depth picture " + (depth == null ? "none" : depth.name + " " + depth.width + "x" + depth.height));
	}

	private static string CloudSays(Cushion c) => c?.Shape == null ? "none" : c.Shape.Puffs.Length + " puffs (" + c.Shape.Moved + " moved out of the view, " + c.Shape.InView + " still in it)";

	// free: the flat area over the thing that must stay free to see (x from, to, z from, to), `up` over its underside
	private static void CloudFrame(ref Cushion c, Transform under, Vector3 at, float middle, CloudShape.Plan o, Vector4 free, float up)
	{
		if (c == null || Gone(c.T))
		{
			c = new Cushion { T = new GameObject("VR_Cloud").transform };
			c.T.gameObject.layer = 0;
			c.T.SetParent(under, false);
		}
		c.T.localPosition = at;
		c.Middle = middle;
		if (CloudPlan(c, o, free, up) is CloudShape other)
		{
			// (another number of parts: this one shrinks away while that one grows)
			var next = new Cushion { T = new GameObject("VR_Cloud").transform, Shape = other, Plan = c.Plan, Middle = middle };
			CloudLeave(ref c);
			c = next;
			c.T.SetParent(under, false);
			c.T.localPosition = at;
			CloudBuild(c);
		}
		if (c.Shape == null)
		{
			return;
		}
		c.Grown = Mathf.MoveTowards(c.Grown, 1f, Time.unscaledDeltaTime / CloudGrow);
		CloudDraw(c);
	}

	// made on another thread; made anew when its thing or your place has changed, its puffs then glide
	// (returned instead of taken over when it has another number of puffs)
	private static CloudShape CloudPlan(Cushion c, CloudShape.Plan o, Vector4 free, float up)
	{
		if (c.Making != null)
		{
			if (!c.Making.IsCompleted)
			{
				return null;
			}
			CloudShape made = c.Making.GetAwaiter().GetResult();
			c.Making = null;
			c.Plan = c.Asked;
			if (c.Shape != null && c.Shape.Puffs.Length != made.Puffs.Length)
			{
				return made;
			}
			made.From(c.Shape);
			c.Shape = made;
			CloudBuild(c);
		}
		Vector3 pot = c.T.InverseTransformPoint(PotCentre);
		o.HasPot = true;
		o.PotX = pot.x;
		o.PotZ = pot.z;
		// your eyes over the spot where the game stands you, and a little to each side
		var eye = new Vector3(crateFrom.x, VRRig.I.Head.position.y, crateFrom.z);
		Vector3 side = Vector3.Cross(Vector3.up, crateWay) * (0.2f * VRRig.S);
		o.Eyes = new[] { c.T.InverseTransformPoint(eye), c.T.InverseTransformPoint(eye - side), c.T.InverseTransformPoint(eye + side) };
		if (c.Shape != null && o.Near(c.Plan))
		{
			return null;
		}
		o.Free = CloudShape.FreeOn(free.x, free.y, free.z, free.w, up, o.Lean);
		c.Asked = o;
		c.Making = Task.Run(() => new CloudShape(o));
		return null;
	}

	private static void CloudBuild(Cushion c)
	{
		CloudShape.Puff[] puffs = c.Shape.Puffs;
		int n = puffs.Length;
		bool first = c.M == null;
		if (first)
		{
			c.M = new Mesh { name = "VR_Cloud" };
			c.M.MarkDynamic();
			c.V = new Il2CppStructArray<Vector3>(n * 4);
			c.C = new Il2CppStructArray<Color>(n * 4);
			c.Tri = new Il2CppStructArray<int>(n * 6);
			c.Tint = new Color[n];
			c.Near = new float[n];
			c.M.vertices = c.V;
			var normals = new Vector3[n * 4];
			Array.Fill(normals, Vector3.back);
			c.M.normals = normals;
		}
		var uv = new Vector2[n * 4];
		for (int i = 0; i < n; i++)
		{
			c.Tint[i] = CloudShape.Tint(puffs[i]);
			CloudShape.Where(puffs[i], out float u0, out float u1, out float v0, out float v1);
			uv[i * 4] = new Vector2(u0, v0);
			uv[i * 4 + 1] = new Vector2(u1, v0);
			uv[i * 4 + 2] = new Vector2(u1, v1);
			uv[i * 4 + 3] = new Vector2(u0, v1);
		}
		c.M.uv = uv;
		CloudColours(c);
		CloudOrder(c);
		if (first)
		{
			c.T.gameObject.AddComponent<MeshFilter>().sharedMesh = c.M;
			MeshRenderer r = c.T.gameObject.AddComponent<MeshRenderer>();
			r.sharedMaterial = cloudMat;
			r.shadowCastingMode = ShadowCastingMode.Off;
			r.receiveShadows = false;
			r.lightProbeUsage = LightProbeUsage.Off;
			r.reflectionProbeUsage = ReflectionProbeUsage.Off;
		}
	}

	private static unsafe void CloudColours(Cushion c)
	{
		Color* p = (Color*)(c.C.Pointer + 4 * IntPtr.Size);
		for (int i = 0; i < c.Tint.Length; i++, p += 4)
		{
			Color t = c.Tint[i];
			t.a *= c.Near[i];
			p[0] = p[1] = p[2] = p[3] = t;
		}
		c.M.colors = c.C;
	}

	private static unsafe void CloudOrder(Cushion c)
	{
		int* p = (int*)(c.Tri.Pointer + 4 * IntPtr.Size);
		foreach (int i in c.Shape.Order)
		{
			int v = i * 4;
			*p++ = v;
			*p++ = v + 1;
			*p++ = v + 2;
			*p++ = v;
			*p++ = v + 2;
			*p++ = v + 3;
		}
		c.M.triangles = c.Tri;
		// (setting them measures the mesh anew, as it was a frame ago)
		c.M.bounds = new Bounds(Vector3.zero, Vector3.one * 3f);
	}

	private static unsafe void CloudDraw(Cushion c)
	{
		Vector3 eye = c.T.InverseTransformPoint(VRRig.I.Head.position);
		float g = c.Grown * c.Grown * (3f - 2f * c.Grown);
		bool faded = c.Shape.Corners((float*)(c.V.Pointer + 4 * IntPtr.Size), c.Near, Time.unscaledTime, Mathf.Min(0.05f, Time.unscaledDeltaTime), eye.x, eye.y, eye.z, c.Middle, g);
		c.M.vertices = c.V;
		if (faded)
		{
			CloudColours(c);
		}
		if (c.Shape.Sort(eye.x, eye.y, eye.z))
		{
			CloudOrder(c);
		}
	}

	// ---- its material

	// false: its picture is still being painted (on another thread)
	private static bool CloudMaterial()
	{
		if (!Gone(cloudMat))
		{
			return true;
		}
		if (Gone(cloudLit) || Gone(cloudForm))
		{
			cloudPicture ??= Task.Run(CloudShape.Picture);
			if (!cloudPicture.IsCompleted)
			{
				return false;
			}
			CloudTextures(cloudPicture.GetAwaiter().GetResult());
			cloudPicture = null;
		}
		for (int way = 0; way < 2; way++)
		{
			if (cloudBad[way])
			{
				continue;
			}
			Material m = way == 0 ? CloudGameMaterial() : CloudPlainMaterial();
			if (m == null || !CloudTest(m, way))
			{
				cloudBad[way] = true;
				continue;
			}
			m.name = "VR_Cloud";
			m.hideFlags |= HideFlags.DontUnloadUnusedAsset;
			cloudMat = m;
			cloudWay = way;
			return true;
		}
		throw new InvalidOperationException("no way to draw a cloud is good here");
	}

	private static void CloudTextures(byte[] px)
	{
		var light = new Color32[px.Length / 4];
		var form = new Color32[light.Length];
		for (int i = 0; i < light.Length; i++)
		{
			byte a = px[i * 4 + 3];
			light[i] = new Color32(px[i * 4], px[i * 4 + 1], px[i * 4 + 2], a);
			form[i] = new Color32(a, a, a, a);
		}
		cloudLit = CloudTexture("VR_CloudLight", light, false);
		cloudForm = CloudTexture("VR_CloudShape", form, true);
	}

	private static Texture2D CloudTexture(string name, Color32[] px, bool linear)
	{
		var t = new Texture2D(CloudShape.Side, CloudShape.Side, TextureFormat.RGBA32, true, linear) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
		t.hideFlags |= HideFlags.DontUnloadUnusedAsset;
		t.SetPixels32(Il2(px), 0);
		t.Apply(true, true);
		return t;
	}

	// The shader the tool wheel cloud's puffs have. Its sparkles have the same one but add their light, so everything that
	// matters is set here, whichever of them it is copied from.
	private static Material CloudGameMaterial()
	{
		GameObject fx = WheelCloud();
		Material from = null;
		if (fx != null)
		{
			foreach (ParticleSystemRenderer r in fx.GetComponentsInChildren<ParticleSystemRenderer>(true))
			{
				Material m = r.sharedMaterial;
				if (m != null && m.shader != null && m.shader.name == "VFX/ase_vfx_unlit" && m.HasProperty("_SoftParticles_Intensity") && (from == null || r.name.Contains("smoke")))
				{
					from = m;
				}
			}
		}
		if (from == null)
		{
			Plugin.L.LogInfo("Clouds: the tool wheel cloud's material isn't there");
			return null;
		}
		var own = new Material(from);
		own.shaderKeywords = new[] { "_ALBEDOONOFF_ON", "_ALPHAONOFF_ON", "_ALPHASOFTPARTICLESONOFF_ON" };
		own.SetTexture("_AlbedoMap", cloudLit);
		own.SetTexture("_AlphaMap", cloudForm);
		foreach (string map in new[] { "_AlbedoMap", "_AlphaMap" })
		{
			own.SetTextureScale(map, Vector2.one);
			own.SetTextureOffset(map, Vector2.zero);
		}
		foreach (string one in new[] { "_AlbedoIntensity", "_AlphaIntensity", "_Intensity", "_Opacity" })
		{
			own.SetFloat(one, 1f);
		}
		foreach (string none in new[] { "_AlbedoRotationSpeed", "_AlbedoRotationOffset", "_AlphaRotationSpeed", "_AlphaRotationOffset", "_AlphaClipThreshhold", "_ZWrite", "_CullingMode" })
		{
			own.SetFloat(none, 0f);
		}
		own.SetVector("_AlbedoSpeed", Vector4.zero);
		own.SetVector("_AlphaSpeed", Vector4.zero);
		own.SetColor("_AlbedoTint", Color.white);
		own.SetFloat("_Src", (float)BlendMode.SrcAlpha);
		own.SetFloat("_Dst", (float)BlendMode.OneMinusSrcAlpha);
		own.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
		own.SetFloat("_SoftParticles_Intensity", CloudSoft * VRRig.S);
		own.renderQueue = 3000;
		Plugin.L.LogInfo("Clouds: material from " + from.name + " (its blend " + from.GetFloat("_Src") + "/" + from.GetFloat("_Dst") + "), now " + own.GetFloat("_Src") + "/" + own.GetFloat("_Dst") + ", "
			+ string.Join(" ", own.shaderKeywords) + ", pictures " + own.GetTexture("_AlbedoMap")?.name + " " + own.GetTexture("_AlphaMap")?.name);
		return own;
	}

	private static Material CloudPlainMaterial()
	{
		Material m = Util.MakeUnlitMaterial(Color.white, 3000);
		if (m != null)
		{
			m.mainTexture = cloudLit;
		}
		return m;
	}

	// one puff drawn with it on a small green picture and read back: the corners must stay as they were, the middle must not
	private static bool CloudTest(Material m, int way)
	{
		const int n = 32;
		var back = new Color(0.2f, 0.5f, 0.2f, 1f);
		RenderTexture rt = RenderTexture.GetTemporary(n, n, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear), was = RenderTexture.active;
		var t = new Texture2D(n, n, TextureFormat.RGBA32, false, true);
		var cmd = new CommandBuffer { name = "DreamlightVR cloud" };
		var quad = new Mesh();
		try
		{
			quad.vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(1f, 1f, 0f), new Vector3(0f, 1f, 0f) };
			quad.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
			quad.uv = new[] { new Vector2(0f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f) };
			quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
			quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
			if (way == 0)
			{
				// (nothing solid is behind it here)
				m.SetFloat("_SoftParticles_Intensity", 1e-5f);
			}
			cmd.SetRenderTarget(new RenderTargetIdentifier(rt));
			cmd.ClearRenderTarget(false, true, back);
			cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(0f, 1f, 0f, 1f, -1f, 1f));
			cmd.DrawMesh(quad, Matrix4x4.identity, m, 0, 0);
			Graphics.ExecuteCommandBuffer(cmd);
			RenderTexture.active = rt;
			t.ReadPixels(new Rect(0, 0, n, n), 0, 0, false);
			Color middle = t.GetPixel(n / 2, n / 2);
			bool good = middle.r > 0.35f && middle.b > 0.45f;
			string corners = "";
			foreach (int i in new[] { 0, 1, 2, 3 })
			{
				Color c = t.GetPixel((i & 1) * (n - 1), (i >> 1) * (n - 1));
				good &= Mathf.Abs(c.r - back.r) < 0.03f && Mathf.Abs(c.g - back.g) < 0.03f && Mathf.Abs(c.b - back.b) < 0.03f;
				corners += " " + c.ToString("F2");
			}
			Plugin.L.LogInfo("Clouds: a test puff with " + (way == 0 ? "the game's soft shader" : "the plain shader") + (good ? " is right" : " is WRONG: not used") + "; middle " + middle.ToString("F2") + ", corners" + corners + " on " + back.ToString("F2"));
			return good;
		}
		catch (Exception ex)
		{
			Warn("the test puff", ex);
			return false;
		}
		finally
		{
			if (way == 0)
			{
				m.SetFloat("_SoftParticles_Intensity", CloudSoft * VRRig.S);
			}
			RenderTexture.active = was;
			cmd.Release();
			RenderTexture.ReleaseTemporary(rt);
			Object.Destroy(t);
			Object.Destroy(quad);
		}
	}

	// what falls on white paper lying there: the sun or moon and the sky, looked at twice a second
	private static void CloudBright()
	{
		if (Time.unscaledTime >= cloudLightAt || cloudLight < 0f)
		{
			cloudLightAt = Time.unscaledTime + 0.5f;
			CloudLight();
		}
		float b = cloudLight * Mathf.Clamp(Plugin.PotCloudBright.Value, 0.2f, 2f);
		if (cloudWay == 0)
		{
			cloudMat.SetFloat("_Intensity", b);
		}
		else
		{
			cloudMat.SetVector("_Color", new Vector4(b, b, b, 1f));
		}
	}

	private static unsafe void CloudLight()
	{
		try
		{
			LightProbes.GetInterpolatedProbe(PotCentre, null, out SphericalHarmonicsL2 sky);
			// (nine numbers for each colour; this is what they give straight up)
			float* f = (float*)&sky;
			Vector4 sun = Shader.GetGlobalVector("_MainLightColor"), from = Shader.GetGlobalVector("_MainLightPosition");
			float all = 0f;
			for (int i = 0; i < 3; i++, f += 9)
			{
				float one = f[0] + f[1] - f[6] - f[8] + sun[i] * Mathf.Clamp01(from.y);
				all += Mathf.Max(0f, one) * (i == 0 ? 0.2126f : i == 1 ? 0.7152f : 0.0722f);
			}
			float want = Mathf.Clamp(all, CloudGlow, 1f);
			if (cloudLight < 0f)
			{
				Plugin.L.LogInfo("Clouds: white paper at the pot gets " + all.ToString("F2") + " of light (sun " + sun.ToString("F2") + " from " + from.ToString("F2") + ")");
				cloudLight = want;
			}
			cloudLight = Mathf.Lerp(cloudLight, want, 0.4f);
		}
		catch (Exception ex)
		{
			// (as by day, and not asked again on this visit)
			Warn("the light on the clouds", ex);
			cloudLight = 1f;
			cloudLightAt = float.MaxValue;
		}
	}

	// ---- away: it shrinks to where it grew from

	private static void CloudLeave(ref Cushion c)
	{
		Cushion x = c;
		c = null;
		if (x == null || Gone(x.T))
		{
			return;
		}
		if (x.Shape == null || !x.T.gameObject.activeInHierarchy)
		{
			CloudFree(x);
			return;
		}
		x.T.SetParent(null, true);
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
				c.Grown -= Time.unscaledDeltaTime / CloudGrow;
				if (!Gone(c.T) && c.Grown > 0f)
				{
					CloudDraw(c);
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
		if (!Gone(c.M))
		{
			Object.Destroy(c.M);
		}
		if (!Gone(c.T))
		{
			Destroy(c.T);
		}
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
		cloudFrames = 0;
		cloudSaidAt = cloudLightAt = 0f;
		cloudLight = -1f;
		cloudMs = cloudMost = 0.0;
	}
}
