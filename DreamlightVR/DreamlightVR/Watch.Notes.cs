using System;
using System.Collections.Generic;
using Assets.UI.Components.Currency;
using HarmonyLib;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Notes from the watch ([UI] WatchNotes): the HUD's pop-ups come from the watch instead of the flat screen.
//  - The game's notifications (level up, friendship, quest or duty done, unlocks...): HudNotifications.ShowNotification
//    (NotificationData: Title, SubText, its icon as IconAddress, SpriteImage or IconRT).
//  - Currency gained: the HUD's "+50" (CurrencyGainNotificationItem.PlayNotification: the currency, its new total and
//    the gain), only the HUD's own (under the HUD, not a shop's).
//  - New items (clothing, furniture, critters, mount gear, decoration sets): HudNewItem.Setup (its title and icon).
//  - The collection reminder (new collection entries): HudCollectionReminder.Show (its ReminderStringID, the text
//    its label is given); the same text again within half a minute is not a new note.
// All are postfixes on methods taking classes and plain numbers (no structs). Each one buzzes the watch's wrist
// (the off hand) as it comes; the game still plays its own sound, as it still runs its own pop-ups, only drawn at no
// size on the flat screen (their HUD parts scaled to zero while this is on, given back when it is off). The notes
// wait in a queue: while the wrist is raised (the watch bright) they rise from the watch one after another, oldest
// first, in the shared notice look (Notice.cs: [UI] NoticeLook) with the game's icon and text; while it is down the
// watch shows the game's new-notification badge (orange dot in a lavender ring, icon_notification's colours) with how
// many wait.
// Everyday pick-ups (Backpack.Gains.cs) are not notes: they gather in the pick-up list (Watch.Pickups.cs), and each
// gets a note at the spot it came from ([UI] PickupNote, SpotNote): the same look, standing there facing you, sized
// for the distance, at the world's depth (hidden behind what is in front), 1.5 s; the same item again soon adds to
// its amount, different items at one spot stack upwards.
internal static partial class Watch
{
	private sealed class Note
	{
		public string Title, Sub, IconAddress;
		public Texture Tex;
		public Rect Uv = new Rect(0f, 0f, 1f, 1f);
	}

	// a note drawn: its text and icon in the shared notice look, rising from the display to Rise over it
	private sealed class NoteView
	{
		public string Name;
		public float Rise, Scale;
		public int Queue;
		public Transform T, Icon;
		public TextMeshPro Text;
		public Notice Back;
		public Material IconMat;
		public Gameloft.UI.AsyncRawImage Loader;
		public Note Now;
		public float At;
		// a spot note: where it stands (world), how long it lives, the item and how many
		public bool Fixed;
		public Vector3 Where;
		public float Life;
		public int Id, Amount;
		public string ItemName;
	}

	private static readonly Queue<Note> notes = new Queue<Note>();
	private static readonly NoteView noteView = new NoteView { Name = "VR_WatchNote", Rise = 0.06f, Scale = 0.6f, Queue = 4600 };
	private static readonly List<NoteView> spotNotes = new List<NoteView>();
	private const float SpotLife = 1.5f;
	private static int notesLogged;
	private static string reminderLast;
	private static float reminderAt = -100f;
	// the HUD parts drawn at no size while the notes are on, and their sizes before
	private static readonly Dictionary<IntPtr, Vector3> flatHidden = new Dictionary<IntPtr, Vector3>();
	// the badge on the display
	private static Transform badge;
	private static TextMeshPro badgeText;

