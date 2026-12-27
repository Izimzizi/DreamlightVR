using System;
using System.Collections.Generic;
using System.Linq;
using Definitions.Items;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// Cooking with your hands: the ingredients this stove offers, loose in a wooden crate beside the pot (Backpack.Pot.cs
// has the rest, Backpack.Pot.Roll.cs how they roll).
//
// What lies in it is the flat menu's own list: every ingredient the game counts for this stove, wherever you keep it
// (backpack, home storage, pantry). Up to three of each kind lie there ([UI] PotCrateEach), as many as you have. Gripped
// (the hand at it, or pointing at it) one comes into the hand, held as an item from the ground is; let go over the pot
// or thrown into it, it goes in; over the crate it falls back in; anywhere else it flies back.
//
// The crate is one of the game's own (the wooden box of an item, 31500497), or built in code; it floats on a cloud (Backpack.Pot.Clouds.cs).
internal static partial class Backpack
{
	private const int CrateBodies = 45;
	private const float Board = 0.012f, CrateGap = 0.012f;

	// a kind of ingredient
	private sealed class CrateItem
	{
		// Show: how many of it lie there at most
		public int Id, Left, Show;
		public Item Item;
		// as it lies when put down: turned so, this large (real metres); its box before that; its place in the crate
		public Quaternion Lies;
		public Vector3 Size, Box, Home;
		// its shape for rolling (null: its box)
		public Mesh Hull;
	}

	// one lying there
	private sealed class CrateBody
	{
		public CrateItem Of;
		public Transform T;
		public Rigidbody Rb;
	}

	private sealed class CrateBox
	{
		public Vector3 Rim;
		public float W, D, Deep, Wall, Under;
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
		// Small: off the spoon, as large as it floated; it grows in the crate
		public float At, BackAt = -1f, Grow = 1f, Small = 1f;
		// flicked off the spoon: how fast (real metres a second), how long, and whether it ends in the crate
		public Vector3 Fly;
		public float FlyTime;
		public bool FlyIn;
		// let go while the VR settings were open: not into the pot
		public bool Paused;
	}

	private enum CrateStep { Want, Kinds, Lay, Copies, Settle, Ready }

	private static Transform crateRoot, crateBoards, crateNote;
	private static readonly List<CrateItem> crate = new List<CrateItem>();
	private static readonly List<CrateBody> crateBodies = new List<CrateBody>();
	private static readonly List<CrateBox> crateBoxes = new List<CrateBox>();
	private static readonly List<Mesh> crateMeshes = new List<Mesh>();
	private static readonly CrateHold[] crateHeld = new CrateHold[2];
	private static readonly List<CrateHold> crateBack = new List<CrateHold>();
	private static readonly CrateBody[] cratePointed = new CrateBody[2];
	private static readonly SpriteRenderer[] crateRings = new SpriteRenderer[2];
	private static readonly List<int> crateWant = new List<int>();
	private static readonly List<CrateItem> crateMore = new List<CrateItem>();
	private static CrateStep crateStep;
	private static int crateNext, crateLeftOut, crateSettled;
	private static float crateLookAt, crateCountAt, crateItemSize, crateMadeAt;
	private static (float Size, int Each, bool Roll, string Look, float Wide, float Thick) crateAs;
	// the items made smaller so that one of each fits (1: not); how high the layers of them reach (from the rim)
	private static float crateShrink = 1f, crateLaid;
	// where the game put you, and the way from there to the pot
	private static Vector3 crateFrom, crateWay;
	private static Material woodLight, woodDark;

	private static bool CrateReady => crateStep == CrateStep.Ready;

	private static (float, int, bool, string, float, float) CrateAsked => (
		Mathf.Clamp(Plugin.PotCrateItem.Value, 0.04f, 0.3f), Mathf.Clamp(Mathf.RoundToInt(Plugin.PotCrateEach.Value), 1, 5),
		Plugin.PotCrateRoll.Value && !rollBroken, crateBuiltOnly ? "Built" : Plugin.PotCrateLook.Value, Mathf.Clamp(Plugin.PotCrateWide.Value, 0.3f, 0.8f), Mathf.Clamp(Plugin.PotCrateThick.Value, 0.01f, 0.08f));

