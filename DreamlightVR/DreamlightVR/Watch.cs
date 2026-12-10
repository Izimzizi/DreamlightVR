using System;
using System.Collections.Generic;
using System.Text;
using Definitions.Items;
using Il2CppInterop.Runtime;
using Mdl.Avatar;
using Mdl.Systems;
using Mdl.Ui;
using Mdl.Utils;
using Meta;
using TMPro;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// A watch on your left wrist ([UI] Watch), on the drawn left forearm (FullBody).
//
// The watch is the wrist accessory your character wears (ClothingItemType.AccWrist), else a plain one: the Gray
// Watch (51100006). Its prefab is loaded (MdlAddressables, the male or female address as the game picks them) and
// its mesh is taken into the forearm's twist bone's space by the mesh's own bind poses (two bones: the hand's, the
// nearer, and the forearm twist bone's, at the elbow). We draw that still copy on the drawn twist bone, so the watch
// rides the forearm like a real one and the wrist bends under it instead of the watch going into the forearm (the
// game's skinned watch follows the hand: the drawn body's copy of it is hidden). Rebuilt when the avatar changes
// (AvatarAppearance.OnAvatarChanged), not polled.
//
// The face is the watch's glass, found in its mesh (FaceFromShape: a part named as the glass, else the flat cap on its
// outer side), and our display lies on it: the valley's time (SystemRoot.Client.MetaClient.LocalTime, what the
// game's clocks show), the
// game's own energy bar (the HUD's ManaBar, moved onto the face) and a quest mark (!) while you track a quest. It is
// dim until you look at your wrist (Gestures.WristLook) and bright while you do.
//
// Over the watch, two pages of the game's own HUD pieces, moved out of the HUD into a canvas over the watch: the
// quest tracker (HudQuestTracker) and the active effects (BuffTip, opened as the d-pad's left opens it:
// BuffContent.ToggleBuffTip). Tap the bright face with your right index fingertip to show or hide them; slide the
// fingertip across the face to turn the page. They hide when you lower the wrist. The pieces go back to the HUD
// when the watch is off or not drawn. With [UI] BackpackItemCard Watch the backpack's item card shows over the watch
// instead (Backpack.InfoPlace). Colours: UiLook.
//
// A tap and a slide are told apart by time and travel (Touch). The watch follows [UI] WatchTwistFollow of the drawn
// forearm's twist (a real forearm turns less than the drawn twist bone may) and can be turned and moved on the forearm
// (WatchRoll / Tilt / Spin, WatchAlong / Out / Round); the display on the face has its own moves (WatchFace*), and
// WatchFaceMarker (temporary) shows the face as measured. Temporary: what became of the game's pieces on the watch is
// recorded in the log (Dump) to learn why the energy bar and the effects list don't show.
internal static class Watch
{
	private const int DefaultWatch = 51100006;
	// the face's canvas, pixels across the face; the pages' canvas, pixels across and its width (metres)
	private const float FaceWidth = 420f;
	private const float PageWidth = 600f;
	private const float PageMetres = 0.16f;

	private static AvatarAppearance appHooked;
	private static AvatarAppearance.AvatarChanged avatarChanged;
	private static bool dirty = true;
	private static bool loading;
	private static AsyncOperationHandle<GameObject> handle;
	private static bool handleSet;
	private static bool worn;
	private static string what = "";
	private static string wornMesh;

	// the watch in the twist bone's space: its mesh, the face's middle, the way out of it, its up, its radius
	private static Mesh model;
	private static Material[] modelMats;
	private static Transform drawn;
	private static Vector3[] shapeVerts;
	private static int[][] shapeTris;
	private static Vector3 axis = Vector3.right;
	private static bool shaped;
	private static Vector3 faceAt;
	private static Vector3 faceOut = Vector3.forward;
	private static Vector3 faceUp = Vector3.up;
	private static float faceRadius = 0.015f;
	private static bool upChosen;

	// the face
	private static Canvas face;
	private static RectTransform faceRoot, energyHolder;
	private static CanvasGroup faceGroup, energyGroup;
	private static Image disc, rim;
	private static TextMeshProUGUI timeText, questMark;
	private static float bright;
	private static int lastMinute = -1;

	// the pages
	private static Canvas pages;
	private static RectTransform pagesRoot, questHolder, buffHolder;
	private static CanvasGroup pagesGroup;
	private static Image dot0, dot1;
	private static TextMeshProUGUI emptyText;
	private static bool open;
	private static int page;
	private static float lowSince = -1f;
	private static float buffSince = -1f;

	// the finger on the face: where it came in (along the face's left-right), whether it slid
	private static bool touching, slid;

	// the game's pieces moved onto the watch
	private sealed class Piece
	{
		public RectTransform T;
		public Transform WasParent;
		public Vector2 WasAnchorMin, WasAnchorMax, WasPivot, WasPos, WasSize;
	}

	private static HudMenu hud;
	private static readonly Dictionary<string, Piece> pieces = new Dictionary<string, Piece>();
	private static float hudLookAt;
	private static bool buffOpenedByUs;

	/// <summary>The watch is drawn.</summary>
	public static bool Shown { get; private set; }

	/// <summary>Where a card over the watch stands (its bottom's middle), in the world.</summary>
	public static Vector3 CardBase => faceRoot != null && !faceRoot.WasCollected ? faceRoot.position + Vector3.up * (0.03f * VRRig.S) : Vector3.zero;

	/// <summary>The backpack shows an item's card over the watch this frame (the pages step aside).</summary>
	public static bool ItemCardUp;

