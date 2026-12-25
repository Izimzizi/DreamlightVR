# Picking things up by hand, and cooking by hand

Goal: the world's items are taken with the hands, not through a prompt and a flat menu. Three parts, built in this
order: items lying on the floor, items on shop shelves, and cooking at a station. All of it reuses the backpack
(`Backpack*.cs`: slots, item models, cards, amount badge, two-hand split, eat at the mouth, the "no" feedback,
`Toast` notices) and the look of `docs/DESIGN_LANGUAGE.md`. Decisions taken by Izimzizi are marked **(decided)**.

**One rule runs through all three parts (decided):** taking something in the hand changes nothing in the game. The
game only acts when the item reaches its goal (the bag, the pot). Letting go anywhere else sends the item back where
it came from.

## 1. Design

### Floor items

- Two ways to take an item, both always on, no setting **(decided)**: bend down and grip it, or point a hand at it
  from up to about 2 m (it highlights) and grip to pull it into the hand.
- In the hand it can be turned and looked at. The game has not picked it up yet.
- Stowing picks it up **(decided)**: over the shoulder into the bag, or into the open bag in front of you. Only then
  is the game's pickup request sent.
- Letting go anywhere else puts the item back where it was lying **(decided)**.
- Bag full: the "no" feedback at the stow moment, and the item goes back to its place.
- The game's interact button keeps working as today.
- Not in the first build: eating an item straight off the floor (the game only eats from the bag).

### Shelves (every shop that has them)

- Reach to a shelf item: the backpack's item card (name, description, price with the coin icon).
- Taken the same two ways as a floor item **(decided)**. A 3D copy comes into the hand; the shelf keeps its item.
- A grab takes one. For more, grip the copy with the other hand and pull apart, as when splitting a stack from the
  bag: the pull distance sets the amount **(decided)**. The amount badge shows how many, the card the total price.
- Stowing buys **(decided)**. Nothing is paid before that.
- Letting go anywhere else: the copy flies back to its shelf, nothing is bought **(decided)**.
- Not enough coins, or bag full: the "no" feedback and the copy flies back.

### Cooking

- Walk up to the station. No flat menu shows. The pot is the menu.
- Ingredients are grabbed from the bag (or are already in the hand) and dropped or thrown into the pot. The game's
  own splash, sound, smoke and chef reaction play. Up to five, as in the flat game.
- What may go in is the game's decision for that station, asked item by item (`CookingStall.GetItemAmount`). At a
  station, the ingredients it accepts look normal in the bag and everything else is dimmed; a dimmed item thrown at
  the pot bounces off with the "no" feedback and goes back where it came from.
- Kitchen-only ingredients: in Remy's realm kitchen only ingredients taken in that kitchen may be cooked. They go
  into the bag, so at that stove they are the undimmed items. A tray beside the pot is only needed if the recording
  shows some of them in the game's separate pantry store.
- Above the pot: the ingredients that are in, as small items in backpack slots. Grab one back out to remove it.
- When the ingredients make a known recipe, the meal's name and stars show on a card by the pot.
- Fuel is automatic, as in the flat game **(decided)**. The station shows the coal cost and how much coal you have,
  with the icon and number of the flat Start Cooking button. With no coal the start control refuses with the "no"
  feedback and the game's own message as a notice.
- Start **(decided)**: stir the pot with a spoon. Every pot gets a spoon of our own, on all station models (none has a
  knob or a spoon of its own), and stirring starts the cook. The flame uses the game's start-cooking sound. How much
  stirring it takes is tuned in the headset.
- Result: the game puts the meal in the bag the moment cooking ends. The meal appears on the station as a 3D
  object; taken, it is a normal held bag item; left alone, it flies into the bag after a few seconds. Stars and
  "new recipe" come as a notice. The game's camera scene is skipped.
- Cook book **(decided)**: a recipe book on the station, opened to a page of known recipes. Tap a recipe = its
  ingredients get a marker in the bag and are added by hand. Hold a recipe = the pot is filled by the game's own
  Autofill.
- Cook again **(decided)**: after a meal a prompt on the pot refills the same ingredients if you still have them.
- Crafting and the other stations follow this model later **(decided)**.

## 2. What the game's code says

Read in `.decomp/`. Everything here is proven from the code unless it is in the "still unproven" list of section 3.

**Floor pickup**

- `Mdl.Navigation.PickUpAction` (an `AnimatedPlayerAction`): `CanQueueTask(PlayerAvatar, GameObject)`, then
  `ExecuteAction` plays "Collect", waits for the action frame and calls `Client.PickUpItem` (backpack items; chosen by
  `ItemExtensions.IsBackpackItem`), then `DisplayPickUpGizmo` shows "+n" at the spot (red when the bag is full).
- The transaction is `Meta.PickUpItem`. Its request holds only `GridID`, `GridObjectID`, `GridObjectItemID` and
  `ByPetID`: no player position. It checks the grid object, sharing and expansion rules and
  `ContainerInventory.CanAddItem`. Companions pick items up from a distance with the same transaction
  (`PetItemPickupPerk` -> `TransactionServiceClient.PickUpItemAsync`). `Meta.PickUpListItem` is the same for items
  that go into a list store instead of the bag; `Meta.PickUpContainerItem` has `AllowBackpackOverflow`.
- `Mdl.Activities.AutomaticPickup` is for drops that fly to the player by themselves (mining, digging, harvest).
- `Definitions.Items.Item` is a struct: methods taking one can't be patched (see `Backpack.Gains.cs`).

