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
// All are postfixes on methods taking classes and plain numbers (no structs). Each one buzzes the watch's wrist
// (the off hand) as it comes; the game still plays its own sound, as it still runs its own pop-ups, only drawn at no
// size on the flat screen (their HUD parts scaled to zero while this is on, given back when it is off). The notes
// wait in a queue: while the wrist is raised (the watch bright) they rise from the watch one after another, oldest
// first, in the shared notice look (Notice.cs: [UI] NoticeLook) with the game's icon and text; while it is down the
// watch shows the game's new-notification badge (orange dot in a lavender ring, icon_notification's colours) with how
// many wait.
internal static partial class Watch
{
	private sealed class Note
	{
		public string Title, Sub, IconAddress;
		public Texture Tex;
		public Rect Uv = new Rect(0f, 0f, 1f, 1f);
	}

	private static readonly Queue<Note> notes = new Queue<Note>();
	private static Transform noteT, noteIcon;
	private static TextMeshPro noteText;
	private static Notice noteBack;
	private static Material noteIconMat;
	private static Gameloft.UI.AsyncRawImage noteLoader;
	private static Note noteNow;
	private static float noteAt;
	private static int notesLogged;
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
		if (!NotesOn)
		{
			notes.Clear();
			EndNote();
			Badge(0);
			return;
		}
		if (noteNow != null && (noteBack == null || noteBack.Done))
		{
			EndNote();
		}
		if (noteNow == null && notes.Count > 0 && Gestures.WristLook && bright > 0.9f)
		{
			StartNote(notes.Dequeue());
		}
		if (noteNow != null)
		{
			NoteTick();
		}
		Badge(noteNow == null ? notes.Count : 0);
	}

	private static void StartNote(Note n)
	{
		noteNow = n;
		noteAt = Time.unscaledTime;
		if (noteT == null || noteT.WasCollected)
		{
			GameObject g = new GameObject("VR_WatchNote");
			g.layer = UiPass.Layer;
			KeepOnReset.Keep(g);
			noteT = g.transform;
			noteText = UiLook.Text(noteT, "", 0.16f, new Vector2(0.3f, 0.06f), Vector3.zero);
			noteText.alignment = TextAlignmentOptions.Left;
			UiLook.OnTop(noteText, 4601);
			GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
			Object.Destroy(q.GetComponent<Collider>());
			q.name = "Icon";
			q.layer = UiPass.Layer;
			noteIcon = q.transform;
			noteIcon.SetParent(noteT, false);
			noteIconMat = UiLook.OnTopMaterial(4601, Color.white);
			q.GetComponent<MeshRenderer>().sharedMaterial = noteIconMat;
		}
		noteT.gameObject.SetActive(true);
		string text = "<b>" + (n.Title ?? "") + "</b>" + (string.IsNullOrEmpty(n.Sub) ? "" : "\n<size=80%>" + n.Sub + "</size>");
		noteText.text = text;
		noteText.rectTransform.sizeDelta = new Vector2(0.3f, 0.06f);
		Vector2 pref = noteText.GetPreferredValues(text, 0.3f, 0f);
		noteText.rectTransform.sizeDelta = new Vector2(Mathf.Min(0.3f, pref.x), pref.y);
		// the icon left of the text, as tall as two lines
		float icon = Mathf.Max(0.03f, Mathf.Min(0.05f, pref.y));
		noteText.transform.localPosition = new Vector3(icon * 0.6f, 0f, 0f);
		noteIcon.localPosition = new Vector3(-noteText.rectTransform.sizeDelta.x * 0.5f, 0f, 0f);
		noteIcon.localScale = new Vector3(icon, icon, 1f);
		noteIconMat.mainTexture = n.Tex;
		noteIconMat.mainTextureOffset = n.Uv.position;
		noteIconMat.mainTextureScale = n.Uv.size;
		noteIcon.gameObject.SetActive(n.Tex != null);
		if (n.Tex == null && !string.IsNullOrEmpty(n.IconAddress))
		{
			LoadNoteIcon(n.IconAddress);
		}
		noteBack = Notice.Behind(noteBack, noteT, 4599, noteText, false);
	}

	private static void LoadNoteIcon(string address)
	{
		try
		{
			if (noteLoader == null || noteLoader.WasCollected)
			{
				GameObject g = new GameObject("VR_WatchNoteIconLoader");
				Object.DontDestroyOnLoad(g);
				RawImage raw = g.AddComponent<RawImage>();
				noteLoader = g.AddComponent<Gameloft.UI.AsyncRawImage>();
				noteLoader._rawImage = raw;
				noteLoader._canSetWhileInactive = true;
			}
			noteLoader._rawImage.texture = null;
			noteLoader.SetIcon(address);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Watch: a note's icon " + address + ": " + ex.Message);
		}
	}

	// rising from the display over half a second to 6 cm over it, facing you, fading as its look fades
	private static void NoteTick()
	{
		float s = VRRig.S;
		float t = Mathf.Clamp01((Time.unscaledTime - noteAt) / 0.5f);
		t = 1f - (1f - t) * (1f - t);
		Vector3 from = spot != null && !spot.WasCollected ? spot.position : CardBase;
		noteT.position = from + Vector3.up * ((0.03f + 0.03f * t) * s);
		noteT.localScale = new Vector3(s, s, s) * 0.6f;
		Vector3 look = noteT.position - VRRig.I.Head.position;
		if (look.sqrMagnitude > 1e-6f)
		{
			noteT.rotation = Quaternion.LookRotation(look, Vector3.up);
		}
		if (noteNow.Tex == null && noteLoader != null && !noteLoader.WasCollected && noteLoader.IsReady)
		{
			RawImage r = noteLoader._rawImage;
			if (r != null && r.texture != null)
			{
				noteNow.Tex = r.texture;
				noteNow.Uv = r.uvRect;
				noteIconMat.mainTexture = r.texture;
				noteIconMat.mainTextureOffset = r.uvRect.position;
				noteIconMat.mainTextureScale = r.uvRect.size;
				noteIcon.gameObject.SetActive(true);
			}
		}
		float a = noteBack.Tick(noteText);
		noteIconMat.color = new Color(1f, 1f, 1f, a);
	}

	private static void EndNote()
	{
		noteNow = null;
		noteBack?.Destroy();
		noteBack = null;
		if (noteT != null && !noteT.WasCollected)
		{
			noteT.gameObject.SetActive(false);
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
		Component[] parts = { hud._hudNotifications, hud._hudItemNotif, hud._currencyNotification };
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
		float d = faceHalfW * 0.9f;
		badge.localPosition = new Vector3(faceHalfW * 0.55f, faceHalfH - faceHalfW * 0.6f, -0.0005f);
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