	private static void PatchNotes(Harmony h)
	{
		try
		{
			h.Patch(AccessTools.Method(typeof(HudNotifications), "ShowNotification"), postfix: new HarmonyMethod(typeof(Watch), nameof(NotificationPost)));
			h.Patch(AccessTools.Method(typeof(CurrencyGainNotificationItem), "PlayNotification"), postfix: new HarmonyMethod(typeof(Watch), nameof(CurrencyPost)));
			h.Patch(AccessTools.Method(typeof(global::HudNewItem), "Setup"), postfix: new HarmonyMethod(typeof(Watch), nameof(NewItemPost)));
			h.Patch(AccessTools.Method(typeof(global::HudCollectionReminder), "Show"), postfix: new HarmonyMethod(typeof(Watch), nameof(ReminderPost)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: the notes' patches not installed: " + ex.Message);
		}
	}

	private static bool NotesOn => Plugin.Watch.Value && Plugin.WatchNotes.Value && Shown;

	private static void NotificationPost(NotificationData notificationData)
	{
		try
		{
			if (!NotesOn || notificationData == null)
			{
				return;
			}
			var n = new Note { Title = notificationData.Title, Sub = notificationData.SubText, IconAddress = notificationData.IconAddress };
			if (notificationData.IconRT != null)
			{
				n.Tex = notificationData.IconRT;
			}
			else if (notificationData.SpriteImage != null && notificationData.SpriteImage.texture != null)
			{
				Sprite s = notificationData.SpriteImage;
				Rect r = s.textureRect;
				n.Tex = s.texture;
				n.Uv = new Rect(r.x / s.texture.width, r.y / s.texture.height, r.width / s.texture.width, r.height / s.texture.height);
			}
			Add(n, "notification " + notificationData.ID + " (sound " + notificationData.NotificationSFX + ")", 0.5f);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: a notification: " + ex.Message);
		}
	}

	private static void CurrencyPost(CurrencyGainNotificationItem __instance, int currencyItemId, int amount, int gain)
	{
		try
		{
			if (!NotesOn || gain == 0 || hud == null || hud.WasCollected || __instance == null || !__instance.transform.IsChildOf(hud.transform))
			{
				return;
			}
			string addr = null;
			try
			{
				addr = Definitions.Items.ItemDatabase.Instance.GetItemData(new Definitions.Items.Item(currencyItemId))?.IconAddress;
			}
			catch
			{
			}
			Add(new Note { Title = (gain > 0 ? "+" : "") + Amount(gain), Sub = Amount(amount), IconAddress = addr }, "currency " + currencyItemId + " " + gain + " (now " + amount + ")", 0.3f);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: a currency gain: " + ex.Message);
		}
	}

	private static void NewItemPost(global::HudNewItem __instance)
	{
		try
		{
			if (!NotesOn || __instance == null)
			{
				return;
			}
			Add(new Note { Title = __instance._itemTitle, IconAddress = __instance._iconAdress }, "new item", 0.3f);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: a new item: " + ex.Message);
		}
	}

	private static void ReminderPost(global::HudCollectionReminder __instance)
	{
		try
		{
			if (!NotesOn || __instance == null)
			{
				return;
			}
			string id = __instance.ReminderStringID;
			string text = string.IsNullOrEmpty(id) ? "" : Mdl.LocalizationManager.FromStringID(id, (Gameloft.Localization.Formatter.IResolver)null, null);
			if (string.IsNullOrEmpty(text) || (text == reminderLast && Time.unscaledTime - reminderAt < 30f))
			{
				return;
			}
			reminderLast = text;
			reminderAt = Time.unscaledTime;
			Add(new Note { Title = text }, "collection reminder " + id, 0.3f);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: the collection reminder: " + ex.Message);
		}
	}

	/// <summary>Backpack.Gains: a note at the spot an item came from ([UI] PickupNote), world position at.</summary>
	public static void SpotNote(Vector3 at, int id, string name, int amount, string iconAddress)
	{
		try
		{
			NoteView v = spotNotes.Find(x => x.Now != null && x.Id == id && (x.Where - at).sqrMagnitude < 0.25f);
			if (v != null)
			{
				v.Amount += amount;
			}
			else
			{
				v = spotNotes.Find(x => x.Now == null);
				if (v == null)
				{
					if (spotNotes.Count >= 8)
					{
						return;
					}
					spotNotes.Add(v = new NoteView { Name = "VR_PickupNote", Fixed = true, Life = SpotLife, Queue = 4570 });
				}
				// above the others still standing at this spot
				int below = spotNotes.FindAll(x => x != v && x.Now != null && (x.Where - at).sqrMagnitude < 0.36f).Count;
				v.Id = id;
				v.Amount = amount;
				v.ItemName = name;
				v.Where = at;
				v.Rise = below;
			}
			ShowNote(v, new Note { Title = (string.IsNullOrEmpty(v.ItemName) ? "" : v.ItemName + "  ") + "+" + v.Amount, IconAddress = iconAddress });
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: a pick-up note: " + ex.Message);
		}
	}

	/// <summary>Each frame (Backpack.GainTick, whether the watch shows or not): the pick-up notes.</summary>
	public static void SpotNotesTick()
	{
		foreach (NoteView v in spotNotes)
		{
			try
			{
				ViewTick(v);
			}
			catch (Exception ex)
			{
				Plugin.L.LogWarning("Watch: a pick-up note: " + ex.Message);
				EndNote(v);
			}
		}
	}

	// a note in: the wrist buzzes (light), it waits its turn
	private static void Add(Note n, string what, float strength)
	{
		notes.Enqueue(n);
		Controls.Haptic(Hand.Off, strength, 0.06f);
		if (notesLogged++ < 40)
		{
			Plugin.L.LogInfo("Watch: note from the game's " + what + ": \"" + n.Title + "\" / \"" + n.Sub + "\", icon " + (n.Tex != null ? n.Tex.name : n.IconAddress ?? "none")
				+ ", " + notes.Count + " waiting");
		}
	}

	// each frame (Tick): the flat pop-ups hidden or given back, the note showing, the badge
	private static void Notes()
	{
		HideFlat(NotesOn);
		HideOnWatch(true);
		if (!NotesOn)
		{
			notes.Clear();
			EndNote(noteView);
			Badge(0);
			return;
		}
		// (never over the pick-up list: Watch.Pickups.cs)
		// (or over the chest phone while it is in a hand: CardBase)
		if (noteView.Now == null && notes.Count > 0 && !listUp && ((Plugin.Watch.Value && Gestures.WristLook && bright > 0.9f) || ChestPhone.Held))
		{
			ShowNote(noteView, notes.Dequeue());
		}
		ViewTick(noteView);
		Badge(noteView.Now == null ? notes.Count : 0);
	}

	private static void ViewTick(NoteView v)
	{
		if (v.Now != null && (v.Back == null || v.Back.Done))
		{
			EndNote(v);
		}
		if (v.Now != null)
		{
			NoteTick(v);
		}
	}

	private static void ShowNote(NoteView v, Note n)
	{
		v.Now = n;
		v.At = Time.unscaledTime;
		if (v.T == null || v.T.WasCollected)
		{
			GameObject g = new GameObject(v.Name);
			g.layer = UiPass.Layer;
			KeepOnReset.Keep(g);
			v.T = g.transform;
			v.Text = UiLook.Text(v.T, "", 0.16f, new Vector2(0.3f, 0.06f), Vector3.zero);
			v.Text.alignment = TextAlignmentOptions.Left;
			UiLook.OnTop(v.Text, v.Queue + 1);
			if (v.Fixed)
			{
				v.Text.fontMaterial.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
			}
			GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
			Object.Destroy(q.GetComponent<Collider>());
			q.name = "Icon";
			q.layer = UiPass.Layer;
			v.Icon = q.transform;
			v.Icon.SetParent(v.T, false);
			v.IconMat = UiLook.OnTopMaterial(v.Queue + 1, Color.white);
			if (v.Fixed)
			{
				v.IconMat.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
			}
			q.GetComponent<MeshRenderer>().sharedMaterial = v.IconMat;
		}
		v.T.gameObject.SetActive(true);
		string text = "<b>" + (n.Title ?? "") + "</b>" + (string.IsNullOrEmpty(n.Sub) ? "" : "\n<size=80%>" + n.Sub + "</size>");
		v.Text.text = text;
		v.Text.rectTransform.sizeDelta = new Vector2(0.3f, 0.06f);
		Vector2 pref = v.Text.GetPreferredValues(text, 0.3f, 0f);
		v.Text.rectTransform.sizeDelta = new Vector2(Mathf.Min(0.3f, pref.x), pref.y);
		// the icon left of the text, as tall as two lines
		float icon = Mathf.Max(0.03f, Mathf.Min(0.05f, pref.y));
		v.Text.transform.localPosition = new Vector3(icon * 0.6f, 0f, 0f);
		v.Icon.localPosition = new Vector3(-v.Text.rectTransform.sizeDelta.x * 0.5f, 0f, 0f);
		v.Icon.localScale = new Vector3(icon, icon, 1f);
		v.IconMat.mainTexture = n.Tex;
		v.IconMat.mainTextureOffset = n.Uv.position;
		v.IconMat.mainTextureScale = n.Uv.size;
		v.Icon.gameObject.SetActive(n.Tex != null);
		if (n.Tex == null && !string.IsNullOrEmpty(n.IconAddress))
		{
			LoadNoteIcon(v, n.IconAddress);
		}
		if (v.Fixed)
		{
			v.Back?.Destroy();
			v.Back = Notice.Brief(v.T, v.Queue - 1, v.Text, v.Life);
			WorldDepth(v.T);
		}
		else
		{
			v.Back = Notice.Behind(v.Back, v.T, v.Queue - 1, v.Text, false);
		}
	}

	// a spot note's back drawn at the world's depth too (its look's materials are made for it: Toast, the cloud)
	private static void WorldDepth(Transform t)
	{
		foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
		{
			if (r == null || r.GetComponent<TextMeshPro>() != null)
			{
				continue;
			}
			foreach (Material m in r.sharedMaterials)
			{
				if (m != null && m.shader != null && m.shader.name == "UI/Default")
				{
					m.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
				}
			}
		}
	}

	private static void LoadNoteIcon(NoteView v, string address)
	{
		try
		{
			if (v.Loader == null || v.Loader.WasCollected)
			{
				GameObject g = new GameObject(v.Name + "IconLoader");
				Object.DontDestroyOnLoad(g);
				RawImage raw = g.AddComponent<RawImage>();
				v.Loader = g.AddComponent<Gameloft.UI.AsyncRawImage>();
				v.Loader._rawImage = raw;
				v.Loader._canSetWhileInactive = true;
			}
			v.Loader._rawImage.texture = null;
			v.Loader.SetIcon(address);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: a note's icon " + address + ": " + ex.Message);
		}
	}

	// rising from the display over half a second to Rise over it, facing you, fading as its look fades
	private static void NoteTick(NoteView v)
	{
		float s = VRRig.S;
		float t = Mathf.Clamp01((Time.unscaledTime - v.At) / 0.5f);
		t = 1f - (1f - t) * (1f - t);
		if (v.Fixed)
		{
			// standing at its spot (above the ones under it), a little up as it comes, big enough for the distance
			float k = Mathf.Max(0.6f, (v.Where - VRRig.I.Head.position).magnitude / s * 0.45f);
			v.T.localScale = new Vector3(s, s, s) * k;
			v.T.position = v.Where + Vector3.up * ((0.02f * t + v.Rise * 0.08f) * k * s);
		}
		else
		{
			Vector3 from = spot != null && !spot.WasCollected ? spot.position : CardBase;
			v.T.position = from + Vector3.up * ((0.03f + (v.Rise - 0.03f) * t) * s);
			v.T.localScale = new Vector3(s, s, s) * v.Scale;
		}
		Vector3 look = v.T.position - VRRig.I.Head.position;
		if (look.sqrMagnitude > 1e-6f)
		{
			v.T.rotation = Quaternion.LookRotation(look, Vector3.up);
		}
		if (v.Now.Tex == null && v.Loader != null && !v.Loader.WasCollected && v.Loader.IsReady)
		{
			RawImage r = v.Loader._rawImage;
			if (r != null && r.texture != null)
			{
				v.Now.Tex = r.texture;
				v.Now.Uv = r.uvRect;
				v.IconMat.mainTexture = r.texture;
				v.IconMat.mainTextureOffset = r.uvRect.position;
				v.IconMat.mainTextureScale = r.uvRect.size;
				v.Icon.gameObject.SetActive(true);
			}
		}
		float a = v.Back.Tick(v.Text);
		v.IconMat.color = new Color(1f, 1f, 1f, a);
	}

	private static void EndNote(NoteView v)
	{
		v.Now = null;
		v.Back?.Destroy();
		v.Back = null;
		if (v.T != null && !v.T.WasCollected)
		{
			v.T.gameObject.SetActive(false);
		}
	}

	// The game's pop-ups on the flat screen: drawn at no size while the notes are on (they still run, with their
	// sounds), their own sizes back when off.
	private static void HideFlat(bool hide)
	{
		if (hud == null || hud.WasCollected)
		{
			flatHidden.Clear();
			return;
		}
		Component[] parts = { hud._hudNotifications, hud._hudItemNotif, hud._currencyNotification, hud._collectionReminder };
		foreach (Component c in parts)
		{
			if (c == null)
			{
				continue;
			}
			Transform t = c.transform;
			if (hide)
			{
				if (!flatHidden.ContainsKey(t.Pointer))
				{
					flatHidden[t.Pointer] = t.localScale;
					Plugin.L.LogInfo("Watch: the HUD's " + c.GetIl2CppType().Name + " hidden from the flat screen (its notes come from the watch)");
				}
				t.localScale = Vector3.zero;
			}
			else if (flatHidden.TryGetValue(t.Pointer, out Vector3 was))
			{
				t.localScale = was;
				flatHidden.Remove(t.Pointer);
			}
		}
	}

	// The HUD's parts the watch shows itself (the energy bar on its display, the currencies on its wallet page): not
	// drawn on the flat screen while the watch is on, whatever [UI] FlatHudInPlay says. The currency list at no size
	// (the wallet reads the amounts from the player's data). The energy bar keeps its size and is only not drawn (its
	// images' CanvasRenderer.cull): the display reads the bar's images in the bar's own space, and watch33's thousandth
	// of its size threw that off (watch34's log: its icon read at (25.5, 110.5) in the bar, (25.5, -21.4) before), so
	// the bar went off the display.
	private static readonly Dictionary<IntPtr, Vector3> watchHidden = new Dictionary<IntPtr, Vector3>();

	private static void HideOnWatch(bool hide)
	{
		if (hud == null || hud.WasCollected)
		{
			watchHidden.Clear();
			return;
		}
		Component bar = hud._manaBar;
		Component money = hud._currencyItems;
		Cull(bar, hide);
		Hide(money, hide, 0f, "currency list");
	}

	private static bool barCulled;

	private static void Cull(Component bar, bool hide)
	{
		if (bar == null || (!hide && !barCulled))
		{
			return;
		}
		foreach (CanvasRenderer r in bar.GetComponentsInChildren<CanvasRenderer>(true))
		{
			if (r != null && r.cull != hide)
			{
				r.cull = hide;
			}
		}
		if (hide && !barCulled)
		{
			Plugin.L.LogInfo("Watch: the HUD's energy bar (" + Util.Path(bar.transform) + ") not drawn on the flat screen (the watch shows it)");
		}
		barCulled = hide;
	}

	private static void Hide(Component c, bool hide, float size, string what)
	{
		if (c == null)
		{
			return;
		}
		Transform t = c.transform;
		if (hide)
		{
			if (!watchHidden.ContainsKey(t.Pointer))
			{
				watchHidden[t.Pointer] = t.localScale;
				Plugin.L.LogInfo("Watch: the HUD's " + what + " (" + Util.Path(t) + ") hidden from the flat screen (the watch shows it)");
			}
			t.localScale = new Vector3(size, size, size);
		}
		else if (watchHidden.TryGetValue(t.Pointer, out Vector3 was))
		{
			t.localScale = was;
			watchHidden.Remove(t.Pointer);
		}
	}

	// the badge at the display's top corner (on the display, after it): the game's notification orange in a lavender
	// ring, with the count when more than one
	private static void Badge(int count)
	{
		if (count <= 0 || spot == null || spot.WasCollected)
		{
			if (badge != null && !badge.WasCollected && badge.gameObject.activeSelf)
			{
				badge.gameObject.SetActive(false);
			}
			return;
		}
		if (badge == null || badge.WasCollected)
		{
			GameObject g = new GameObject("VR_WatchBadge");
			g.layer = UiPass.Layer;
			badge = g.transform;
			Dot(badge, "Ring", 1f, UiLook.Frame, 3060);
			Dot(badge, "Dot", 0.78f, UiLook.Notify, 3061);
			badgeText = UiLook.Text(badge, "", 0.6f, new Vector2(1f, 1f), new Vector3(0f, 0f, -0.01f));
			badgeText.fontStyle = FontStyles.Bold;
			badgeText.color = Color.white;
			badgeText.fontMaterial.renderQueue = 3062;
		}
		if (badge.parent == null || badge.parent.Pointer != spot.Pointer)
		{
			badge.SetParent(spot, false);
		}
		badge.gameObject.SetActive(true);
		float d = DotUnit * 0.9f;
		badge.localPosition = DotPlace(true);
		badge.localRotation = Quaternion.identity;
		badge.localScale = new Vector3(d, d, d);
		badgeText.text = count > 1 ? (count > 9 ? "9+" : count.ToString()) : "";
	}

	private static void Dot(Transform parent, string name, float size, Color c, int queue)
	{
		GameObject g = new GameObject(name);
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		// (Shapes.Circle is 1.28 units across)
		g.transform.localScale = new Vector3(size / 1.28f, size / 1.28f, 1f);
		SpriteRenderer r = g.AddComponent<SpriteRenderer>();
		r.sprite = Shapes.Circle;
		Material m = UiLook.OnTopMaterial(queue, Color.white);
		if (m != null)
		{
			r.sharedMaterial = m;
		}
		r.color = c;
	}
}
