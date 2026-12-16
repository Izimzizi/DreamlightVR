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

## Measured (watch29 record, 15 December)

From `BepInEx/dreamlightvr_tablet_record.txt` after opening the inventory, wardrobe, catalog, map, duties, collection,
quest log, events, premium shop, settings, a conversation, storage, a stall shop and cooking (1920 x 1080 window).

- Every menu is on the MenuStack canvas, CanvasScaler ScaleWithScreenSize, reference 1920 x 1080, match height,
  scale 1: the layout is the same at any window height; the UI texture is 1920 x 1080.
- Text (font size on the texture): body and list text 20 to 28 px (medians 21.7 to 28, 2.0 to 2.6 % of the height);
  the smallest real text 12 to 15 px (the settings' game guide list, the quest log's filter names), the inventory's
  "Eat:" / "Sell:" 20 px. The 11 to 13 px ones in wardrobe, catalog and map are our own VR button letters (VR_Glyph),
  which we can make bigger.
- In degrees at 40 cm (picture height from the texture's 16:9 inside the tablet): 25 x 16 cm (19.9 deg): body 0.40 to
  0.52, smallest 0.22 to 0.37; 30 x 19 cm (23.8 deg): body 0.48 to 0.62, smallest 0.26 to 0.44; 35 x 22 cm
  (27.7 deg): body 0.56 to 0.72, smallest 0.31 to 0.51. Today's panel (0.7 m at 0.5 m, 43 deg high) gives body text
  0.8 to 1.1 deg.
- Touch targets: list rows and filter headers are 50 px high (4.6 %), map harvest icons 58 px, inventory slots 100 px,
  scrollbars 8 px wide. 50 px is 0.65 cm on the 25 x 16 tablet, 0.78 cm on 30 x 19, 0.91 cm on 35 x 22; a fingertip
  wants about 1 cm or more.
- Phone parts that read raw touches: the inventory and storage (BackpackSlotInventoryItem x49-50,
  InventoryDragAndDrop), wardrobe, catalog, map, cooking (CookingMenu, RecipeContent), duties (MobileHoldCommand x6:
  hold-to-claim buttons). Collection, quest log, events, settings, shops: none.
- Phone layouts: real, with their sprites, but they are HUD touch controls (HudMobile: joystick, camera pad, use-tool,
  interact, run, ride, report buttons, a mobile energy bar and menu / inventory / tool buttons, all inactive) and, on
  the menu bar, only a close button (btn_close, 100 px) and a "Default Settings" button. MobileMainMenuBar is the same
  bar (UiRoot/MainMenuBar). No bigger phone versions of the menus themselves were found.
- Opening by code: at HUD start `UiRoot.MainMenuBar` already exists (inactive, its 9 tab buttons, map, events and shop
  buttons there; IsEventsMenuAllowed and IsInGameShopAllowed true), so HandleMainMenuRedirection has what it needs
  before the bar was ever opened (**not called yet**).
- Recorded too early (opened data still loading a second in): duties (0 buttons), events (0), premium shop (no text).

## Decisions (15 December) and what watch30 built

- Left hip, taken with the off (watch) hand, tapped with the main hand's index finger.
  (watch32: the grab spot is placed from the head, 55 cm below, 20 cm left and 12 cm forward along the body's
  facing, 20 cm size, as 45 % of the standing eye height below the head put it at the seat when seated.)
  (watch34: held like a thing in the hand: its face turned to your eyes once, as you take it, then it turns only
  with the hand.)
- The game's own menus behind a home screen of large icons. Phone layouts dropped: they hold only the HUD's touch
  controls, no phone versions of the menus.
- Size: 35 x 22 cm by default (the window's shape, 35 cm wide), setting 25 to 45 cm: the record shows 30 x 19 too
  small for rows and normal text.
- Letting go: back to the hip at once, never floating.
- Station menus (cooking, crafting, stall shops, gifts) stay on the panel at arm's reach for now.
- Our button pictures (the smallest text measured) drawn 1.5x on the tablet.
- Step 3, later: tap a row to track, long press (the duties' hold-to-claim buttons: a plain tap is what a mouse
  click does on PC), drag and drop, map zoom.
- The game's own phone / tablet model was not looked for in depth: the slab is ours (navy body, gold line).
  (watch38: two models built in code, switched live with [UI] TabletModel: Slate, held by its left edge, and
  Storybook, held by its spine. The hand holds it on its grip frame (HeldItem.GripPoseOn: the grip line along the
  edge, the knuckles' way into the body, the front the palm's way); the slate's mid-plane 1.6 cm behind the middle of
  the fist with its edge 0.8 cm into the palm, the book's spine round the middle of the fist like a handle; sliders
  move it. The thumb closes until its pad meets the front, the fingers until theirs meet the back (Fingers, the
  handle wrap with a face instead of a bar). Drawn with PBR/PBR Clothing: colour = _MainTex x _Tint, metallic and
  smoothness from _MapsTex x and z, decals at uv1 (black); from its disassembly, .decomp/shaders/pbr_clothing.)
  (watch40: Storybook dropped. The held turn was 90 degrees off: the face pointed the palm's way, the test tuned it
  with the turn slider at its 60 degree end and 24 degrees of tilt. Now held as a handle: the edge in the fist along
  the grip line, the body running the palm's way, the face back along the knuckles' way, the edge 1.5 cm back from
  the middle of the fist. "Fingers on the tablet:" lines record the curls, each pad in the tablet's axes and its
  distance to its face, and the middle of the fist, once a second while held.)
