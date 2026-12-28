using System;
using System.Collections.Generic;
using System.Text;
using Definitions.Items;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Mdl.Avatar;
using Mdl.Systems;
using Mdl.Ui;
using Mdl.Utils;
using Meta;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// A watch on your left wrist ([UI] Watch), on the drawn left forearm (FullBody).
//
// The watch is the wrist accessory your character wears (ClothingItemType.AccWrist), else a plain one: the Gray
// Watch (51100006); [UI] WatchModel picks any wrist item instead (by default the red fitness watch, 51100000). Its
// prefab is loaded (MdlAddressables, the male or female address as the game picks them) and its mesh is taken into
// the forearm's twist bone's space by the mesh's own bind poses. We draw that still copy on the drawn twist bone, so
// the watch rides the forearm like a real one and the wrist bends under it instead of the watch going into the
// forearm (the game's skinned watch follows the hand: the drawn body's copy of it is hidden). Rebuilt when the
// avatar changes (AvatarAppearance.OnAvatarChanged), not polled.
//
// The display. The red fitness watch (mesh watch02_default_01, texture watch02_texture_01_unisex_df) paints its
// screen in its texture: a tall oval (two half circles joined by straight sides) at pixels 23-144 x 22-486 of the
// 512 px texture (read from the asset). Our display is a copy of the watch's own triangles that reach that part of
// the texture, with the same UVs (mapped onto our display's texture) and lifted a hair off the surface: it lies on
// the painted screen exactly, follows the band's curve and covers it. Any other watch gets the same display floating
// just over it. It is drawn with the UI (layer 5: the shared UI path).
//
// The display's texture is drawn here (DrawFace) in the game's flat UI colours (docs/DESIGN_LANGUAGE.md): the navy
// face in a lavender-white rim; the quest mark (!) at the top while you track a quest; under it the HUD's own energy
// bar (ManaBar) stood upright, its icon at the bottom: every image of it that is on, with its own sprite, colour and
// place as the game has them that moment, so its fill, 2 s tween, low-energy and empty looks and well-fed part are
// the game's own.
// It is dim until you look at your wrist (Gestures.WristLook) and bright while you do. Its top is the side away from
// your thumb.
//
// Over the watch, two pages of the game's own HUD pieces, moved out of the HUD into a canvas over the watch: the
// quest tracker (HudQuestTracker) and the active effects (BuffTip, opened as the d-pad's left opens it:
// BuffContent.ToggleBuffTip). Tap the bright display with your right index fingertip to show or hide them; slide the
// fingertip across it to turn the page. They hide when you lower the wrist. The pieces go back to the HUD when the
// watch is off or not drawn. With [UI] BackpackItemCard Watch the backpack's item card shows over the watch instead
// (Backpack.InfoPlace). Colours: UiLook.
//
// A tap and a slide are told apart by time and travel (Touch), on the display's own plane and size. The watch follows
// [UI] WatchTwistFollow of the drawn forearm's twist (a real forearm turns less than the drawn twist bone may) and can
// be turned and moved on the forearm (WatchRoll / Tilt / Spin, WatchAlong / Out / Round).
//
// A check: once, 3 s after the watch first shows, a camera of ours draws it close up into
// BepInEx\dreamlightvr_watch_check.png (CheckPicture).
internal static partial class Watch
{
	private const int DefaultWatch = 51100006;
	// the pages' canvas, pixels across and its width (metres)
	private const float PageWidth = 600f;
	private const float PageMetres = 0.16f;

	private static AvatarAppearance appHooked;
	private static AvatarAppearance.AvatarChanged avatarChanged;
	private static bool dirty = true;
	private static bool loading;
	private static AsyncOperationHandle<GameObject> handle;
	private static bool handleSet;
	// the prefab of the model drawn now (kept loaded while drawn)
	private static AsyncOperationHandle<GameObject> held;
	private static bool heldSet;
	private static string handName = "Bip001 L Hand", twistName = "bn_foreArm_twist_L_01";
	private static readonly Dictionary<string, Matrix4x4> bodyBinds = new Dictionary<string, Matrix4x4>();

	private static void Release(AsyncOperationHandle<GameObject> h)
	{
		try
		{
			MdlAddressables.Release(h);
		}
		catch
		{
		}
	}

	// a bone's bind pose in the character's own skin (its rest pose), by name
	private static bool BodyBind(string name, out Matrix4x4 m)
	{
		m = Matrix4x4.identity;
		if (string.IsNullOrEmpty(name))
		{
			return false;
		}
		if (bodyBinds.TryGetValue(name, out m))
		{
			return true;
		}
		PlayerAvatar pl = Game.LocalPlayer;
		if (pl == null || pl.WasCollected)
		{
			return false;
		}
		foreach (SkinnedMeshRenderer r in pl.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (r == null || r.sharedMesh == null || Ours(r.transform))
			{
				continue;
			}
			Il2CppReferenceArray<Transform> bones = r.bones;
			Il2CppStructArray<Matrix4x4> bp = r.sharedMesh.bindposes;
			if (bones == null || bp == null)
			{
				continue;
			}
			for (int i = 0; i < Math.Min(bones.Length, bp.Length); i++)
			{
				if (bones[i] != null && bones[i].name == name)
				{
					m = bp[i];
					bodyBinds[name] = m;
					return true;
				}
			}
		}
		return false;
	}

	private static bool Ours(Transform t)
	{
		for (; t != null; t = t.parent)
		{
			if (FullBody.IsOurs(t))
			{
				return true;
			}
		}
		return false;
	}
	private static bool worn;
	// the model asked for is the very item your character wears
	private static bool wearsIt;
	private static string what = "";
	private static string wornMesh;

	// the watch in the twist bone's space: its mesh, the forearm's line
	private static Mesh model;
	private static Material[] modelMats;

	/// <summary>The watch model's first material (the game's), once it is loaded (Tablet: its lit shader).</summary>
	internal static Material ModelMaterial => modelMats != null && modelMats.Length > 0 ? modelMats[0] : null;
	private static Transform drawn;
	private static Vector3 axis = Vector3.right;
	private static bool shaped;

	// the display, in the same space: its mesh (on the screen, or floating), its middle, the way out of it, its top
	// (along the band), its half size on its plane (for the finger) and its texture's shape (tall / wide)
	private static Mesh faceMesh;
	private static Vector3 faceAt, faceOut = Vector3.forward, faceUp = Vector3.up;
	private static float faceHalfW = 0.006f, faceHalfH = 0.02f;
	private static int texW = 160, texH = 640;
	private static bool upChosen, flip;
	// the display's middle as a transform (forward into it, up its top), its renderer, texture and brightness
	private static Transform spot;
	private static MeshRenderer faceR;
	private static Texture2D faceTex;
	private static float bright;

	// the pages
	private static Canvas pages;
	private static RectTransform pagesRoot, questHolder, buffHolder, activityHolder;
	private static CanvasGroup pagesGroup;
	private static Image dot0, dot1, dot2;
	private static TextMeshProUGUI emptyText;
	private static bool open;
	private static int page;
	private static float lowSince = -1f;

	// the finger on the face: where it came in (along the face's left-right), whether it slid
	private static bool touching, slid, touchWasPhone;

	// the game's pieces moved onto the watch
	private sealed class Piece
	{
		public RectTransform T;
		public Transform WasParent;
		public Vector2 WasAnchorMin, WasAnchorMax, WasPivot, WasPos, WasSize;
	}

	private static HudMenu hud;

	/// <summary>The game's HUD, once found (ControllerHints).</summary>
	internal static HudMenu Hud => hud != null && !hud.WasCollected ? hud : null;
	private static readonly Dictionary<string, Piece> pieces = new Dictionary<string, Piece>();
	private static float hudLookAt;
	private static bool buffOpenedByUs;

	/// <summary>The watch is drawn.</summary>
	public static bool Shown { get; private set; }

	/// <summary>Where a card over the watch stands (its bottom's middle), in the world.</summary>
	public static Vector3 CardBase => ChestPhone.Held && screenSpot != null && !screenSpot.WasCollected ? screenSpot.position + screenSpot.up * (screenHalfH + 0.03f * VRRig.S)
		: spot != null && !spot.WasCollected ? spot.position + Vector3.up * (0.03f * VRRig.S) : Vector3.zero;

	/// <summary>The backpack shows an item's card over the watch this frame (the pages step aside).</summary>
	public static bool ItemCardUp;

	public static void Tick()
	{
		// (watch50: the pages also run for the chest phone with the watch switched off; the watch isn't drawn then)
		bool watch = Plugin.Watch.Value;
		bool on = (watch || ChestPhone.Shows) && VRRig.Ready && Game.LocalPlayer != null && !Game.LocalPlayer.WasCollected;
		if (!on || !FullBody.DrawnHand(true, out Transform hand, out Transform twist, out Vector3 knuckles, out Vector3 thumb) || twist == null)
		{
			Hide();
			return;
		}
		try
		{
			SlowStart();
			handName = hand.name;
			twistName = twist.name;
			Hook();
			Load();
			bool placed = Place(hand, twist, thumb);
			SlowMark(0);
			if (!placed)
			{
				Hide();
				return;
			}
			if (!watch)
			{
				// only the phone's pages: the watch not drawn, the game's own worn watch left as it is
				foreach (Component c in new Component[] { drawn, faceR })
				{
					if (c != null && !c.WasCollected && c.gameObject.activeSelf)
					{
						c.gameObject.SetActive(false);
					}
				}
				ShowGameWatch();
			}
			else
			{
				foreach (Component c in new Component[] { drawn, faceR })
				{
					if (c != null && !c.WasCollected && !c.gameObject.activeSelf)
					{
						c.gameObject.SetActive(true);
					}
				}
				HideGameWatch(hand);
			}
			if (!watch)
			{
				open = false;
			}
			SlowMark(1);
			ScreensTick();
			SlowMark(2);
			TakePieces();
			SlowMark(3);
			Face();
			SlowMark(4);
			Touch();
			SlowMark(8);
			Pages();
			SlowMark(9);
			Notes();
			SlowMark(10);
			TimerTick();
			SlowMark(11);
			OnlineTick();
			SlowMark(12);
			if (watch && Plugin.Recorders.Value)
			{
				CheckPicture();
			}
			SlowMark(13);
			SlowEnd();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: " + ex);
			Hide();
		}
	}

	private static void Hide()
	{
		if (!Plugin.Watch.Value)
		{
			ShowGameWatch();
		}
		if (!Shown && pieces.Count == 0)
		{
			return;
		}
		Shown = false;
		ScreensHide();
		Show(pages, false);
		foreach (Component c in new Component[] { drawn, faceR })
		{
			if (c != null && !c.WasCollected && c.gameObject.activeSelf)
			{
				c.gameObject.SetActive(false);
			}
		}
		open = false;
		CloseBuffs();
		HideFlat(false);
		HideOnWatch(false);
		EndNote(noteView);
		Badge(0);
		GiveBackAll();
		TimerShow(false);
	}

	private static void Show(Canvas c, bool on)
	{
		if (c != null && !c.WasCollected && c.gameObject.activeSelf != on)
		{
			c.gameObject.SetActive(on);
		}
	}

	// ---- the watch's model and shape ----

	// [UI] WatchModel (testing): every wrist item the game has (ItemType Clothing 5, ClothingItemType AccWrist 11: IDs
	// 511xxxxx), by ID; NextModel goes round them and Worn
	private static List<int> wristItems;
	private static bool modelHooked;

	private static int TestModel()
	{
		if (!modelHooked)
		{
			modelHooked = true;
			Plugin.WatchModel.SettingChanged += (EventHandler)((object s, EventArgs e) => dirty = true);
		}
		return int.TryParse(Plugin.WatchModel.Value, out int id) && id > 0 ? id : 0;
	}

