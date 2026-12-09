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
// The face is where the watch stands furthest out from the forearm's line (wrist to elbow, from the bind poses); our
// display lies on it: the valley's time (SystemRoot.Client.MetaClient.LocalTime, what the game's clocks show), the
// game's own energy bar (the HUD's ManaBar, moved onto the face) and a quest mark (!) while you track a quest. It is
// dim until you look at your wrist (Gestures.WristLook) and bright while you do.
//
// Over the watch, two pages of the game's own HUD pieces, moved out of the HUD into a canvas over the watch: the
// quest tracker (HudQuestTracker) and the active effects (BuffTip, opened as the d-pad's left opens it:
// BuffContent.ToggleBuffTip). Tap the bright face with your right index fingertip to show or hide them; slide the
// fingertip across the face to turn the page. They hide when you lower the wrist. The pieces go back to the HUD
// when the watch is off or not drawn. With [UI] BackpackItemCard Watch the backpack's item card shows over the watch
// instead (Backpack.InfoPlace). Colours: UiLook.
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

	// the finger on the face: where it came in (along the face's left-right), whether it slid
	private static bool touching, slid;
	private static float touchX;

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
		if (!worn)
		{
			item = Item.New(DefaultWatch);
		}
		ClothingItemData d = ItemDatabase.Instance.GetItemData(item)?.TryCast<ClothingItemData>();
		what = (worn ? "worn " : "plain ") + item.ItemID + " " + (d != null ? d.Name : "?") + (male ? " (male)" : " (female)");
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

	// the face: where the watch stands furthest out from the forearm's line
	private static void FaceFromShape()
	{
		shaped = true;
		if (shapeVerts == null)
		{
			return;
		}
		Vector3 mid = Vector3.zero;
		foreach (Vector3 p in shapeVerts)
		{
			mid += p;
		}
		mid /= shapeVerts.Length;
		Vector3 outward = Vector3.ProjectOnPlane(mid, axis);
		if (outward.sqrMagnitude < 1e-8f)
		{
			Plugin.L.LogWarning("Watch: the watch sits on the forearm's line; no face found");
			return;
		}
		outward.Normalize();
		float top = float.MinValue;
		foreach (Vector3 p in shapeVerts)
		{
			top = Mathf.Max(top, Vector3.Dot(p, outward));
		}
		Vector3 c = Vector3.zero;
		int n = 0;
		foreach (Vector3 p in shapeVerts)
		{
			if (Vector3.Dot(p, outward) > top - 0.002f)
			{
				c += p;
				n++;
			}
		}
		c /= Mathf.Max(1, n);
		// the face's radius: the watch's reach round the face's middle a little below its top (the glass and bezel)
		float r = 0f;
		foreach (Vector3 p in shapeVerts)
		{
			if (Vector3.Dot(p, outward) > top - 0.004f)
			{
				r = Mathf.Max(r, Vector3.ProjectOnPlane(p - c, outward).magnitude);
			}
		}
		faceAt = c;
		faceOut = outward;
		faceRadius = Mathf.Clamp(r, 0.008f, 0.025f);
		Plugin.L.LogInfo("Watch: face at " + c.ToString("F3") + " from the twist bone, out " + outward.ToString("F2") + ", radius " + r.ToString("F3")
			+ " m (used " + faceRadius.ToString("F3") + "), " + n + " vertices on top");
	}

	// ---- where it is ----

	private static bool Place(Transform hand, Transform twist, Vector3 thumb)
	{
		if (!shaped || model == null)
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
		if (drawn == null || drawn.WasCollected)
		{
			GameObject g = new GameObject("VR_WatchModel");
			drawn = g.transform;
			g.AddComponent<MeshFilter>().sharedMesh = model;
			g.AddComponent<MeshRenderer>().sharedMaterials = modelMats;
		}
		Attach(drawn, twist, Vector3.zero, Quaternion.identity, Vector3.one);
		drawn.gameObject.layer = twist.gameObject.layer;
		if (face == null || face.WasCollected)
		{
			BuildFace();
		}
		float k = faceRadius * 2f / FaceWidth;
		Attach(face.transform, twist, faceAt + faceOut * 0.001f, Quaternion.LookRotation(-faceOut, faceUp), new Vector3(k, k, k));
		Show(face, true);
		Shown = true;
		return true;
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

	private static void Touch()
	{
		Transform f = face.transform;
		Vector3 tip = FingerPoint.Of(Hand.Main);
		Vector3 local = f.InverseTransformPoint(tip);
		// on the face: within its round (and a little more) and less than 1.5 cm off its surface
		float off = Vector3.Dot(tip - f.position, -f.forward);
		bool on = new Vector2(local.x, local.y).magnitude < FaceWidth * 0.6f && Mathf.Abs(off) < 0.015f * VRRig.S;
		if (on && !touching)
		{
			touchX = local.x;
			slid = false;
		}
		else if (on && touching && !slid && Mathf.Abs(local.x - touchX) > FaceWidth * 0.5f && open)
		{
			// slid across: the other page
			slid = true;
			page = 1 - page;
			Controls.Haptic(Hand.Main, 0.25f, 0.02f);
			Plugin.L.LogInfo("Watch: slid to " + (page == 0 ? "the tracked quest" : "the active effects"));
		}
		else if (!on && touching && !slid && bright > 0.9f)
		{
			// a tap (in and out without sliding)
			open = !open;
			Controls.Haptic(Hand.Main, 0.3f, 0.03f);
			Controls.Haptic(Hand.Off, 0.2f, 0.03f);
			Plugin.L.LogInfo("Watch: tapped, pages " + (open ? "shown" : "hidden"));
		}
		touching = on;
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
		buffHolder = Child("Effects", pagesRoot, new Vector2(0f, 40f), new Vector2(PageWidth, PageWidth));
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
			CloseBuffs();
			return;
		}
		questHolder.gameObject.SetActive(page == 0);
		buffHolder.gameObject.SetActive(page == 1);
		dot0.color = UiLook.Faded(UiLook.Frame, page == 0 ? 1f : 0.3f);
		dot1.color = UiLook.Faded(UiLook.Frame, page == 1 ? 1f : 0.3f);
		string empty = null;
		if (page == 0)
		{
			CloseBuffs();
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
		t.position = p;
		Vector3 look = p - VRRig.I.Head.position;
		t.rotation = Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : VRRig.I.Head.forward, Vector3.up);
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
