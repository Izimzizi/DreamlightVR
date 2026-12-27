using System;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Hook;
using Il2CppInterop.Common;
using Mdl.Buildings;
using Mdl.Ui;
using UnityEngine;
using Response = Meta.CookWithIngredients.Types.Response;
using Task = Il2CppSystem.Threading.Tasks.Task;

namespace DreamlightVR;

// Cooking with your hands: a recipe cooked for the first time. The game always plays its result scene for one (its own
// camera, the meal, NewRecipePopup), whatever its skip setting says. The recipe is learned before that, with the answer
// itself (Response.ApplyThis -> Cookbook.UnlockRecipe); the scene and its window only show. So at our pot the scene isn't
// started, and the meal comes out of the soup as ever, with the game's music for it. If the hook can't be set or fails,
// the game's scene runs, and you are back at the pot after it.
internal static partial class Backpack
{
	// CookingStall.CookWithIngredients' local function ResultAnimation(Response, CancellationToken). Hooked by its address: a
	// token is a struct of one pointer, and patching a method with struct arguments breaks it
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr SceneCall(IntPtr self, IntPtr response, IntPtr token, IntPtr method);

	private static SceneCall sceneMine, sceneGame;
	private static INativeDetour sceneHook;
	private static bool sceneLeftOut;
	private static float newSayAt = -1f;
	// the music for a new meal is on, at that stove
	private static CookingStall tuneStall;

	private static void HookScene()
	{
		try
		{
			MethodInfo m = null;
			foreach (Type t in typeof(CookingStall).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
			{
				foreach (MethodInfo x in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
				{
					ParameterInfo[] p = x.GetParameters();
					if (x.ReturnType == typeof(Task) && p.Length == 2 && p[0].ParameterType == typeof(Response) && p[1].ParameterType == typeof(Il2CppSystem.Threading.CancellationToken))
					{
						if (m != null)
						{
							throw new Exception("more than one method looks like it");
						}
						m = x;
					}
				}
			}
			if (m == null)
			{
				throw new Exception("its method isn't there");
			}
			var info = (IntPtr)Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m).GetValue(null);
			IntPtr code = info == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(info);
			if (code == IntPtr.Zero)
			{
				throw new Exception("the game has no code for " + m.Name);
			}
			sceneMine = Scene;
			sceneHook = INativeDetour.CreateAndApply(code, sceneMine, out sceneGame);
			Plugin.L.LogInfo("Cooking: a new recipe stays at the pot (the game's result scene hooked: " + m.DeclaringType.Name + "." + m.Name + ")");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Cooking: a new recipe has the game's own scene: " + ex.Message);
		}
	}

	private static IntPtr Scene(IntPtr self, IntPtr response, IntPtr token, IntPtr method)
	{
		try
		{
			if (LeavesOutScene(self, response))
			{
				IntPtr done = Task.CompletedTask.Pointer;
				sceneLeftOut = true;
				newSayAt = Time.unscaledTime + 2f;
				Plugin.L.LogInfo("Cooking: the game's result scene and its window left out");
				return done;
			}
		}
		catch (Exception ex)
		{
			Warn("the game's result scene", ex);
		}
		return sceneGame(self, response, token, method);
	}

	private static bool LeavesOutScene(IntPtr self, IntPtr response)
	{
		if (self == IntPtr.Zero || response == IntPtr.Zero || pot == null || potFlat || Gone(pot) || Gone(potStall) || cookMeal == 0)
		{
			return false;
		}
		CookingStall s = new CookingStall.__c__DisplayClass81_0(self).__4__this;
		return !Gone(s) && s.Pointer == potStall.Pointer && !s.IsTutorial && new Response(response).MealItemID == cookMeal;
	}

	// what the game made of it, once per new recipe
	private static void NewTick()
	{
		if (newSayAt > 0f && Time.unscaledTime >= newSayAt)
		{
			newSayAt = -1f;
			var r = pot != null && !Gone(potStall) ? BackpackContent.PlayerProfile?.Cookbook : null;
			Plugin.L.LogInfo("Cooking: 2 s after the new recipe: the game knows " + (r == null ? "?" : r.Recipes.Count.ToString()) + " recipes, the pot is " + (PotActive ? "still the menu" : pot == null ? "closed" : "under another menu") + ", view " + Game.View);
		}
		if (tuneStall is not null && mealWait < 0f && Gone(meal))
		{
			TuneOff();
		}
	}

	// as in the game's scene: the music by the meal's stars; when its window closes, the end of it
	private static void TuneOn()
	{
		TuneOff();
		try
		{
			GameObject at = potStall.audioEmitter;
			var stars = potStall._mCookingMealRating;
			if (stars != null && cookStars > 0 && cookStars <= stars.Length)
			{
				stars[cookStars - 1]?.SetValue(at);
			}
			tuneStall = potStall;
			potStall._mCookingSuccess?.Post(at, false);
		}
		catch (Exception ex)
		{
			Warn("a new meal's music", ex);
		}
	}

	private static void TuneOff()
	{
		CookingStall s = tuneStall;
		tuneStall = null;
		if (s is null)
		{
			return;
		}
		try
		{
			// (the stove itself may be gone with its scene; its events aren't)
			s._mCookingDone?.Post(Gone(s) ? Game.LocalPlayer.gameObject : s.audioEmitter);
		}
		catch (Exception ex)
		{
			Warn("the end of a new meal's music", ex);
		}
	}
}