	// what can fail in it, left out one by one: the rolling, then the game's box. False: nothing left to leave out
	private static bool crateBuiltOnly;

	private static bool CrateSimpler()
	{
		if (crateAs.Roll && !rollBroken)
		{
			rollBroken = true;
			Plugin.L.LogInfo("Crate: again, with the ingredients lying still");
		}
		else if (BoxOf(crateAs.Look) != null)
		{
			crateBuiltOnly = true;
			Plugin.L.LogInfo("Crate: again, with the built crate");
		}
		else
		{
			return false;
		}
		CrateForget();
		return true;
	}

	// ---- made, a little a frame

	private static void CrateTick()
	{
		if (!PotStands())
		{
			return;
		}
		if (Gone(crateRoot))
		{
			crateRoot = NewPart("VR_PotCrate", null);
			crateRoot.gameObject.layer = 0;
			CrateForget();
			PlayerSpot();
			crateMadeAt = Time.unscaledTime;
			crateLookAt = 0f;
		}
		if (crateStep != CrateStep.Want && !crateAs.Equals(CrateAsked) && crateHeld[0] == null && crateHeld[1] == null && scoopHold == null && crateBack.Count == 0)
		{
			CrateForget();
		}
		if (crateStep != CrateStep.Ready)
		{
			CrateMake();
			if (crateStep != CrateStep.Ready)
			{
				return;
			}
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
				CrateFill(c);
				if (!CrateReady)
				{
					// (the rolling failed there: all is made anew)
					return;
				}
			}
		}
		CrateForRecipe();
		CrateHands();
	}

	private static readonly HashSet<int> crateNoModel = new HashSet<int>();

	// what the open recipe still needs always lies there: one that was left out takes the place of a kind that isn't needed
	private static void CrateForRecipe()
	{
		if (markPlan == null || Cooking || crateBoxes.Count == 0)
		{
			return;
		}
		int id = markPlan.Add.Find(x => !crateNoModel.Contains(x) && !crate.Exists(c => c.Id == x));
		if (id == 0)
		{
			return;
		}
		GameObject prefab = PotPrefab(PrefabOf(id), out bool ready);
		if (!ready)
		{
			return;
		}
		CrateItem less = null;
		if (crate.Count >= CrateBodies)
		{
			less = crate.FindLast(c => !markPlan.Use.Contains(c.Id) && !potIn.Contains(c.Id) && !potDrops.Exists(d => d.Id == c.Id) && !Array.Exists(crateHeld, g => g?.Of == c) && !crateBack.Exists(g => g.Of == c));
			if (less == null)
			{
				return;
			}
			foreach (CrateBody b in crateBodies.FindAll(x => x.Of == less))
			{
				CrateGone(b);
				Destroy(b.T);
			}
			crate.Remove(less);
			if (!Gone(less.Hull))
			{
				Object.Destroy(less.Hull);
			}
		}
		CrateKind(id, prefab);
		CrateItem now = crate.Find(c => c.Id == id);
		if (now == null)
		{
			crateNoModel.Add(id);
			return;
		}
		now.Show = 1;
		now.Left = CrateLeft(id);
		now.Home = less != null ? less.Home : new Vector3(0f, -crateBoxes[0].Deep * 0.5f, 0f);
		CrateBody first = crateBodies.Find(b => b.Of == now);
		first.T.localPosition = crateAs.Roll ? new Vector3(now.Home.x, crateItemSize * 0.6f, now.Home.z) : now.Home;
		first.T.localRotation = now.Lies;
		Shown(first.T, true);
		if (crateAs.Roll)
		{
			RollBody(first, Vector3.zero);
		}
		CrateCount();
		Plugin.L.LogInfo("Crate: " + NameOf(id) + " laid in for the open recipe" + (less != null ? ", in the place of " + NameOf(less.Id) : ""));
	}

	private static void CrateMake()
	{
		switch (crateStep)
		{
			case CrateStep.Want:
				if (Time.unscaledTime < crateLookAt)
				{
					return;
				}
				crateAs = CrateAsked;
				crateItemSize = crateAs.Size;
				crateShrink = 1f;
				BoxPrefab(crateAs.Look, out _);
				// (the menu's list isn't there yet the first frames)
				Allowed(0);
				crateWant.Clear();
				foreach (int id in potOffer)
				{
					if (CrateLeft(id) > 0 || potIn.Contains(id))
					{
						crateWant.Add(id);
					}
				}
				if (crateWant.Count == 0)
				{
					if (crateBoxes.Count == 0 && Time.unscaledTime - crateMadeAt > 1f)
					{
						crateBoxes.Add(CrateOne());
						CrateBuild();
						CrateSays("Nothing to cook with here yet");
						Plugin.L.LogInfo("Crate: empty: the game's list for this stove has nothing you have");
					}
					if (crateBoxes.Count > 0)
					{
						// (something may still be bought or picked up)
						crateLookAt = Time.unscaledTime + 0.5f;
					}
					return;
				}
				crateLeftOut = Mathf.Max(0, crateWant.Count - CrateBodies);
				if (crateLeftOut > 0)
				{
					crateWant.RemoveRange(CrateBodies, crateLeftOut);
				}
				CrateSays(null);
				crateNext = 0;
				crateStep = CrateStep.Kinds;
				return;
			case CrateStep.Kinds:
				if (crateNext < crateWant.Count)
				{
					int id = crateWant[crateNext];
					GameObject prefab = PotPrefab(PrefabOf(id), out bool ready);
					if (ready)
					{
						crateNext++;
						CrateKind(id, prefab);
					}
					return;
				}
				crateStep = CrateStep.Lay;
				return;
			case CrateStep.Lay:
				BoxPrefab(crateAs.Look, out bool box);
				if (!box)
				{
					return;
				}
				CrateBox one = CrateOne();
				if (!CrateFits(one))
				{
					// (all again, smaller)
					CrateKindsAway();
					crateItemSize = crateAs.Size * crateShrink;
					crateNext = 0;
					crateStep = CrateStep.Kinds;
					return;
				}
				CrateLay(one);
				CrateBuild();
				crateNext = 0;
				crateStep = CrateStep.Copies;
				return;
			case CrateStep.Copies:
				if (crateNext < crateMore.Count)
				{
					CrateItem c = crateMore[crateNext++];
					// (over the others of its kind: they fall in)
					int under = crateBodies.FindAll(b => b.Of == c).Count;
					CrateNew(c, new Vector3(c.Home.x, crateLaid + crateItemSize * (0.55f + 1.05f * (under - 1)), c.Home.z), c.Lies);
					return;
				}
				crateSettled = 0;
				crateStep = CrateStep.Settle;
				if (crateAs.Roll)
				{
					// (failing, it starts again to lie still)
					RollStart();
				}
				return;
			case CrateStep.Settle:
				if (crateAs.Roll && (!RollSettle(ref crateSettled) || crateStep != CrateStep.Settle))
				{
					return;
				}
				foreach (CrateItem c in crate)
				{
					c.Left = CrateLeft(c.Id);
				}
				foreach (CrateBody b in crateBodies)
				{
					Shown(b.T, true);
				}
				CrateCount();
				crateStep = CrateStep.Ready;
				Plugin.L.LogInfo("Cooking: the crate: " + crate.Count + " kinds of " + potOffer.Count + " this stove takes, " + crateBodies.Count + " lying there" + (crateAs.Roll ? " and rolling" : ", still") + (crateLeftOut > 0 ? ", " + crateLeftOut + " kinds left out: from the backpack, or when a recipe that needs them is opened" : "") + ", " + (Time.unscaledTime - crateMadeAt).ToString("F1") + " s after the menu: " + string.Join(", ", crate.ConvertAll(c => NameOf(c.Id) + " x" + c.Left)));
				return;
		}
	}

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

	// as many of it lying there as there should be: one more falls in, one too many goes (one a frame)
	private static void CrateFill(CrateItem c)
	{
		int there = 0, away = 0;
		CrateBody last = null;
		foreach (CrateBody b in crateBodies)
		{
			if (b.Of == c)
			{
				there++;
				last = b;
			}
		}
		foreach (CrateHold g in crateHeld)
		{
			away += g != null && g.Of == c ? 1 : 0;
		}
		foreach (CrateHold g in crateBack)
		{
			away += g.Of == c ? 1 : 0;
		}
		int each = c.Show;
		if (there > Mathf.Max(0, c.Left))
		{
			CrateGone(last);
			Destroy(last.T);
			crateCountAt = 0f;
		}
		else if (there < Mathf.Min(each - away, c.Left) && crateBodies.Count < CrateBodies)
		{
			CrateBody b = CrateNew(c, crateAs.Roll ? new Vector3(c.Home.x, crateItemSize * 0.6f, c.Home.z) : c.Home, c.Lies);
			if (b != null)
			{
				Shown(b.T, true);
				if (crateAs.Roll)
				{
					RollBody(b, Vector3.zero);
				}
				crateCountAt = 0f;
			}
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
		n -= scoopHold != null && scoopHold.Of.Id == id ? 1 : 0;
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

	// a kind: its first one, how it lies, and its shape
	private static void CrateKind(int id, GameObject prefab)
	{
		var c = new CrateItem { Id = id, Item = Item.New(id), Lies = Quaternion.identity };
		CrateBody first = CrateNew(c, Vector3.zero, Quaternion.identity);
		if (first == null)
		{
			Plugin.L.LogInfo("Cooking: " + NameOf(id) + " has no model: not in the crate");
			return;
		}
		Vector3 b = c.Box = modelBox.size * (crateItemSize / Mathf.Max(1e-4f, Mathf.Max(modelBox.size.x, Mathf.Max(modelBox.size.y, modelBox.size.z))));
		// laid down: something tall on its side, and turned a little, always the same way for the same item
		bool tall = b.y > 1.25f * Mathf.Max(b.x, b.z);
		float yaw = (id * 7919L % 71) - 35f + (id % 2) * 180f;
		if (tall)
		{
			b = new Vector3(b.x, b.z, b.y);
		}
		float cos = Mathf.Abs(Mathf.Cos(yaw * Mathf.Deg2Rad)), sin = Mathf.Abs(Mathf.Sin(yaw * Mathf.Deg2Rad));
		c.Lies = Quaternion.Euler(0f, yaw, 0f) * (tall ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity);
		c.Size = new Vector3(b.x * cos + b.z * sin, b.y, b.x * sin + b.z * cos);
		crate.Add(c);
		if (crateAs.Roll)
		{
			RollShape(c, first.T);
		}
	}

	// one more of it, not shown yet; null: no model
	private static CrateBody CrateNew(CrateItem c, Vector3 at, Quaternion turn)
	{
		GameObject prefab = PotPrefab(PrefabOf(c.Id), out _);
		Transform t = NewPart("Item " + c.Id, crateRoot);
		Transform m = prefab != null ? ItemModel(prefab, t, crateItemSize, "in the crate: " + c.Id) : null;
		if (m == null)
		{
			Destroy(t);
			return null;
		}
		InWorld(t, m);
		t.localPosition = at;
		t.localRotation = turn;
		t.gameObject.SetActive(false);
		var b = new CrateBody { Of = c, T = t };
		crateBodies.Add(b);
		return b;
	}

	// no longer lying there; its model is the caller's
	private static void CrateGone(CrateBody b)
	{
		RollGone(b);
		crateBodies.Remove(b);
		for (int i = 0; i < 2; i++)
		{
			if (cratePointed[i] == b)
			{
				cratePointed[i] = null;
			}
		}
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

	// How many of each lie in it: one of every kind, then a second, a third while there is room up to about the rim (lying
	// loose, items take about as much room as their boxes). False: not even one of each fits, they are made smaller.
	private static bool CrateFits(CrateBox box)
	{
		float room = box.W * box.D * box.Deep * 0.9f, full = 0f, longest = 0f;
		foreach (CrateItem c in crate)
		{
			full += c.Box.x * c.Box.y * c.Box.z;
			longest = Mathf.Max(longest, Mathf.Max(c.Size.x, c.Size.z));
			c.Show = 1;
		}
		if (crateShrink == 1f && crate.Count > 0 && (full > room || longest > box.W))
		{
			crateShrink = Mathf.Min(1f, Mathf.Min(0.98f * Mathf.Pow(room / full, 1f / 3f), 0.98f * box.W / longest));
			Plugin.L.LogInfo("Crate: one of each of " + crate.Count + " kinds doesn't fit at " + crateAs.Size.ToString("F2") + " m: made x" + crateShrink.ToString("F2"));
			return false;
		}
		crateMore.Clear();
		for (int n = 2; n <= crateAs.Each && crateAs.Roll; n++)
		{
			foreach (CrateItem c in crate)
			{
				float v = c.Box.x * c.Box.y * c.Box.z;
				if (c.Show == n - 1 && CrateLeft(c.Id) >= n && full + v <= room && crate.Count + crateMore.Count < CrateBodies)
				{
					c.Show = n;
					full += v;
					crateMore.Add(c);
				}
			}
		}
		Plugin.L.LogInfo("Crate: filled to " + (full / room * 90f).ToString("F0") + "% of its room");
		return true;
	}

	// the kinds in rows on its floor, and when that is full in further layers over them (loose ones fall down)
	private static void CrateLay(CrateBox box)
	{
		crateBoxes.Clear();
		crateBoxes.Add(box);
		int at = 0;
		float up = 0f;
		while (at < crate.Count)
		{
			// a layer: rows from the front to the back
			var rows = new List<(int From, int N, float Wide, float Deep)>();
			float deep = CrateGap, high = 0f;
			while (at < crate.Count)
			{
				int n = 0;
				float w = 0f, d = 0f, h = 0f;
				while (at + n < crate.Count && (n == 0 || w + crate[at + n].Size.x + (n + 2) * CrateGap <= box.W))
				{
					w += crate[at + n].Size.x;
					d = Mathf.Max(d, crate[at + n].Size.z);
					h = Mathf.Max(h, crate[at + n].Size.y);
					n++;
				}
				if (rows.Count > 0 && deep + d + CrateGap > box.D)
				{
					break;
				}
				rows.Add((at, n, w, d));
				deep += d + CrateGap;
				high = Mathf.Max(high, h);
				at += n;
			}
			float gap = Mathf.Max(0f, box.D - deep) / (rows.Count + 1), z = -box.D * 0.5f + CrateGap + gap;
			foreach (var r in rows)
			{
				float space = Mathf.Max(0f, box.W - r.Wide) / (r.N + 1), left = -box.W * 0.5f + space;
				for (int i = r.From; i < r.From + r.N; i++)
				{
					CrateItem c = crate[i];
					c.Home = new Vector3(left + c.Size.x * 0.5f, -box.Deep + up + c.Size.y * 0.5f, z + r.Deep * 0.5f);
					CrateBody b = crateBodies.Find(o => o.Of == c);
					b.T.localPosition = c.Home;
					b.T.localRotation = c.Lies;
					left += c.Size.x + space;
				}
				z += r.Deep + CrateGap + gap;
			}
			up += high + 0.004f;
		}
		crateLaid = up - box.Deep;
	}

	// ---- the crate: the game's wooden box, or a floor and slatted sides between four posts

	private static void CrateBuild()
	{
		CrateUnbuild();
		crateBoards = NewPart("Boards", crateRoot);
		crateBoards.gameObject.layer = 0;
		Mesh box = BoxMesh(out MeshRenderer of);
		if (Gone(box) && BoxOf(crateAs.Look) != null)
		{
			Plugin.L.LogInfo("Crate: the game's box isn't there: built one");
		}
		// (docs/DESIGN_LANGUAGE.md has no wood: the browns of the plain spoon)
		bool game = !Gone(box);
		woodLight = Util.Keep(Tablet.PlainLit(new Color(0.62f, 0.43f, 0.26f), "VR_CrateWood"));
		woodDark = Util.Keep(Tablet.PlainLit(new Color(0.45f, 0.29f, 0.16f), "VR_CratePosts"));
		foreach (CrateBox b in crateBoxes)
		{
			if (game)
			{
				BoxBuild(b, box, of);
			}
			else
			{
				CrateSlats(b);
			}
		}
	}

	private static void CrateUnbuild()
	{
		Destroy(crateBoards);
		crateBoards = null;
		foreach (Mesh m in crateMeshes)
		{
			Object.Destroy(m);
		}
		crateMeshes.Clear();
		// (their one-pixel pictures are kept by Util.Keep: few, only when it is built anew)
		if (!Gone(woodLight))
		{
			Object.Destroy(woodLight);
		}
		if (!Gone(woodDark))
		{
			Object.Destroy(woodDark);
		}
	}

	// how far its underside is below its floor
	private static float CrateUnder(CrateBox b) => b.Under > 0f ? b.Under : Board;

	private static void CrateSlats(CrateBox b)
	{
		var light = new Boards();
		var dark = new Boards();
		float x = b.W * 0.5f + b.Wall, z = b.D * 0.5f + b.Wall, post = 0.026f, top = 0.008f, low = -b.Deep - Board;
		light.Add(new Vector3(0f, -b.Deep - Board * 0.5f, 0f), new Vector3(2f * x, Board, 2f * z));
		int slats = Mathf.Max(3, Mathf.RoundToInt(b.Deep / 0.032f));
		float step = b.Deep / slats, high = step * 0.72f;
		for (int i = 0; i < slats; i++)
		{
			float y = -b.Deep + step * (i + 0.5f);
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
				dark.Add(new Vector3(sx * (x + post * 0.4f), (top + low) * 0.5f, sz * (z + post * 0.4f)), new Vector3(post, top - low, post));
			}
		}
		light.Make("Wood", crateBoards, b.Rim, woodLight);
		dark.Make("Posts", crateBoards, b.Rim, woodDark);
	}

	// a small card over the crate; null: none
	private static void CrateSays(string text)
	{
		Destroy(crateNote);
		crateNote = null;
		if (text == null)
		{
			return;
		}
		crateNote = NewPart("VR_CrateNote", null);
		UiLook.CardPart(crateNote, "Frame", new Vector2(0.256f, 0.056f), new Vector3(0f, 0f, 0.002f), UiLook.Faded(UiLook.Frame, UiLook.CardOpacity), 4400);
		UiLook.CardPart(crateNote, "Face", new Vector2(0.25f, 0.05f), new Vector3(0f, 0f, 0.001f), UiLook.Faded(UiLook.Face, UiLook.CardOpacity), 4401);
		var t = Text(crateNote, text, 0.14f, new Vector2(0.24f, 0.045f), Vector3.zero);
		t.color = UiLook.Ink;
		OnTop(t, 4403);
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
			crateMeshes.Add(m);
			g.AddComponent<MeshFilter>().sharedMesh = m;
			g.AddComponent<MeshRenderer>().sharedMaterial = mat;
		}
	}

	// ---- the hands

	// what of it that hand is at (near), or points at: the bag and everything at the pot come first
	private static CrateBody CrateAt(Hand h)
	{
		if (!CrateReady || Gone(crateRoot) || !crateRoot.gameObject.activeSelf)
		{
			return null;
		}
		float s = VRRig.S, best = Mathf.Max(0.03f, Plugin.PickupNearReach.Value) * s;
		Vector3 p = HandT(h).position;
		CrateBody at = null;
		foreach (CrateBody c in crateBodies)
		{
			if (Gone(c.T))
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
		if (BookHas(h) || UsesHand(h) || state != State.Away && NearBag(h) || Gestures.OverShoulder(h, 0f))
		{
			return null;
		}
		Transform aim = h == Hand.Main ? VRRig.I.MainAim : VRRig.I.OffAim;
		float range = Mathf.Min(1.5f, Plugin.PickupFarRange.Value) * s, beside = Plugin.PickupCone.Value;
		foreach (CrateBody c in crateBodies)
		{
			if (Gone(c.T))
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
			CrateBody was = cratePointed[i], now = PotAt(h, out _) == 4 ? CrateAt(h) : null;
			cratePointed[i] = now;
			if (now != null && now.Of != was?.Of)
			{
				Controls.Haptic(h, 0.25f, 0.02f);
			}
		}
	}

	// into the hand: b, one lying there; or (null) a new one from where from is
	private static void CrateTake(Hand h, CrateItem c, CrateBody b, Transform from, string where)
	{
		Transform t;
		if (b != null)
		{
			CrateGone(b);
			t = b.T;
			t.SetParent(null, true);
		}
		else
		{
			b = CrateNew(c, Vector3.zero, Quaternion.identity);
			if (b == null)
			{
				PotNo(h, "Can't be taken");
				return;
			}
			crateBodies.Remove(b);
			t = b.T;
			t.SetParent(null, true);
			t.SetPositionAndRotation(from.position, from.rotation);
			t.gameObject.SetActive(true);
		}
		t.localScale = Vector3.one * VRRig.S;
		var g = new CrateHold { Of = c, H = h, T = t, At = Time.unscaledTime, From = t.position };
		g.Turn = Quaternion.Inverse(HandT(h).rotation) * t.rotation;
		g.Hold = FindHold(t, t.Find("Model"), Quaternion.Inverse(t.rotation) * PalmOut(h, out _));
		if (where == "pot" && Floats)
		{
			g.Grow = floatSize / crateItemSize;
			t.localScale *= g.Grow;
		}
		crateHeld[(int)h] = g;
		cratePointed[(int)h] = null;
		CrateCount();
		Controls.Haptic(h, 0.3f, 0.03f);
		Plugin.L.LogInfo("Cooking: took " + NameOf(c.Id) + " from the " + where + " with the " + (h == Hand.Main ? "main" : "off") + " hand, " + CrateLeft(c.Id) + " left; held " + g.Hold.How);
	}

	private static void CrateLetGo(Hand h, CrateHold g)
	{
		crateHeld[(int)h] = null;
		CrateLeave(h, g, HandVelocity(h));
	}

	// out of a hand or off the spoon, at that speed (real metres): into the pot (inPot: from wherever it is), the crate, or back
	private static void CrateLeave(Hand h, CrateHold g, Vector3 v, bool inPot = false, float inTime = 0.45f)
	{
		CrateCount();
		RollHandOff(h);
		string how = "back to the crate";
		float time = inTime;
		if (!g.Paused && !Gone(g.T) && (inPot || PotCatches(g.T.position, v, out time)))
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
		else if (!Gone(g.T) && RollOver(crateRoot.InverseTransformPoint(g.T.position)))
		{
			Plugin.L.LogInfo("Cooking: let go of " + NameOf(g.Of.Id) + " at " + v.magnitude.ToString("F2") + " m/s: falls into the crate");
			CrateLand(g, Quaternion.Inverse(crateRoot.rotation) * v);
			return;
		}
		Plugin.L.LogInfo("Cooking: let go of " + NameOf(g.Of.Id) + " at " + v.magnitude.ToString("F2") + " m/s: " + how);
		if (!Gone(g.T))
		{
			CrateFlyBack(g);
		}
	}

	private static void CrateFlyBack(CrateHold g)
	{
		g.From = g.T.position;
		g.FromTurn = g.T.rotation;
		g.BackAt = Time.unscaledTime;
		crateBack.Add(g);
	}

	// one of the hands' lies in the crate again, moving with v (the crate's directions)
	private static void CrateLand(CrateHold g, Vector3 v)
	{
		if (!crateAs.Roll && crateBodies.Exists(b => b.Of == g.Of) || !crate.Contains(g.Of) || !CrateReady)
		{
			Destroy(g.T);
			CrateCount();
			return;
		}
		g.T.SetParent(crateRoot, true);
		g.T.localScale = Vector3.one * g.Small;
		if (g.Small != 1f)
		{
			scoopGrows.Add((g.T, g.Small, Time.unscaledTime));
		}
		var body = new CrateBody { Of = g.Of, T = g.T };
		crateBodies.Add(body);
		if (crateAs.Roll)
		{
			RollBody(body, v);
		}
		else
		{
			g.T.localPosition = g.Of.Home;
			g.T.localRotation = g.Of.Lies;
		}
		CrateCount();
	}

	// WishCard (Backpack.Grab.cs): the card of what a hand means in the crate: its name and how many are left
	private static bool CrateCard()
	{
		CrateBody b = PotActive ? cratePointed[0] ?? cratePointed[1] : null;
		if (b == null || Gone(b.T))
		{
			return false;
		}
		CrateItem c = b.Of;
		string key = "crate " + c.Id + " x" + c.Left;
		if (cardWish == null || cardWish.Key != key)
		{
			ItemText t = TextsFor(c.Id);
			cardWish = new CardWish { Key = key, Text = new ItemText { Name = t.Name, Description = t.Description, Energy = t.Energy, Stars = t.Stars, Icon = t.Icon, Cost = c.Left + " left" } };
		}
		cardWish.At = b.T.position + Vector3.up * (c.Size.y * 0.5f * VRRig.S);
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
		// its rim at the soup's height
		Vector3 at = CrateSpot();
		at.y = PotCentre.y + (Plugin.PotCrateUp.Value + CrateHover()) * s;
		crateRoot.SetPositionAndRotation(at, Quaternion.LookRotation(crateWay, Vector3.up));
		crateRoot.localScale = Vector3.one * s;
		if (!Gone(crateNote))
		{
			Vector3 over = at + Vector3.up * (0.1f * s);
			crateNote.SetPositionAndRotation(over, Quaternion.LookRotation(crateWay, Vector3.up));
			crateNote.localScale = Vector3.one * s;
		}
		RollFrame();
		foreach (CrateHold g in crateHeld)
		{
			if (g == null || Gone(g.T))
			{
				continue;
			}
			Quaternion turn = HandT(g.H).rotation * g.Turn;
			float t = Mathf.Clamp01((Time.unscaledTime - g.At) / Mathf.Max(0.05f, Plugin.PickupPullTime.Value));
			g.T.localScale = Vector3.one * (s * Mathf.Lerp(g.Grow, 1f, t));
			g.T.SetPositionAndRotation(Vector3.Lerp(g.From, FistSpot(g.H) - turn * g.Hold.At * s, t * t * (3f - 2f * t)), turn);
		}
		for (int i = crateBack.Count - 1; i >= 0; i--)
		{
			if (i >= crateBack.Count)
			{
				// (the rolling failed meanwhile: all gone)
				break;
			}
			CrateHold g = crateBack[i];
			if (Gone(g.T))
			{
				crateBack.RemoveAt(i);
				CrateCount();
				continue;
			}
			if (ScoopFlies(g))
			{
				continue;
			}
			float t = Mathf.Clamp01((Time.unscaledTime - g.BackAt) / Mathf.Max(0.05f, Plugin.PickupFlyBack.Value));
			// rolling: to just over the rim, from where it falls in
			Vector3 to = crateAs.Roll ? new Vector3(g.Of.Home.x, crateItemSize * 0.6f, g.Of.Home.z) : g.Of.Home;
			float e = t * t * (3f - 2f * t);
			g.T.localScale = Vector3.one * (s * Mathf.Lerp(g.Small, 1f, e));
			g.T.SetPositionAndRotation(Vector3.Lerp(g.From, crateRoot.TransformPoint(to), e) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 0.08f * s), Quaternion.Slerp(g.FromTurn, crateRoot.rotation * g.Of.Lies, e));
			if (t >= 1f)
			{
				crateBack.RemoveAt(i);
				g.Small = 1f;
				CrateLand(g, Vector3.zero);
			}
		}
		CrateRings(PotActive && !SettingsMenu.Open);
	}

	private static void CrateRings(bool on)
	{
		float strength = Mathf.Clamp01(Plugin.PickupRing.Value);
		for (int i = 0; i < 2; i++)
		{
			CrateBody c = on && strength > 0f ? cratePointed[i] : null;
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
		ScoopForget();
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
		RollClear();
		CrateKindsAway();
		crateBoxes.Clear();
		crateStep = CrateStep.Want;
	}

	private static void CrateKindsAway()
	{
		foreach (CrateBody b in crateBodies)
		{
			Destroy(b.T);
		}
		crateBodies.Clear();
		foreach (CrateItem c in crate)
		{
			if (c.Hull != null)
			{
				Object.Destroy(c.Hull);
			}
		}
		crate.Clear();
	}

	private static void CrateClear()
	{
		CrateForget();
		CrateUnbuild();
		CrateSays(null);
		Destroy(crateRoot);
		crateRoot = null;
	}
}
