using System;
using System.Collections.Generic;
using Definitions.Items;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands: the ingredients this stove offers, lying in a wooden crate beside the pot (Backpack.Pot.cs
// has the rest).
//
// What lies in it is the flat menu's own list: every ingredient the game counts for this stove, wherever you keep it
// (backpack, home storage, pantry). One loose model of each kind. Gripped (the hand at it, or pointing at it), one of it
// comes into the hand, held as an item from the ground is; let go over the pot or thrown into it, it goes in; anywhere
// else it goes back. When none of a kind is left, its model is gone until one comes back out of the pot.
internal static partial class Backpack
{
	private const int CrateKinds = 15, CrateMost = 3;
	private const float CrateDeep = 0.09f, Board = 0.012f, CrateGap = 0.012f;

	private sealed class CrateItem
	{
		public int Id;
		public Item Item;
		public Transform T;
		// as it lies there: its size (real metres), which crate, where in it
		public Quaternion Lies;
		public Vector3 Size, At;
		public int Crate, Left;
	}

	// one in a hand, or on its way back
	private sealed class CrateHold
	{
		public CrateItem Of;
		public Hand H;
		public Transform T;
		public HoldPoint Hold;
		public Quaternion Turn;
		public Vector3 From;
		public Quaternion FromTurn;
		// BackAt: since when it flies back (under 0: held); Paused: let go while the VR settings were open
		public float At, BackAt = -1f;
		public bool Paused;
	}

	private static Transform crateRoot, crateBoards;
	private static readonly List<CrateItem> crate = new List<CrateItem>();
	private static readonly CrateHold[] crateHeld = new CrateHold[2];
	private static readonly List<CrateHold> crateBack = new List<CrateHold>();
	private static readonly CrateItem[] cratePointed = new CrateItem[2];
	private static readonly SpriteRenderer[] crateRings = new SpriteRenderer[2];
	private static List<int> crateWant;
	private static int crateNext, crateLeftOut;
	private static bool crateReady;
	private static float crateCountAt, crateItemSize, crateBuiltScale, crateBuiltUp;
	// where the game put you, and the way from there to the pot
	private static Vector3 crateFrom, crateWay;
	private static Material woodLight, woodDark;

	// ---- made, one model a frame

	private static void CrateTick()
	{
		if (Gone(crateRoot))
		{
			crateRoot = NewPart("VR_PotCrate", null);
			crateRoot.gameObject.layer = 0;
			crateWant = null;
			CrateForget();
			PlayerSpot();
		}
		float size = Mathf.Clamp(Plugin.PotCrateItem.Value, 0.04f, 0.3f);
		if (crateWant != null && Mathf.Abs(size - crateItemSize) > 0.001f && crateHeld[0] == null && crateHeld[1] == null && crateBack.Count == 0)
		{
			crateWant = null;
			CrateForget();
		}
		if (crateWant == null)
		{
			// (the menu's list isn't there yet the first frames)
			Allowed(0);
			if (potOffer.Count == 0)
			{
				return;
			}
			crateWant = new List<int>();
			foreach (int id in potOffer)
			{
				if (CrateLeft(id) > 0 || potIn.Contains(id))
				{
					crateWant.Add(id);
				}
			}
			crateLeftOut = Mathf.Max(0, crateWant.Count - CrateKinds * CrateMost);
			if (crateLeftOut > 0)
			{
				crateWant.RemoveRange(CrateKinds * CrateMost, crateLeftOut);
			}
			crateNext = 0;
			crateItemSize = size;
			crateReady = false;
		}
		if (!crateReady)
		{
			if (crateNext < crateWant.Count)
			{
				int id = crateWant[crateNext];
				GameObject prefab = PotPrefab(PrefabOf(id), out bool ready);
				if (!ready)
				{
					return;
				}
				crateNext++;
				CrateModel(id, prefab, size);
				return;
			}
			CrateLay();
			crateReady = true;
			crateCountAt = 0f;
			Plugin.L.LogInfo("Cooking: the crate: " + crate.Count + " kinds of " + potOffer.Count + " this stove takes" + (crateLeftOut > 0 ? ", " + crateLeftOut + " more only in the flat menu" : "") + ": " + string.Join(", ", crate.ConvertAll(c => NameOf(c.Id) + " x" + CrateLeft(c.Id))));
		}
		if (Mathf.Abs(crateBuiltScale - CrateScale) > 0.001f || Mathf.Abs(crateBuiltUp - Plugin.PotCrateUp.Value) > 0.001f)
		{
			CrateLay();
		}
		if (crateAgainAt > 0f && Time.unscaledTime >= crateAgainAt)
		{
			crateAgainAt = -1f;
			CrateCount();
		}
		if (Time.unscaledTime >= crateCountAt)
		{
			crateCountAt = float.MaxValue;
			foreach (CrateItem c in crate)
			{
				c.Left = CrateLeft(c.Id);
				Shown(c.T, c.Left > 0);
			}
		}
		CrateHands();
	}

	private static float CrateScale => Mathf.Clamp(Plugin.PotCrateSize.Value, 0.7f, 2.5f);

	// counted again; after a change in the pot also a second later, when the game has taken what was cooked
	private static float crateAgainAt = -1f;

	private static void CrateCount(bool again = false)
	{
		crateCountAt = 0f;
		if (again)
		{
			crateAgainAt = Time.unscaledTime + 1f;
		}
	}

	// how many of it can still go in: the game's count for this stove, without what is in the pot, on its way or in a hand
	private static int CrateLeft(int id)
	{
		int n = potStall.GetItemAmount(Item.New(id), pot._mcIngredientsContent.IngredientState);
		foreach (int x in potIn)
		{
			n -= x == id ? 1 : 0;
		}
		foreach (PotDrop d in potDrops)
		{
			n -= d.Id == id ? 1 : 0;
		}
		foreach (CrateHold c in crateHeld)
		{
			n -= c != null && c.Of.Id == id ? 1 : 0;
		}
		foreach (CrateHold c in crateBack)
		{
			n -= c.Of.Id == id ? 1 : 0;
		}
		foreach (Held hd in held)
		{
			n -= hd != null && hd.Id == id ? hd.Amount : 0;
		}
		return n;
	}

	private static void PlayerSpot()
	{
		Transform me = Game.LocalPlayer != null && !Game.LocalPlayer.WasCollected ? Game.LocalPlayer.transform : null;
		Vector3 head = VRRig.I.Head.position;
		crateFrom = me != null ? me.position : new Vector3(head.x, potStall.transform.position.y, head.z);
		Vector3 way = Vector3.ProjectOnPlane(PotCentre - crateFrom, Vector3.up);
		crateWay = way.sqrMagnitude > 1e-4f ? way.normalized : Vector3.ProjectOnPlane(VRRig.I.Head.forward, Vector3.up).normalized;
	}

	private static void CrateModel(int id, GameObject prefab, float size)
	{
		Transform t = NewPart("Item " + id, crateRoot);
		Transform m = prefab != null ? ItemModel(prefab, t, size, "in the crate: " + id) : null;
		if (m == null)
		{
			Destroy(t);
			Plugin.L.LogInfo("Cooking: " + NameOf(id) + " has no model: not in the crate");
			return;
		}
		InWorld(t, m);
		t.gameObject.SetActive(false);
		Vector3 b = modelBox.size * (size / Mathf.Max(1e-4f, Mathf.Max(modelBox.size.x, Mathf.Max(modelBox.size.y, modelBox.size.z))));
		// laid down: something tall on its side, and turned a little, always the same way for the same item
		bool tall = b.y > 1.25f * Mathf.Max(b.x, b.z);
		float yaw = (id * 7919L % 71) - 35f + (id % 2) * 180f;
		if (tall)
		{
			b = new Vector3(b.x, b.z, b.y);
		}
		float c = Mathf.Abs(Mathf.Cos(yaw * Mathf.Deg2Rad)), s = Mathf.Abs(Mathf.Sin(yaw * Mathf.Deg2Rad));
		crate.Add(new CrateItem
		{
			Id = id, Item = Item.New(id), T = t,
			Lies = Quaternion.Euler(0f, yaw, 0f) * (tall ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity),
			Size = new Vector3(b.x * c + b.z * s, b.y, b.x * s + b.z * c),
		});
	}

	// drawn with the world, not with the UI over it (as the spoon)
	private static void InWorld(Transform t, Transform model)
	{
		Transform fill = model != null ? model.Find("AlphaFill") : null;
		if (fill != null)
		{
			Object.DestroyImmediate(fill.gameObject);
		}
		SetLayer(t, 0);
	}

	// the items in rows on the crates' floors, and the crates round them
	private static void CrateLay()
	{
		crateBuiltScale = CrateScale;
		crateBuiltUp = Plugin.PotCrateUp.Value;
		float s = VRRig.S;
		// from the rim down to the floor you stand on
		float tall = Mathf.Max(CrateDeep + 0.1f, (PotCentre.y - crateFrom.y) / s + crateBuiltUp);
		Destroy(crateBoards);
		crateBoards = NewPart("Boards", crateRoot);
		crateBoards.gameObject.layer = 0;
		int out1 = Plugin.PotCrateSide.Value >= 0f ? -1 : 1;
		float x = 0f, before = 0f;
		for (int k = 0; k * CrateKinds < crate.Count; k++)
		{
			List<CrateItem> mine = crate.GetRange(k * CrateKinds, Mathf.Min(CrateKinds, crate.Count - k * CrateKinds));
			float area = 0f, wide = 0.26f;
			foreach (CrateItem c in mine)
			{
				area += (c.Size.x + CrateGap) * (c.Size.z + CrateGap);
				wide = Mathf.Max(wide, c.Size.x + 2f * CrateGap);
			}
			wide = Mathf.Max(wide, Mathf.Min(0.5f, Mathf.Sqrt(area * 1.5f)));
			var rows = new List<(int From, int N, float Wide, float Deep)>();
			int at = 0;
			float deep = CrateGap;
			while (at < mine.Count)
			{
				int n = 0;
				float w = 0f, d = 0f;
				while (at + n < mine.Count && (n == 0 || w + mine[at + n].Size.x + (n + 2) * CrateGap <= wide))
				{
					w += mine[at + n].Size.x;
					d = Mathf.Max(d, mine[at + n].Size.z);
					n++;
				}
				rows.Add((at, n, w, d));
				deep += d + CrateGap;
				at += n;
			}
			float full = Mathf.Max(deep, 0.18f), z = -deep * 0.5f + CrateGap;
			x += k == 0 ? 0f : out1 * ((before + wide) * 0.5f * crateBuiltScale + 0.05f);
			before = wide;
			foreach (var r in rows)
			{
				float space = (wide - r.Wide) / (r.N + 1), left = -wide * 0.5f + space;
				for (int i = r.From; i < r.From + r.N; i++)
				{
					CrateItem c = mine[i];
					c.Crate = k;
					c.At = new Vector3(x + (left + c.Size.x * 0.5f) * crateBuiltScale, -CrateDeep + c.Size.y * 0.5f, (z + r.Deep * 0.5f) * crateBuiltScale);
					c.T.localPosition = c.At;
					c.T.localRotation = c.Lies;
					left += c.Size.x + space;
				}
				z += r.Deep + CrateGap;
			}
			CrateBuild(new Vector3(x, 0f, 0f), wide * crateBuiltScale, full * crateBuiltScale, tall);
		}
	}

	// ---- the crate: a floor, slatted sides, and four posts down to the ground with a shelf low between them

	private static void CrateBuild(Vector3 rim, float w, float d, float tall)
	{
		if (Gone(woodLight) || Gone(woodDark))
		{
			// (docs/DESIGN_LANGUAGE.md has no wood: the browns of the plain spoon)
			woodLight = Util.Keep(Tablet.PlainLit(new Color(0.62f, 0.43f, 0.26f), "VR_CrateWood"));
			woodDark = Util.Keep(Tablet.PlainLit(new Color(0.45f, 0.29f, 0.16f), "VR_CratePosts"));
		}
		var light = new Boards();
		var dark = new Boards();
		float x = w * 0.5f + Board, z = d * 0.5f + Board, post = 0.026f;
		light.Add(new Vector3(0f, -CrateDeep - Board * 0.5f, 0f), new Vector3(2f * x, Board, 2f * z));
		const int slats = 3;
		float step = CrateDeep / slats, high = step * 0.72f;
		for (int i = 0; i < slats; i++)
		{
			float y = -CrateDeep + step * (i + 0.5f);
			foreach (int side in new[] { -1, 1 })
			{
				light.Add(new Vector3(0f, y, side * (z - Board * 0.5f)), new Vector3(2f * x, high, Board));
				light.Add(new Vector3(side * (x - Board * 0.5f), y, 0f), new Vector3(Board, high, 2f * z));
			}
		}
		foreach (int sx in new[] { -1, 1 })
		{
			foreach (int sz in new[] { -1, 1 })
			{
				dark.Add(new Vector3(sx * (x + post * 0.4f), -tall * 0.5f + 0.004f, sz * (z + post * 0.4f)), new Vector3(post, tall + 0.008f, post));
			}
		}
		if (tall > 0.45f)
		{
			light.Add(new Vector3(0f, -tall + 0.14f, 0f), new Vector3(2f * x, Board, 2f * z));
		}
		light.Make("Slats", crateBoards, rim, woodLight);
		dark.Make("Posts", crateBoards, rim, woodDark);
	}

	private sealed class Boards
	{
		private readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
		private readonly List<Vector2> uv = new List<Vector2>();
		private readonly List<int> t = new List<int>();

		public void Add(Vector3 c, Vector3 size)
		{
			for (int axis = 0; axis < 3; axis++)
			{
				foreach (int side in new[] { -1, 1 })
				{
					Vector3 o = Vector3.zero, a = Vector3.zero, b = Vector3.zero;
					o[axis] = side * 0.5f;
					a[(axis + 1) % 3] = 0.5f;
					b[(axis + 2) % 3] = 0.5f * side;
					int i = v.Count;
					// (seen from outside clockwise: a x b points outwards)
					foreach (Vector3 p in new[] { o - a - b, o - a + b, o + a + b, o + a - b })
					{
						v.Add(c + Vector3.Scale(p, size));
						n.Add(o * 2f);
						uv.Add(new Vector2(Vector3.Dot(p, a) * 2f + 0.5f, Vector3.Dot(p, b) * 2f + 0.5f));
					}
					t.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
				}
			}
		}

		public void Make(string name, Transform parent, Vector3 at, Material mat)
		{
			GameObject g = new GameObject(name);
			g.layer = 0;
			g.transform.SetParent(parent, false);
			g.transform.localPosition = at;
			Mesh m = new Mesh { name = "VR_" + name };
			m.vertices = v.ToArray();
			m.normals = n.ToArray();
			m.uv = uv.ToArray();
			// (the plain shader draws a mesh without colours invisible)
			var white = new Color[v.Count];
			Array.Fill(white, Color.white);
			m.colors = white;
			m.triangles = t.ToArray();
			m.RecalculateTangents();
			m.RecalculateBounds();
			g.AddComponent<MeshFilter>().sharedMesh = m;
			g.AddComponent<MeshRenderer>().sharedMaterial = mat;
		}
	}

	// ---- the hands

	// what of it that hand is at (near), or points at: the bag and everything at the pot come first
	private static CrateItem CrateAt(Hand h)
	{
		if (!crateReady || Gone(crateRoot) || !crateRoot.gameObject.activeSelf)
		{
			return null;
		}
		float s = VRRig.S, best = Mathf.Max(0.03f, Plugin.PickupNearReach.Value) * s;
		Vector3 p = HandT(h).position;
		CrateItem at = null;
		foreach (CrateItem c in crate)
		{
			if (c.Left <= 0 || Gone(c.T))
			{
				continue;
			}
			float d = (c.T.position - p).magnitude - crateItemSize * 0.35f * s;
			if (d < best)
			{
				best = d;
				at = c;
			}
		}
		if (at != null)
		{
			return at;
		}
		if (UsesHand(h) || state != State.Away && NearBag(h) || Gestures.OverShoulder(h, 0f))
		{
			return null;
		}
		Transform aim = h == Hand.Main ? VRRig.I.MainAim : VRRig.I.OffAim;
		float range = Mathf.Min(1.5f, Plugin.PickupFarRange.Value) * s, beside = Plugin.PickupCone.Value;
		foreach (CrateItem c in crate)
		{
			if (c.Left <= 0 || Gone(c.T))
			{
				continue;
			}
			Vector3 to = c.T.position - aim.position;
			float angle = Vector3.Angle(aim.forward, to);
			if (to.magnitude < range && angle < beside)
			{
				beside = angle;
				at = c;
			}
		}
		return at;
	}

	private static void CrateHands()
	{
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			int i = (int)h;
			if (state == State.Away)
			{
				// (with the bag out its own tick does)
				Trail(h, Time.unscaledTime);
			}
			CrateHold g = crateHeld[i];
			if (g != null)
			{
				cratePointed[i] = null;
				if (!Controls.Held(h, Btn.Grip))
				{
					CrateLetGo(h, g);
				}
				continue;
			}
			CrateItem was = cratePointed[i], now = PotAt(h, out _) == 4 ? CrateAt(h) : null;
			cratePointed[i] = now;
			if (now != null && now != was)
			{
				Controls.Haptic(h, 0.25f, 0.02f);
			}
		}
	}

	// one of it into the hand, from where from is
	private static void CrateTake(Hand h, CrateItem c, Transform from, string where)
	{
		GameObject prefab = PotPrefab(PrefabOf(c.Id), out _);
		Transform t = NewPart("VR_PotIngredient", null);
		Transform m = prefab != null ? ItemModel(prefab, t, crateItemSize, "from the crate: " + c.Id) : null;
		if (m == null)
		{
			Destroy(t);
			PotNo(h, "Can't be taken");
			return;
		}
		InWorld(t, m);
		t.localScale = Vector3.one * VRRig.S;
		t.SetPositionAndRotation(from.position, from.rotation);
		var g = new CrateHold { Of = c, H = h, T = t, At = Time.unscaledTime, From = from.position };
		g.Turn = Quaternion.Inverse(HandT(h).rotation) * from.rotation;
		g.Hold = FindHold(t, m, Quaternion.Inverse(from.rotation) * PalmOut(h, out _));
		crateHeld[(int)h] = g;
		cratePointed[(int)h] = null;
		CrateCount();
		Controls.Haptic(h, 0.3f, 0.03f);
		Plugin.L.LogInfo("Cooking: took " + NameOf(c.Id) + " from the " + where + " with the " + (h == Hand.Main ? "main" : "off") + " hand, " + (c.Left - 1) + " left; held " + g.Hold.How);
	}

	private static void CrateLetGo(Hand h, CrateHold g)
	{
		crateHeld[(int)h] = null;
		CrateCount();
		Vector3 v = HandVelocity(h);
		string how = "back to the crate";
		if (!g.Paused && !Gone(g.T) && PotCatches(g.T.position, v, out float time))
		{
			bool room = potIn.Count + potDrops.Count < PotMost;
			// (the last one may have gone in from the bag meanwhile)
			if (room && CrateLeft(g.Of.Id) > 0)
			{
				// (its own object flies on into the pot)
				potDrops.Add(new PotDrop { T = g.T, From = g.T.position, Velocity = v * VRRig.S, At = Time.unscaledTime, Time = time, Id = g.Of.Id, Slot = -1, Item = g.Of.Item, H = h });
				Plugin.L.LogInfo("Cooking: let go of " + NameOf(g.Of.Id) + " at " + v.magnitude.ToString("F2") + " m/s: into the pot");
				return;
			}
			string why = room ? "None of it left for this stove" : Localized("cooking.cooking_ingredient_number_exeeded_title");
			PotNo(h, why);
			how = "refused (" + why + "), back to the crate";
		}
		Plugin.L.LogInfo("Cooking: let go of " + NameOf(g.Of.Id) + " at " + v.magnitude.ToString("F2") + " m/s: " + how);
		if (Gone(g.T))
		{
			return;
		}
		g.From = g.T.position;
		g.FromTurn = g.T.rotation;
		g.BackAt = Time.unscaledTime;
		crateBack.Add(g);
	}

	// WishCard (Backpack.Grab.cs): the card of what a hand means in the crate: its name and how many are left
	private static bool CrateCard()
	{
		CrateItem c = PotActive ? cratePointed[0] ?? cratePointed[1] : null;
		if (c == null || Gone(c.T))
		{
			return false;
		}
		string key = "crate " + c.Id + " x" + c.Left;
		if (cardWish == null || cardWish.Key != key)
		{
			ItemText t = TextsFor(c.Id);
			cardWish = new CardWish { Key = key, Text = new ItemText { Name = t.Name, Description = t.Description, Energy = t.Energy, Stars = t.Stars, Icon = t.Icon, Cost = c.Left + " left" } };
		}
		cardWish.At = c.T.position + Vector3.up * (c.Size.y * 0.5f * VRRig.S);
		return true;
	}

	// ---- just before drawing

	private static void CratePlace()
	{
		if (Gone(crateRoot))
		{
			return;
		}
		float s = VRRig.S;
		// beside the way from you to the pot; its rim at the soup's height
		Vector3 right = Vector3.Cross(Vector3.up, crateWay);
		Vector3 at = crateFrom + crateWay * (Plugin.PotCrateForward.Value * s) - right * (Plugin.PotCrateSide.Value * s);
		at.y = PotCentre.y + Plugin.PotCrateUp.Value * s;
		crateRoot.SetPositionAndRotation(at, Quaternion.LookRotation(crateWay, Vector3.up));
		crateRoot.localScale = Vector3.one * s;
		foreach (CrateHold g in crateHeld)
		{
			if (g == null || Gone(g.T))
			{
				continue;
			}
			Quaternion turn = HandT(g.H).rotation * g.Turn;
			float t = Mathf.Clamp01((Time.unscaledTime - g.At) / Mathf.Max(0.05f, Plugin.PickupPullTime.Value));
			g.T.SetPositionAndRotation(Vector3.Lerp(g.From, FistSpot(g.H) - turn * g.Hold.At * s, t * t * (3f - 2f * t)), turn);
		}
		for (int i = crateBack.Count - 1; i >= 0; i--)
		{
			CrateHold g = crateBack[i];
			float t = Mathf.Clamp01((Time.unscaledTime - g.BackAt) / Mathf.Max(0.05f, Plugin.PickupFlyBack.Value));
			if (t >= 1f || Gone(g.T) || Gone(g.Of.T))
			{
				Destroy(g.T);
				crateBack.RemoveAt(i);
				CrateCount();
				if (!Gone(g.Of.T))
				{
					// (no gap until the next count)
					Shown(g.Of.T, true);
				}
				continue;
			}
			float e = t * t * (3f - 2f * t);
			g.T.SetPositionAndRotation(Vector3.Lerp(g.From, crateRoot.TransformPoint(g.Of.At), e) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 0.08f * s), Quaternion.Slerp(g.FromTurn, crateRoot.rotation * g.Of.Lies, e));
		}
		CrateRings(PotActive && !SettingsMenu.Open);
	}

	private static void CrateRings(bool on)
	{
		float strength = Mathf.Clamp01(Plugin.PickupRing.Value);
		for (int i = 0; i < 2; i++)
		{
			CrateItem c = on && strength > 0f ? cratePointed[i] : null;
			bool show = c != null && !Gone(c.T) && c.T.gameObject.activeInHierarchy && !(i == 1 && cratePointed[0] == c);
			SpriteRenderer r = crateRings[i];
			if (!show)
			{
				if (!Gone(r) && r.gameObject.activeSelf)
				{
					r.gameObject.SetActive(false);
				}
				continue;
			}
			if (Gone(r))
			{
				crateRings[i] = r = ThinRing("VR_CrateRing");
			}
			r.color = UiLook.Faded(UiLook.Frame, strength);
			r.gameObject.SetActive(true);
			Vector3 at = c.T.position, look = at - VRRig.I.Head.position;
			r.transform.SetPositionAndRotation(at, Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : Vector3.forward, Vector3.up));
			r.transform.localScale = Vector3.one * (crateItemSize * 1.15f * VRRig.S / RingUnits);
		}
	}

	// ---- away

	// what is in a hand or flying: gone at once (a pop-up of the game, the end)
	private static void CrateDrop()
	{
		for (int i = 0; i < 2; i++)
		{
			Destroy(crateHeld[i]?.T);
			crateHeld[i] = null;
			cratePointed[i] = null;
		}
		foreach (CrateHold g in crateBack)
		{
			Destroy(g.T);
		}
		crateBack.Clear();
		CrateCount();
		CrateRings(false);
	}

	private static void CrateForget()
	{
		CrateDrop();
		foreach (CrateItem c in crate)
		{
			Destroy(c.T);
		}
		crate.Clear();
		crateReady = false;
	}

	private static void CrateClear()
	{
		CrateForget();
		Destroy(crateRoot);
		crateRoot = crateBoards = null;
		crateWant = null;
	}
}
