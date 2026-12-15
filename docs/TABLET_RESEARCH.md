# Tablet from the hip: research (step 7)

Research only, from the game's decompiled code (`.decomp/`, Cpp2IL ISIL + class outlines) and our own code, 15
December. Nothing here is tested in the headset. **(unverified)** marks what only a run can settle.

Decisions so far (the maintainer): menus open from a tablet taken from the hip; a finger tap on a duty, event or collection
row can track it; footer hints work by finger; no emote wheel. Earlier idea (8 December): the tablet held in the
controller hand, worked by the other hand's finger (touch and drag).

## 1. The menus and how they are opened

All main menus go through one switch: `MainMenuBar.RedirectFromType(RedirectionType, MenuParam = null)` (public).
Any `Menu` has `HandleMainMenuRedirection(RedirectionType)`, which finds the bar through `UiRoot.Instance` and calls
it; `HudMenu.HandleMainMenuRedirection(...)` is the call a tablet home screen would make (the HUD is always there in
play). **(unverified: whether it works while the bar isn't open yet; the HUD's own buttons use it.)** The HUD also has
direct ones: `WardrobeRedirect()`, `CatalogRedirect()`, `MountsRedirect()`, `RedirectToStarpathAA(eventID, page)`,
`OnInventoryClickedAsync` (the inventory, waits to stand).

| Menu | Class | RedirectionType |
|---|---|---|
| Map (fast travel) | MapMenu | MenuMap 66560 (MainMenuGoToMap 131081); only where `MainMenuBar.IsMapAvailable` |
| Dreamlight duties / achievements | (main menu tab) | MenuAchievement 73472, MainMenuGoToAchievement |
| Collection | CollectionMenu | MenuCollection 73216, MainMenuGoToCollection |
| Quest log (journal) | (main menu tab) | MenuQuestLog 74752, MainMenuGoToQuestList |
| Events / star path | EventsMenu, EventHub | MenuEvents 77056, MenuEventHub 75264, MainMenuGoToEvents; only if `IsEventsMenuAllowed` |
| In-game shop (premium) | PremiumShopMenu | MenuInGameShop 69122, MainMenuGoToInGameShop; only if `IsInGameShopAllowed` |
| Community center | CommunityCenterMenu | MenuCommunityCenter 77312; only if `IsCommunityCenterMenuAllowed` |
| Wardrobe | WardrobeMenu | MenuWardrobe 66816 (HudGoToWardrobe) |
| Furniture catalog | CatalogMenu | MenuCatalog 66048 (HudGoToCatalog) |
| Mounts | MountsMenu | MenuMounts 66304 (HudGoToMounts) |
| Inventory | (our backpack) | MenuInventory 78080 |
| Settings | (main menu) | MenuSettings 75008 |
| Camera | PhotoMenu | MenuPhoto 68864 |
| Phone | (phone menu) | MenuPhone 77824 **(unverified: what it holds on PC)** |
| House expansion | HouseExpansionMenu | MenuHouseExpansion 76032 |
| Storage | (storage) | MenuStorage 75776 |
| Shops, gifts, cooking, crafting | StoreMenu, GiftMenu, CookingMenu, crafting | MenuShop 69120, MenuGift 69376, MenuCooking 74240, MenuCrafting 76800: opened from a stall, a villager, a station in the world, not from a home screen |