**Shelves**

- `Mdl.Buildings.ShoppingStall : Stall` runs the shops with stall shelves. `Shelves` (the spots) and `shelfItems`
  (the objects; shelf i is the `ShopSlot` with `SlotId` i), `OnShelfClicked(GameObject)`, events
  `StallShelfInteractionEvent` / `StallShelfHoverEvent` (`StallShelfInteractionEventArgs`), `GetShop()`, `ShopName`,
  `GetShopData`, `RefreshCost`, `AreShelvesShown`.
- The shop definition has `IsDispenser` and `RestrictItemsToCurrentScene`, and the shelf panel has "free" and
  "collect" texts for dispensers: the form of Remy's free shelves (section 3).
- A second shop system exists: `StoreShelf : StoreDisplay : Display` (`SlotPositions`), bought through
  `DisplaySlotData`. Scrooge's store uses it.
- Buying: `BuyItem(GameObject shelf, int amount, CancellationToken, bool)` -> `TransactionServiceClient.
  ShopBuyItemAsync` (`Profile.CanAddItem`, price from `ItemPriceDatabases.TryGetPrice`).
- The flat side: `Mdl.Ui.RemiShopMenu` listens to the two shelf events and shows `GardeningStallShelfItemInfoContent`
  (amount and price); `ItemAmountSelector` is the amount control.

**Cooking**

- `Mdl.Buildings.CookingStall : Stall`. `_cookingPot` (Transform), `State` (`CookingStallState`:
  PlayerCookingStation / CookBook / Pantry), `IsTutorial`, `StartCookingClosesMenu`, `EndFlowMealPosition` and the
  other `EndFlow*` spots, `EndFlowResultPopup`, `featureOverride` (`ICookingStallFeatureOverride`: `IsValidItem`,
  `GetExtraAmount`, `CanStartCooking`), `selectedIngredients`, `previouslyMadeMeal`, `SelectedRecipe`.
- The game already has a physical way in, made for phones: `AddIngredient(Item, isDragging, ct)` spawns the item's
  prefab (`MdlAddressables.InstantiateAsync`) on layer "CookingMiniGame", `Update` follows the touch, `DropIngredient`
  -> `CookingDragAndDropSettings.CheckPot(Rigidbody)` (fields force, magnet, catchDistance, catchLerp, inRadius,
  inOffset, surface, target, smokeVFX, splashVFX, potSmokeVFX, sfxIngredientHitPot) -> `SuccessCallback` ->
  `OnIngredientsChanged` (chef animations) + `VibrationsManager.TriggerMediumImpact`.
- By code: `AddIngredientImmediately(Item)`, `RemoveIngredient(Item, index, animate)`, `RemoveAllIngredients`,
  `GetChosenRecipeFromIngredients()`, `CanStartCooking`, `SelectedIngredientList`.
- Start: `CookWithIngredients(ct)` -> `TransactionServiceClient.CookWithIngredientsAsync` with the stall's
  `InteractingPlayerAvatar` (so the stall must be in its interaction). Refusals: NotEnoughIngredients 3,
  NotEnoughMana 4, NotEnoughCombustible 5, InvalidIngredients 6, InventoryFull 7, NotAllowed 8. Then the result
  scene (`ResultAnimation`: camera move, meal model at `EndFlowMealPosition`, result pop-up). The meal is added to
  the bag by the transaction itself.
- Allowed ingredients: `CookingStall.GetItemAmount(Item, ItemState)` = 0 when `featureOverride.IsValidItem` says no,
  else `ProfilePlayer.GetItemAmount(item, state, includePantry: true)` + `GetExtraAmount`. That count includes home
  storage and the other player inventories, so an answer above 0 does not mean the item is in the bag. The flat list
  (`CookingIngredientsContent`: `_allIngredientItems`, `_allAllowedIngredients`, `ingredientState`, `_pantry`,
  `_showBackpackItems`, `GetAvailableIngredients`) is built from it.
- Stores: the transaction takes ingredients from the backpack, home storage, other inventories and the pantry
  (`ProfilePlayer.Pantry`, a `ListInventory`, id 2, one `CompatibleItemType`). `ItemState` can hold a
  `SceneRestriction`; a station's item data can hold `CookingStationInteraction` (`RestrictMealsToCurrentScene`,
  `NoCombustibleSpent`, `StartWithIngredientsTab`).
- Fuel: `Definitions.Activities.CookingData.CombustibleItemID` / `CombustileAmount`, taken by the transaction. The
  flat cost is on `Mdl.Ui.CookingStation` (the UI class): `_coalCost`, `_cookButtonIcon`, `_cookButtonAmount`.
  `CookingMenu._flameBuffCounter` is a cooking buff ("x N"), not fuel.
- Flat flow: `CookingMenu` (`OnPush`, `OnFocusIn`, `StartCooking`, `OnCookingStarted` which closes the menu only
  when `StartCookingClosesMenu` is set, `OnCookingCancelled`, `OnSkipCookingResultChanged`) owns a
  `Mdl.Ui.CookingStation` (`StartCookingTask` -> `CookingStall.CookWithIngredients`, `OnAutofillClickTask`,
  `SetIngredients`, `RefreshCookingButton`) and `CookingHistoryContent`.

## 3. What build A's recording proved

One walk on 2026-12-23: the Peaceful Meadow, Goofy's stall, Scrooge's store, Remy's realm kitchen, a stove at home.
Everything here was read from that recording unless it says "inference".

### Floor items

