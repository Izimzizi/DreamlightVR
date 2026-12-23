using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Mdl.Avatar;
using Mdl.Navigation;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// The head for the phone camera's selfie lens (PhoneCamera). The drawn body has no head (left out so it is out of
// your view, its head bone shrunk), so the selfie lens would show a headless body. This is the head as the game
// builds it (AvatarAppearance.combinedHead and the pieces skinned to the head only: hair, hats...), drawn again on
// copies of the game's head bones (the face's own bones: jaw, lips, eyes, brows) that sit on the drawn body's head
// as the IK posed it, with the game's face animation and blend shapes copied every frame. It is on a layer of its
// own that only the phone's lens draws (PhoneCamera.Layer), never your eyes.
internal static partial class FullBody
{
	private sealed class SelfiePiece
	{
		public SkinnedMeshRenderer Src, Dst;
		public int Shapes;
		// the material slots whose own property block was copied last frame (to clear it when the game's goes)
		public bool[] SlotSet;
	}

	private static MaterialPropertyBlock selfieBlock;

	private static GameObject selfieGo;
	private static Transform selfieRoot;
	private static IntPtr selfieFor;
	private static readonly List<SelfiePiece> selfiePieces = new List<SelfiePiece>();
	private static readonly List<(Transform game, Transform copy)> selfieBones = new List<(Transform, Transform)>();
	private static bool selfieLogged;

	/// <summary>PhoneCamera, after the body is posed: the selfie head drawn on that layer (on) or not drawn.</summary>
	internal static void SelfieHead(bool on, int layer)
	{
		try
		{
			if (!on || !On || !built || cloneGo == null || cloneGo.WasCollected || head == null || gameHead == null || gameHead.WasCollected)
			{
				SelfieShow(false);
				return;
			}
			if (selfieGo == null || selfieGo.WasCollected || selfieFor != cloneGo.Pointer)
			{
				SelfieBuild(layer);
			}
			if (selfieGo == null)
			{
				return;
			}
			// on the drawn head as posed, at the size the game's head has (the drawn one is shrunk)
			Transform parent = head.parent;
			float k = (parent != null ? Mathf.Abs(parent.lossyScale.x) : 1f) * Mathf.Abs(gameHead.localScale.x);
			selfieRoot.SetPositionAndRotation(head.position, head.rotation);
			selfieRoot.localScale = new Vector3(k, k, k);
			foreach ((Transform g, Transform c) in selfieBones)
			{
				if (g == null || g.WasCollected)
				{
					continue;
				}
				c.localPosition = g.localPosition;
				c.localRotation = g.localRotation;
				c.localScale = g.localScale;
			}
			foreach (SelfiePiece p in selfiePieces)
			{
				if (p.Src == null || p.Src.WasCollected || p.Dst == null || p.Dst.WasCollected)
				{
					continue;
				}
				for (int i = 0; i < p.Shapes; i++)
				{
					p.Dst.SetBlendShapeWeight(i, p.Src.GetBlendShapeWeight(i));
				}
				CopyBlocks(p);
			}
			SelfieShow(true);
		}
		catch (Exception ex)
		{
			if (!selfieLogged)
			{
				selfieLogged = true;
				Plugin.L.LogWarning("Phone camera: the selfie head: " + ex.Message);
			}
			SelfieShow(false);
		}
	}

	// The game draws the head's look from property blocks, not its materials (AvatarAppearance.headMPB on
	// combinedHead: the eyes' colours _EyeColor, _EyeColor2, _EyeColor3 (SetEyeballColors), the face's makeup
	// _MakeupTex / _MakeupMapsTex (UpdateMakeup, DisableMakeup) and its normal map _AvatarNormalTex
	// (UpdateFaceNormalMap)), and some pieces per material slot (Renderer.SetPropertyBlock(block, index)). Up to
	// watch55 the copy had none of them: black eyes, a plain face. Copied every frame, the renderer's own and each slot's.
	private static void CopyBlocks(SelfiePiece p)
	{
		selfieBlock ??= new MaterialPropertyBlock();
		p.Src.GetPropertyBlock(selfieBlock);
		p.Dst.SetPropertyBlock(selfieBlock);
		int n = p.SlotSet.Length;
		for (int i = 0; i < n; i++)
		{
			p.Src.GetPropertyBlock(selfieBlock, i);
			if (!selfieBlock.isEmpty)
			{
				p.Dst.SetPropertyBlock(selfieBlock, i);
				p.SlotSet[i] = true;
			}
			else if (p.SlotSet[i])
			{
				p.Dst.SetPropertyBlock(null, i);
				p.SlotSet[i] = false;
			}
		}
	}

