using System;
using System.Collections.Generic;
using System.Text;
using Definitions.Items;
using Il2CppInterop.Runtime;
using Mdl.Avatar;
using Mdl.Missions;
using Mdl.Systems;
using Mdl.Ui;
using Mdl.Utils;
using Meta;
using Meta.Missions;
using TMPro;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// A watch on your left wrist ([UI] Watch), on the drawn left hand (FullBody).
//
// The watch is the wrist accessory your character wears (ClothingItemType.AccWrist: the game's own skinned watch,
// which the drawn body already shows on the left forearm), else a plain one: the Gray Watch (51100006), drawn by us
// on the drawn hand. Either way the watch's prefab is loaded (MdlAddressables, the male or female address as the game
// picks them) to learn its shape: its vertices are taken into the hand bone's space by the mesh's own bind pose (the
// bind pose nearest the watch is the hand's; the other is the forearm's twist bone, at the elbow), and the face is
// where the watch reaches furthest out of the back of the hand. Rebuilt when the avatar changes
// (AvatarAppearance.OnAvatarChanged), not polled.
//
// Our display lies on that face: the valley's time (SystemRoot.Client.MetaClient.LocalTime, what the game's clocks
// show), your energy (ProfilePlayer.Mana against the maximum for your level, as the game's energy bar; a bar under
// the number) and a quest mark (!) while you track a quest. It is dim until you look at your wrist (Gestures.WristLook)
// and bright while you do. Touch it with the right index fingertip while it is bright: the tracked quest's card
// (its title and current objectives, MissionSlot.GetCurrentDescriptions, as the HUD's tracker shows them) rises
// over the watch in the shared card look (UiLook); it closes when you lower the wrist or touch again. With [UI]
// BackpackItemCard Watch the backpack's item card shows there instead (Backpack.InfoPlace).
internal static class Watch
{
	private const int DefaultWatch = 51100006;

	private static AvatarAppearance appHooked;
	private static AvatarAppearance.AvatarChanged avatarChanged;
	private static bool dirty = true;
	private static bool loading;
	private static AsyncOperationHandle<GameObject> handle;
	private static bool handleSet;
	private static bool worn;
	private static string what = "";

	// the watch's shape in the hand bone's space: the face's middle, the way out of it, its radius
	private static bool shaped;
	private static Vector3 faceAt = new Vector3(-0.03f, 0f, 0.03f);
	private static Vector3 faceOut = Vector3.forward;
	private static float faceRadius = 0.015f;
	private static Mesh plainMesh;
	private static Material[] plainMats;
	private static Transform plain;

	private static Transform face;
	private static Transform faceOn;
	private static SpriteRenderer disc, rim, barBack, barFill;
	private static TextMeshPro timeText, energyText, questMark;
	private static float bright;
	private static int lastMinute = -1;
	private static string lastEnergy;
	private static bool sideChecked;

	// the tracker card
	private static Transform card, cardBody;
	private static bool cardOpen;
	private static string cardShown, cardStyle;
	private static float cardOpacity = -1f;
	private static float cardReadAt, lowSince = -1f;
	private static bool touching;

	/// <summary>The watch's face, in the world, while it is drawn.</summary>
	public static bool Shown { get; private set; }

	/// <summary>Where a card over the watch stands (its bottom's middle), in the world.</summary>
	public static Vector3 CardBase => face != null ? face.position + Vector3.up * (0.03f * VRRig.S) : Vector3.zero;

	/// <summary>The backpack shows an item's card over the watch this frame (the tracker steps aside).</summary>
	public static bool ItemCardUp;

	public static void Tick()
	{
		bool on = Plugin.Watch.Value && VRRig.Ready && Game.LocalPlayer != null && !Game.LocalPlayer.WasCollected;
		if (!on || !FullBody.DrawnHand(true, out Transform hand, out Vector3 knuckles, out Vector3 thumb))
		{
			Hide();
			return;
		}
		try
		{
			Hook();
			Load();
			Place(hand, knuckles, thumb);
			Face();
			Touch();
			Tracker();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: " + ex);
			Hide();
		}
	}