- A floor item is a scene object under its level grid (`.../Village04Grids/<level grid>/<prefab>(Clone)`; in a realm
  under the realm's root), layer 10 `GridObjects`. On its root: `ItemScript` (the item), `GridObjectScript` (`GridID`,
  `GridObjectID`, `GridObjectItemID`, cell, state), `PlayerTaskCollider` and one collider (sphere radius 0.4 to 0.45
  for soil and soft wood, capsule for the clothing bag and the fish).
- The amount is in the grid state: `ItemAmountState.Amount` (soil 2, the dropped fish 4). A single soft wood had a null
  state (inference: null means 1). A bag of clothing holds `ItemAmountState.State.ConsummableData` (`ItemID`, `Amount`).
- `GridObjectID` goes above 2^31 for things lying in a realm (2147483651): never keep it in an `int`.
- Thrown out of the bag, an item has the same classes, ids and `PickUpAction`. The clothing bag also carried
  `RewardSpawnAnimation` (its prefab has it) and `BoingScaleEffect`.
- All 15 item kinds seen loaded their prefab without a slow frame, and the objects carry their own renderers. Their
  meshes are not readable: show the object or its prefab, never read vertices. Each has a `Grass Mask` child (a 1 m
  quad, material `Unlit/GrassMask`) that must be off in the hand. Sizes: soil 0.41 x 0.22 x 0.47 m, soft wood
  0.80 x 0.15 x 0.88 m, bream 0.47 x 0.41 x 0.74 m.
- `PlayerTaskCollider`'s action tells the kinds apart: `PickUpAction` (task `PickUp`) for materials and dropped items,
  `CollectLootPresentAction` for loot chests. Flowers showed no action there, yet `PickUpAction.CanQueueTask` was
  asked about them and said yes: a `Flower` hands its pickup task out through `Flower.GetTask()` while it has
  something to give (from the code).
- `PickUpAction.CanQueueTask` said yes 13 times, 0.08 to 1.46 m from the character. The bag changed 0.3 to 0.7 s after
  the task ran. All four pickups went to the backpack.

### Shelves

- Goofy's stall: `ShopName` GardeningStall, menu `GardeningStallMenu`, `IsDispenser` and `RestrictItemsToCurrentScene`
  false. Remy's shelves: `RatatouilleRealmDispenser01` to `03`, menu `RemiShopMenu`, both flags true.
- Six shelves each, `Shelves/Element_01` to `06`. The shelf index is the `ShopSlot.SlotId`, not the element's number:
  at Goofy's stall shelf 0 is `Element_04`.
- Every filled shelf holds a real object with an `ItemScript`, its renderer (mesh not readable), a disabled collider, a
  `BoingScaleEffect` and a fitted scale (0.65 to 1.0). It is a child of its spot; the click lands on the spot, which
  has its own `BoxCollider`.
- A slot: item, amount (-1 = no limit), `HasLimit`, currency 80000000 `StarCoin`, price. Goofy: seeds unlimited at 1
  to 10 coins, crops up to 10 at 3 to 66. Dispenser slots still list a price; the panel shows 0 and 99 at most.
- A stall whose shop has no data (its building is locked, inference) still has its six spots, all empty.
- A buy: shelf event `StallShelfInteractionEvent` (at Goofy's stall also `OnShelfClicked`; Remy's shelves never called
  it), the panel 0.2 s later, then on Buy the bag and the coins change in the same frame and the panel hides.
- Food from a dispenser gets the item state `SceneRestriction` 1540000043 (`Worlds!Ratatouille`) and its own bag slot,
  apart from unmarked food of the same kind. Leaving the realm took it out of the bag, the meal cooked there included
  (`MealData.SceneRestriction`).
- Scrooge's store is the other system: `StoreShelf` (four `SlotPositions`) and `StoreStage`, items with
  `DisplaySlotData`. Looking at one runs `InteractWithDisplayAction` on the item and opens a `DialogueMenu`.

### Cooking

| | Realm stove 40001076 | Home stove 40000498 |
| --- | --- | --- |
| `State` | PlayerCookingStation | PlayerCookingStation |
| `featureOverride` | null | null |
| `RestrictMealsToCurrentScene` | true | false |
| `NoCombustibleSpent` | true | false |
| `StartWithIngredientsTab` | true | false |
| `StartCookingClosesMenu` | false | false |
| `NeedEmployee` | true (Remy) | false |
| `_cookingPot` from the root | (0, 1.173, 0) | (0, 1.173, 0) |
| `EndFlowMealPosition` from the root | (0, 1.175, 0) | (0, 1.175, 0) |
| Pot shown while idle | yes | no: `ToEnableWhenInteracting` shows it |

- `CookingDragAndDropSettings`, the same on all five stations seen: force 1000, magnet (5, 7), positionMultiplier
  (2.5, 1.4), cameraDistance 2, catchDistance 0.5, catchLerp 10, inRadius 0.21, inOffset 0.05; surface and target are
  both `Pot_Top2`, 0.33 m above the pot's origin.
- Parts: `Pot01_High`, `Pot_Top2` (the soup), flame meshes, `HobLight`, steam and bubble emitters. The stove bodies are
  merged meshes.
- The survey looked at all 51 cooking stations in 2.4 s. No part is named like a knob or a spoon. One has a lid
  (`EggCookingStation_Lid`), one an animator (`WitchOven`). 37 of 51 have the standard pot `Pot01_High`; the others
  have their own, such as `CookingWok` (7) or an alchemy pot (3).