	/// <summary>Logged once per selfie lens: what the game's head pieces carry and what the copies got (materials,
	/// shaders, property blocks: the renderer's own and per slot, with the eye and face properties).</summary>
	internal static void SelfieRecord()
	{
		try
		{
			if (selfiePieces.Count == 0)
			{
				Plugin.L.LogInfo("Phone camera: selfie look record: no head copy");
				return;
			}
			var mpb = new MaterialPropertyBlock();
			string Block(Renderer r, int slot)
			{
				if (slot < 0)
				{
					r.GetPropertyBlock(mpb);
				}
				else
				{
					r.GetPropertyBlock(mpb, slot);
				}
				if (mpb.isEmpty)
				{
					return "empty";
				}
				string s = "";
				foreach (string c in new[] { "_EyeColor", "_EyeColor2", "_EyeColor3", "_Tint", "_ColorOne" })
				{
					if (mpb.HasColor(c))
					{
						Color v = mpb.GetColor(c);
						s += " " + c + " (" + v.r.ToString("F2") + ", " + v.g.ToString("F2") + ", " + v.b.ToString("F2") + ")";
					}
				}
				foreach (string t in new[] { "_MakeupTex", "_MakeupMapsTex", "_AvatarNormalTex", "_MainTex" })
				{
					if (mpb.HasTexture(t))
					{
						Texture tx = mpb.GetTexture(t);
						s += " " + t + " " + (tx != null ? tx.name + " " + tx.width + "x" + tx.height : "none");
					}
				}
				return s.Length > 0 ? s.Trim() : "set (none of the listed)";
			}
			string Side(Renderer r)
			{
				Il2CppReferenceArray<Material> ms = r.sharedMaterials;
				string s = "layer " + r.gameObject.layer + ", rendering layers 0x" + r.renderingLayerMask.ToString("X") + ", block: " + Block(r, -1);
				for (int i = 0; ms != null && i < ms.Length; i++)
				{
					Material m = ms[i];
					s += "; slot " + i + " " + (m != null ? m.name + " (" + (m.shader != null ? m.shader.name : "-") + ", keywords " + string.Join(" ", m.shaderKeywords) + ")" : "none") + " block: " + Block(r, i);
				}
				return s;
			}
			foreach (SelfiePiece p in selfiePieces)
			{
				if (p.Src == null || p.Src.WasCollected || p.Dst == null || p.Dst.WasCollected)
				{
					continue;
				}
				Plugin.L.LogInfo("Phone camera: selfie look record: " + p.Src.name + ": the game's: " + Side(p.Src));
				Plugin.L.LogInfo("Phone camera: selfie look record: " + p.Src.name + ": the copy's: " + Side(p.Dst));
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Phone camera: selfie look record failed: " + ex.Message);
		}
	}

	private static void SelfieShow(bool on)
	{
		foreach (SelfiePiece p in selfiePieces)
		{
			if (p.Dst != null && !p.Dst.WasCollected && p.Dst.forceRenderingOff == on)
			{
				p.Dst.forceRenderingOff = !on;
			}
		}
	}

	private static void SelfieBuild(int layer)
	{
		if (selfieGo != null && !selfieGo.WasCollected)
		{
			UnityEngine.Object.Destroy(selfieGo);
		}
		selfieGo = null;
		selfiePieces.Clear();
		selfieBones.Clear();
		selfieFor = cloneGo.Pointer;
		AvatarAppearance app = Appearance();
		SkinnedMeshRenderer headMesh = app != null ? app.combinedHead : null;
		Transform gNeck = gameHead.parent;
		// the head pieces: the game's head mesh and every piece with no bone outside the head and neck (as Build left out)
		List<SkinnedMeshRenderer> take = new List<SkinnedMeshRenderer>();
		foreach (SkinnedMeshRenderer r in visualRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false))
		{
			if (!IsBodyPiece(r))
			{
				continue;
			}
			bool isHead = headMesh != null && r.Pointer == headMesh.Pointer;
			bool onHeadOnly = true;
			Il2CppReferenceArray<Transform> bs = r.bones;
			if (bs != null)
			{
				foreach (Transform b in bs)
				{
					if (b != null && b.Pointer != gNeck.Pointer && b.Pointer != gameHead.Pointer && !b.IsChildOf(gameHead))
					{
						onHeadOnly = false;
						break;
					}
				}
			}
			if (isHead || onHeadOnly)
			{
				take.Add(r);
			}
		}
		if (take.Count == 0)
		{
			Plugin.L.LogInfo("Phone camera: the selfie head: no head pieces under " + Util.Path(visualRoot));
			selfieFor = IntPtr.Zero;
			return;
		}
		selfieGo = new GameObject(ObjName + "_SelfieHead");
		selfieRoot = selfieGo.transform;
		Dictionary<IntPtr, Transform> copies = new Dictionary<IntPtr, Transform> { [gameHead.Pointer] = selfieRoot };
		Transform CopyOf(Transform g)
		{
			if (g == null)
			{
				return null;
			}
			if (copies.TryGetValue(g.Pointer, out Transform c))
			{
				return c;
			}
			if (g.IsChildOf(gameHead))
			{
				Transform parent = CopyOf(g.parent);
				c = new GameObject(g.name).transform;
				c.SetParent(parent, false);
				c.localPosition = g.localPosition;
				c.localRotation = g.localRotation;
				c.localScale = g.localScale;
				selfieBones.Add((g, c));
			}
			else
			{
				// the neck and anything above it: the drawn body's own bone
				c = CloneOf(g);
			}
			copies[g.Pointer] = c;
			return c;
		}
		List<string> names = new List<string>();
		foreach (SkinnedMeshRenderer r in take)
		{
			GameObject go = new GameObject(ObjName + "_Selfie_" + r.name);
			go.layer = layer;
			go.transform.SetParent(selfieRoot, false);
			SkinnedMeshRenderer d = go.AddComponent<SkinnedMeshRenderer>();
			Transform[] mapped = new Transform[r.bones.Length];
			for (int i = 0; i < mapped.Length; i++)
			{
				mapped[i] = CopyOf(r.bones[i]);
			}
			d.sharedMesh = r.sharedMesh;
			d.bones = new Il2CppReferenceArray<Transform>(mapped);
			d.rootBone = CopyOf(r.rootBone) ?? selfieRoot;
			d.sharedMaterials = r.sharedMaterials;
			d.localBounds = r.localBounds;
			d.updateWhenOffscreen = true;
			d.shadowCastingMode = ShadowCastingMode.Off;
			d.receiveShadows = r.receiveShadows;
			d.lightProbeUsage = r.lightProbeUsage;
			d.reflectionProbeUsage = r.reflectionProbeUsage;
			d.probeAnchor = r.probeAnchor != null ? r.probeAnchor : r.rootBone;
			d.renderingLayerMask = r.renderingLayerMask;
			d.forceRenderingOff = true;
			selfiePieces.Add(new SelfiePiece
			{
				Src = r, Dst = d, Shapes = r.sharedMesh != null ? r.sharedMesh.blendShapeCount : 0,
				SlotSet = new bool[r.sharedMaterials != null ? r.sharedMaterials.Length : 0],
			});
			names.Add(r.name);
		}
		Plugin.L.LogInfo("Phone camera: the selfie head built on layer " + layer + ": " + string.Join(", ", names) + " (" + selfieBones.Count + " face and hair bones copied)");
	}
}