	private static void Hide()
	{
		Shown = false;
		if (face != null && !face.WasCollected && face.gameObject.activeSelf)
		{
			face.gameObject.SetActive(false);
		}
		if (plain != null && !plain.WasCollected && plain.gameObject.activeSelf)
		{
			plain.gameObject.SetActive(false);
		}
		CloseCard();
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
				Plugin.L.LogWarning("Watch: the watch's prefab didn't load (" + handle.Status + "); the face sits on the back of the wrist");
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

	// the watch's vertices in the hand bone's space, its face, and (not worn) a still copy to draw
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
			Matrix4x4[] binds = src.bindposes;
			Mesh m = src;
			string from = "its mesh";
			if (!src.isReadable)
			{
				m = new Mesh();
				smr.BakeMesh(m, true);
				from = "a baked copy (the mesh isn't readable)";
			}
			Vector3[] v = m.vertices;
			if (v == null || v.Length == 0 || binds == null || binds.Length == 0)
			{
				Plugin.L.LogWarning("Watch: " + prefab.name + ": no vertices (" + (v?.Length ?? 0) + ") or bind poses (" + (binds?.Length ?? 0) + ") from " + from);
				return;
			}
			// the bind pose whose bone the watch sits nearest: the hand's
			int best = 0;
			float bestD = float.MaxValue;
			var sb = new StringBuilder();
			for (int k = 0; k < binds.Length; k++)
			{
				Vector3 c = Vector3.zero;
				foreach (Vector3 p in v)
				{
					c += binds[k].MultiplyPoint3x4(p);
				}
				c /= v.Length;
				sb.Append(" " + k + ": " + c.magnitude.ToString("F3") + " m");
				if (c.magnitude < bestD)
				{
					bestD = c.magnitude;
					best = k;
				}
			}
			Matrix4x4 b = binds[best];
			Vector3[] hv = new Vector3[v.Length];
			for (int i = 0; i < v.Length; i++)
			{
				hv[i] = b.MultiplyPoint3x4(v[i]);
			}
			Plugin.L.LogInfo("Watch: " + prefab.name + ", " + v.Length + " vertices from " + from + "; the watch's middle from each bind pose's bone:" + sb + "; the hand's is " + best);
			shapeVerts = hv;
			shaped = false;
			if (!worn)
			{
				plainMesh = new Mesh { name = "VR_PlainWatch" };
				plainMesh.vertices = hv;
				Vector3[] n = m.normals;
				if (n != null && n.Length == hv.Length)
				{
					for (int i = 0; i < n.Length; i++)
					{
						n[i] = b.MultiplyVector(n[i]).normalized;
					}
					plainMesh.normals = n;
				}
				plainMesh.uv = m.uv;
				plainMesh.subMeshCount = m.subMeshCount;
				for (int s = 0; s < m.subMeshCount; s++)
				{
					plainMesh.SetTriangles(m.GetTriangles(s), s);
				}
				plainMesh.RecalculateBounds();
				plainMats = smr.sharedMaterials;
			}
			else
			{
				plainMesh = null;
			}
			if (plain != null && !plain.WasCollected)
			{
				Object.Destroy(plain.gameObject);
				plain = null;
			}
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

	private static Vector3[] shapeVerts;

	// the face from the shape, once the hand's axes are known (the back of the hand is the way out)
	private static void FaceFromShape(Vector3 back)
	{
		shaped = true;
		if (shapeVerts == null)
		{
			return;
		}
		float top = float.MinValue;
		foreach (Vector3 p in shapeVerts)
		{
			top = Mathf.Max(top, Vector3.Dot(p, back));
		}
		Vector3 c = Vector3.zero;
		int n = 0;
		foreach (Vector3 p in shapeVerts)
		{
			if (Vector3.Dot(p, back) > top - 0.004f)
			{
				c += p;
				n++;
			}
		}
		c /= Mathf.Max(1, n);
		float r = 0f;
		foreach (Vector3 p in shapeVerts)
		{
			if (Vector3.Dot(p, back) > top - 0.006f)
			{
				r = Mathf.Max(r, Vector3.ProjectOnPlane(p - c, back).magnitude);
			}
		}
		faceAt = c;
		faceOut = back;
		faceRadius = Mathf.Clamp(r, 0.008f, 0.03f);
		Plugin.L.LogInfo("Watch: face at " + c.ToString("F3") + " in the hand's space, radius " + faceRadius.ToString("F3") + " m (" + n + " vertices on top), facing " + back.ToString("F2"));
	}

	// ---- where it is ----

	private static void Place(Transform hand, Vector3 knuckles, Vector3 thumb)
	{
		// the back of the left hand: knuckles x thumb (fingers forward, thumb to the right, back up)
		Vector3 back = Vector3.Cross(knuckles, thumb).normalized;
		if (!sideChecked)
		{
			// against the controller: the top of the left wrist is -x of its grip pose (Gestures)
			sideChecked = true;
			Transform ctl = VRRig.I.LeftHand;
			float dot = ctl != null ? Vector3.Dot(hand.rotation * back, -ctl.right) : 1f;
			Plugin.L.LogInfo("Watch: the back of the drawn left hand vs the controller's wrist top: " + dot.ToString("F2") + (dot < 0f ? " (turned round)" : ""));
			backSign = dot < 0f ? -1f : 1f;
		}
		back *= backSign;
		if (!shaped && !loading)
		{
			FaceFromShape(back);
		}
		if (face == null || face.WasCollected)
		{
			BuildFace();
		}
		if (face.parent == null || face.parent.Pointer != hand.Pointer)
		{
			face.SetParent(hand, false);
		}
		// up on the face: away from the thumb (12 o'clock away from you with the arm across in front)
		Vector3 up = Vector3.ProjectOnPlane(-thumb, back);
		face.localPosition = faceAt + back * 0.0015f;
		face.localRotation = Quaternion.LookRotation(-back, up.sqrMagnitude > 1e-6f ? up : knuckles);
		float d = faceRadius * 2f;
		face.localScale = new Vector3(d, d, d);
		if (!face.gameObject.activeSelf)
		{
			face.gameObject.SetActive(true);
		}
		Shown = true;
		// the plain watch, when none is worn
		if (!worn && plainMesh != null)
		{
			if (plain == null || plain.WasCollected)
			{
				GameObject g = new GameObject("VR_PlainWatch");
				plain = g.transform;
				g.AddComponent<MeshFilter>().sharedMesh = plainMesh;
				g.AddComponent<MeshRenderer>().sharedMaterials = plainMats;
				Plugin.L.LogInfo("Watch: the plain watch drawn on the left hand");
			}
			if (plain.parent == null || plain.parent.Pointer != hand.Pointer)
			{
				plain.SetParent(hand, false);
				plain.gameObject.layer = hand.gameObject.layer;
			}
			plain.localPosition = Vector3.zero;
			plain.localRotation = Quaternion.identity;
			plain.localScale = Vector3.one;
			if (!plain.gameObject.activeSelf)
			{
				plain.gameObject.SetActive(true);
			}
		}
		else if (plain != null && !plain.WasCollected && plain.gameObject.activeSelf)
		{
			plain.gameObject.SetActive(false);
		}
	}

	private static float backSign = 1f;

	// ---- the face ----

	// the face, one unit across (scaled to the watch's face): a deep disc in a lavender rim, the time, the energy
	// with its bar, the quest mark
	private static void BuildFace()
	{
		GameObject g = new GameObject("VR_Watch");
		g.layer = UiPass.Layer;
		face = g.transform;
		GameObject on = new GameObject("On");
		on.layer = UiPass.Layer;
		faceOn = on.transform;
		faceOn.SetParent(face, false);
		rim = Disc(face, "Rim", 1f, UiLook.Frame, 0f, 3000);
		disc = Disc(face, "Disc", 0.88f, UiLook.Face, -0.002f, 3001);
		timeText = Label(faceOn, 3f, new Vector3(0f, 0.06f, -0.004f), UiLook.Ink, true);
		energyText = Label(faceOn, 1.4f, new Vector3(0f, -0.17f, -0.004f), UiLook.EnergyInk, false);
		barBack = Bar(faceOn, "BarBack", new Vector2(0.5f, 0.045f), new Vector3(0f, -0.27f, -0.003f), UiLook.Faded(UiLook.Frame, 0.35f), 3002);
		barFill = Bar(faceOn, "BarFill", new Vector2(0.5f, 0.045f), new Vector3(0f, -0.27f, -0.004f), UiLook.EnergyInk, 3003);
		questMark = Label(faceOn, 2f, new Vector3(0f, 0.3f, -0.004f), UiLook.QuestMark, true);
		questMark.text = "!";
		lastMinute = -1;
		lastEnergy = null;
		bright = 0f;
	}

	private static SpriteRenderer Disc(Transform parent, string name, float size, Color color, float z, int queue)
	{
		GameObject g = new GameObject(name);
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = new Vector3(0f, 0f, z);
		g.transform.localScale = new Vector3(size, size, 1f);
		SpriteRenderer r = g.AddComponent<SpriteRenderer>();
		r.sprite = Shapes.Circle;
		Material m = new Material(Shader.Find("UI/Default")) { renderQueue = queue };
		UiPass.DepthTested(m);
		r.sharedMaterial = m;
		// the sprite is 128 px at 100 px per unit: 1.28 units across
		g.transform.localScale = new Vector3(size / 1.28f, size / 1.28f, 1f);
		r.color = color;
		return r;
	}

	private static SpriteRenderer Bar(Transform parent, string name, Vector2 size, Vector3 at, Color color, int queue)
	{
		GameObject g = new GameObject(name);
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = at;
		SpriteRenderer r = g.AddComponent<SpriteRenderer>();
		r.sprite = Shapes.RoundRect;
		r.drawMode = SpriteDrawMode.Sliced;
		r.size = size;
		Material m = new Material(Shader.Find("UI/Default")) { renderQueue = queue };
		UiPass.DepthTested(m);
		r.sharedMaterial = m;
		r.color = color;
		return r;
	}

	private static TextMeshPro Label(Transform parent, float size, Vector3 at, Color color, bool bold)
	{
		// (a TextMeshPro's font size 10 is about one unit tall)
		TextMeshPro t = UiLook.Text(parent, "", size, new Vector2(0.8f, size * 0.1f), at);
		t.color = color;
		t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
		return t;
	}

	private static void Face()
	{
		bool look = Gestures.WristLook;
		bright = Mathf.MoveTowards(bright, look ? 1f : 0f, Time.unscaledDeltaTime / 0.2f);
		float a = Mathf.Lerp(0.3f, 1f, bright);
		disc.color = new Color(UiLook.Face.r * a, UiLook.Face.g * a, UiLook.Face.b * a, 1f);
		rim.color = UiLook.Faded(UiLook.Frame, Mathf.Lerp(0.5f, 1f, bright));
		// what is on it: readable only while bright (dimmed numbers otherwise)
		float ink = Mathf.Lerp(0.25f, 1f, bright);
		Il2CppSystem.DateTime now = SystemRoot.Instance.Client.MetaClient.LocalTime;
		int minute = now.Hour * 60 + now.Minute;
		if (minute != lastMinute)
		{
			lastMinute = minute;
			timeText.text = new DateTime(2000, 1, 1, now.Hour, now.Minute, 0).ToString(System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern);
		}
		ProfilePlayer pl = BackpackContent.PlayerProfile;
		if (pl != null)
		{
			int mana = pl.Mana, max = Mathf.Max(1, pl.GetMaximumManaAmountForLevel(pl.Level));
			string e = mana.ToString();
			if (e != lastEnergy)
			{
				lastEnergy = e;
				energyText.text = e;
				float f = Mathf.Clamp01(mana / (float)max);
				barFill.size = new Vector2(Mathf.Max(0.045f, 0.5f * f), 0.045f);
				barFill.transform.localPosition = new Vector3(-0.25f + 0.25f * f, -0.27f, -0.004f);
			}
		}
		Profile prof = BackpackContent.FullProfile;
		questMark.gameObject.SetActive(prof != null && prof.HasTrackedMission);
		timeText.color = UiLook.Faded(UiLook.Ink, ink);
		energyText.color = UiLook.Faded(UiLook.EnergyInk, ink);
		questMark.color = UiLook.Faded(UiLook.QuestMark, ink);
		barBack.color = UiLook.Faded(UiLook.Frame, 0.35f * ink);
		barFill.color = UiLook.Faded(UiLook.EnergyInk, ink);
	}

	// ---- the touch ----

	private static void Touch()
	{
		Vector3 tip = FingerPoint.Of(Hand.Main);
		// the face's radius in the world (it is one unit across), and a little more
		float reach = face.lossyScale.x * 0.5f + 0.012f * VRRig.S;
		bool on = (tip - face.position).magnitude < reach;
		if (on && !touching && bright > 0.9f)
		{
			cardOpen = !cardOpen;
			Controls.Haptic(Hand.Main, 0.3f, 0.03f);
			Controls.Haptic(Hand.Off, 0.2f, 0.03f);
			cardReadAt = 0f;
			Plugin.L.LogInfo("Watch: touched, quest card " + (cardOpen ? "open" : "closed"));
		}
		touching = on;
	}

	// ---- the tracked quest's card ----

	private static void Tracker()
	{
		if (!cardOpen)
		{
			CloseCard();
			return;
		}
		// closes when the wrist goes down (a moment, so a glance away doesn't)
		if (!Gestures.WristLook)
		{
			lowSince = lowSince < 0f ? Time.unscaledTime : lowSince;
			if (Time.unscaledTime - lowSince > 0.6f)
			{
				cardOpen = false;
				CloseCard();
				return;
			}
		}
		else
		{
			lowSince = -1f;
		}
		if (card == null || card.WasCollected)
		{
			GameObject g = new GameObject("VR_WatchQuest");
			g.layer = UiPass.Layer;
			card = g.transform;
			cardShown = null;
		}
		if (Time.unscaledTime >= cardReadAt)
		{
			cardReadAt = Time.unscaledTime + 2f;
			ReadQuest(out string title, out List<(string text, bool done)> lines);
			string key = title + "|" + string.Join("|", lines) + "|" + UiLook.CardStyle + "|" + UiLook.CardOpacity;
			if (key != cardShown)
			{
				cardShown = key;
				BuildCard(title, lines);
			}
		}
		bool show = !ItemCardUp;
		if (card.gameObject.activeSelf != show)
		{
			card.gameObject.SetActive(show);
		}
		Vector3 p = CardBase;
		card.position = p;
		card.rotation = UiLook.FacingYou(p, VRRig.I.Head.position, VRRig.I.Head.forward, 6f);
		float k = VRRig.S * 0.9f;
		card.localScale = new Vector3(k, k, k);
	}

	private static void CloseCard()
	{
		lowSince = -1f;
		if (card != null && !card.WasCollected && card.gameObject.activeSelf)
		{
			card.gameObject.SetActive(false);
		}
		cardShown = null;
	}

	// the tracked quest's title and current objectives, as the HUD's tracker shows them
	private static void ReadQuest(out string title, out List<(string text, bool done)> lines)
	{
		lines = new List<(string, bool)>();
		title = null;
		try
		{
			Profile prof = BackpackContent.FullProfile;
			if (prof == null || !prof.HasTrackedMission)
			{
				return;
			}
			int id = prof.TrackedMission;
			MissionSlot slot = null;
			Il2CppSystem.Collections.IEnumerator e = prof.World.GetValidMissionSlot((Il2CppSystem.Func<MissionSlot, bool>)null).Cast<Il2CppSystem.Collections.IEnumerable>().GetEnumerator();
			while (e.MoveNext())
			{
				MissionSlot s = e.Current?.TryCast<MissionSlot>();
				if (s != null && s.MissionId == id)
				{
					slot = s;
					break;
				}
			}
			if (slot == null || slot.Data == null)
			{
				return;
			}
			title = MissionSlotExtenstions.ResolveString(slot, slot.Data.DisplayName, null);
			var descs = slot.GetCurrentDescriptions(Mdl.LocalizationManager.LocalizatorInstance);
			if (descs != null)
			{
				for (int i = 0; i < descs.Count; i++)
				{
					DescriptionInfo d = descs[i];
					if (d == null || string.IsNullOrWhiteSpace(d.Description))
					{
						continue;
					}
					string amount = d.CurrentAmount.HasValue && d.TargetAmount.HasValue ? " " + d.CurrentAmount.Value + "/" + d.TargetAmount.Value : "";
					lines.Add((new string(' ', Math.Max(0, d.Indentation) * 2) + d.Description + amount, d.Completed));
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: the tracked quest: " + ex.Message);
		}
	}

	private static void BuildCard(string title, List<(string text, bool done)> lines)
	{
		if (cardBody != null && !cardBody.WasCollected)
		{
			Object.Destroy(cardBody.gameObject);
		}
		GameObject g = new GameObject("Body");
		g.layer = UiPass.Layer;
		cardBody = g.transform;
		cardBody.SetParent(card, false);
		float inner = UiLook.CardWidth - 2f * UiLook.CardPad;
		float faceTop;
		if (UiLook.CardStyle == "Art")
		{
			// the window holds the quest mark, as the art look holds an item's picture
			faceTop = UiLook.Window(cardBody, out Vector3 mid);
			TextMeshPro mark = UiLook.Text(cardBody, "!", 0.4f, new Vector2(UiLook.CardArt, UiLook.CardArt), mid);
			mark.fontStyle = FontStyles.Bold;
			mark.color = UiLook.QuestMark;
			UiLook.OnTop(mark, 4403);
		}
		else
		{
			faceTop = UiLook.Band(cardBody, "QUEST");
		}
		float y = faceTop - UiLook.CardPad;
		y = UiLook.Block(cardBody, title ?? "No quest tracked", 0.075f, UiLook.Ink, true, inner, y);
		y = UiLook.Line(cardBody, y);
		if (title == null)
		{
			y = UiLook.Block(cardBody, "Track a quest in the quest log and it shows here.", 0.055f, UiLook.DescInk, false, inner, y);
		}
		foreach (var l in lines)
		{
			y = UiLook.Block(cardBody, (l.done ? "<s>" : "") + l.text + (l.done ? "</s>" : ""), 0.055f, l.done ? UiLook.Faded(UiLook.DescInk, 0.5f) : UiLook.DescInk, false, inner, y);
			y -= 0.002f;
		}
		UiLook.Finish(cardBody, faceTop, y);
	}
}