Not found as menus: mail (no mail menu class seen; **unverified**), multiplayer (player selector `HudMenu._playerSelectorMenu`
and the report button; the start menu's StartMenuMultiplayer is the title screen). Furniture / edit mode is a world
mode (section 6).

## 2. How menus are drawn today

- VrScreen renders the game's UI into one RenderTexture at the game window's size (`VrScreen.Size`: Screen.width x
  height, clamped to 4096; 1920 x 1080 fallback), so menus render at the window resolution and keep its layout.
- ScreenPlace's Panel spot shows the whole texture on a quad `PanelWidth` wide (0.7 m default) at `PanelDistance`
  (0.5 m) below the eyes (`PanelHeight` -0.25). That is about 70 degrees wide.
- A 25 x 16 cm tablet at 40 cm is about 35 x 23 degrees: half the angle of today's panel, so every glyph is half as
  big in view. 1080 rows over 23 degrees is about 47 texture pixels per degree, about twice what a headset shows
  (the Frame is roughly 20 to 25 per degree **(unverified)**), so the headset, not the texture, sets the limit.
- Smallest text sizes: **unknown from code** (they are prefab values). Estimate: a 1080-row layout with footer and
  tag text around 18 to 22 px is 1.7 to 2 % of the height = 0.4 to 0.46 degrees on the tablet, near the 0.4 to 0.5
  degree point where text stops being comfortable; at 35 cm it gains 15 %. A record-only build should log, per menu
  opened, the smallest TMP `fontSize * canvas scale / Screen.height` of the active texts (and the menu's name).

## 3. Touch

- The game's menus take Unity EventSystem pointer events (the phone build uses them): buttons click on
  pointerClick, ScrollRects scroll on drag.
- 36 menus also read raw `Input.touchCount` / `Input.GetTouch` on the phone platform for drag-and-drop and hold
  (InventoryDragAndDrop, CatalogMenu, CookingMenu / CookingIngredientItem, WardrobeMenu / WardrobeItemsContent,
  MountsMenu, ItemAmountSelector, MobileHoldCommand (press-and-hold buttons), RadialMenu, CollectionItem, ...). Those
  paths are behind `PlatformUtils.GetRuntimePlatform()` checks and see no touches on PC.
- The map: panning is its ScrollRect (drag works through pointer events); pinch zoom is `MoveGesture`, run only on
  the mobile platform; `MapMenu.ZoomInOut(float scaleDelta)` is public, so a tablet can zoom by calling it (a
  two-finger gesture or a +/- of ours).
- FingerTouch today: enter / exit (highlight), down / click / up, and drag (initializePotentialDrag, begin / drag /
  end after the finger slides 3 cm), so tap and list scrolling work. Missing: long press (MobileHoldCommand reads raw
  touches: needs our own hold-to-click, or the button's command run after a hold), drag-and-drop that reads raw
  touches, pinch (map: call ZoomInOut), the scroll wheel (IScrollHandler is not sent).

## 4. Phone layouts

- `HudMobile` and `MobileMainMenuBar` are MonoBehaviours referenced from the PC prefabs (`HudMenu._mobileElements`,
  `MainMenuBar._mobileButtons`, `_closeBtnMobile`, `MainMenuShortcutBar._mobileResetSettingsButton`,
  `_dynamicLeftMobileShortcutBar`), so the objects are in the PC build. **(unverified: whether their children,
  sprites and sizes are in it, or empty stubs.)**
- They are switched by `PlatformUtils.IsMobile()` / `GetRuntimePlatform()` (105 ISIL files read it). Turning that on
  (a Harmony patch on `IsMobile`) would flip every path at once: touch-only input code, the mobile HUD (virtual
  stick buttons), store and account paths, quality settings. Too broad; switching single objects
  (`_mobileButtons`, `_closeBtnMobile`) on is safer.
- A record-only build would log: for HudMobile, MobileMainMenuBar and `_mobileButtons`, whether each object has
  children, their Graphics with sprites, and their RectTransform sizes; and which of them become active if set
  active by hand.

## 5. Menus that need controller input

- Furniture placement (edit mode): rotate, height, camera pan / yaw (Layouts: EditModeCam_*, EditMode_FloatingHeightY
  on the sticks).
- Wardrobe, mounts, avatar and boat customising: the preview turns with a stick.
- The camera (PhotoMenu): aim, zoom and filters on sticks and bumpers.
- Map zoom (sticks / triggers today; ZoomInOut covers it).
- Tab left / right (bumpers): the tabs are buttons too, so a finger works.
- Press-and-hold commands (MobileHoldCommand on phone; a held button on PC).

## 6. Not really menus

- Furniture / edit mode: a world mode with its own HUD and camera (EditModeCam); our input layouts keep the sticks.
  Not a tablet thing; the catalog that feeds it is a menu.
- Camera / phone (PhotoMenu): in ScreenPlace.GameCameraMenus, the view goes to the game's camera. A tablet that shows
  the game camera's picture would suit it (a real phone-camera), but it is its own piece of work.
- Wardrobe, mounts, house expansion, companion playground, avatar import: GameCameraMenus too (the 3D preview comes
  from the game's camera). On a tablet the preview would be a picture in the menu; the theater view today shows it
  big.
- Cooking and crafting stations: normal menus on the Panel spot (opened at the station). A tablet could show them,
  but they open from the world, so the panel at arm's reach may suit them better.

## 7. Hip holster on our side

- The full-body copy has the pelvis (`FullBody.cs`: `gPelvis`), so a grab zone at a hip is straightforward: a
  sphere beside the pelvis, a grip there takes the tablet (as the backpack's over-shoulder grab).
- Taken: the main hand (right by default, `Controls.Index(Hand.Main) == 1`) has the tool ring; the backpack sits
  behind the head (`Backpack.BackSpot`: 25 cm back, 20 cm down) and is reached over the shoulder; the watch is on the
  left wrist (`Watch`: `DrawnHand(true)`).
- Free: both hips. The left hip, taken with the off hand (the watch hand) and worked with the main hand's index
  finger, matches the 8 December idea (tablet in the controller hand, the other hand's finger), and keeps the tool
  hand free. Left-handed players: mirror it.