	private static List<int> WristItems()
	{
		if (wristItems != null)
		{
			return wristItems;
		}
		var list = new List<int>();
		try
		{
			Il2CppSystem.Collections.IEnumerator e = ItemDatabase.Instance.GetAllByType(ItemType.Clothing).Cast<Il2CppSystem.Collections.IEnumerable>().GetEnumerator();
			while (e.MoveNext())
			{
				ClothingItemData d = e.Current?.TryCast<ClothingItemData>();
				if (d != null && d.ID / 100000 == 511 && !string.IsNullOrEmpty(d.PrefabAddress))
				{
					list.Add(d.ID);
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: the game's wrist items: " + ex.Message);
			return list;
		}
		list.Sort();
		wristItems = list;
		Plugin.L.LogInfo("Watch: the game has " + list.Count + " wrist items (for [UI] WatchModel)");
		return list;
	}

	private static string NameOf(int id)
	{
		try
		{
			ClothingItemData d = ItemDatabase.Instance.GetItemData(Item.New(id))?.TryCast<ClothingItemData>();
			if (d == null)
			{
				return id.ToString();
			}
			string s = string.IsNullOrEmpty(d.DisplayName) ? null : Mdl.LocalizationManager.FromStringID(d.DisplayName, (Gameloft.Localization.Formatter.IResolver)null, null);
			return string.IsNullOrEmpty(s) || s == d.DisplayName ? d.Name : s;
		}
		catch
		{
			return id.ToString();
		}
	}

	/// <summary>[UI] WatchModel as shown in the settings menu.</summary>
	public static string ModelName
	{
		get
		{
			int id = TestModel();
			if (id == 0)
			{
				return "Worn";
			}
			List<int> all = WristItems();
			return NameOf(id) + " (" + (all.IndexOf(id) + 1) + " / " + all.Count + ")";
		}
	}

	/// <summary>The next (dir +1) or the one before (-1) of Worn and the game's wrist items.</summary>
	public static void NextModel(int dir)
	{
		List<int> all = WristItems();
		int at = all.IndexOf(TestModel());
		int next = ((at + 1 + dir) % (all.Count + 1) + all.Count + 1) % (all.Count + 1) - 1;
		Plugin.WatchModel.Value = next < 0 ? "Worn" : all[next].ToString();
		dirty = true;
	}

	private static AvatarAppearance App()
	{
		PlayerAvatar p = Game.LocalPlayer;
		return p != null && !p.WasCollected ? p.GetComponentInChildren<AvatarAppearance>(true) : null;
	}

	private static void Hook()
	{
		AvatarAppearance app = App();
		if (app == null || (appHooked != null && !appHooked.WasCollected && appHooked.Pointer == app.Pointer))
		{
			return;
		}
		avatarChanged ??= DelegateSupport.ConvertDelegate<AvatarAppearance.AvatarChanged>((Action<AvatarAppearance>)(a => dirty = true));
		app.add_OnAvatarChanged(avatarChanged);
		appHooked = app;
		dirty = true;
	}

	// Another model on your wrist than the wrist item your character wears: that item's mesh, so the drawn body's copy of it
	// can be hidden too (both were drawn, one in the other). Only its name is read.
	private static AsyncOperationHandle<GameObject> under;
	private static bool underLoading;

	private static void LoadUnder()
	{
		if (!underLoading || !under.IsDone)
		{
			return;
		}
		underLoading = false;
		GameObject prefab = under.Status == AsyncOperationStatus.Succeeded ? under.Result : null;
		SkinnedMeshRenderer smr = prefab != null ? prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
		if (smr != null && smr.sharedMesh != null && !worn)
		{
			HideMesh(smr.sharedMesh.name);
		}
		Release(under);
	}

	// the character's own wrist item, by its mesh: hidden while ours is drawn
	private static void HideMesh(string mesh)
	{
		if (mesh != wornMesh)
		{
			ShowGameWatch();
			wornMesh = mesh;
		}
	}

	private static string PrefabOf(ClothingItemData d, bool male) =>
		d == null ? null : male && !string.IsNullOrEmpty(d.MalePrefabAddress) ? d.MalePrefabAddress : d.PrefabAddress;

	private static void Load()
	{
		LoadUnder();
		if (loading)
		{
			if (!handle.IsDone)
			{
				return;
			}
			loading = false;
			GameObject prefab = handle.Status == AsyncOperationStatus.Succeeded ? handle.Result : null;
			if (prefab == null)
			{
				Plugin.L.LogWarning("Watch: the watch's prefab didn't load (" + handle.Status + ")");
				return;
			}
			Shape(prefab);
			return;
		}
		if (!dirty)
		{
			return;
		}
		if (underLoading)
		{
			// (the last look first)
			return;
		}
		dirty = false;
		AvatarAppearance app = App();
		bool male = app != null && app.IsMale;
		Item item = default;
		worn = false;
		try
		{
			if (app != null && app.CurrentAvatar != null)
			{
				item = app.CurrentAvatar.CurrentClothingItem(ClothingItemType.AccWrist);
				worn = item.ItemID != 0;
			}
		}
		catch
		{
		}
		int test = TestModel();
		wearsIt = worn && item.ItemID == test;
		if (test != 0)
		{
			string underAddr = worn && !wearsIt ? PrefabOf(ItemDatabase.Instance.GetItemData(item)?.TryCast<ClothingItemData>(), male) : null;
			if (!string.IsNullOrEmpty(underAddr))
			{
				under = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)underAddr);
				underLoading = true;
			}
			item = Item.New(test);
			worn = false;
		}
		else if (!worn)
		{
			item = Item.New(DefaultWatch);
		}
		ClothingItemData d = ItemDatabase.Instance.GetItemData(item)?.TryCast<ClothingItemData>();
		what = (test != 0 ? "test model " : worn ? "worn " : "plain ") + item.ItemID + " " + (d != null ? d.Name : "?") + (male ? " (male)" : " (female)");
		string addr = PrefabOf(d, male);
		if (string.IsNullOrEmpty(addr))
		{
			Plugin.L.LogWarning("Watch: no prefab for " + what);
			return;
		}
		if (handleSet)
		{
			Release(handle);
		}
		handle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)addr);
		handleSet = true;
		loading = true;
		Plugin.L.LogInfo("Watch: the " + what + " (" + addr + ")");
	}

	// the watch's mesh in the twist bone's space, from the mesh's bind poses
	private static void Shape(GameObject prefab)
	{
		bool ok = false;
		GameObject hide = new GameObject("VR_WatchTemp");
		hide.SetActive(false);
		try
		{
			GameObject inst = Object.Instantiate(prefab, hide.transform);
			SkinnedMeshRenderer smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
			Mesh src = smr != null ? smr.sharedMesh : null;
			if (src == null)
			{
				Plugin.L.LogWarning("Watch: " + prefab.name + " has no skinned mesh: not drawn");
				return;
			}
			if (worn || wearsIt)
			{
				HideMesh(src.name);
			}
			Matrix4x4[] binds = src.bindposes;
			Vector3[] v = src.vertices;
			if (v == null || v.Length == 0 || binds == null || binds.Length < 1)
			{
				Plugin.L.LogWarning("Watch: " + prefab.name + ": " + (v?.Length ?? 0) + " vertices, " + (binds?.Length ?? 0) + " bind poses: no shape");
				return;
			}
			// Into the twist bone's space. Each bind pose's bone by name (the prefab's own bones); the bone that moves most
			// of the vertices is the watch's; from its bind pose to the twist bone's by the body's skin's bind poses (the
			// same rest pose: twist <- body's bone). Without names: the nearest bind pose is the hand's, the farthest
			// the twist bone's (one bind pose: the hand's if the watch sits within 12 cm of its bone).
			Il2CppReferenceArray<Transform> bones = smr.bones;
			string[] names = new string[binds.Length];
			for (int k = 0; k < binds.Length; k++)
			{
				names[k] = bones != null && k < bones.Length && bones[k] != null ? bones[k].name : null;
			}
			int[] moves = new int[binds.Length];
			BoneWeight[] w = src.boneWeights;
			if (w != null && w.Length == v.Length)
			{
				foreach (BoneWeight bw in w)
				{
					if (bw.boneIndex0 >= 0 && bw.boneIndex0 < moves.Length)
					{
						moves[bw.boneIndex0]++;
					}
				}
			}
			int main = 0;
			var sb = new StringBuilder();
			int handK = 0, twistK = 0;
			float near = float.MaxValue, far = -1f;
			for (int k = 0; k < binds.Length; k++)
			{
				if (moves[k] > moves[main])
				{
					main = k;
				}
				Vector3 c = Vector3.zero;
				foreach (Vector3 p in v)
				{
					c += binds[k].MultiplyPoint3x4(p);
				}
				float d = (c / v.Length).magnitude;
				sb.Append(" " + k + ": " + (names[k] ?? "?") + " " + d.ToString("F3") + " m, moves " + moves[k]);
				if (d < near)
				{
					near = d;
					handK = k;
				}
				if (d > far)
				{
					far = d;
					twistK = k;
				}
			}
			Matrix4x4 b;
			string how;
			bool haveTwist = BodyBind(twistName, out Matrix4x4 bodyTwist);
			bool haveHand = BodyBind(handName, out Matrix4x4 bodyHand);
			if (names[main] != null && names[main] == twistName)
			{
				b = binds[main];
				how = "its bone is the twist bone";
			}
			else if (names[main] != null && haveTwist && BodyBind(names[main], out Matrix4x4 bodyBone))
			{
				b = bodyTwist * bodyBone.inverse * binds[main];
				how = "its bone " + names[main] + " to the twist bone by the body's rest pose";
			}
			else if (binds.Length >= 2)
			{
				b = binds[twistK];
				how = "no bone names: the farthest bind pose (" + twistK + ") as the twist bone's";
			}
			else if (near < 0.12f && haveTwist && haveHand)
			{
				b = bodyTwist * bodyHand.inverse * binds[0];
				how = "no bone names, one bind pose " + near.ToString("F3") + " m from its bone: the hand's, to the twist bone by the body's rest pose";
			}
			else
			{
				b = binds[0];
				how = "no bone names, one bind pose: taken as the twist bone's";
			}
			// the forearm's line: from the twist bone to the wrist (the hand bone at rest)
			Vector3 wrist = haveTwist && haveHand ? (bodyTwist * bodyHand.inverse).MultiplyPoint3x4(Vector3.zero)
				: b.MultiplyPoint3x4(binds[handK].inverse.MultiplyPoint3x4(Vector3.zero));
			axis = wrist.normalized;
			var mats = new StringBuilder();
			foreach (Material m in smr.sharedMaterials)
			{
				mats.Append(" " + (m != null ? m.name + " (" + (m.shader != null ? m.shader.name + (m.shader.isSupported ? "" : ", NOT SUPPORTED") : "no shader") + ")" : "none"));
			}
			Plugin.L.LogInfo("Watch: " + prefab.name + ", " + v.Length + " vertices; bind poses:" + sb + "; " + how + "; wrist "
				+ wrist.ToString("F3") + " from the twist bone; materials:" + mats);
			Vector3[] tv = new Vector3[v.Length];
			for (int i = 0; i < v.Length; i++)
			{
				tv[i] = b.MultiplyPoint3x4(v[i]);
			}
			shaped = false;
			model = new Mesh { name = "VR_Watch_" + src.name };
			model.vertices = tv;
			Vector3[] n = src.normals;
			if (n != null && n.Length == tv.Length)
			{
				for (int i = 0; i < n.Length; i++)
				{
					n[i] = b.MultiplyVector(n[i]).normalized;
				}
				model.normals = n;
			}
			else
			{
				n = null;
			}
			model.uv = src.uv;
			model.subMeshCount = src.subMeshCount;
			for (int s = 0; s < src.subMeshCount; s++)
			{
				model.SetTriangles(src.GetTriangles(s), s);
			}
			model.RecalculateBounds();
			modelMats = smr.sharedMaterials;
			if (drawn != null && !drawn.WasCollected)
			{
				Object.Destroy(drawn.gameObject);
				drawn = null;
			}
			FaceFromModel(src, tv, n);
			ok = true;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: shape of " + prefab.name + ": " + ex.Message);
		}
		finally
		{
			Object.Destroy(hide);
			// the model drawn keeps its prefab loaded (its materials and textures): the one before is let go only now; a
			// watch that can't be drawn shows nothing (not the one before)
			if (ok)
			{
				if (heldSet)
				{
					Release(held);
				}
				held = handle;
				heldSet = true;
			}
			else
			{
				Release(handle);
				model = null;
				shaped = false;
				if (drawn != null && !drawn.WasCollected)
				{
					Object.Destroy(drawn.gameObject);
					drawn = null;
				}
				if (heldSet)
				{
					Release(held);
					heldSet = false;
				}
			}
			handleSet = false;
		}
	}

	// The red fitness watch's screen in its texture: its mesh's name starts so, and the painted oval spans these pixels
	// of its 512 px texture (from the top left; a pixel past the painted edge all round, so none of it shows)
	private const string ScreenMesh = "watch02_default";
	private const float ScreenX0 = 22f, ScreenX1 = 145f, ScreenY0 = 21f, ScreenY1 = 488f, ScreenTex = 512f;
	// our display's texture: its width in pixels and a clear border round it (so nothing spills past its edge)
	private const int TexWide = 160, TexPad = 4;
	// how far the display is lifted off the watch's surface (metres)
	private const float Lift = 0.0004f;

	private static void FaceFromModel(Mesh src, Vector3[] v, Vector3[] n)
	{
		shaped = true;
		upChosen = false;
		faceMesh = null;
		Vector2[] uv = src.uv;
		if (src.name.StartsWith(ScreenMesh) && uv != null && uv.Length == v.Length && n != null && n.Length == v.Length && OnScreen(src, v, n, uv))
		{
			return;
		}
		Floating(v);
	}

	// the screen's part of the texture in UVs (Unity's: v from the bottom)
	private static bool InScreen(Vector2 p) => p.x >= ScreenX0 / ScreenTex && p.x <= ScreenX1 / ScreenTex
		&& p.y >= 1f - ScreenY1 / ScreenTex && p.y <= 1f - ScreenY0 / ScreenTex;

	// The display on the painted screen: every triangle with a corner in the screen's part of the texture, copied with
	// its UVs turned into our texture's (the screen's rectangle onto our display's drawn part), lifted along its
	// normals. The display's plane, middle, top and size from those triangles: its normal their area-weighted normal,
	// its top the texture's up (dP/dv) on that plane, its shape (tall / wide) the screen's real size along its UVs.
	private static bool OnScreen(Mesh src, Vector3[] v, Vector3[] n, Vector2[] uv)
	{
		int[] t = src.triangles;
		var pts = new List<Vector3>();
		var raw = new List<Vector2>();
		var idx = new List<int>();
		var map = new Dictionary<int, int>();
		Vector3 centre = Vector3.zero, normal = Vector3.zero, alongV = Vector3.zero;
		float area = 0f, perU = 0f, perV = 0f;
		int count = 0;
		float u0 = ScreenX0 / ScreenTex, u1 = ScreenX1 / ScreenTex, v0 = 1f - ScreenY1 / ScreenTex, v1 = 1f - ScreenY0 / ScreenTex;
		for (int k = 0; k + 2 < t.Length; k += 3)
		{
			if (!InScreen(uv[t[k]]) && !InScreen(uv[t[k + 1]]) && !InScreen(uv[t[k + 2]]))
			{
				continue;
			}
			count++;
			for (int j = 0; j < 3; j++)
			{
				int i = t[k + j];
				if (!map.TryGetValue(i, out int m))
				{
					m = pts.Count;
					map[i] = m;
					pts.Add(v[i] + n[i] * Lift);
					raw.Add(new Vector2((uv[i].x - u0) / (u1 - u0), (uv[i].y - v0) / (v1 - v0)));
				}
				idx.Add(m);
			}
			Vector3 a = v[t[k]], b = v[t[k + 1]], c = v[t[k + 2]];
			Vector3 cr = Vector3.Cross(b - a, c - a);
			if (Vector3.Dot(cr, n[t[k]] + n[t[k + 1]] + n[t[k + 2]]) < 0f)
			{
				cr = -cr;
			}
			float ar = cr.magnitude * 0.5f;
			area += ar;
			centre += (a + b + c) / 3f * ar;
			normal += cr;
			// the surface's way and stretch along the texture's u and v (dP/du, dP/dv)
			Vector2 d1 = uv[t[k + 1]] - uv[t[k]], d2 = uv[t[k + 2]] - uv[t[k]];
			float det = d1.x * d2.y - d2.x * d1.y;
			if (Mathf.Abs(det) > 1e-10f)
			{
				Vector3 dPdu = ((b - a) * d2.y - (c - a) * d1.y) / det;
				Vector3 dPdv = ((c - a) * d1.x - (b - a) * d2.x) / det;
				perU += dPdu.magnitude * ar;
				perV += dPdv.magnitude * ar;
				alongV += dPdv * ar;
			}
		}
		if (count == 0 || area < 1e-8f || perU <= 0f || perV <= 0f)
		{
			Plugin.L.LogWarning("Watch: the " + what + ": no triangle reaches its texture's screen: a floating display instead");
			return false;
		}
		centre /= area;
		faceOut = normal.normalized;
		faceUp = Vector3.ProjectOnPlane(alongV, faceOut).normalized;
		float wide = (u1 - u0) * perU / area, tall = (v1 - v0) * perV / area;
		texW = TexWide;
		texH = Mathf.Clamp(Mathf.RoundToInt(TexWide * tall / wide), TexWide, TexWide * 8);
		// the display's middle on its outermost point; its size on its plane from the corners inside the screen's part
		float top = float.MinValue;
		foreach (Vector3 p in pts)
		{
			top = Mathf.Max(top, Vector3.Dot(p, faceOut));
		}
		faceAt = centre + faceOut * (top - Vector3.Dot(centre, faceOut));
		Vector3 across = Vector3.Cross(faceUp, faceOut);
		float hw = 0f, hh = 0f;
		foreach (KeyValuePair<int, int> e in map)
		{
			if (InScreen(uv[e.Key]))
			{
				Vector3 d = v[e.Key] - faceAt;
				hw = Mathf.Max(hw, Mathf.Abs(Vector3.Dot(d, across)));
				hh = Mathf.Max(hh, Mathf.Abs(Vector3.Dot(d, faceUp)));
			}
		}
		faceHalfW = Mathf.Max(0.003f, hw);
		faceHalfH = Mathf.Max(0.003f, hh);
		var fuv = new Vector2[raw.Count];
		var cols = new Color[raw.Count];
		for (int i = 0; i < raw.Count; i++)
		{
			fuv[i] = new Vector2((TexPad + raw[i].x * texW) / (texW + 2f * TexPad), (TexPad + raw[i].y * texH) / (texH + 2f * TexPad));
			cols[i] = Color.white;
		}
		faceMesh = new Mesh { name = "VR_WatchScreen" };
		faceMesh.vertices = pts.ToArray();
		faceMesh.uv = fuv;
		faceMesh.colors = cols;
		faceMesh.triangles = idx.ToArray();
		faceMesh.RecalculateBounds();
		Vector3 outward = Vector3.ProjectOnPlane(centre, axis).normalized;
		Plugin.L.LogInfo("Watch: the " + what + ": the display lies on the screen its texture paints (pixels " + ScreenX0 + "-" + ScreenX1 + " x " + ScreenY0 + "-"
			+ ScreenY1 + " of " + ScreenTex + "): " + count + " of " + t.Length / 3 + " triangles, " + v.Length + " vertices; the screen " + (wide * 1000f).ToString("F1")
			+ " x " + (tall * 1000f).ToString("F1") + " mm along its surface (texture " + texW + " x " + texH + " px), " + (faceHalfW * 2000f).ToString("F1") + " x "
			+ (faceHalfH * 2000f).ToString("F1") + " mm seen from straight on; its middle " + faceAt.ToString("F4") + " from the twist bone, facing "
			+ Vector3.Angle(faceOut, outward).ToString("F0") + " degrees from straight out of the forearm");
		return true;
	}

	// any other watch: a flat display 1.6 cm wide floating 8 mm over its top, straight out from the forearm
	private static void Floating(Vector3[] v)
	{
		Vector3 mid = Vector3.zero;
		foreach (Vector3 p in v)
		{
			mid += p;
		}
		mid /= Mathf.Max(1, v.Length);
		Vector3 outward = Vector3.ProjectOnPlane(mid, axis);
		outward = outward.sqrMagnitude > 1e-8f ? outward.normalized : Vector3.Cross(axis, Vector3.up).normalized;
		float outTop = float.MinValue;
		foreach (Vector3 p in v)
		{
			outTop = Mathf.Max(outTop, Vector3.Dot(p, outward));
		}
		faceOut = outward;
		faceUp = Vector3.Cross(outward, axis).normalized;
		faceAt = mid + outward * (outTop + 0.008f - Vector3.Dot(mid, outward));
		texW = TexWide;
		texH = TexWide * 3;
		faceHalfW = 0.008f;
		faceHalfH = faceHalfW * texH / texW;
		Vector3 across = Vector3.Cross(faceUp, faceOut);
		float pw = faceHalfW * (texW + 2f * TexPad) / texW, ph = faceHalfH * (texH + 2f * TexPad) / texH;
		faceMesh = new Mesh { name = "VR_WatchFloating" };
		faceMesh.vertices = new[] { faceAt - across * pw - faceUp * ph, faceAt + across * pw - faceUp * ph, faceAt + across * pw + faceUp * ph, faceAt - across * pw + faceUp * ph };
		faceMesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
		faceMesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
		faceMesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
		faceMesh.RecalculateBounds();
		Plugin.L.LogInfo("Watch: the " + what + " has no screen we know: the display floats just over it");
	}


	// ---- where it is ----

	// the watch's own frame: on the forearm, turned with [UI] WatchTwistFollow of the drawn twist bone's twist (its
	// turn round the forearm's line relative to the forearm bone); at 100 % it is the twist bone itself
	private static Transform frame;
	private static float twistLogAt;

	private static bool Place(Transform hand, Transform twist, Vector3 thumb)
	{
		if (!shaped || model == null || faceMesh == null)
		{
			return false;
		}
		Transform lower = hand.parent;
		if (lower == null)
		{
			return false;
		}
		// the display's top: the side away from the thumb (away from you with the arm across in front); the texture is
		// drawn turned round when the screen's own top is the thumb's side
		if (!upChosen)
		{
			upChosen = true;
			Vector3 thumbHere = Quaternion.Inverse(twist.rotation) * (hand.rotation * thumb);
			flip = Vector3.Dot(faceUp, -thumbHere) < 0f;
			faceDrawn = null;
			Plugin.L.LogInfo("Watch: the display's top " + (flip ? "turned round: " : "as painted: ") + (flip ? -faceUp : faceUp).ToString("F2")
				+ " (the thumb " + thumbHere.ToString("F2") + " in the twist bone's space)");
		}
		if (frame == null || frame.WasCollected)
		{
			frame = new GameObject("VR_WatchFrame").transform;
		}
		if (frame.parent == null || frame.parent.Pointer != lower.Pointer)
		{
			frame.SetParent(lower, false);
		}
		bool own = twist != lower;
		frame.localPosition = own ? twist.localPosition : Vector3.zero;
		frame.localScale = own ? twist.localScale : Vector3.one;
		frame.localRotation = own ? FollowTwist(twist.localRotation, hand.localPosition, Plugin.WatchTwistFollow.Value / 100f) : Quaternion.identity;
		if (own && Time.unscaledTime >= twistLogAt)
		{
			twistLogAt = Time.unscaledTime + 30f;
			Plugin.L.LogInfo("Watch: the twist bone turned " + TwistAngle(twist.localRotation, hand.localPosition).ToString("F0")
				+ " degrees round the forearm (the watch follows " + Plugin.WatchTwistFollow.Value.ToString("F0") + " % of it)");
		}
		// [UI] WatchRoll / Tilt / Spin and Along / Out / Round, round the display's middle
		Quaternion turn = Quaternion.AngleAxis(Plugin.WatchRoll.Value, axis)
			* Quaternion.AngleAxis(Plugin.WatchTilt.Value, Vector3.Cross(faceOut, axis).normalized)
			* Quaternion.AngleAxis(Plugin.WatchSpin.Value, -faceOut);
		Vector3 pivot = axis * Vector3.Dot(faceAt, axis);
		Vector3 move = (axis * Plugin.WatchAlong.Value + faceOut * Plugin.WatchOut.Value + faceUp * Plugin.WatchRound.Value) * 0.01f;
		if (drawn == null || drawn.WasCollected)
		{
			GameObject g = new GameObject("VR_WatchModel");
			drawn = g.transform;
			g.AddComponent<MeshFilter>().sharedMesh = model;
			g.AddComponent<MeshRenderer>().sharedMaterials = modelMats;
		}
		Attach(drawn, frame, pivot + move - turn * pivot, turn, Vector3.one);
		drawn.gameObject.layer = twist.gameObject.layer;
		// the display and its middle ride the model (the same space)
		if (faceR == null || faceR.WasCollected)
		{
			GameObject g = new GameObject("VR_WatchDisplay");
			g.AddComponent<MeshFilter>();
			faceR = g.AddComponent<MeshRenderer>();
			faceR.sharedMaterial = Util.MakeUnlitMaterial(Color.white, 3050);
			faceDrawn = null;
		}
		MeshFilter mf = faceR.GetComponent<MeshFilter>();
		if (mf.sharedMesh != faceMesh)
		{
			mf.sharedMesh = faceMesh;
		}
		Attach(faceR.transform, drawn, Vector3.zero, Quaternion.identity, Vector3.one);
		faceR.gameObject.layer = 5;
		if (spot == null || spot.WasCollected)
		{
			spot = new GameObject("VR_WatchSpot").transform;
		}
		Attach(spot, drawn, faceAt, Quaternion.LookRotation(-faceOut, flip ? -faceUp : faceUp), Vector3.one);
		Shown = true;
		return true;
	}


	// a turn split into its twist round the forearm's line (toHand: the hand's way from the forearm bone) and the rest;
	// the twist scaled by f
	private static Quaternion FollowTwist(Quaternion q, Vector3 toHand, float f)
	{
		Vector3 a = toHand.normalized;
		Vector3 p = a * Vector3.Dot(new Vector3(q.x, q.y, q.z), a);
		float m = Mathf.Sqrt(p.sqrMagnitude + q.w * q.w);
		if (m < 1e-6f)
		{
			return q;
		}
		Quaternion tw = new Quaternion(p.x / m, p.y / m, p.z / m, q.w / m);
		Quaternion swing = q * Quaternion.Inverse(tw);
		return swing * Quaternion.AngleAxis(TwistAngle(q, toHand) * f, a);
	}

	private static float TwistAngle(Quaternion q, Vector3 toHand)
	{
		Vector3 a = toHand.normalized;
		float ang = 2f * Mathf.Atan2(Vector3.Dot(new Vector3(q.x, q.y, q.z), a), q.w) * Mathf.Rad2Deg;
		return ang > 180f ? ang - 360f : ang < -180f ? ang + 360f : ang;
	}


	private static void Attach(Transform t, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale)
	{
		if (t.parent == null || t.parent.Pointer != parent.Pointer)
		{
			t.SetParent(parent, false);
		}
		t.localPosition = pos;
		t.localRotation = rot;
		t.localScale = scale;
		if (!t.gameObject.activeSelf)
		{
			t.gameObject.SetActive(true);
		}
	}

	// the drawn body's copy of the game's watch follows the hand into the forearm: ours stands in for it
	private static SkinnedMeshRenderer gameWatch;
	private static float gameWatchLookAt;

	private static void HideGameWatch(Transform hand)
	{
		if (wornMesh == null)
		{
			return;
		}
		if (gameWatch != null && !gameWatch.WasCollected)
		{
			if (gameWatch.enabled)
			{
				gameWatch.enabled = false;
			}
			return;
		}
		// (looked for once a second until found: the drawn body is rebuilt when the outfit changes)
		if (Time.unscaledTime < gameWatchLookAt)
		{
			return;
		}
		gameWatchLookAt = Time.unscaledTime + 1f;
		Transform top = hand;
		while (top.parent != null && FullBody.IsOurs(top.parent))
		{
			top = top.parent;
		}
		foreach (SkinnedMeshRenderer r in top.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (r != null && r.enabled && r.sharedMesh != null && r.sharedMesh.name.StartsWith(wornMesh))
			{
				r.enabled = false;
				gameWatch = r;
				Plugin.L.LogInfo("Watch: the drawn body's " + r.name + " hidden (ours rides the forearm)");
			}
		}
	}

	// ---- the display ----

	// The energy shown is the HUD's own energy bar (ManaBar), drawn upright on the display: every image of it that is
	// on (the track, the fill, its low / empty / well-fed versions and glows, the icon), with its own sprite (9-sliced as
	// the game slices it, and filled as it fills), colour and alpha, where the game has it now in the bar's own space.
	// So it looks and behaves as the flat bar does: its 2 s change tween, its low-energy warning, the well-fed part,
	// the empty icon, its shake. The bar's space is turned a quarter round (the icon at the bottom, the bar going up)
	// and scaled so its track is 0.32 of the display's width. The bar is looked at 30 times a second and the display
	// drawn again when something on it changed (at most 20 times a second). Not drawn: its particles (the well-fed
	// sparkles) and the "+" of a refill (a text).
	private const float BarWide = 0.32f;

	// one image of the bar as it is now: its rectangle in the bar's space, its picture and how it is drawn
	private sealed class BarPart
	{
		public float X0, X1, Y0, Y1;
		public Pixels Pic;
		public Color Tint;
		// the tint's parts, read once (Color's own calls go into the game's code)
		public float TintR, TintG, TintB, TintA;
		public bool Sliced, Stretch;
		public float Fill = 1f;
		// on the display (its width's units): along the bar from the icon's middle, and across
		public float A0, A1, C0, C1;
	}

	// a sprite's (or raw texture's) pixels, read once; its 9-slice border in the bar's units (left, bottom, right, top)
	private sealed class Pixels
	{
		public Color[] Px;
		public int W, H;
		public Vector4 Border;
		public float UnitsPerPx;
	}

	private static readonly Dictionary<string, Pixels> pics = new Dictionary<string, Pixels>();
	private static readonly List<BarPart> barParts = new List<BarPart>();
	private static ManaBar barSeen;
	// the icon's middle at rest (the bar's space): the display's anchor
	private static Vector2 iconAt;
	private static bool iconAtSet;
	private static float barLookAt, barDrawnAt;
	private static string faceDrawn;
	private static bool questQ;
	private static readonly StringBuilder barState = new StringBuilder();

	private static void Face()
	{
		bright = Mathf.MoveTowards(bright, Gestures.WristLook ? 1f : 0f, Time.unscaledDeltaTime / 0.2f);
		float a = Mathf.Lerp(0.3f, 1f, bright);
		Material m = faceR.sharedMaterial;
		if (m != null)
		{
			m.color = new Color(a, a, a, 1f);
		}
		if (Time.unscaledTime < barLookAt && faceTex != null && !faceTex.WasCollected)
		{
			return;
		}
		barLookAt = Time.unscaledTime + 1f / 30f;
		Profile prof = BackpackContent.FullProfile;
		questQ = prof != null && prof.HasTrackedMission;
		SlowMark(4);
		ReadBar();
		SlowMark(5);
		string state = barState + "/" + questQ + "/" + flip + "/" + texW + "x" + texH;
		if ((state != faceDrawn && Time.unscaledTime >= barDrawnAt) || faceTex == null || faceTex.WasCollected)
		{
			faceDrawn = state;
			barDrawnAt = Time.unscaledTime + 0.05f;
			DrawFace(questQ);
			if (m != null && m.mainTexture != faceTex)
			{
				m.mainTexture = faceTex;
			}
		}
		SlowMark(6);
		// the phone's screen, its bar drawn the same way
		ScreenFace(barState + "/" + questQ);
		SlowMark(7);
	}

	// Record (watch55): a tick of the watch that took over 20 ms says which of its parts took the time ("Watch: slow
	// frame"), to name the 150 to 470 ms frames seen in the frame-time log since watch13. Costs a clock read per part.
	private static readonly System.Diagnostics.Stopwatch slowClock = new System.Diagnostics.Stopwatch();
	private static readonly string[] SlowNames = { "place", "show/hide", "screens", "game pieces", "face (other)", "bar read", "watch face drawn",
		"phone screen drawn", "touch", "pages", "notes", "timer", "online", "picture check" };
	private static readonly double[] slowMs = new double[14];
	private static double slowLast;
	private static float slowLogAt;

	private static void SlowStart()
	{
		System.Array.Clear(slowMs, 0, slowMs.Length);
		slowClock.Restart();
		slowLast = 0;
	}

	private static void SlowMark(int part)
	{
		double now = slowClock.Elapsed.TotalMilliseconds;
		slowMs[part] += now - slowLast;
		slowLast = now;
	}

	private static void SlowEnd()
	{
		double total = slowClock.Elapsed.TotalMilliseconds;
		if (total < 20.0 || Time.unscaledTime < slowLogAt)
		{
			return;
		}
		slowLogAt = Time.unscaledTime + 1f;
		var sb = new System.Text.StringBuilder("Watch: slow frame, " + total.ToString("F1") + " ms:");
		for (int i = 0; i < slowMs.Length; i++)
		{
			if (slowMs[i] >= 0.5)
			{
				sb.Append(' ').Append(SlowNames[i]).Append(' ').Append(slowMs[i].ToString("F1")).Append(',');
			}
		}
		sb.Append(" (the watch face " + (texW + 2 * TexPad) + " x " + (texH + 2 * TexPad) + " px, the phone screen " + (hostTexW + 2 * TexPad) + " x " + (hostTexH + 2 * TexPad) + " px)");
		Plugin.L.LogInfo(sb.ToString());
	}

	// The bar's images that are on now, in the order the game draws them, each with its rectangle in the bar's space
	// (ManaBar's own RectTransform: x along the bar, y across), and a short text of all of it to tell a change.
	private static void ReadBar()
	{
		barParts.Clear();
		barState.Clear();
		ManaBar bar = hud != null && !hud.WasCollected ? hud._manaBar : null;
		if (bar == null)
		{
			return;
		}
		Transform root = bar.transform;
		if (barSeen == null || barSeen.WasCollected || barSeen.Pointer != bar.Pointer)
		{
			barSeen = bar;
			iconAtSet = false;
			pics.Clear();
		}
		try
		{
			if (!iconAtSet)
			{
				Transform icon = root.Find("Icon");
				RectTransform ir = icon != null ? icon.GetComponent<RectTransform>() : null;
				if (ir == null)
				{
					return;
				}
				iconAt = root.InverseTransformPoint(ir.TransformPoint(ir.rect.center));
				iconAtSet = true;
				Plugin.L.LogInfo("Watch: the HUD's energy bar drawn on the display (its icon at " + iconAt.ToString("F1") + " in the bar)");
			}
			foreach (Graphic g in root.GetComponentsInChildren<Graphic>(false))
			{
				if (g == null || !g.enabled || !g.gameObject.activeInHierarchy)
				{
					continue;
				}
				Image im = g.TryCast<Image>();
				RawImage raw = im == null ? g.TryCast<RawImage>() : null;
				if (im == null && raw == null)
				{
					continue;
				}
				float alpha = g.color.a * (g.canvasRenderer != null ? g.canvasRenderer.GetAlpha() : 1f);
				foreach (CanvasGroup cg in g.GetComponentsInParent<CanvasGroup>())
				{
					alpha *= cg.alpha;
					if (cg.transform == root)
					{
						break;
					}
				}
				if (alpha < 0.01f)
				{
					continue;
				}
				Pixels pic = im != null ? SpritePixels(im) : RawPixels(raw);
				if (pic == null)
				{
					continue;
				}
				RectTransform rt = g.rectTransform;
				Rect r = rt.rect;
				Vector3 p0 = root.InverseTransformPoint(rt.TransformPoint(r.min)), p1 = root.InverseTransformPoint(rt.TransformPoint(r.max));
				var part = new BarPart
				{
					X0 = Mathf.Min(p0.x, p1.x), X1 = Mathf.Max(p0.x, p1.x), Y0 = Mathf.Min(p0.y, p1.y), Y1 = Mathf.Max(p0.y, p1.y),
					Pic = pic, Tint = new Color(g.color.r, g.color.g, g.color.b, alpha),
				};
				part.TintR = part.Tint.r;
				part.TintG = part.Tint.g;
				part.TintB = part.Tint.b;
				part.TintA = part.Tint.a;
				if (im != null)
				{
					part.Sliced = im.type == Image.Type.Sliced;
					part.Stretch = im.type == Image.Type.Sliced || im.type == Image.Type.Filled;
					if (im.type == Image.Type.Filled && im.fillMethod == Image.FillMethod.Horizontal)
					{
						part.Fill = im.fillOrigin == 0 ? im.fillAmount : -im.fillAmount;
					}
					if (im.type == Image.Type.Simple && im.preserveAspect)
					{
						Fit(part);
					}
				}
				barParts.Add(part);
				barState.Append(g.name).Append(Mathf.RoundToInt(part.X0 * 2f)).Append(',').Append(Mathf.RoundToInt(part.X1 * 2f)).Append(',')
					.Append(Mathf.RoundToInt(part.Y0 * 2f)).Append(',').Append(Mathf.RoundToInt(alpha * 32f)).Append(',').Append(Mathf.RoundToInt(part.Fill * 200f)).Append(';');
			}
		}
		catch (Exception ex)
		{
			barParts.Clear();
			barState.Clear().Append("failed");
			if (iconAtSet)
			{
				Plugin.L.LogWarning("Watch: the HUD's energy bar: " + ex.Message);
				iconAtSet = false;
			}
		}
	}

	// a picture kept whole in its rectangle (Image.preserveAspect): the rectangle shrunk to the picture's shape
	private static void Fit(BarPart p)
	{
		float w = p.X1 - p.X0, h = p.Y1 - p.Y0, ar = (float)p.Pic.W / Mathf.Max(1, p.Pic.H);
		if (w / Mathf.Max(1e-4f, h) > ar)
		{
			float nw = h * ar, cx = (p.X0 + p.X1) * 0.5f;
			p.X0 = cx - nw * 0.5f;
			p.X1 = cx + nw * 0.5f;
		}
		else
		{
			float nh = w / ar, cy = (p.Y0 + p.Y1) * 0.5f;
			p.Y0 = cy - nh * 0.5f;
			p.Y1 = cy + nh * 0.5f;
		}
	}

	private static Pixels SpritePixels(Image im)
	{
		Sprite s = im.sprite;
		if (s == null || s.texture == null)
		{
			return null;
		}
		string key = s.name + "|" + s.texture.GetInstanceID();
		if (pics.TryGetValue(key, out Pixels p))
		{
			return p;
		}
		Rect tr = s.textureRect;
		Texture t = s.texture;
		int w = Mathf.Max(1, Mathf.RoundToInt(tr.width)), h = Mathf.Max(1, Mathf.RoundToInt(tr.height));
		// UI units per sprite pixel: the canvas's 100 per unit over the sprite's own, by the image's multiplier
		float upp = 100f / Mathf.Max(1f, s.pixelsPerUnit) / Mathf.Max(0.01f, im.pixelsPerUnitMultiplier);
		p = new Pixels
		{
			Px = Read(t, new Rect(tr.x / t.width, tr.y / t.height, tr.width / t.width, tr.height / t.height), w, h), W = w, H = h,
			Border = s.border * upp, UnitsPerPx = upp,
		};
		pics[key] = p;
		Plugin.L.LogInfo("Watch: the energy bar's sprite " + s.name + " (" + w + " x " + h + " px, border " + s.border + ") read");
		return p;
	}

	private static Pixels RawPixels(RawImage raw)
	{
		Texture t = raw.texture;
		if (t == null)
		{
			return null;
		}
		string key = t.name + "|" + t.GetInstanceID();
		if (pics.TryGetValue(key, out Pixels p))
		{
			return p;
		}
		int w = Mathf.Clamp(t.width, 1, 256), h = Mathf.Clamp(t.height, 1, 256);
		p = new Pixels { Px = Read(t, raw.uvRect, w, h), W = w, H = h, Border = Vector4.zero, UnitsPerPx = 1f };
		pics[key] = p;
		Plugin.L.LogInfo("Watch: the energy bar's icon " + t.name + " (" + t.width + " x " + t.height + ") read");
		return p;
	}

	// a part's colour at (u, v) of its rectangle (0..1 each; its size w x h in the bar's units): 9-sliced as Unity slices
	// (the borders keep their size, shrunk together when the rectangle is smaller), filled from its left or right
	private static Rgba Sample(BarPart p, float u, float v, float w, float h, float scale)
	{
		if ((p.Fill >= 0f && u > p.Fill) || (p.Fill < 0f && u < 1f + p.Fill))
		{
			return default;
		}
		Pixels pic = p.Pic;
		float sx, sy;
		if (p.Sliced)
		{
			sx = Slice(u * w, w, pic.Border.x * scale, pic.Border.z * scale, pic.W, pic.UnitsPerPx * scale);
			sy = Slice(v * h, h, pic.Border.y * scale, pic.Border.w * scale, pic.H, pic.UnitsPerPx * scale);
		}
		else
		{
			sx = u * pic.W;
			sy = v * pic.H;
		}
		int x = Math.Clamp((int)sx, 0, pic.W - 1), y = Math.Clamp((int)sy, 0, pic.H - 1);
		Color c = pic.Px[y * pic.W + x];
		return new Rgba(c.r * p.TintR, c.g * p.TintG, c.b * p.TintB, c.a * p.TintA);
	}

	private static float Slice(float d, float size, float b0, float b1, int px, float upp)
	{
		float k = b0 + b1 > size && b0 + b1 > 0f ? size / (b0 + b1) : 1f;
		b0 *= k;
		b1 *= k;
		float p0 = b0 / (upp * k), p1 = b1 / (upp * k);
		if (d < b0)
		{
			return d / (upp * k);
		}
		if (d > size - b1)
		{
			return px - (size - d) / (upp * k);
		}
		float mid = size - b0 - b1;
		return mid > 1e-4f ? p0 + (d - b0) / mid * (px - p0 - p1) : p0;
	}

	// The display's texture, in its width's units (x from the middle, y down from the top; t = the drawn part's height):
	// the oval's outline (two half circles of radius 0.5 joined by straight sides) in the game's light frame colour,
	// the navy face 0.07 inside it; the quest mark in its top half circle; the HUD's energy bar stood up, its icon's
	// middle 0.62 over the bottom. The bar is thick as BarWide (k display widths per bar unit across it); along it, it
	// is shortened to reach from the icon to 0.95 under the top (the flat bar is far longer than the display): the
	// places and lengths of its stretching parts (track, fills) along it are scaled to that, while its round ends, the
	// icon and the other whole pictures keep their shape (their sizes scaled as across). Edges smoothed over a pixel;
	// the border round it clear.
	private static void DrawFace(bool quest)
	{
		int w = texW + 2 * TexPad, h = texH + 2 * TexPad;
		if (faceTex == null || faceTex.WasCollected || faceTex.width != w || faceTex.height != h)
		{
			if (faceTex != null && !faceTex.WasCollected)
			{
				Object.Destroy(faceTex);
			}
			faceTex = new Texture2D(w, h, TextureFormat.RGBA32, true);
			faceTex.name = "VR_WatchFaceTex";
			faceTex.wrapMode = TextureWrapMode.Clamp;
			faceTex.filterMode = FilterMode.Trilinear;
			faceTex.anisoLevel = 4;
			faceTex.hideFlags = HideFlags.HideAndDontSave;
			faceFresh = true;
		}
		float px = texW;
		float t = (float)texH / texW;
		// the bar's space to the display's: k display widths per bar unit (its track 20 units thick)
		float k = BarWide / 20f;
		float iconY = t - 0.62f;
		float reach = 0f;
		foreach (BarPart p in barParts)
		{
			reach = Mathf.Max(reach, p.X1 - iconAt.x);
		}
		float ka = reach > 1f ? Mathf.Min(k, (iconY - 0.95f) / reach) : k;
		foreach (BarPart p in barParts)
		{
			float mid = ((p.X0 + p.X1) * 0.5f - iconAt.x) * ka, half = (p.X1 - p.X0) * 0.5f * (p.Stretch ? ka : k);
			if (p.Stretch)
			{
				p.A0 = (p.X0 - iconAt.x) * ka;
				p.A1 = (p.X1 - iconAt.x) * ka;
			}
			else
			{
				p.A0 = mid - half;
				p.A1 = mid + half;
			}
			p.C0 = (p.Y0 - iconAt.y) * k;
			p.C1 = (p.Y1 - iconAt.y) * k;
		}
		Rgba frameC = Rgba.Of(UiLook.Frame), faceC = Rgba.Of(UiLook.Face), markC = Rgba.Of(UiLook.QuestMark);
		Rgba clear = new Rgba(frameC.R, frameC.G, frameC.B, 0f);
		bool flipped = flip;
		int n = barParts.Count;
		// a pixel's place in the display's width units (x from the middle, y down from the top), turned round if flipped
		void At(int xx, int yy, out float x, out float y)
		{
			x = (xx + 0.5f - TexPad) / px - 0.5f;
			y = (h - TexPad - (yy + 0.5f)) / px;
			if (flipped)
			{
				x = -x;
				y = t - y;
			}
		}
		Rgba BasePx(int xx, int yy)
		{
			At(xx, yy, out float x, out float y);
			float outer = Cover(Capsule(x, y, 0f, t, 0.5f), px);
			if (outer <= 0f)
			{
				return clear;
			}
			Rgba c = frameC;
			c = Over(c, faceC, Cover(Capsule(x, y, 0.07f, t - 0.07f, 0.43f), px));
			if (quest)
			{
				float dy = y - 0.7f;
				c = Over(c, markC, Cover(Math.Min(Capsule(x, y, 0.22f, 0.56f, 0.075f), MathF.Sqrt(x * x + dy * dy) - 0.085f), px));
			}
			c.A = outer;
			return c;
		}
		Rgba PartsPx(int xx, int yy, Rgba c)
		{
			At(xx, yy, out float x, out float y);
			// a quarter turn: up the display is along the bar, the display's right is the bar's down
			float al = iconY - y, ac = -x;
			for (int i = 0; i < n; i++)
			{
				BarPart p = barParts[i];
				if (al < p.A0 || al >= p.A1 || ac < p.C0 || ac >= p.C1)
				{
					continue;
				}
				float pw = p.A1 - p.A0, ph = p.C1 - p.C0;
				Rgba sc = Sample(p, (al - p.A0) / pw, (ac - p.C0) / ph, pw, ph, k);
				c = Over(c, sc, sc.A);
			}
			return c;
		}
		// the bar's rectangle on the texture: al = iconY - y, ac = -x (flipped: x and y turned round)
		int bx0 = 0, by0 = 0, bx1 = 0, by1 = 0;
		if (n > 0)
		{
			float a0 = float.MaxValue, a1 = float.MinValue, c0 = float.MaxValue, c1 = float.MinValue;
			foreach (BarPart p in barParts)
			{
				a0 = Math.Min(a0, p.A0);
				a1 = Math.Max(a1, p.A1);
				c0 = Math.Min(c0, p.C0);
				c1 = Math.Max(c1, p.C1);
			}
			float ya = iconY - a1, yb = iconY - a0, xa = -c1, xb = -c0;
			if (flipped)
			{
				xa = -xa;
				xb = -xb;
				ya = t - ya;
				yb = t - yb;
			}
			PixelBox(xa, xb, ya, yb, px, h, out bx0, out by0, out bx1, out by1);
		}
		string key = w + "x" + h + "/" + flipped + "/" + quest + "/" + ColourKey(UiLook.Frame) + "/" + ColourKey(UiLook.Face) + "/" + ColourKey(UiLook.QuestMark);
		Paint(facePaint, faceTex, faceFresh, w, h, key, BasePx, PartsPx, bx0, by0, bx1, by1);
		faceFresh = false;
	}

	private static readonly Painter facePaint = new Painter();
	private static bool faceFresh;

	// the distance from a standing capsule (x from -r to r, y from top to bottom, round ends of radius r); - inside
	private static float Capsule(float x, float y, float top, float bottom, float r)
	{
		float lo = top + r, hi = Math.Max(top + r, bottom - r);
		float cy = y < lo ? lo : y > hi ? hi : y;
		float dy = y - cy;
		return MathF.Sqrt(x * x + dy * dy) - r;
	}

	// a distance (in the width's units) to how much of the pixel is inside
	private static float Cover(float d, float px) => Clamp01F(0.5f - d * px);


	// a part of a texture (UVs), read back through the GPU at w x h
	private static Color[] Read(Texture tex, Rect part, int w, int h)
	{
		RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
		RenderTexture was = RenderTexture.active;
		Texture2D read = new Texture2D(w, h, TextureFormat.RGBA32, false);
		try
		{
			Graphics.Blit(tex, rt, part.size, part.position);
			RenderTexture.active = rt;
			read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
			read.Apply();
			return read.GetPixels();
		}
		finally
		{
			RenderTexture.active = was;
			RenderTexture.ReleaseTemporary(rt);
			Object.Destroy(read);
		}
	}

	// ---- the check picture ----

	// Once, 3 s after the watch first shows: a camera of ours 7 cm straight out from the display draws the watch and
	// the display (their layers) into a 512 px picture for two frames; the picture is then written to
	// BepInEx\dreamlightvr_watch_check.png.
	private static float checkAt = -1f;
	private static bool checkDone;
	private static Camera checkCam;
	private static RenderTexture checkRt;
	private static int checkFrame;

	private static void CheckPicture()
	{
		if (checkDone || spot == null)
		{
			return;
		}
		if (checkAt < 0f)
		{
			checkAt = Time.unscaledTime + 3f;
			return;
		}
		if (Time.unscaledTime < checkAt)
		{
			return;
		}
		try
		{
			float s = spot.lossyScale.x;
			float d = 0.07f * s;
			if (checkCam == null)
			{
				checkRt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
				checkRt.Create();
				GameObject g = new GameObject("VR_WatchCheckCam");
				checkCam = g.AddComponent<Camera>();
				checkCam.clearFlags = CameraClearFlags.SolidColor;
				checkCam.backgroundColor = new Color(0.5f, 0.5f, 0.5f, 1f);
				checkCam.cullingMask = (1 << drawn.gameObject.layer) | (1 << 5);
				checkCam.nearClipPlane = 0.005f * s;
				checkCam.farClipPlane = 1f;
				checkCam.depth = -60f;
				checkCam.targetTexture = checkRt;
				checkCam.stereoTargetEye = StereoTargetEyeMask.None;
				checkCam.allowHDR = false;
				checkCam.allowMSAA = false;
				checkCam.fieldOfView = 2f * Mathf.Atan(Mathf.Max(faceHalfH, faceHalfW) * 1.6f * s / d) * Mathf.Rad2Deg;
				UniversalAdditionalCameraData ud = Util.UData(checkCam);
				ud.renderType = CameraRenderType.Base;
				ud.renderPostProcessing = false;
				ud.allowXRRendering = false;
				VrScreen.Plain(checkCam);
				checkFrame = Time.frameCount;
			}
			checkCam.transform.position = spot.position - spot.forward * d;
			checkCam.transform.rotation = Quaternion.LookRotation(spot.forward, spot.up);
			if (Time.frameCount < checkFrame + 3)
			{
				return;
			}
			checkDone = true;
			RenderTexture was = RenderTexture.active;
			Texture2D pic = new Texture2D(512, 512, TextureFormat.RGBA32, false);
			RenderTexture.active = checkRt;
			pic.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
			pic.Apply();
			RenderTexture.active = was;
			string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "dreamlightvr_watch_check.png");
			System.IO.File.WriteAllBytes(path, ImageConversion.EncodeToPNG(pic));
			Object.Destroy(pic);
			Plugin.L.LogInfo("Watch: the check picture of the watch close up written to " + path);
		}
		catch (Exception ex)
		{
			checkDone = true;
			Plugin.L.LogWarning("Watch: the check picture: " + ex.Message);
		}
		if (checkDone)
		{
			if (checkCam != null)
			{
				Object.Destroy(checkCam.gameObject);
				checkCam = null;
			}
			if (checkRt != null)
			{
				checkRt.Release();
				Object.Destroy(checkRt);
				checkRt = null;
			}
		}
	}

	// ---- the pages' canvas ----

	private static Canvas MakeCanvas(string name, float width, out RectTransform root)
	{
		GameObject go = new GameObject(name);
		KeepOnReset.Keep(go);
		go.layer = 5;
		Canvas c = go.AddComponent<Canvas>();
		c.renderMode = RenderMode.WorldSpace;
		c.sortingOrder = 220;
		root = go.GetComponent<RectTransform>();
		root.sizeDelta = new Vector2(width, width);
		VrScreen.Own(c);
		return c;
	}

	private static RectTransform Child(string name, RectTransform parent, Vector2 pos, Vector2 size)
	{
		GameObject g = new GameObject(name);
		g.layer = 5;
		RectTransform t = g.AddComponent<RectTransform>();
		t.SetParent(parent, false);
		t.anchorMin = t.anchorMax = t.pivot = new Vector2(0.5f, 0.5f);
		t.anchoredPosition = pos;
		t.sizeDelta = size;
		return t;
	}

	private static Image Round(RectTransform parent, string name, float size, Color color)
	{
		Image i = Child(name, parent, Vector2.zero, new Vector2(size, size)).gameObject.AddComponent<Image>();
		i.sprite = Shapes.Circle;
		i.color = color;
		i.raycastTarget = false;
		return i;
	}

	private static TextMeshProUGUI Label(RectTransform parent, string name, Vector2 pos, float size, Color color)
	{
		TextMeshProUGUI t = Child(name, parent, pos, new Vector2(PageWidth, size * 1.2f)).gameObject.AddComponent<TextMeshProUGUI>();
		t.alignment = TextAlignmentOptions.Center;
		t.fontSize = size;
		t.fontStyle = FontStyles.Bold;
		t.color = color;
		t.raycastTarget = false;
		return t;
	}


	// ---- the game's HUD pieces ----

	private static void TakePieces()
	{
		if (hud == null || hud.WasCollected)
		{
			hud = null;
			if (Time.unscaledTime < hudLookAt)
			{
				return;
			}
			hudLookAt = Time.unscaledTime + 1f;
			foreach (HudMenu h in Object.FindObjectsByType<HudMenu>(FindObjectsSortMode.None))
			{
				if (h != null)
				{
					hud = h;
					break;
				}
			}
			if (hud == null)
			{
				return;
			}
			// (another HUD: the old one's pieces back to it, or away with it)
			GiveBackAll();
		}
		BuildPages();
		Take("quest", hud._questTracker, questHolder, false);
		BuffContent bc = hud._buffContent;
		Take("buffs", bc != null ? bc.BuffTip : null, buffHolder, false);
		Take("activity", hud._activityTracker, activityHolder, false);
	}

	// a piece of the game's is on the watch and showing something
	private static bool Shows(string key)
	{
		if (!pieces.TryGetValue(key, out Piece p) || p.T == null || p.T.WasCollected || !p.T.gameObject.activeInHierarchy)
		{
			return false;
		}
		foreach (Graphic g in p.T.GetComponentsInChildren<Graphic>(false))
		{
			if (g != null && g.enabled && g.color.a > 0.01f)
			{
				return true;
			}
		}
		return false;
	}

	// a piece's shown parts (all its graphics) kept round the quest page's middle (its holder at the page's middle)
	private static void Middle(string key, RectTransform holder)
	{
		if (!pieces.TryGetValue(key, out Piece p) || p.T == null || p.T.WasCollected || holder == null)
		{
			return;
		}
		holder.anchoredPosition = Vector2.zero;
		p.T.pivot = new Vector2(0.5f, 1f);
		p.T.anchoredPosition = Vector2.zero;
		float y0 = float.MaxValue, y1 = float.MinValue;
		foreach (Graphic g in p.T.GetComponentsInChildren<Graphic>(false))
		{
			if (g == null || !g.enabled)
			{
				continue;
			}
			RectTransform r = g.rectTransform;
			Rect rect = r.rect;
			float a = holder.InverseTransformPoint(r.TransformPoint(rect.min)).y, b = holder.InverseTransformPoint(r.TransformPoint(rect.max)).y;
			y0 = Mathf.Min(y0, a, b);
			y1 = Mathf.Max(y1, a, b);
		}
		if (y0 <= y1 && y1 - y0 < 2000f)
		{
			p.T.anchoredPosition = new Vector2(0f, -(y0 + y1) * 0.5f);
		}
	}

	// the activity tracker under the quest: its holder's top just under the quest tracker's visible parts
	private static void UnderQuest()
	{
		if (!pieces.TryGetValue("quest", out Piece q) || q.T == null || q.T.WasCollected || activityHolder == null)
		{
			return;
		}
		float bottom = float.MaxValue;
		foreach (Graphic g in q.T.GetComponentsInChildren<Graphic>(false))
		{
			if (g == null || !g.enabled)
			{
				continue;
			}
			RectTransform r = g.rectTransform;
			Rect rect = r.rect;
			bottom = Mathf.Min(bottom, questHolder.InverseTransformPoint(r.TransformPoint(rect.min)).y, questHolder.InverseTransformPoint(r.TransformPoint(rect.max)).y);
		}
		if (bottom < float.MaxValue && bottom > -2000f)
		{
			activityHolder.anchoredPosition = new Vector2(0f, bottom - 16f);
		}
		if (pieces.TryGetValue("activity", out Piece a) && a.T != null && !a.T.WasCollected)
		{
			// hung from its top middle (it grows downwards with what it tracks)
			a.T.pivot = new Vector2(0.5f, 1f);
			a.T.anchoredPosition = Vector2.zero;
		}
	}

	// the game's piece into our holder (fit: scaled to the holder's width), kept as it was to give back
	private static void Take(string key, Component c, RectTransform into, bool fit)
	{
		if (c == null || into == null)
		{
			return;
		}
		RectTransform rt = c.GetComponent<RectTransform>();
		if (rt == null)
		{
			return;
		}
		if (pieces.TryGetValue(key, out Piece p) && p.T != null && !p.T.WasCollected && p.T.Pointer == rt.Pointer && rt.parent != null && rt.parent.Pointer == into.Pointer)
		{
			// the game moves some of its pieces itself (the effects list): kept at our holder's middle
			rt.anchoredPosition = Vector2.zero;
			return;
		}
		Vector2 size = rt.rect.size;
		Piece was = new Piece
		{
			T = rt, WasParent = rt.parent, WasAnchorMin = rt.anchorMin, WasAnchorMax = rt.anchorMax, WasPivot = rt.pivot,
			WasPos = rt.anchoredPosition, WasSize = rt.sizeDelta,
		};
		rt.SetParent(into, false);
		rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
		if (size.x > 1f && size.y > 1f)
		{
			rt.sizeDelta = size;
		}
		rt.anchoredPosition = Vector2.zero;
		rt.localRotation = Quaternion.identity;
		float s = fit && size.x > 1f ? into.sizeDelta.x / size.x : 1f;
		rt.localScale = new Vector3(s, s, s);
		pieces[key] = was;
		Plugin.L.LogInfo("Watch: the game's " + c.GetIl2CppType().Name + " (" + size.ToString("F0") + " px) onto the watch" + (fit ? ", scaled " + s.ToString("F2") : ""));
	}

	private static void GiveBackAll()
	{
		foreach (Piece p in pieces.Values)
		{
			try
			{
				if (p.T != null && !p.T.WasCollected && p.WasParent != null && !p.WasParent.WasCollected)
				{
					p.T.SetParent(p.WasParent, false);
					p.T.anchorMin = p.WasAnchorMin;
					p.T.anchorMax = p.WasAnchorMax;
					p.T.pivot = p.WasPivot;
					p.T.anchoredPosition = p.WasPos;
					p.T.sizeDelta = p.WasSize;
					p.T.localScale = Vector3.one;
					CanvasGroup g = p.T.GetComponent<CanvasGroup>();
					if (g != null)
					{
						g.alpha = 1f;
					}
				}
				else if (p.T != null && !p.T.WasCollected)
				{
					// the HUD it came from is gone (Return to title): left on our canvas it lay under the next one's
					Object.Destroy(p.T.gameObject);
				}
			}
			catch
			{
			}
		}
		pieces.Clear();
	}

	// ---- the finger on the display: a tap shows or hides the pages, a slide across turns the page ----

	// The face is solid (TouchStop): the drawn fingertip rests on it while your finger goes deeper. A touch starts only
	// from above the face, at the moment the fingertip meets it (a tick, a flash); a finger that comes in from behind
	// or the side under the surface starts none until it has been above it again. While in contact: resting
	// [UI] WatchTapDwell with at most WatchTapTravel3 of sideways travel is a tap (fired on the glass, a second tick);
	// a quick tap, lifted off before the dwell with at most that travel, fires as it lifts (watch31's records: 8 of
	// his quick taps were in contact 0.11 to 0.17 s and moved 0.3 to 1.3 cm, 7 of them under 1 cm, and fired nothing).
	// Sliding WatchSlideTravel turns the page (no tap in that contact). Deeper than 6 cm, or off the face sideways
	// while under it, cancels. All in the face's own space (it moves with your arm).
	private enum Contact { Away, Behind, On }

	private static Contact contact;
	private static float touchAt, travel, drag, depthMax;
	private static Vector2 touchFrom;
	private static bool tapped, wasAbove, onFace;

	private static void Touch()
	{
		// watch50: the phone's screen while it is in a hand (touched by the other hand's finger), else the watch (when it
		// is on)
		bool onPhone = TouchOnPhone;
		if (!onPhone && (!Plugin.Watch.Value || spot == null || spot.WasCollected))
		{
			contact = Contact.Away;
			touching = false;
			return;
		}
		if (onPhone != touchWasPhone)
		{
			touchWasPhone = onPhone;
			contact = Contact.Away;
			wasAbove = false;
		}
		Transform f = onPhone ? screenSpot : spot;
		Hand th = TouchHand;
		float s = VRRig.S;
		bool ready = TouchStop.Tip(th, out Vector3 tip);
		Vector3 normal = -f.forward;
		Vector3 rel = tip - f.position;
		float off = Vector3.Dot(rel, normal) / s;
		Vector2 at = new Vector2(Vector3.Dot(rel, f.right), Vector3.Dot(rel, f.up)) / s;
		float hw = (onPhone ? screenHalfW : faceHalfW * spot.lossyScale.x) / s, hh = (onPhone ? screenHalfH : faceHalfH * spot.lossyScale.x) / s;
		bool inside = Mathf.Abs(at.x) < hw + 0.006f && Mathf.Abs(at.y) < hh + 0.006f;
		// [UI] WatchSwipeStart: a slide may start this far either side of the face (across it, the way it slides): the
		// face is 1.5 cm across, and watch39's slides that began beside it were refused ("came in from behind or the
		// side", 16 times) or cancelled ("off the face") before the 1.2 cm a slide needs. Taps stay on the face.
		float swipe = Mathf.Max(0f, Plugin.WatchSwipeStart.Value) * 0.01f;
		bool zone = Mathf.Abs(at.x) < hw + 0.006f + swipe && Mathf.Abs(at.y) < hh + 0.006f;
		inside = zone;
		if (ready)
		{
			TouchStop.Near(th, Mathf.Max(0f, Mathf.Max(Mathf.Abs(at.x) - (hw + 0.006f + swipe), Mathf.Abs(at.y) - (hh + 0.006f))), off);
		}
		switch (contact)
		{
		case Contact.Away:
			if (!ready || !inside)
			{
				wasAbove = false;
				break;
			}
			if (off > 0f)
			{
				wasAbove = true;
				if (off < 0.02f)
				{
					TouchStop.Ring(th, tip - normal * off * s, normal, off);
				}
				break;
			}
			if (!wasAbove || off < -0.03f)
			{
				// under the face without having come from above: never a touch
				contact = Contact.Behind;
				Plugin.L.LogInfo("Watch touch: refused, the finger came in from behind or the side (" + (off * 100f).ToString("F1") + " cm under the face, at ("
					+ (at.x * 100f).ToString("F1") + ", " + (at.y * 100f).ToString("F1") + ") cm" + (wasAbove ? "" : ", not seen above the face first") + ")");
				break;
			}
			contact = Contact.On;
			touchAt = Time.unscaledTime;
			touchFrom = at;
			// taps land up to 1.2 cm beside the face (watch40: five taps 1.6 to 1.9 cm from its middle, 0.3 to 0.6 cm
			// past the 6 mm margin, refused as "started beside the face")
			onFace = Mathf.Abs(at.x) < hw + 0.012f;
			travel = drag = depthMax = 0f;
			tapped = slid = false;
			TouchStop.Contact(th, tip - normal * off * s, normal);
			Plugin.L.LogInfo("Watch: contact at (" + (at.x * 100f).ToString("F1") + ", " + (at.y * 100f).ToString("F1") + ") cm on the face; " + TouchStop.Where(th, FingerPoint.Of(th)));
			break;
		case Contact.Behind:
			if (!ready || !inside || off > 0.01f)
			{
				contact = Contact.Away;
				wasAbove = ready && inside && off > 0f;
			}
			break;
		case Contact.On:
			float depth = -off;
			depthMax = Mathf.Max(depthMax, depth);
			Vector2 moved = at - touchFrom;
			travel = Mathf.Max(travel, moved.magnitude);
			drag = moved.x;
			float dwell = Time.unscaledTime - touchAt;
			string end = null;
			if (!ready || depth > TouchStop.MaxDepth || (!inside && depth > 0.005f && Mathf.Abs(moved.x) < Plugin.WatchSlideTravel.Value * 0.01f))
			{
				end = "cancelled (" + (!ready ? "the hand lost" : depth > TouchStop.MaxDepth ? "too deep" : "off the face") + ")";
			}
			else if (off > 0.004f)
			{
				if (!slid && !tapped && onFace && travel <= Plugin.WatchTapTravel3.Value * 0.01f && (bright > 0.9f || onPhone))
				{
					// a quick tap: lifted before the dwell, without sliding
					Tap(dwell, "lifted");
				}
				end = slid ? "a slide" : tapped ? "a tap" : "nothing (" + (!onFace ? "started beside the face and didn't slide far enough" : travel > Plugin.WatchTapTravel3.Value * 0.01f ? "moved too far for a tap, not far enough for a slide" : "the display not lit") + ")";
			}
			if (end != null)
			{
				contact = Contact.Away;
				wasAbove = off > 0f;
				Plugin.L.LogInfo((slid || tapped ? "Watch: finger off after " : "Watch touch: refused, finger off after ") + dwell.ToString("F2") + " s, " + (travel * 100f).ToString("F1") + " cm sideways, " + (depthMax * 100f).ToString("F1")
					+ " cm deep at most, ended at (" + (at.x * 100f).ToString("F1") + ", " + (at.y * 100f).ToString("F1") + "): " + end);
				break;
			}
			if (depth > 0f)
			{
				// the drawn finger rests on the glass
				TouchStop.Want(th, normal * depth * s);
			}
			if (!slid && onPhone && !PhoneCamera.Active && Mathf.Abs(moved.y) >= Plugin.WatchSlideTravel.Value * 0.01f && Mathf.Abs(moved.y) > Mathf.Abs(moved.x))
			{
				// up or down on the phone: through a page taller than its screen
				slid = true;
				TouchStop.Fired(th);
				Scroll(moved.y > 0f ? 1 : -1);
			}
			else if (!slid && !(onPhone && PhoneCamera.Active) && (open || onPhone) && Mathf.Abs(drag) >= Plugin.WatchSlideTravel.Value * 0.01f)
			{
				slid = true;
				// towards the 9 o'clock side: the next page; back: the one before (round: quest, effects, wallet)
				page = (page + (drag < 0f ? 1 : 2)) % 3;
				scroll = 0f;
				fxIndex = 0;
				TouchStop.Fired(th);
				Plugin.L.LogInfo("Watch: slid " + (drag * 100f).ToString("F1") + " cm: " + (page == 0 ? "the tracked quest" : page == 1 ? "the active effects" : "the wallet"));
			}
			else if (!slid && !tapped && onFace && dwell >= Plugin.WatchTapDwell.Value && travel <= Plugin.WatchTapTravel3.Value * 0.01f && (bright > 0.9f || onPhone))
			{
				Tap(dwell, "on the glass");
			}
			break;
		}
		touching = contact == Contact.On;
	}

	private static void Tap(float dwell, string how)
	{
		tapped = true;
		TouchStop.Fired(TouchHand);
		if (PhoneCamera.Active && TouchOnPhone)
		{
			// the phone camera's buttons
			PhoneCamera.Tap(touchFrom * VRRig.S);
			return;
		}
		if (CameraTap())
		{
			return;
		}
		if (listUp)
		{
			// a tap while the pick-up list shows only clears it
			ClearPickups();
		}
		else if (!TouchOnPhone)
		{
			// on the watch: its pages opened over it (from the chest phone) or closed
			open = !open;
			Controls.Haptic(Hand.Off, 0.2f, 0.03f);
		}
		Plugin.L.LogInfo("Watch: a tap (" + how + ", " + dwell.ToString("F2") + " s on the glass, " + (travel * 100f).ToString("F1") + " cm sideways): " + (listUp ? "pick-up list cleared" : TouchOnPhone ? "on the phone, nothing there to tap" : "pages " + (open ? "shown over the watch" : "hidden")));
	}

	// ---- the pages over the watch ----

	private static void BuildPages()
	{
		if (pages != null && !pages.WasCollected)
		{
			return;
		}
		pages = MakeCanvas("VR_WatchPages", PageWidth, out pagesRoot);
		pagesGroup = pagesRoot.gameObject.AddComponent<CanvasGroup>();
		pagesGroup.interactable = false;
		pagesGroup.blocksRaycasts = false;
		questHolder = Child("Quest", pagesRoot, new Vector2(0f, 40f), new Vector2(PageWidth, PageWidth));
		// (named as a safe area: the effects list sizes itself by the nearest one above it, BuffTip.SetSafeArea, and
		// without one it fails and stays see-through)
		// tall, so the list never scrolls (Watch.Buffs.cs: FitBuffs scales it to the page)
		buffHolder = Child("Effects_SafeArea", pagesRoot, new Vector2(0f, 40f), new Vector2(PageWidth, BuffRoom));
		// the activity tracker: under the quest (UnderQuest) should both show, else in the middle (Middle)
		activityHolder = Child("Activity", questHolder, Vector2.zero, new Vector2(PageWidth, 0f));
		BuildWallet();
		BuildPickups();
		emptyText = Label(pagesRoot, "Empty", new Vector2(0f, 40f), 34f, UiLook.DescInk);
		emptyText.rectTransform.sizeDelta = new Vector2(PageWidth, 60f);
		// which page: three dots under them, the lit one gold (the game's selected colour)
		dot0 = Round(pagesRoot, "Page0", 18f, UiLook.Frame);
		dot1 = Round(pagesRoot, "Page1", 18f, UiLook.Frame);
		dot2 = Round(pagesRoot, "Page2", 18f, UiLook.Frame);
		dot0.rectTransform.anchoredPosition = new Vector2(-32f, -PageWidth * 0.5f + 40f);
		dot1.rectTransform.anchoredPosition = new Vector2(0f, -PageWidth * 0.5f + 40f);
		dot2.rectTransform.anchoredPosition = new Vector2(32f, -PageWidth * 0.5f + 40f);
		pages.gameObject.SetActive(false);
		pieces.Remove("quest");
		pieces.Remove("buffs");
	}

	private static void Pages()
	{
		if (pages == null || pages.WasCollected)
		{
			return;
		}
		if (open && !Gestures.WristLook)
		{
			lowSince = lowSince < 0f ? Time.unscaledTime : lowSince;
			if (Time.unscaledTime - lowSince > 0.6f)
			{
				open = false;
			}
		}
		else
		{
			lowSince = -1f;
		}
		bool list = PickupList();
		// (always on the chest phone's screen when it has them: Watch.Screens)
		bool show = (open || list || PagesOnScreen) && !ItemCardUp;
		Show(pages, show);
		if (!show)
		{
			CloseBuffs();
			return;
		}
		// the pick-up list (Watch.Pickups.cs) in the pages' place, alone
		pickupHolder.gameObject.SetActive(list);
		foreach (Component c in new Component[] { dot0, dot1, dot2 })
		{
			c.gameObject.SetActive(!list);
		}
		if (list)
		{
			questHolder.gameObject.SetActive(false);
			walletHolder.gameObject.SetActive(false);
			emptyText.gameObject.SetActive(false);
			CloseBuffs();
			Pickups();
			PlacePages();
			return;
		}
		questHolder.gameObject.SetActive(page == 0);
		dot0.color = page == 0 ? UiLook.Gold : UiLook.Faded(UiLook.Frame, 0.4f);
		dot1.color = page == 1 ? UiLook.Gold : UiLook.Faded(UiLook.Frame, 0.4f);
		dot2.color = page == 2 ? UiLook.Gold : UiLook.Faded(UiLook.Frame, 0.4f);
		walletHolder.gameObject.SetActive(page == 2);
		string empty = null;
		if (page == 2)
		{
			CloseBuffs();
			Wallet();
		}
		else if (page == 0)
		{
			CloseBuffs();
			// the game tracks a quest or a duty (event, collection...), never both: whichever it is, in the middle
			Profile prof = BackpackContent.FullProfile;
			bool quest = prof != null && prof.HasTrackedMission && Shows("quest");
			bool activity = Shows("activity");
			if (quest)
			{
				UnderQuest();
			}
			else if (activity)
			{
				Middle("activity", activityHolder);
			}
			else
			{
				empty = "Nothing tracked";
			}
		}
		else
		{
			OpenBuffs();
			Centre("buffs", buffHolder, "BuffDetailList");
			FitBuffs();
			if (!pieces.ContainsKey("buffs") || TestNoEffects)
			{
				empty = "No active effects";
			}
		}
		emptyText.gameObject.SetActive(empty != null);
		if (TestNoEffects && page == 1)
		{
			buffHolder.gameObject.SetActive(false);
		}
		if (empty != null)
		{
			emptyText.text = empty;
		}
		PlacePages();
	}

	// above the watch, facing you
	private static void PlacePages()
	{
		if (PagesOnScreen)
		{
			ScreenPageLayout();
			return;
		}
		if (pagesRoot.sizeDelta.y != PageWidth)
		{
			WatchPageLayout();
		}
		Vector3 p = CardBase + Vector3.up * (PageMetres * 0.5f * VRRig.S);
		Transform t = pages.transform;
		Vector3 look = p - VRRig.I.Head.position;
		t.rotation = Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : VRRig.I.Head.forward, Vector3.up);
		// while a slide is under way (not turned yet) the pages follow the finger sideways, up to a third of their width
		float follow = touching && !slid ? Mathf.Clamp(drag * VRRig.S * 2f, -PageMetres * VRRig.S / 3f, PageMetres * VRRig.S / 3f) : 0f;
		t.position = p + t.right * follow;
		float k = PageMetres * VRRig.S / PageWidth;
		t.localScale = new Vector3(k, k, k);
	}

	// the active effects list, opened as the d-pad's left opens it (it closes itself, e.g. when you walk: opened again)
	private static void OpenBuffs()
	{
		BuffContent bc = hud != null && !hud.WasCollected ? hud._buffContent : null;
		if (bc == null || bc.BuffTip == null || bc.BuffTip.gameObject.activeSelf)
		{
			return;
		}
		ownToggle = true;
		try
		{
			bc.ToggleBuffTip();
		}
		finally
		{
			ownToggle = false;
		}
		buffOpenedByUs = true;
	}

	// a piece of the game's kept at its holder's middle by the parts it shows (named; their rects, not every graphic
	// under them: some, like the effects list's background and the energy bar's sparkles, are laid out far away)
	private static void Centre(string key, RectTransform holder, params string[] parts)
	{
		if (!pieces.TryGetValue(key, out Piece p) || p.T == null || p.T.WasCollected || holder == null || p.T.parent == null || p.T.parent.Pointer != holder.Pointer)
		{
			return;
		}
		float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
		foreach (string name in parts)
		{
			Transform t = p.T.Find(name);
			RectTransform r = t != null ? t.GetComponent<RectTransform>() : null;
			if (r == null || !r.gameObject.activeInHierarchy)
			{
				continue;
			}
			Rect rect = r.rect;
			foreach (Vector2 c in new[] { rect.min, rect.max })
			{
				Vector3 l = holder.InverseTransformPoint(r.TransformPoint(c));
				x0 = Mathf.Min(x0, l.x);
				x1 = Mathf.Max(x1, l.x);
				y0 = Mathf.Min(y0, l.y);
				y1 = Mathf.Max(y1, l.y);
			}
		}
		Vector2 off = new Vector2((x0 + x1) * 0.5f, (y0 + y1) * 0.5f);
		if (x0 <= x1 && off.magnitude < 2000f)
		{
			p.T.anchoredPosition -= off;
		}
	}

	// While the effects list is on the watch it stays open: the game closes it when you move or press anything (its
	// Update) and stops you walking while it is open (StopMovementTask, from its OnEnable); neither on the watch.
	public static void ApplyPatches(Harmony h)
	{
		try
		{
			h.Patch(AccessTools.Method(typeof(BuffTip), "Update"), prefix: new HarmonyMethod(typeof(Watch), nameof(BuffTipPre)));
			h.Patch(AccessTools.Method(typeof(BuffTip), "StopMovementTask"), prefix: new HarmonyMethod(typeof(Watch), nameof(BuffTipPre)));
			h.Patch(AccessTools.Method(typeof(BuffContent), "ToggleBuffTip"), prefix: new HarmonyMethod(typeof(Watch), nameof(ToggleBuffTipPre)));
			PatchNotes(h);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: the effects list's patches not installed: " + ex.Message);
		}
	}

	// The game's own opening and closing of the effects list (BuffContent.ToggleBuffTip: the HUD's "Tooltip"
	// command, which its gamepad shortcut sends, and BuffTip.Update closing it when you walk) while the list is on the
	// watch: left out, so the list shows only on the watch's effects page (OpenBuffs / CloseBuffs toggle it themselves).
	// Each one is logged with the d-pad buttons held at that moment, to name the shortcut.
	private static bool ownToggle;

	private static bool ToggleBuffTipPre(BuffContent __instance)
	{
		try
		{
			if (ownToggle || __instance == null)
			{
				return true;
			}
			BuffTip bt = __instance.BuffTip;
			Transform p = bt != null ? bt.transform.parent : null;
			bool onWatch = p != null && buffHolder != null && !buffHolder.WasCollected && p.Pointer == buffHolder.Pointer;
			int b = FrameControls.Buttons;
			string pad = ((b & 0x0001) != 0 ? " up" : "") + ((b & 0x0002) != 0 ? " down" : "") + ((b & 0x0004) != 0 ? " left" : "") + ((b & 0x0008) != 0 ? " right" : "");
			Plugin.L.LogInfo("Watch: the game " + (bt != null && bt.gameObject.activeSelf ? "closing" : "opening") + " its effects list (d-pad held:" + (pad.Length > 0 ? pad : " none")
				+ "; the watch " + (open ? "showing page " + page : "closed") + "): " + (onWatch ? "left out, the list is on the watch's effects page" : "let through, the list is not on the watch"));
			return !onWatch;
		}
		catch
		{
			return true;
		}
	}

	private static bool BuffTipPre(BuffTip __instance)
	{
		try
		{
			Transform p = __instance != null ? __instance.transform.parent : null;
			return p == null || buffHolder == null || buffHolder.WasCollected || p.Pointer != buffHolder.Pointer;
		}
		catch
		{
			return true;
		}
	}

	private static void CloseBuffs()
	{
		if (!buffOpenedByUs)
		{
			return;
		}
		buffOpenedByUs = false;
		BuffContent bc = hud != null && !hud.WasCollected ? hud._buffContent : null;
		if (bc != null && bc.BuffTip != null && bc.BuffTip.gameObject.activeSelf)
		{
			ownToggle = true;
			try
			{
				bc.ToggleBuffTip();
			}
			finally
			{
				ownToggle = false;
			}
		}
	}
}