- The interaction moves the character to the station's `AvatarPosition` (0.92 m from the realm stove, 0.765 m from the
  home stove) facing it, and the head goes along. Walking is off, `IsBusy` is on, control maps 9 (Cooking) and 32
  (CookingStall) are on.
- `CanStartCooking` is true from the first ingredient that makes a meal; `SelectedRecipe` may stay empty.
- One cook at home, from `OnCookingStarted`: bag changed after 0.25 s (ingredients, coal and meal together), meal model
  seen at `EndFlowMealPosition` after 1 s, then the menu closes and `NewRecipePopup` opens. The cooking menu comes back
  after it.
- Bag full: `InventoryFullMenu` opens instead. Backing out keeps the ingredients in the pot. Making room there drops
  the chosen stack on the floor by the stove.
- Allowed ingredients: the realm stove listed only the marked food (24 apples held, 5 of them marked: 5 with the
  menu's `ingredientState`, 24 without). So `GetItemAmount` must be asked with the menu's state. The home stove listed
  every ingredient in the bag. The pantry store was empty at both.
- Fuel: coal 31700017, one a cook at home, none at the realm stove.
- Autofill sets `SelectedRecipe` first, then adds the ingredients one by one 0.3 s apart. Halfway through, the
  ingredients can already make another meal: wait until autofilling is over.

### Cost

The file reached 0.6 MB of its 4 MB. The recorder's slowest single calls took up to 17 ms (planned: 1.5 ms a frame).

### What build B's test added (2026-12-23)

- Works: far pickup, buying from a shelf (3 and 96 at once), the way back. All 14 grabs were made by pointing.
- Second cook: the bag changed 0.12 s after `OnCookingStarted`, the meal model stood at `EndFlowMealPosition` by
  0.81 s, `NewRecipePopup` came at 1.1 s with the game's own camera. The cooking menu comes back after it.
- The character is drawn as usual while the menu is open and hidden only during the result scene.
- Spoon: item 31201214 (`RLM_AliceIP_Alic_010_Spoons`) is one spoon, 0.38 m long, one mesh, its bowl at -z.
- Faults, all with a proven cause:
  - The backpack stopped opening: a material kept only by the mod was destroyed by the game's clean-up of unused
    assets, and `??=` doesn't see that. Five of five openings failed there. That an area change triggered it is an
    inference; the new bag was not the cause.
  - Ground stacks showed 1: the interop reads an `int?` of the game wrongly. `ItemAmountState.amount_` is now read
    where it lies.
  - Items hung in the air beside the fist: the hand was at the middle of the item's box, where these meshes have
    nothing (5.1 cm to the nearest surface for soil, 5.2 for soft wood, 3.3 for a daisy). Bag items are held the same
    way but drawn 6 cm large, so the gap is millimetres.
  - Black round petals, with [Camera] `UiAntiAliasing2` Off: the second drawing that makes an item solid in the UI
    picture ignored the shader's cut-out (maps texture, green under 0.5).

### Still unproven

- a full bag or missing coins at a pickup or a buy; a purchase at Scrooge's store (recorder)
- the cooking transaction without coal; a stove outdoors, a wok, an alchemy pot (recorder)

## 4. Builds

| Build | Holds | Test |
| --- | --- | --- |
| A | Recording only, done (section 3) | Walked on 2026-12-23 |
| B | Floor grab and shelf grab, stow to pick up or buy (section 5); recorder for C | Floor items, two shops, a cook |
| C | Build B's faults fixed; pot: add, remove, allowed items, recipe card, fuel, start, result (section 6) | Section 6 |
| C2 | Build C's faults fixed; the crate of ingredients (section 7) | Section 7 |
| C3 | The crate's ingredients roll and are pushed by the hands; faults found in C2's log (section 8) | Section 8 |
| C4 | C3 showed no spoon and no crate at a stove visited before the bag was opened (section 9) | Section 8's route |
| C5 | A crate of one size; walking while cooking, and an end when too far away (section 10) | Section 10 |
| C6 | Thinner boards and a plank box; the crate finds a free spot; the legs walk (section 11) | Section 11 |
| C7 | The ingredients float in the pot instead of slots above it (section 12) | Section 12 |
| D | Cook book, cook again, fixes from the list | A few meals in a row |

Every VR form here gets a setting that brings the flat menu back, and falls back to it by itself when it fails.

## 5. Build B as built

`Backpack.Goods.cs` (what can be taken, and the game's answers), `Backpack.Grab.cs` (hands, stow, requests).
`[UI] HandPickup`, on by default; off, the mod behaves as before. First person only, and not while mounted or in a menu.

**From the code**

- Ground items come from the game's own event `GridScript.OnGridGameObjectAdded`. If a grip ever finds an item the list
  missed, a search by colliders twice a second takes over and the log says so. Stalls come from `ShoppingStall.Start`.
- May it be taken: the item's task is `PickUpAction`, `PlayerTaskDefinition.CanQueueTask` says yes (no distance in it)
  and `ItemExtensions.IsBackpackItem`. `AutomaticPickup` drops are skipped.
- Stowing a ground item sends `Client.PickUpItem` with the grid, object and item ids, as `PickUpAction` does.
- Stowing a shelf item calls `ShoppingStall.BuyItem(Shelves[shelf], amount, ct, false)`. By the code it needs neither
  the stall's interaction nor its panel, so there is no step that opens the flat panel.
- The most a pull can set: the slot's limit, the coins held (`GetCurrencyAmount`) and `Profile.CanAddItem`.

**Ways it differs from section 1**

- The hovered item is not grown or moved, since it is the game's object: a ring in the bag's slot look goes round it,
  with its card (since build C a thin ring, `[UI] PickupRing`). Pointing has no line-of-sight test.
- Not enough coins or no room is the game's refusal at the stow, not a check before the grab.
- No answer in 10 s counts as a refusal.

**Temporary sliders** (VR settings, "Pick up by hand"): near reach, far range, pointing cone, pull-in time, stow zone,
fly-back time, place in the hand.

**Recorder** (record only, `BepInEx/dreamlightvr_pickup_record.txt`): Scrooge purchases, stations and pots of new kinds,
cooks, and one search of the item database for spoons half a minute after the bag has loaded.

**Test route** (walked; unproven parts in bold)

1. Meadow, first person: grip an item at your feet, turn it, let go: it flies back.
2. Grip it again, let go **over your shoulder**: it is in the bag.
3. Point at one 2 m away, grip, stow it: **does the game accept a far pickup?** Then the same with **a flower**.
4. Bag out: stow one **over the open bag**. If you can, one with a full bag: **the "no" and the way back**.
5. Goofy's stall: hover (card, price), grab one, let go beside it, grab again and stow: **the first buy by hand**.
6. Grab one, pull apart with the other hand, stow: **amount and total price**. Buy one **from 2 m away**.
7. Tune the "Pick up by hand" sliders while holding an item.
8. Scrooge's store: buy one cheap thing the normal way (recorded).
9. An outdoor stove, and a wok or alchemy pot if you have one: cook once with Autofill, once by hand (take one
   ingredient back out), and press start once without coal (recorded).
10. Remy's realm kitchen: take one from a free shelf by hand: **"free" on the card, kept apart in the bag**.

## 6. Build C as built

**Fixes** (causes in section 3)

- Kept materials carry `HideAndDontSave` and are made again when gone (`UiLook.Disc`, `Util.Keep`). The log has a line
  for each outfit change and each bag-out: model, handle, slots, how often the material was made.
- `Backpack.Hold.cs`: the hand holds the item's surface on the line out of the palm nearest the item's middle. Thin
  there: in the middle of the fist. Thick: resting on the palm. The fingers close round it, for bag items too. The
  game keeps most meshes only on the graphics card, so they are read back once each. If that fails, the hand goes to
  the middle of the nearest part. The `Pickup: took` line says which it was.
- `Backpack.Cutout.cs`: the solid drawing takes its shape from the maps texture.
- The amount pull is slow for the first few and then grows; a thin ring replaces the cloud round world items.

**The pot** (`Backpack.Pot.cs`, `Backpack.Pot.Cook.cs`; `[UI] HandCooking`, on; first person; needs the backpack)

- At a stall in state `PlayerCookingStation` that isn't the tutorial's, `CookingMenu` stays open at no size with its
  canvases off. The mod then doesn't count it as a menu, so the bag and the hands work. Only B reaches the game.
- Add: `AddIngredientImmediately`, then the drop path's splash (`sfxIngredientHitPot`, `Success`). Five at most, the
  number in `AddIngredientTask`. Remove: `SelectedIngredientItem.OnRemoveClickHandler`.
- Allowed: the item is in the menu's list, carries the kitchen's mark if the menu asks for one, and `GetItemAmount`
  with the menu's `ingredientState` is above what is already in.
- Card: name and stars only when the flat menu shows its result picture (a recipe you know), else "Unknown dish".
  Coal: cost and amount held, with the flat button's icon; nothing where the flat button shows none.
- Start: `CanStartCooking`, then `CookingMenu.StartCooking`. A refusal shows the reason from `TryCookWithIngredients`.
- Result: the game's own "skip cooking result" value is set for the one cook and put back, never saved. It has no
  effect on a **new** recipe: there the game's camera scene and pop-up still show.
- The meal shows at its real size at `EndFlowMealPosition`. It is in the bag already; taking it holds that bag item.
- The way back: the "Flat menu" button, `HandCooking` off, or any error in the pot.

**Left out**: eating or using items at a stove (the game is busy with the cooking); a throw beside the pot returns to
the bag instead of dropping on the ground; cook book, Autofill and cook again (build D, in the flat menu until then).

**Temporary sliders** (VR settings, "Pick up by hand"): ring, amount growth, pot width, spoon turns, length and lean,
slot height, card place, meal delay.

**Test route** (walked in part; unproven parts in bold)

1. Backpack out, away, out again in the valley, inside a house and after changing the bag: it opens each time.
2. Point at soil or wood: only a thin ring. Grip it: **it sits in the palm, fingers round it**, with the real amount.
3. Grip a yellow or red flower, then look at it in the bag: no black round the petals.
4. Goofy's stall: pull one apart, slowly, then far. Is 2, 3, 5 easy to hit? Point at nothing: no ring.
5. Reach right up to an item to grip it; stow one **over the open bag**. Neither has been tried yet.
6. Home stove, press A as always, then take the bag out: **no flat menu, other items dimmed**. Drop one ingredient in,
   throw one in, throw a wrong item: it comes back.
7. Grip one above the pot: it comes out into your hand. Put it back.
8. Grip the spoon and stir until the ring is full: **a known meal, no camera scene**. Take it; next time leave it.
9. Stir with an empty pot (refused), touch "Flat menu", leave with B; then **B from the pot**.
10. Remy's realm kitchen: **only its own food undimmed, no coal**. An outdoor stove or a wok if you pass one.

## 7. Build C2 as built

**What build C's test showed** (2026-12-23), with causes

- Items were still held by air: no mesh could be read back (5 of 5). Unity's `GraphicsBuffer.GetData` calls
  `Il2CppSystem.Object.GetType()`, which this game's build doesn't have; the fallback was the empty middle again.
- Black beside petals and leaves: the shader `PBR/PBR Wind` bends them in its vertex step (`_USEWINDHIERARCHY_ON`: wind
  noise and a table of pivots). The solid second drawing doesn't, so it lay beside them. The cut-out mask also had no
  smaller copies (mip levels), so it was off on small items.
- The spoon lay over the soup: it was drawn in the UI picture, which is laid over the finished world and tested only
  against the world's saved depth. That the soup is missing from that depth is an inference.
- Works: bag after an area and an outfit change, near grip, stowing over the open bag, buying, a full bag's refusal,
  adding, stirring, two cooks of new recipes. B: the hidden menu doesn't react by itself; our own call of its exit does.

**Fixes**

- The mesh is read with `InternalGetData`, which exists and needs nothing missing. If that fails, the item is drawn in 40
  thin slices along each axis into a small texture and read back; the log says which way it was.
  `.decomp/tools/missing.ps1 <dll>` (local) lists every call of the mod that ends in a method the game doesn't have.
- Items in the hand and the bag use a copy of their material without the wind keywords (the shader has that version);
  the mask has its smaller copies and fades out on the solid side.
- The spoon is drawn with the world. Gripped, it follows the hand freely; stirring counts while its bowl is in the pot's
  opening and in the soup; let go, it glides back to its rest.
- Items in the bag are no longer dimmed at a stove. A refused one still gets the "no" and comes back.

**The crate (decided)** (`Backpack.Pot.Crate.cs`)

- One loose model of each ingredient whose `GetItemAmount` with the menu's `ingredientState` is above 0, in the menu's
  order. That count covers the bag, home storage, the other inventories and the pantry.
- Added by item (`AddIngredientImmediately`), without a bag slot. The game takes it from its stores when it cooks.
- Grip at one or point and grip. The card shows its name and how many are left. Let go elsewhere, it flies back. One
  taken out of the pot goes to the crate too.
- Up to 15 kinds a crate, three crates; the log says how many kinds were left out (they are in the flat menu).
- Built in code: floor, slatted sides, four posts down to the floor you stand on. Browns of our own, as
  `docs/DESIGN_LANGUAGE.md` says nothing about wood. The recorder looks for a crate among the game's own models (`PROP`).
- Not in it: it doesn't look for walls or furniture where it stands; ingredients with no model are left out.

**Test route** (unproven parts in bold)

1. Soft wood, then a yellow flower: point and grip. **Your hand is on a stick, on the stem; no black by the leaves.**
2. Pick up something that lies there as a stack: **the number is right**. Look at flowers in the bag: no black.
3. Home stove, press A: **a crate on your left with loose ingredients**. Move it with the sliders if it is in the way.
4. Grip one in the crate, point at another and grip: card with name and "left". Let one go beside: it flies back.
5. Drop one in the pot, throw one in, add one from the bag. **Take one out above the pot**, let go: back to the crate.
6. The spoon: **the soup covers its bowl; lift it right out, dip it in again**, let go in the air: back to the pot.
7. Fruit Salad again (two apples) and stir: **no camera scene this time. Take the meal in your hand.**
8. Touch **"Flat menu"**, leave with B, start again: the pot is back.
9. Remy's realm kitchen: **the crate has only that kitchen's own food, no coal**.

## 8. Build C3 as built

**What build C2's test showed** (2026-12-23), with causes

- Works: the mesh is read back (44 of 44 grabs), crate, pot, taking out, spoon, a known recipe without a camera scene.
- A known recipe was called new: we read the flat menu's result picture. Now the game's cookbook is asked
  (`Cookbook.IsRecipeUnlocked`).
- A cook with a full bag was given up when the game's menu for it closed. By the code the meal comes after that: the call
  goes through `InventoryFullInterceptor`, which opens `InventoryFullMenu`, takes its answer and sends the same call
  again. We now wait 5 s after the menu closes, and the game's skip setting stays ours until the cook is over. That the
  setting going back too soon caused the camera scene is an inference.
- Freezes of 93 to 289 ms: the cut-out masks, counted for a million pixels with calls into the game. Now spread over
  frames with the counting on another thread; until it is ready that item has no fill. The log has the longest step.
  The loops that look for the item's surface in the hand no longer call into the game per triangle either.
- A stove with nothing to cook with showed no crate: now an empty one with a note.

**The rolling ingredients** (`Backpack.Pot.Roll.cs`)

- A scene of its own with its own physics, stepped by us each frame (about 90 steps a second, at most 4 a frame), in the
  crate's space and in real metres. Nothing of the game can touch the items, nor they the game.
- Each kind has one convex hull of up to 72 corners from its own mesh; thin ones and those that can't be read, a box.
- Up to three of a kind (`PotCrateEach`), as many as you have, 45 in all. They fall in and settle before they are shown.
- The drawn hand's palm, fingertips and half way to them push, at most `PotCratePush` fast. Not while that hand holds
  something, and not for 0.35 s after it lets go of one. The spoon and held items don't push.
- Let go over the crate it falls in with the hand's speed (at most `PotCrateSpeed`); elsewhere it flies back and falls in
  from just above. One that is out of the crate or under its floor flies back.
- When all lie still and no hand is near, nothing is computed.
- Way back: `PotCrateRoll` off = one of each kind, lying still. If the physics fails it does that by itself and logs it.

**The crate's look**: the game's wooden box (of item 31500497, 0.76 x 0.39 x 0.83 m, open on top, a flat floor inside)
scaled to what lies in it, on a stand of ours. `PotCrateLook` Built = our slatted crate. The others looked at offline:

| Model | What it is |
| --- | --- |
| Wicker basket | Closed, a lid on top |
| Market basket 01, basket 010 | Shallow oval bowls: items would roll out over the rim |
| Market basket 04 | A tall vase shape |
| Fruit basket 004 | A bowl with its fruit in the same mesh |
| Picnic basket 01 | Looks closed |
| Crate 01, vegetable crate | Their meshes weren't in the bundles that were exported: not seen |

**Unproven until the test**: everything about how it feels and what it costs (the log has `Crate:` lines, once a second
while something moves), the hulls, the game box's look with its own material, the full bag, the empty crate.

**Test route** (unproven parts in bold)

1. Home stove, press A: **a wooden box on your left, ingredients lying loose on each other**, up to three of each.
2. **Push them with an open hand, slowly and fast; dig in.** Do they roll right, too light, too wild? Sliders: "crate: ...".
3. **Push one over the edge: it flies back.** Grip one, let go over the box: it falls in. Throw one away: it flies back.
4. Take all of one kind: the box shows fewer as they run out; the card has the real count.
5. Cook a recipe you know: **the card names it**, no "New recipe". **Take the meal in your hand.**
6. Fill the bag, cook, throw something away in the game's menu: **the meal still comes, no camera scene**.
7. Touch "Flat menu", leave with B, start again: **the pot is back**.
8. Settings: "crate: look" Built, then "crate: ingredients roll" off: **both change at once**. Put back what you like.
9. A realm kitchen without food: **an empty crate with a note**.
10. Pick up flowers and leafy things, open the bag: **no short freeze**.

## 9. Build C4: C3 with its parts in place

**What went wrong in C3** (2026-12-23, proven from the log and the code): the spoon, crate, card and button were all made,
but nothing put them in their place. That is done by `Backpack.Place`, which was hooked only when the bag came out for the
first time. In C3's session the stove came first (both visits before the hook), in C2's the bag. The fault is older.

- `Place` is now hooked as soon as something of the pot's, or an item in a hand, is there.
- The spoon, card, crate and button are guarded one by one: one that fails is left out for that visit, with its error in the
  log. Without the spoon or the button the flat menu comes. A failing crate is tried again with still items, then with
  the built crate, then left out; the bag still works.
- If nothing is put in its place within a second, the flat menu comes by itself.
- 2.5 s after the pot appears the log has a `Cooking: shown:` line: where each part is and whether a camera draws it.

## 10. Build C5 as built

**What build C4's test showed** (2026-12-23): everything is in its place, the loose ingredients felt good. 16 bodies, all as
hulls; 0.26 ms a frame on average while something moves (one frame of 33 ms, cause not known), no errors. The crate's size
followed its contents and the ingredients' size slider (0.45, then 0.56 m), which made no sense for loose things.

**The crate**: always `PotCrateWide` wide inside (0.45 m) and as deep as the game's box is for that width (0.24 m). It is
filled with one of every kind, then a second and a third while there is room to about the rim. If one of each doesn't
fit, they are made smaller by just that much (logged). At most 45 kinds; more are in the flat menu only.
`PotCrateSize` is gone.

**What holds you at a stove** (the game's code)

- `InteractWithStallAction.ExecuteAction` takes `PlayerNavigation.OverrideAllScope` and `OverrideControlMaps`.
  `BeginTemporaryOverrideAll` counts up and sets the walking agent's speed to 0 once.
- While it counts, `PlayerNavigation.Update` skips the control scheme, so nobody calls `ControlSchemesUtil.MoveWithAxes`.
  That call is the walking: it turns it on (`PlayerAvatar.PrepareMovement`), sets the agent's speed, and turns it off
  again (`ChangeMovementEnabled(false)`) when the stick is let go. Nothing else holds the character.
- The cook request (`CookWithIngredients.Request`) has the station, the ingredients and the bag, no place. The meal's spot is the
  stove's. `Stall.ResetInteraction` teleports the stove's cook (the employee), not you.
- So at the pot we make that call from the stick (`Backpack.Pot.Walk.cs`), with the game's own speed and walls.

**Built**: `PotWalk` (on): walk and turn at the pot, not during the cook itself or a pop-up. `PotLeaveAt` (2.0 m, 1.2 to 4):
your head farther from the pot than that ends it through the menu's own exit, with a notice. Pot, spoon and crate stay.

**Test route** (unproven parts in bold)

1. Stove, press A: the crate has a normal size. Take some out, use one kind up: **its size stays**.
2. Settings: "crate: size, width inside". Is 0.45 m right?
3. **Walk with the stick to the crate, round the stove, turn.** Take something there and carry it to the pot.
4. Stop and stir: **the meal comes as before**. Walk with the meal waiting beside the stove.
5. Put one thing in the pot, **walk away: at 2 m a notice comes and the cooking ends**. You walk on normally.
6. Go back and start again: **the pot is empty, nothing is lost**.
7. "walk while cooking" off: you stand still, as before.

## 11. Build C6 as built

**What build C5's test showed** (2026-12-23): size right, boards too thick; walking works, the legs only slide; the crate stands
relative to where A was pressed, not to where the game walks you; nothing keeps it out of a wall.

**The boxes** (`Backpack.Pot.Boxes.cs`). Measured from the game's meshes:

| Look | Model | Inside | Boards | At 0.45 m inside |
| --- | --- | --- | --- | --- |
| Game | wooden toy box, 0.76 x 0.83 m | 0.58 x 0.58 x 0.31 m | 6 cm, corners 9 cm | 5 cm, corners 7 cm |
| Planks | low plank box (furniture 40001246) | 0.41 x 0.28 x 0.14 m | ends 4 cm, sides 1.4 cm | ends 4.4 cm, sides 1.8 cm |

So the thickness is the toy box's own proportion. What is outside the hollow is now pressed together so that a board is at most
`PotCrateThick` (0.02 m; 0.08 = as the game has it). Planks is made a little deeper and higher than the model. Also looked at:
Crate01 (a closed shipping crate), StallBasket (a shallow bowl), LaundryBasket01 (laundry in the mesh), CrateAndBasket (a pile
in one mesh), FruitCrate (the plank box again).

**Where you stand** (`Backpack.Pot.Spot.cs`): the game opens the menu while `PlayerTask.MoveAvatar` ->
`PlayerAvatar.GoToPosition` still walks you round. `AvatarGoingSomewhere` counts that. The crate, our walking and the
distance rule start when it is over and you stand still.

**A free spot** (`PotCrateFree`, on): the stove's own `GridScript` is asked as `GridExtensions.VerifyConflicts` does for
furniture. Taken = off the grid, floor type Void, or layers Low, Medium or High there (the stove's own cells don't count). Between
you and the spot there must be floor. Order: the spot set, the other side, closer on each side, behind you; if none is free, the least
taken. Proven: what the grid's answers mean. Not proven: that fixed scenery of a realm kitchen is on the grid. The log has
`Crate: record` lines with colliders and walkable ground for the first six spots, only to compare.

**The legs**: `PlayerNavigation.Update` sets the animator's speed and the footsteps, but takes the speed as 0 while the stove's
override counts, unless `PlayerAvatar.numberOfGoTo` is above 0; then it takes the agent's velocity. `Backpack.Pot.Walk.cs` holds
that count one higher while the stick walks you, and turns the character the way it goes.

**Test route** (unproven parts in bold)

1. Remy's kitchen, press A from the far side: **the crate comes once you stand at the stove, on your right**.
2. **Are the boards thin now, and does the wood look right?** Slider "crate: boards at most".
3. "crate: look" Planks: **does the low box show**, do things lie and roll in it?
4. Walk and look down: **the legs walk**, with footsteps; let go: they stop. Walk sideways and backwards too.
5. At home, a stove in a corner with a wall on the right: **the crate stands on the left or closer, not in the wall**.
6. Furniture on both sides of a stove: **it finds what is free**.
7. A campfire or stove in the valley: **the same**.
8. Cook a meal and walk off: legs and walking are normal afterwards.

## 12. Build C7 as built

**What build C6's test showed** (2026-12-25): crate fine, legs walk. The corner stove is untested: furniture can't be moved
in VR yet (building mode needs a rework). Only the home stove was used, its set crate spot always free. The grid, the colliders
and the walkable ground agree there.

**Ingredients in the pot** (`Backpack.Pot.Float.cs`, `PotItems`: InPot, or AbovePot for the slots)

- The soup: the drop target `Pot_Top2` is a flat disc on the standard pot (0.46 m wide in the world, material
  `VFX_Cooking_PotTop`, its bounds have no height, so its place is the level). The Mulan stations have it as an empty
  object and a mesh `MulanCookingStation01_liquid` beside it. Found by that name, or `soup`, if it is flat, drawn and near.
  Pots with the soup in one mesh with the pot (alchemy pot, pirate station) keep the slots; the log says so.
- Opening = 0.92 of the soup's half width. An item is at most 0.74 of that long, so five discs fit side by side.
- `PotItemSize` 0.10 m, `PotItemDeep` 0.45 (the part under the soup). Laid with the thinnest side up.
- Moved by our own code, not physics: discs that keep off each other, the wall and the spoon; a swirl that follows the spoon; a
  spring up and down. First error: fixed places. Second: the slots for that visit.
- Dropped in, it shrinks or grows to its size there, dips and comes up. Cooking, all sink; a refused cook brings them back up.
- The hand takes what is nearest: an item's surface or the spoon's handle (from 13 cm above its bowl).

**Ending by distance** came at 2.3 to 3.2 m instead of 2.0: 0.3 s of waiting (against a slip of the headset's tracking) at a
run of 3.6 m/s is another metre. The wait is now only for the headset alone; is the character itself that far, it ends at once.

**Test route** (unproven parts in bold)

1. Home stove: no slots above the pot. Drop an apple in: **it dips, comes up and floats, its lower part under the soup**.
2. Throw one in, add one from the bag, up to five: **all five fit and keep apart**.
3. Hand near one: thin ring. Grip: **you hold that one**, the card changes. Let go over the pot: back in. Beside: to the crate.
4. **Take the spoon with items around it, and an item that lies against the spoon**.
5. Stir slowly, the other way, then stop: **they go round with the spoon and calm down**.
6. Sliders "pot: ingredient size" and "pot: under the soup".
7. Stir until it cooks: **they sink**, the meal comes. Take it by hand.
8. Items in, then run away: **it ends at about 2 m**.
9. "pot: ingredients" AbovePot: the slots are back.
10. Remy's or another kind of stove: **it floats there too, or shows the slots**.