	public static void Tick()
	{
		bool on = Plugin.Watch.Value && VRRig.Ready && Game.LocalPlayer != null && !Game.LocalPlayer.WasCollected;
		if (!on || !FullBody.DrawnHand(true, out Transform hand, out Transform twist, out Vector3 knuckles, out Vector3 thumb) || twist == null)
		{
			Hide();
			return;
		}
		try
		{
			Hook();
			Load();
			if (!Place(hand, twist, thumb))
			{
				Hide();
				return;
			}
			HideGameWatch(hand);
			TakePieces();
			Face();
			Touch();
			Pages();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: " + ex);
			Hide();
		}
	}

	private static void Hide()
	{
		if (!Shown && pieces.Count == 0)
		{
			return;
		}
		Shown = false;
		Show(face, false);
		Show(pages, false);
		if (drawn != null && !drawn.WasCollected && drawn.gameObject.activeSelf)
		{
			drawn.gameObject.SetActive(false);
		}
		open = false;
		CloseBuffs();
		GiveBackAll();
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
			Plugin.WatchModel.SettingChanged += (object s, EventArgs e) => dirty = true;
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

	private static void Load()
	{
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
		if (test != 0)
		{
			item = Item.New(test);
			worn = false;
		}
		else if (!worn)
		{
			item = Item.New(DefaultWatch);
		}
		ClothingItemData d = ItemDatabase.Instance.GetItemData(item)?.TryCast<ClothingItemData>();
		what = (test != 0 ? "test model " : worn ? "worn " : "plain ") + item.ItemID + " " + (d != null ? d.Name : "?") + (male ? " (male)" : " (female)");
		string addr = d == null ? null : male && !string.IsNullOrEmpty(d.MalePrefabAddress) ? d.MalePrefabAddress : d.PrefabAddress;
		if (string.IsNullOrEmpty(addr))
		{
			Plugin.L.LogWarning("Watch: no prefab for " + what);
			return;
		}
		if (handleSet)
		{
			try
			{
				MdlAddressables.Release(handle);
			}
			catch
			{
			}
		}
		handle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)addr);
		handleSet = true;
		loading = true;
		Plugin.L.LogInfo("Watch: the " + what + " (" + addr + ")");
	}

	// the watch's mesh in the twist bone's space, from the mesh's bind poses
	private static void Shape(GameObject prefab)
	{
		GameObject hide = new GameObject("VR_WatchTemp");
		hide.SetActive(false);
		try
		{
			GameObject inst = Object.Instantiate(prefab, hide.transform);
			SkinnedMeshRenderer smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
			Mesh src = smr != null ? smr.sharedMesh : null;
			if (src == null)
			{
				Plugin.L.LogWarning("Watch: " + prefab.name + " has no skinned mesh");
				return;
			}
			wornMesh = worn ? src.name : null;
			Matrix4x4[] binds = src.bindposes;
			Vector3[] v = src.vertices;
			if (v == null || v.Length == 0 || binds == null || binds.Length < 2)
			{
				Plugin.L.LogWarning("Watch: " + prefab.name + ": " + (v?.Length ?? 0) + " vertices, " + (binds?.Length ?? 0) + " bind poses: no shape");
				return;
			}
			// the hand's bind pose is the one the watch sits nearest; the twist bone's the farthest
			int handK = 0, twistK = 0;
			float near = float.MaxValue, far = 0f;
			var sb = new StringBuilder();
			for (int k = 0; k < binds.Length; k++)
			{
				Vector3 c = Vector3.zero;
				foreach (Vector3 p in v)
				{
					c += binds[k].MultiplyPoint3x4(p);
				}
				float d = (c / v.Length).magnitude;
				sb.Append(" " + k + ": " + d.ToString("F3") + " m");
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
			Matrix4x4 b = binds[twistK];
			Vector3[] tv = new Vector3[v.Length];
			for (int i = 0; i < v.Length; i++)
			{
				tv[i] = b.MultiplyPoint3x4(v[i]);
			}
			// the forearm's line: from the twist bone to the wrist (the hand bone at bind)
			Vector3 wrist = b.MultiplyPoint3x4(binds[handK].inverse.MultiplyPoint3x4(Vector3.zero));
			axis = wrist.normalized;
			Plugin.L.LogInfo("Watch: " + prefab.name + ", " + v.Length + " vertices; the watch's middle from each bind pose's bone:" + sb
				+ "; hand " + handK + ", twist bone " + twistK + ", wrist " + wrist.ToString("F3") + " from the twist bone");
			shapeVerts = tv;
			shapeTris = new int[src.subMeshCount][];
			for (int sm = 0; sm < src.subMeshCount; sm++)
			{
				shapeTris[sm] = src.GetTriangles(sm);
			}
			shaped = false;
			upChosen = false;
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
			FaceFromShape();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: shape of " + prefab.name + ": " + ex.Message);
		}
		finally
		{
			Object.Destroy(hide);
		}
	}

	// The face: the watch's glass, taken from its mesh. First the part (submesh) whose material is named as glass, a
	// face, a dial, a screen, a crystal or a lens; else the flat cap on the watch's outer side: from the triangle that
	// stands furthest out from the forearm's line, every triangle joined to it (by shared vertices) that faces within
	// 12 degrees of it. Its plane: the area-weighted normal of its triangles; its middle: the middle of its extent on
	// that plane; its radius: its furthest point from that middle.
	private static void FaceFromShape()
	{
		shaped = true;
		if (shapeVerts == null || shapeTris == null)
		{
			return;
		}
		Vector3[] v = shapeVerts;
		Vector3 mid = Vector3.zero;
		foreach (Vector3 p in v)
		{
			mid += p;
		}
		mid /= v.Length;
		Vector3 outward = Vector3.ProjectOnPlane(mid, axis);
		if (outward.sqrMagnitude < 1e-8f)
		{
			Plugin.L.LogWarning("Watch: the watch sits on the forearm's line; no face found");
			return;
		}
		outward.Normalize();
		// the parts, for the log; a part named as the glass is the face
		var sb = new StringBuilder("Watch: the " + what + ": its parts:");
		List<int> cap = null;
		string how = null;
		for (int s = 0; s < shapeTris.Length; s++)
		{
			string mat = modelMats != null && s < modelMats.Length && modelMats[s] != null ? modelMats[s].name : "?";
			int[] t = shapeTris[s];
			Vector3 c = Vector3.zero;
			foreach (int i in t)
			{
				c += v[i];
			}
			c /= Mathf.Max(1, t.Length);
			sb.Append("\n    " + s + ": " + mat + ", " + t.Length / 3 + " triangles, middle " + c.ToString("F3") + ", out " + Vector3.Dot(c, outward).ToString("F3") + " m");
			string low = mat.ToLowerInvariant();
			if (cap == null && (low.Contains("glass") || low.Contains("face") || low.Contains("dial") || low.Contains("screen") || low.Contains("crystal") || low.Contains("lens")))
			{
				cap = new List<int>();
				for (int k = 0; k < t.Length; k += 3)
				{
					cap.Add(s << 24 | k);
				}
				how = "the part " + s + " (" + mat + ")";
			}
		}
		Plugin.L.LogInfo(sb.ToString());
		if (cap == null)
		{
			cap = Regions(v, outward);
			how = "the largest flat region on its outer side (no part is named as the glass)";
		}
		if (cap == null || cap.Count == 0)
		{
			Plugin.L.LogWarning("Watch: no face found on the watch's mesh");
			return;
		}
		// the plane
		Vector3 n = Vector3.zero;
		float area = 0f;
		foreach (int id in cap)
		{
			Tri(v, id, out Vector3 a, out Vector3 b, out Vector3 c);
			Vector3 cr = Vector3.Cross(b - a, c - a);
			n += Vector3.Dot(cr, outward) >= 0f ? cr : -cr;
			area += cr.magnitude * 0.5f;
		}
		n.Normalize();
		// 12 o'clock: round the wrist (as before, the side away from the thumb is chosen in Place); 3 o'clock: across
		Vector3 up = Vector3.ProjectOnPlane(Vector3.Cross(outward, axis), n).normalized;
		Vector3 across = Vector3.Cross(n, up);
		float minU = float.MaxValue, maxU = float.MinValue, minA = float.MaxValue, maxA = float.MinValue, top = float.MinValue;
		var used = new HashSet<int>();
		foreach (int id in cap)
		{
			int s = id >> 24, k = id & 0xFFFFFF;
			for (int j = 0; j < 3; j++)
			{
				int i = shapeTris[s][k + j];
				if (!used.Add(i))
				{
					continue;
				}
				Vector3 p = v[i];
				minU = Mathf.Min(minU, Vector3.Dot(p, up));
				maxU = Mathf.Max(maxU, Vector3.Dot(p, up));
				minA = Mathf.Min(minA, Vector3.Dot(p, across));
				maxA = Mathf.Max(maxA, Vector3.Dot(p, across));
				top = Mathf.Max(top, Vector3.Dot(p, n));
			}
		}
		// its middle: area-weighted; its radius: the circle of its area, or its reach if that is less (a ring-shaped face)
		Vector3 centre = Vector3.zero;
		foreach (int id in cap)
		{
			Tri(v, id, out Vector3 a, out Vector3 b, out Vector3 c);
			centre += (a + b + c) / 3f * (Vector3.Cross(b - a, c - a).magnitude * 0.5f);
		}
		centre /= Mathf.Max(1e-12f, area);
		centre += n * (top - Vector3.Dot(centre, n));
		float reach = 0f;
		foreach (int i in used)
		{
			reach = Mathf.Max(reach, Vector3.ProjectOnPlane(v[i] - centre, n).magnitude);
		}
		float r = Mathf.Min(reach, Mathf.Sqrt(area / Mathf.PI));
		// the check: the case's outline across the forearm's way (3 to 9 o'clock; the strap runs the other way), from
		// the watch's vertices in its top 12 mm; the face's middle within a quarter of the case's width of the case's,
		// its radius at least 0.6 of the case's half-width; else the case's middle and 0.8 of its half-width
		float caseTop = float.MinValue;
		foreach (Vector3 p in v)
		{
			caseTop = Mathf.Max(caseTop, Vector3.Dot(p, n));
		}
		float lo = float.MaxValue, hi = float.MinValue;
		foreach (Vector3 p in v)
		{
			if (Vector3.Dot(p, n) > caseTop - 0.012f)
			{
				lo = Mathf.Min(lo, Vector3.Dot(p, across));
				hi = Mathf.Max(hi, Vector3.Dot(p, across));
			}
		}
		float caseHalf = (hi - lo) * 0.5f, caseMid = (hi + lo) * 0.5f;
		float off = Mathf.Abs(Vector3.Dot(centre, across) - caseMid);
		string check = "the case " + (caseHalf * 2000f).ToString("F1") + " mm across, the face's middle " + (off * 1000f).ToString("F1") + " mm off the case's";
		if (caseHalf > 0.003f && (off > caseHalf * 0.5f || r < caseHalf * 0.6f))
		{
			// the case's middle across, and along the strap the middle of the case's top 4 mm near that line
			float uLo = float.MaxValue, uHi = float.MinValue;
			foreach (Vector3 p in v)
			{
				if (Vector3.Dot(p, n) > caseTop - 0.004f && Mathf.Abs(Vector3.Dot(p, across) - caseMid) < caseHalf * 0.5f)
				{
					uLo = Mathf.Min(uLo, Vector3.Dot(p, up));
					uHi = Mathf.Max(uHi, Vector3.Dot(p, up));
				}
			}
			float u = uLo <= uHi ? (uLo + uHi) * 0.5f : Vector3.Dot(centre, up);
			centre = across * caseMid + up * u + n * caseTop;
			r = caseHalf * 0.8f;
			how += "; FAILED the check (" + check + ", radius " + (Mathf.Min(reach, Mathf.Sqrt(area / Mathf.PI)) * 1000f).ToString("F1")
				+ " mm): the case's middle and 0.8 of its half-width used instead";
		}
		else
		{
			how += "; " + check;
		}
		faceAt = centre;
		faceOut = n;
		faceRadius = Mathf.Clamp(r, 0.004f, 0.03f);
		Plugin.L.LogInfo("Watch: the " + what + ": the face is " + how + ": " + cap.Count + " triangles (" + (area * 1e4f).ToString("F2") + " cm2), " + used.Count
			+ " vertices; at " + centre.ToString("F4") + " from the twist bone, its normal " + n.ToString("F3") + " ("
			+ Vector3.Angle(n, outward).ToString("F0") + " degrees from straight out of the forearm), " + ((maxU - minU) * 1000f).ToString("F1") + " x "
			+ ((maxA - minA) * 1000f).ToString("F1") + " mm, radius " + (r * 1000f).ToString("F1") + " mm");
	}

	// a triangle by its id (part << 24 | first index)
	private static void Tri(Vector3[] v, int id, out Vector3 a, out Vector3 b, out Vector3 c)
	{
		int[] t = shapeTris[id >> 24];
		int k = id & 0xFFFFFF;
		a = v[t[k]];
		b = v[t[k + 1]];
		c = v[t[k + 2]];
	}

	// The flat regions of the watch's outer side: triangles in its top 12 mm (by how far out from the forearm's line),
	// grown from the largest not yet taken over the triangles joined to it (by shared places) that face within 20
	// degrees of it. The largest by area is the face (the dial; the bezel's and the strap's faces are narrow, the crown
	// and lugs small). Each region of 0.05 cm2 or more is logged.
	private static List<int> Regions(Vector3[] v, Vector3 outward)
	{
		var ids = new List<int>();
		var normals = new List<Vector3>();
		var areas = new List<float>();
		var byVert = new Dictionary<Vector3Int, List<int>>();
		Vector3Int Key(Vector3 p) => new Vector3Int(Mathf.RoundToInt(p.x * 20000f), Mathf.RoundToInt(p.y * 20000f), Mathf.RoundToInt(p.z * 20000f));
		float top = float.MinValue;
		foreach (Vector3 p in v)
		{
			top = Mathf.Max(top, Vector3.Dot(p, outward));
		}
		for (int s = 0; s < shapeTris.Length; s++)
		{
			int[] t = shapeTris[s];
			for (int k = 0; k + 2 < t.Length; k += 3)
			{
				Vector3 a = v[t[k]], b = v[t[k + 1]], c = v[t[k + 2]];
				Vector3 cr = Vector3.Cross(b - a, c - a);
				if (cr.sqrMagnitude < 1e-14f || Vector3.Dot((a + b + c) / 3f, outward) < top - 0.012f)
				{
					continue;
				}
				// turned outward (a mesh's winding may differ); one facing sideways is no face's
				Vector3 nn = cr.normalized;
				if (Vector3.Dot(nn, outward) < 0f)
				{
					nn = -nn;
				}
				if (Vector3.Dot(nn, outward) < 0.5f)
				{
					continue;
				}
				int me = ids.Count;
				ids.Add(s << 24 | k);
				normals.Add(nn);
				areas.Add(cr.magnitude * 0.5f);
				for (int j = 0; j < 3; j++)
				{
					Vector3Int key = Key(v[t[k + j]]);
					if (!byVert.TryGetValue(key, out List<int> l))
					{
						byVert[key] = l = new List<int>();
					}
					l.Add(me);
				}
			}
		}
		var order = new List<int>();
		for (int i = 0; i < ids.Count; i++)
		{
			order.Add(i);
		}
		order.Sort((x, y) => areas[y].CompareTo(areas[x]));
		var taken = new bool[ids.Count];
		float cos = Mathf.Cos(20f * Mathf.Deg2Rad);
		List<int> best = null;
		float bestArea = 0f;
		var sb = new StringBuilder("Watch: the flat regions on the watch's outer side (top 12 mm, " + ids.Count + " triangles):");
		int listed = 0;
		foreach (int seed in order)
		{
			if (taken[seed])
			{
				continue;
			}
			Vector3 sn = normals[seed];
			var region = new List<int>();
			float area = 0f;
			Vector3 mid = Vector3.zero;
			var todo = new Queue<int>();
			taken[seed] = true;
			todo.Enqueue(seed);
			while (todo.Count > 0)
			{
				int me = todo.Dequeue();
				region.Add(ids[me]);
				Tri(v, ids[me], out Vector3 a, out Vector3 b, out Vector3 c);
				area += areas[me];
				mid += (a + b + c) / 3f * areas[me];
				int s = ids[me] >> 24, k = ids[me] & 0xFFFFFF;
				for (int j = 0; j < 3; j++)
				{
					foreach (int o in byVert[Key(v[shapeTris[s][k + j]])])
					{
						if (!taken[o] && Vector3.Dot(normals[o], sn) >= cos)
						{
							taken[o] = true;
							todo.Enqueue(o);
						}
					}
				}
			}
			mid /= Mathf.Max(1e-12f, area);
			if (area >= 5e-6f && listed < 12)
			{
				listed++;
				sb.Append("\n    " + region.Count + " triangles, " + (area * 1e4f).ToString("F2") + " cm2, middle " + mid.ToString("F4") + ", "
					+ ((top - Vector3.Dot(mid, outward)) * 1000f).ToString("F1") + " mm below the top, facing " + sn.ToString("F2") + " ("
					+ Vector3.Angle(sn, outward).ToString("F0") + " degrees from straight out)");
			}
			if (area > bestArea)
			{
				bestArea = area;
				best = region;
			}
		}
		Plugin.L.LogInfo(sb.ToString());
		return best;
	}

	// ---- where it is ----

	// the watch's own frame: on the forearm, turned with [UI] WatchTwistFollow of the drawn twist bone's twist (its
	// turn round the forearm's line relative to the forearm bone); at 100 % it is the twist bone itself
	private static Transform frame;
	private static float twistLogAt;

	private static bool Place(Transform hand, Transform twist, Vector3 thumb)
	{
		if (!shaped || model == null)
		{
			return false;
		}
		Transform lower = hand.parent;
		if (lower == null)
		{
			return false;
		}
		// up on the face: round the wrist, away from the thumb (12 o'clock away from you with the arm across in front)
		if (!upChosen)
		{
			upChosen = true;
			Vector3 round = Vector3.Cross(faceOut, axis).normalized;
			Vector3 thumbHere = Quaternion.Inverse(twist.rotation) * (hand.rotation * thumb);
			faceUp = Vector3.Dot(round, -thumbHere) >= 0f ? round : -round;
			Plugin.L.LogInfo("Watch: face up " + faceUp.ToString("F2") + " (the thumb " + thumbHere.ToString("F2") + " in the twist bone's space)");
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
		// [UI] WatchRoll / Tilt / Spin and Along / Out / Round, round the face's middle
		Vector3 three = Vector3.Cross(faceUp, -faceOut).normalized;
		Quaternion turn = Quaternion.AngleAxis(Plugin.WatchRoll.Value, axis)
			* Quaternion.AngleAxis(Plugin.WatchTilt.Value, Vector3.Cross(faceOut, axis).normalized)
			* Quaternion.AngleAxis(Plugin.WatchSpin.Value, -faceOut);
		Vector3 pivot = axis * Vector3.Dot(faceAt, axis);
		Vector3 move = (axis * Plugin.WatchAlong.Value + faceOut * Plugin.WatchOut.Value + faceUp * Plugin.WatchRound.Value) * 0.01f;
		Vector3 Moved(Vector3 v) => pivot + move + turn * (v - pivot);
		if (drawn == null || drawn.WasCollected)
		{
			GameObject g = new GameObject("VR_WatchModel");
			drawn = g.transform;
			g.AddComponent<MeshFilter>().sharedMesh = model;
			g.AddComponent<MeshRenderer>().sharedMaterials = modelMats;
		}
		Attach(drawn, frame, Moved(Vector3.zero), turn, Vector3.one);
		drawn.gameObject.layer = twist.gameObject.layer;
		if (face == null || face.WasCollected)
		{
			BuildFace();
		}
		// the display: on the measured face, moved by [UI] WatchFace*
		Vector3 at = faceAt + faceOut * (Plugin.WatchFaceLift.Value * 0.001f) + (three * Plugin.WatchFaceX.Value + faceUp * Plugin.WatchFaceY.Value) * 0.001f;
		float k = faceRadius * 2f / FaceWidth * Mathf.Max(0.1f, Plugin.WatchFaceSize.Value / 100f);
		Attach(face.transform, frame, Moved(at), turn * Quaternion.LookRotation(-faceOut, faceUp) * Quaternion.AngleAxis(-Plugin.WatchFaceTurn.Value, Vector3.forward), new Vector3(k, k, k));
		Show(face, true);
		Marker(Moved(faceAt), turn);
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

	// TEMPORARY [UI] WatchFaceMarker: the measured face (with the watch's moves, before the display's own): a ring of
	// its size and its axes, red out, green 12 o'clock, blue along the forearm towards the hand
	private static Transform marker;

	private static void Marker(Vector3 at, Quaternion turn)
	{
		if (!Plugin.WatchFaceMarker.Value)
		{
			if (marker != null && !marker.WasCollected && marker.gameObject.activeSelf)
			{
				marker.gameObject.SetActive(false);
			}
			return;
		}
		if (marker == null || marker.WasCollected)
		{
			marker = new GameObject("VR_WatchMarker").transform;
			GameObject ring = new GameObject("Ring");
			ring.transform.SetParent(marker, false);
			SpriteRenderer sr = ring.AddComponent<SpriteRenderer>();
			sr.sprite = Shapes.Circle;
			sr.sharedMaterial = Util.MakeUnlitMaterial(new Color(1f, 1f, 1f, 0.35f), 3100);
			sr.color = new Color(1f, 1f, 1f, 0.35f);
			Bar(marker, "Out", new Color(1f, 0.2f, 0.2f));
			Bar(marker, "Up", new Color(0.2f, 1f, 0.2f));
			Bar(marker, "Along", new Color(0.3f, 0.5f, 1f));
		}
		if (marker.parent == null || marker.parent.Pointer != frame.Pointer)
		{
			marker.SetParent(frame, false);
		}
		marker.localPosition = at;
		marker.localRotation = Quaternion.identity;
		marker.localScale = Vector3.one;
		Quaternion faceTurn = turn * Quaternion.LookRotation(faceOut, faceUp);
		Transform ring2 = marker.Find("Ring");
		ring2.localRotation = faceTurn;
		float d = faceRadius * 2f / 1.28f;
		ring2.localScale = new Vector3(d, d, d);
		Point(marker.Find("Out"), turn * faceOut);
		Point(marker.Find("Up"), turn * faceUp);
		Point(marker.Find("Along"), turn * axis);
		if (!marker.gameObject.activeSelf)
		{
			marker.gameObject.SetActive(true);
		}
	}

	// a thin bar 3 cm long from the marker's middle
	private static void Bar(Transform parent, string name, Color c)
	{
		GameObject pivot = new GameObject(name);
		pivot.transform.SetParent(parent, false);
		GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
		Object.Destroy(g.GetComponent<Collider>());
		g.transform.SetParent(pivot.transform, false);
		g.transform.localPosition = new Vector3(0f, 0f, 0.015f);
		g.transform.localScale = new Vector3(0.001f, 0.001f, 0.03f);
		g.GetComponent<MeshRenderer>().sharedMaterial = Util.MakeUnlitMaterial(c, 3101);
	}

	private static void Point(Transform bar, Vector3 dir)
	{
		if (bar != null && dir.sqrMagnitude > 1e-8f)
		{
			bar.localRotation = Quaternion.LookRotation(dir, Mathf.Abs(Vector3.Dot(dir.normalized, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up);
		}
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

	// ---- the face ----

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
		TextMeshProUGUI t = Child(name, parent, pos, new Vector2(FaceWidth, size * 1.2f)).gameObject.AddComponent<TextMeshProUGUI>();
		t.alignment = TextAlignmentOptions.Center;
		t.fontSize = size;
		t.fontStyle = FontStyles.Bold;
		t.color = color;
		t.raycastTarget = false;
		return t;
	}

	// a deep disc in a lavender rim; the time over the game's energy bar; the quest mark at the top
	private static void BuildFace()
	{
		face = MakeCanvas("VR_Watch", FaceWidth, out faceRoot);
		faceGroup = faceRoot.gameObject.AddComponent<CanvasGroup>();
		faceGroup.interactable = false;
		faceGroup.blocksRaycasts = false;
		rim = Round(faceRoot, "Rim", FaceWidth, UiLook.Frame);
		disc = Round(faceRoot, "Disc", FaceWidth * 0.9f, UiLook.Face);
		timeText = Label(faceRoot, "Time", new Vector2(0f, 45f), 110f, UiLook.Ink);
		questMark = Label(faceRoot, "Quest", new Vector2(0f, 150f), 70f, UiLook.QuestMark);
		questMark.text = "!";
		energyHolder = Child("Energy", faceRoot, new Vector2(0f, -85f), new Vector2(FaceWidth * 0.7f, 80f));
		energyGroup = energyHolder.gameObject.AddComponent<CanvasGroup>();
		lastMinute = -1;
		bright = 0f;
		pieces.Remove("energy");
	}

	private static void Face()
	{
		bool look = Gestures.WristLook;
		bright = Mathf.MoveTowards(bright, look ? 1f : 0f, Time.unscaledDeltaTime / 0.2f);
		// dim: the face nearly dark, what is on it faint; bright: all of it
		faceGroup.alpha = 1f;
		float a = Mathf.Lerp(0.15f, 1f, bright);
		disc.color = new Color(UiLook.Face.r * a, UiLook.Face.g * a, UiLook.Face.b * a, 1f);
		rim.color = new Color(UiLook.Frame.r * Mathf.Lerp(0.3f, 1f, bright), UiLook.Frame.g * Mathf.Lerp(0.3f, 1f, bright), UiLook.Frame.b * Mathf.Lerp(0.3f, 1f, bright), 1f);
		float ink = Mathf.Lerp(0.06f, 1f, bright);
		Il2CppSystem.DateTime now = SystemRoot.Instance.Client.MetaClient.LocalTime;
		int minute = now.Hour * 60 + now.Minute;
		if (minute != lastMinute)
		{
			lastMinute = minute;
			timeText.text = new DateTime(2000, 1, 1, now.Hour, now.Minute, 0).ToString(System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern);
		}
		Profile prof = BackpackContent.FullProfile;
		questMark.gameObject.SetActive(prof != null && prof.HasTrackedMission);
		timeText.color = UiLook.Faded(UiLook.Ink, ink);
		questMark.color = UiLook.Faded(UiLook.QuestMark, ink);
		energyGroup.alpha = ink;
		Centre("energy", energyHolder);
		if (bright > 0.9f)
		{
			Dump("energy", energyHolder);
		}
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
			pieces.Clear();
		}
		BuildPages();
		Take("energy", hud._manaBar, energyHolder, true);
		Take("quest", hud._questTracker, questHolder, false);
		BuffContent bc = hud._buffContent;
		Take("buffs", bc != null ? bc.BuffTip : null, buffHolder, false);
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
			}
			catch
			{
			}
		}
		pieces.Clear();
	}

	// ---- the finger on the face: a tap shows or hides the pages, a slide across turns the page ----

	// the finger on the face: when it came in and where (world), the most it has moved on the face's plane, its slide
	// sideways now (the face's 9 to 3 o'clock way; the pages follow it)
	private static float touchAt, travel, drag;
	private static Vector3 touchFrom;

	// A tap: the fingertip comes onto the face and leaves within [UI] WatchTapTime, having moved at most WatchTapTravel;
	// it shows or hides the pages. A slide: while on the face the fingertip goes WatchSwipe sideways; it turns the page
	// at once (a stronger tick), and lifting after it is never a tap. Anything else does nothing.
	private static void Touch()
	{
		Transform f = face.transform;
		Vector3 tip = FingerPoint.Of(Hand.Main);
		Vector3 normal = -f.forward;
		Vector3 rel = tip - f.position;
		float off = Vector3.Dot(rel, normal);
		float planar = Vector3.ProjectOnPlane(rel, normal).magnitude;
		float radius = f.lossyScale.x * FaceWidth * 0.5f;
		float s = VRRig.S;
		float swipe = Mathf.Max(0.005f, Plugin.WatchSwipe.Value * 0.01f) * s;
		// on the face: over it (a little past its edge) and within 1.5 cm of its surface; once on, a slide may go its
		// length past the edge and 2.5 cm off the surface before it counts as lifted
		bool on = touching
			? planar < radius + swipe + 0.01f * s && Mathf.Abs(off) < 0.025f * s
			: planar < radius + 0.008f * s && Mathf.Abs(off) < 0.015f * s;
		if (on && !touching)
		{
			touchAt = Time.unscaledTime;
			touchFrom = tip;
			travel = 0f;
			drag = 0f;
			slid = false;
		}
		else if (on)
		{
			Vector3 moved = Vector3.ProjectOnPlane(tip - touchFrom, normal);
			travel = Mathf.Max(travel, moved.magnitude);
			drag = Vector3.Dot(moved, f.right);
			if (!slid && open && Mathf.Abs(drag) >= swipe)
			{
				slid = true;
				page = 1 - page;
				Controls.Haptic(Hand.Main, 0.5f, 0.05f);
				Plugin.L.LogInfo("Watch: slid " + (drag * 100f / s).ToString("F1") + " cm: " + (page == 0 ? "the tracked quest" : "the active effects"));
			}
		}
		else if (touching)
		{
			float held = Time.unscaledTime - touchAt;
			bool tap = !slid && held <= Plugin.WatchTapTime.Value && travel <= Plugin.WatchTapTravel.Value * 0.01f * s && bright > 0.9f;
			if (tap)
			{
				open = !open;
				Controls.Haptic(Hand.Main, 0.3f, 0.03f);
				Controls.Haptic(Hand.Off, 0.2f, 0.03f);
			}
			Plugin.L.LogInfo("Watch: finger off after " + held.ToString("F2") + " s, moved " + (travel * 100f / s).ToString("F1") + " cm: "
				+ (slid ? "a slide" : tap ? "a tap, pages " + (open ? "shown" : "hidden") : "neither (too long, moved too far or the face dim)"));
			drag = 0f;
		}
		touching = on;
	}

	// TEMPORARY: what became of a piece of the game's HUD on the watch (energy bar, effects list): each part's active
	// state, place and size in our holder's pixels, scale, layer, alpha, shader and any canvas of its own
	private static readonly Dictionary<string, int> dumped = new Dictionary<string, int>();
	private static readonly Dictionary<string, float> dumpAt = new Dictionary<string, float>();
	private static readonly HashSet<string> dumpMissed = new HashSet<string>();

	private static void Dump(string key, RectTransform holder)
	{
		if (!pieces.TryGetValue(key, out Piece p) || p.T == null || p.T.WasCollected || holder == null)
		{
			if (dumpMissed.Add(key))
			{
				Plugin.L.LogInfo("Watch: (record) " + key + ": not on the watch (" + (pieces.ContainsKey(key) ? "gone" : "never taken") + ", holder "
					+ (holder == null ? "missing" : "there") + ")");
			}
			return;
		}
		dumped.TryGetValue(key, out int n);
		if (n >= 3 || (dumpAt.TryGetValue(key, out float at) && Time.unscaledTime < at))
		{
			return;
		}
		dumped[key] = n + 1;
		dumpAt[key] = Time.unscaledTime + 5f;
		var sb = new StringBuilder("Watch: (record) " + key + ": holder active " + holder.gameObject.activeInHierarchy + ", holder scale "
			+ holder.lossyScale.x.ToString("G3") + ", canvas " + (face != null && holder.IsChildOf(face.transform) ? "face" : "pages"));
		int count = 0;
		foreach (RectTransform t in p.T.GetComponentsInChildren<RectTransform>(true))
		{
			if (++count > 40)
			{
				sb.Append("\n    ...");
				break;
			}
			Vector3 lp = holder.InverseTransformPoint(t.position);
			sb.Append("\n    " + Path(t, p.T) + ": " + (t.gameObject.activeSelf ? "on" : "OFF") + (t.gameObject.activeInHierarchy ? "" : " (hidden)")
				+ ", at " + ((Vector2)lp).ToString("F0") + " z " + lp.z.ToString("F1") + ", size " + t.rect.size.ToString("F0")
				+ ", scale " + (t.lossyScale.x / Mathf.Max(1e-9f, holder.lossyScale.x)).ToString("G3") + ", layer " + t.gameObject.layer);
			CanvasGroup g = t.GetComponent<CanvasGroup>();
			if (g != null)
			{
				sb.Append(", group alpha " + g.alpha.ToString("F2"));
			}
			Canvas c = t.GetComponent<Canvas>();
			if (c != null)
			{
				sb.Append(", CANVAS " + c.renderMode + " override " + c.overrideSorting + " order " + c.sortingOrder + (c.enabled ? "" : " off"));
			}
			Graphic gr = t.GetComponent<Graphic>();
			if (gr != null)
			{
				CanvasRenderer cr = gr.canvasRenderer;
				Material m = gr.materialForRendering;
				sb.Append(", " + gr.GetIl2CppType().Name + (gr.enabled ? "" : " off") + " a " + gr.color.a.ToString("F2")
					+ (cr != null ? " cr a " + cr.GetAlpha().ToString("F2") + (cr.cull ? " CULLED" : "") : "")
					+ ", " + (m != null && m.shader != null ? m.shader.name : "no material"));
			}
			if (t.GetComponent<Mask>() != null || t.GetComponent<RectMask2D>() != null)
			{
				sb.Append(", MASK");
			}
		}
		Plugin.L.LogInfo(sb.ToString());
	}

	private static string Path(Transform t, Transform top)
	{
		string s = t.name;
		while (t != top && t.parent != null)
		{
			t = t.parent;
			s = t.name + "/" + s;
		}
		return s;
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
		buffHolder = Child("Effects_SafeArea", pagesRoot, new Vector2(0f, 40f), new Vector2(PageWidth, PageWidth));
		emptyText = Label(pagesRoot, "Empty", new Vector2(0f, 40f), 34f, UiLook.DescInk);
		emptyText.rectTransform.sizeDelta = new Vector2(PageWidth, 60f);
		// which page: two dots under them, the lit one in the frame's lavender
		dot0 = Round(pagesRoot, "Page0", 18f, UiLook.Frame);
		dot1 = Round(pagesRoot, "Page1", 18f, UiLook.Frame);
		dot0.rectTransform.anchoredPosition = new Vector2(-16f, -PageWidth * 0.5f + 40f);
		dot1.rectTransform.anchoredPosition = new Vector2(16f, -PageWidth * 0.5f + 40f);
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
		bool show = open && !ItemCardUp;
		Show(pages, show);
		if (!show)
		{
			buffSince = -1f;
			CloseBuffs();
			return;
		}
		Dump("energy", energyHolder);
		questHolder.gameObject.SetActive(page == 0);
		buffHolder.gameObject.SetActive(page == 1);
		dot0.color = UiLook.Faded(UiLook.Frame, page == 0 ? 1f : 0.3f);
		dot1.color = UiLook.Faded(UiLook.Frame, page == 1 ? 1f : 0.3f);
		string empty = null;
		if (page == 0)
		{
			buffSince = -1f;
			CloseBuffs();
			Dump("quest", questHolder);
			Profile prof = BackpackContent.FullProfile;
			bool any = pieces.TryGetValue("quest", out Piece q) && q.T != null && !q.T.WasCollected && q.T.gameObject.activeInHierarchy;
			if (prof == null || !prof.HasTrackedMission || !any)
			{
				empty = "No quest tracked";
			}
		}
		else
		{
			OpenBuffs();
			Centre("buffs", buffHolder);
			buffSince = buffSince < 0f ? Time.unscaledTime : buffSince;
			if (Time.unscaledTime - buffSince > 1f)
			{
				Dump("buffs", buffHolder);
			}
			if (!pieces.ContainsKey("buffs"))
			{
				empty = "No active effects";
			}
		}
		emptyText.gameObject.SetActive(empty != null);
		if (empty != null)
		{
			emptyText.text = empty;
		}
		Vector3 p = CardBase + Vector3.up * (PageMetres * 0.5f * VRRig.S);
		Transform t = pages.transform;
		Vector3 look = p - VRRig.I.Head.position;
		t.rotation = Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : VRRig.I.Head.forward, Vector3.up);
		// while a slide is under way (not turned yet) the pages follow the finger sideways, up to a third of their width
		float follow = touching && !slid ? Mathf.Clamp(drag * 2f, -PageMetres * VRRig.S / 3f, PageMetres * VRRig.S / 3f) : 0f;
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
		bc.ToggleBuffTip();
		buffOpenedByUs = true;
	}

	// a piece of the game's kept at its holder's middle: what it shows (its graphics that are on) is laid out beside its
	// own middle (the energy bar's to the left of it; the effects list where the game's effects button is)
	private static readonly Vector3[] corners = new Vector3[4];

	private static void Centre(string key, RectTransform holder)
	{
		if (!pieces.TryGetValue(key, out Piece p) || p.T == null || p.T.WasCollected || holder == null || p.T.parent == null || p.T.parent.Pointer != holder.Pointer)
		{
			return;
		}
		float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
		foreach (Graphic g in p.T.GetComponentsInChildren<Graphic>(false))
		{
			if (!g.enabled || g.rectTransform.rect.width < 1f)
			{
				continue;
			}
			g.rectTransform.GetWorldCorners(corners);
			foreach (Vector3 c in corners)
			{
				Vector3 l = holder.InverseTransformPoint(c);
				x0 = Mathf.Min(x0, l.x);
				x1 = Mathf.Max(x1, l.x);
				y0 = Mathf.Min(y0, l.y);
				y1 = Mathf.Max(y1, l.y);
			}
		}
		if (x0 <= x1)
		{
			p.T.anchoredPosition -= new Vector2((x0 + x1) * 0.5f, (y0 + y1) * 0.5f) / Mathf.Max(1e-6f, p.T.localScale.x) * p.T.localScale.x;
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
			bc.ToggleBuffTip();
		}
	}
}
