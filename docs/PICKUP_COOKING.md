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
- Not built: eating an item straight off the floor (the game only eats from the bag).

### Shelves (every shop that has them)

- Reach to a shelf item: the backpack's item card (name, description, price with the coin icon).
- Taken the same two ways as a floor item **(decided)**. A 3D copy comes into the hand; the shelf keeps its item.
- A grab takes one. For more, grip the copy with the other hand and pull apart, as when splitting a stack from the
  bag: the pull distance sets the amount, slowly for the first few **(decided)**. The amount badge shows how many, the
  card the total price.
- Stowing buys **(decided)**. Nothing is paid before that.
- Letting go anywhere else: the copy flies back to its shelf, nothing is bought **(decided)**.
- Not enough coins, or bag full: the "no" feedback and the copy flies back.

### Cooking

- Walk up to the station. No flat menu shows. The pot is the menu.
- A crate beside the station holds the ingredients it takes, as loose models that roll and are pushed by the hands
  **(decided)**. It has one normal size, whatever lies in it. One that falls out flies back.
- Ingredients are grabbed from the crate or the bag and dropped or thrown into the pot, with the game's own splash and
  sound. Up to five, as in the flat game.
- What may go in is the game's decision for that station, asked item by item. A wrong item gets the "no" feedback and
  goes back where it came from. Items in the bag are not dimmed at a stove: it looked bad.
- In Remy's realm kitchen only food taken in that kitchen may be cooked.
- What is in the pot floats in it as its own model; grab one to take it back out **(decided)**.
- You walk and turn as usual while cooking; too far from the pot, the cooking ends **(decided)**.
- When the ingredients make a known recipe, the meal's name and stars show on a card that hangs over the pot.
- Fuel is automatic, as in the flat game **(decided)**. The station shows the coal cost and how much coal you have,
  with the icon and number of the flat Start Cooking button. With no coal the start control refuses with the "no"
  feedback and the game's own message as a notice.
- Start **(decided)**: stir the pot with a spoon. Every pot gets one (no station has a knob or a spoon of its own), a real
  one that can be lifted out and dipped in again.
- Result: the game puts the meal in the bag the moment cooking ends. The meal appears on the station as a 3D
  object; taken, it is a normal held bag item; left alone, it flies into the bag after a few seconds. Its stars and
  "new recipe" are on the pot's card. The game's camera scene is skipped, for a new recipe
  too **(decided)**.
- The crate and the cook book float beside the stove, each on one big soft purple cloud of our own **(decided)**; they stay at their place.
- Cook book **(decided)**: a real book with pages that turn. A list of known recipes; a touch on
  one turns to its own page, which shows what goes in and has a button that fills the pot. No held touches.
- Cook again **(decided)**: after a meal a prompt on the pot refills the same ingredients if you still have them.
- Crafting and the other stations follow this model later **(decided)**.
- Every VR form here has a setting that brings the flat menu back, and falls back to it by itself when it fails.

## 2. What the game's code says

Read in `.decomp/`. Everything here is proven from the code unless it is in the "still unproven" list of section 3 or marked as an inference.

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
- Five at most: the number is in `CookingIngredientsContent.AddIngredientTask`. `SelectedIngredientItem.
  OnRemoveClickHandler` takes one out. `Cookbook.IsRecipeUnlocked` says whether a recipe is known.
- Recipes: `RecipesListContent.UpdateInfo` fills `_allRecipes` (`RecipeInfo`: known, favourite, visible, asked for by a
  quest, an order or as a gift). The filters are those flags, "can cook" and the meal types (`MealTypeTagItemData`). A
  recipe's `Ingredient` is one item, any of a kind, or a list; `IsIngredientValid` answers for an item. The realm stove
  narrows the ingredients, not the recipes.
- Autofill (`CookingStation.OnAutofillClickTask`) empties the pot, takes for each ingredient the valid items you have
  most of first, then by sell price, tries combinations until the game answers with that recipe, and adds them. It works
  on the flat page: the recipe selected there, its canvases and animations. `CookWithIngredients.ChooseRecipe` is the
  answer to "what do these make".
- A full bag: the call goes through `InventoryFullInterceptor`, which opens `InventoryFullMenu`, takes its answer and
  sends the same call again. The meal comes after that.
- The game's "skip cooking result" setting has no effect on a new recipe: its scene and pop-up always show.
- The recipe is learned with the answer to the cook (`CookWithIngredients.Response.ApplyThis` → `Cookbook.UnlockRecipe`).
  The scene and `NewRecipePopup` only show; the window also sets `CookingMenu.PreSelectedRecipeItemData` when it closes.

**What holds you at a stove**

- `InteractWithStallAction.ExecuteAction` takes `PlayerNavigation.OverrideAllScope` and `OverrideControlMaps`.
  `BeginTemporaryOverrideAll` counts up and sets the walking agent's speed to 0 once.
- While it counts, `PlayerNavigation.Update` skips the control scheme, so nobody calls `ControlSchemesUtil.MoveWithAxes`.
  That call is the walking: it turns it on (`PlayerAvatar.PrepareMovement`), sets the agent's speed, and turns it off
  again (`ChangeMovementEnabled(false)`) when the stick is let go. Nothing else holds the character.
- `PlayerNavigation.Update` also sets the animator's speed and the footsteps. It takes the speed as 0 while the override
  counts, unless `PlayerAvatar.numberOfGoTo` is above 0 (`AvatarGoingSomewhere`); then it takes the agent's velocity.
- The menu opens while the game still walks you round to the front: `PlayerTask.MoveAvatar` ->
  `PlayerAvatar.GoToPosition`, counted in `numberOfGoTo`.
- The cook request (`CookWithIngredients.Request`) has the station, the ingredients and the bag, no place. The meal's spot
  is the stove's. `Stall.ResetInteraction` teleports the stove's cook (the employee), not you.

**The furniture grid**

- `GridScript` (`IsOnGrid`, `GetFloorType`, `GetLayersForPosition`), found from a stove's `GridObjectScript.GridScript`.
  Floor type `Void` = no floor there. Layers of a cell come from what stands on it: Ground 1, Floor 2 (rugs), Low 4,
  Medium 8, High 16, Clear 32, Blocking 64. `GridExtensions.VerifyConflicts` judges furniture you put down by these.

**Limits of this game's build and its shaders**

- `GraphicsBuffer.GetData` calls `Il2CppSystem.Object.GetType()`, which the build doesn't have; `InternalGetData` works.
  `.decomp/tools/missing.ps1 <dll>` (local) lists every call of the mod that ends in a method the game lacks.
- The interop reads an `int?` of the game wrongly: `ItemAmountState.amount_` is read where it lies.
- A material kept only by the mod is destroyed by the game's clean-up of unused assets, and `??=` doesn't see that.
- `PBR/PBR` cuts out by its maps texture (green under 0.5). `PBR/PBR Wind` bends leaves in its vertex step
  (`_USEWINDHIERARCHY_ON`: wind noise and a table of pivots).

## 3. What recordings and models proved

From a walk through the Peaceful Meadow, Goofy's stall, Scrooge's store, Remy's realm kitchen and a stove at home, from the
logs since, and from the game's exported models. What isn't proven says "inference".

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
- The soup on the standard pot is `Pot_Top2`: a flat disc 0.46 m wide in the world, material `VFX_Cooking_PotTop`, bounds
  without height. On the Mulan stations it is an empty object, with the mesh `MulanCookingStation01_liquid` beside it.
  The alchemy pot and the pirate station have the soup in one mesh with the pot. On some stations its renderer is off.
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

- The character is drawn as usual while the menu is open and hidden only during the result scene.
- The hidden menu does react to B (`CookingMenu.HandleRedirection`): it takes out the last ingredient, and leaves once
  the pot is empty. Calling its exit leaves at once.
- Spoon: item 31201214 (`RLM_AliceIP_Alic_010_Spoons`) is one spoon, 0.38 m long, one mesh, its bowl at -z, the hollow
  open to +y, deepest 8.5 cm from the tip.
- The middle of an item's box is often empty: 5.1 cm to the nearest surface for soil, 5.2 for soft wood, 3.3 for a daisy.
- Something drawn in the UI picture isn't covered by the soup (inference: the soup isn't in the world's saved depth).

### Boxes and baskets among the game's models

| Model | What it is |
| --- | --- |
| Wooden toy box (item 31500497, 0.76 x 0.39 x 0.83 m) | Open, flat floor; inside 0.58 x 0.58 x 0.31 m, boards 6 cm, corners 9 |
| `FlowerBox_Empty` (furniture 40001246) | Low plank box; inside 0.41 x 0.28 x 0.14 m, ends 4 cm, sides 1.4 |
| `FruitCrate` | The same kind of plank box |
| Crate01 | A closed shipping crate |
| StallBasket, market baskets 01 and 010 | Shallow bowls: items would roll out |
| Market basket 04 | A tall vase shape |
| LaundryBasket01, fruit basket 004, CrateAndBasket | Their contents, or a whole pile, in one mesh |
| Wicker basket, picnic basket 01 | Closed |

### Still unproven

- a full bag or missing coins at a pickup or a buy; a purchase at Scrooge's store (recorder)
- the cooking transaction without coal; a stove outdoors, a wok, an alchemy pot (recorder)
- whether the fixed scenery of a realm kitchen is on the furniture grid

## 4. How it works now

### Taking and stowing

`Backpack.Goods.cs` (what can be taken, and the game's answers), `Backpack.Grab.cs` (hands, stow, requests). `[UI]
HandPickup`, on by default. First person only, and not while mounted or in a menu.

- Ground items come from the game's own event `GridScript.OnGridGameObjectAdded`. If a grip ever finds an item the list
  missed, a search by colliders twice a second takes over and the log says so. Stalls come from `ShoppingStall.Start`.
- May it be taken: the item's task is `PickUpAction`, `PlayerTaskDefinition.CanQueueTask` says yes (no distance in it)
  and `ItemExtensions.IsBackpackItem`. `AutomaticPickup` drops are skipped.
- Stowing a ground item sends `Client.PickUpItem` with the grid, object and item ids, as `PickUpAction` does.
- Stowing a shelf item calls `ShoppingStall.BuyItem(Shelves[shelf], amount, ct, false)`. It needs neither the stall's
  interaction nor its panel.
- The most a pull can set: the slot's limit, the coins held (`GetCurrencyAmount`) and `Profile.CanAddItem`.
- The hovered item is not grown or moved, since it is the game's object: a thin ring goes round it (`[UI] PickupRing`),
  with its card. Pointing has no line-of-sight test.
- Not enough coins or no room is the game's refusal at the stow, not a check before the grab. No answer in 10 s counts as
  a refusal.

### Held in the hand

- `Backpack.Hold.cs`: the hand holds the item's surface on the line out of the palm nearest the item's middle, because the
  middle of its box is often empty. Thin there: in the middle of the fist. Thick: resting on the palm.
- The game keeps most meshes only on the graphics card, so each is read back once (`InternalGetData`). If that fails, the
  item is drawn in 40 thin slices along each axis and read back; failing that, the middle of the nearest part.
- `Backpack.Cutout.cs`: a second drawing makes an item solid in the UI picture; it takes its shape from the maps texture.
  Its mask is counted on another thread, spread over frames, since at once it froze the game for up to 0.3 s. Items
  use a copy of their material without the wind keywords, or the solid drawing would lie beside the bent leaves.
- Kept materials carry `HideAndDontSave` and are made again when gone (`UiLook.Disc`, `Util.Keep`).

### The pot

`Backpack.Pot.cs`, `Backpack.Pot.Cook.cs`; `[UI] HandCooking`, on; first person; needs the backpack.

- At a stall in state `PlayerCookingStation` that isn't the tutorial's, `CookingMenu` stays open at no size with its
  canvases off. The mod then doesn't count it as a menu, so the bag and the hands work. Only B reaches the game.
- Add: `AddIngredientImmediately`, then the drop path's splash (`sfxIngredientHitPot`, `Success`). Remove:
  `SelectedIngredientItem.OnRemoveClickHandler`.
- Allowed: the item is in the menu's list, carries the kitchen's mark if the menu asks for one, and `GetItemAmount`
  with the menu's `ingredientState` is above what is already in.
- Card (`Backpack.Pot.Card.cs`): a small thing of paper that tells only of the pot: what is still to go in, what stirring
  makes, the meal that came out with its stars. Before the cook, name and stars only for a recipe you know (`Cookbook.IsRecipeUnlocked`), else "New recipe". Coal: cost and amount
  held, with the flat button's icon; nothing where the flat button shows none.
- The spoon is drawn with the world, so the soup covers its bowl. In the soup it belongs to the pot
  (`SpoonHold`, `PotHold.cs`): the bowl's hollow stays 3.5 cm under, goes where the hand would take it, inside the wall and a
  little behind (`PotStirThick`), and the handle runs through the fist, leaning on the rim at most. It comes out when the fist is
  9 cm higher than it was stirring, or 5.5 cm and quick (0.3 m/s) or with the bowl clearly over the soup. Out of the soup it lies in the hand as gripped
  and the pot is solid for it: in only over the rim. The drawn hand stays on the handle (`TouchStop.Hold`); more than 15 cm
  from the real one, the spoon goes to the hand's side of the wall, over the rim.
- The numbers were set on the recorded ways of four sessions: no part of the spoon in the wall, every real lift let go, one stir of 21 did
  (the spoon was nearly out of the soup).
- The pot's inside is read from the usual pot's mesh (`Pot01_High`; real metres): 0.186 wide at the soup, 0.197 at the rim, the
  rim 0.138 over the soup, the floor 0.27 under it. Another pot gets a round wall from its soup's width and a 5 cm rim.
- Let go in the pot, it glides to its rest; outside, it goes back over the rim. Let go faster than `BackpackThrowSpeed`, it flies
  off (`SpoonFly`) for a second, 3 m, or until it hits something, then back in an arc round the head and the book, into
  the opening from above. It can be caught. Something in its bowl flies as flicked. Let go while stirring, it is never thrown.
- The soup turns with the bowl (`SoupTurn`, `PotSoupTurn`) and rests about 1.6 s after. `Pot_Top2` is a flat round disc, its pivot
  in its middle, its picture still, its normals straight up, drawn solid: it is turned as a whole. Checked with the game's own compiled
  shader. The bubbles are effects of their own and stay. A pot whose soup is part of its mesh can't turn it.
- Start: `CanStartCooking`, then `CookingMenu.StartCooking`. A refusal shows the reason from `TryCookWithIngredients`.
- The game's own "skip cooking result" value is set for the one cook and put back once it is over, never saved. After a full
  bag's menu closes, the meal is waited for 5 s.
- The meal rises out of the middle of the soup with the game's splash and floats over the pot at its real size (`PotMealHigh`),
  not at `EndFlowMealPosition`: that is inside the pot, which stays on the stove here. The card moves up over it, the resting
  spoon is out of the way meanwhile, and it goes as soon as the next ingredients are on their way. It is our own model; it is in the bag already; taking it holds that bag item.
- New recipe (`Backpack.Pot.New.cs`): `ResultAnimation` is hooked by its address (its token argument is a struct, which
  Harmony breaks); at our pot it returns a finished task. The meal then comes as for a known recipe, 3 s longer, with "New
  recipe" and the stars on the card and the scene's music (`_mCookingMealRating`, `_mCookingSuccess`; at the end
  `_mCookingDone`). No hook, another stall or another meal: the game's scene runs, and the pot is back after it.
- Back at the pot from a menu of the game (that scene, a full bag): a B pressed within 0.8 s is the one that closed it and
  doesn't end the cooking.
- The meal is told of on the card alone. No note before your eyes (that one comes only when the card is missing), no pick-up
  note and no second flight from the hand (`MealShownAtPot`). The game's own picture of a given item (`UiRoot/World/GiveTaskInfo`, a
  `GardeningTaskInfo`: an icon and an amount) runs unseen: it doesn't bring the flat screen to arm's reach (`MealPictureUp`).
- Messages (`Backpack.Pot.Note.cs`), such as why something was refused, stand still in the world over the card, or over the cook book
  while you look at that. "Too far from the stove" stands 2 m ahead of you, as you are away from the pot then.
- The spoon, card, crate, clouds and floating items are guarded one by one: one that fails is left out or gets its simpler
  form. Without the spoon, or if nothing is put in its place within a second, the flat menu comes. `HandCooking` off
  brings it too, also in the middle of a visit. There is no button for it.
- What belongs to the stove holds still: its places and facings come once from the spot the game stands you on, never from
  the head. The card hangs over the pot (`PotCardHigh`), sways a little (`PotCardSway`) and rests while a hand is near; it
  can be read and touched from both sides.
- Left out: eating or using items at a stove (the game is busy with the cooking). A throw beside the pot returns to the bag
  or the crate instead of dropping on the ground.

### What is in the pot

`Backpack.Pot.Float.cs`; `PotItems`: InPot, or AbovePot for slots over the pot.

- The soup is `Pot_Top2` when it is drawn, else a flat, drawn object near it named liquid or soup. Its bounds give the
  level and the opening (0.92 of its half width). A pot without one keeps the slots; the log says so.
- An item is `PotItemSize` large, at most 0.74 of the opening's half width: then five discs fit side by side.
  `PotItemDeep` is the part under the soup. It lies with its thinnest side up.
- Moved by our own code, not physics, as five discs need no more: they keep off each other, the wall and the spoon; a
  spring moves them up and down. First error: fixed places. Second: the slots for that visit.
- Dropped in, one changes to its size there, dips and comes up. Cooking, all sink; a refused cook brings them back up.
- What counts as stirring (`Circling`, `PotStir.cs`): the bowl going round the middle of its own way, wherever in the pot. Its
  way over a third of a second must be round, not flat (the area it sweeps against its length), and at least about 1.5 cm across.
  Turning back by 60 degrees or pausing 0.4 s starts the count again. To and fro, arcs and poking never add
  up to it; the round halves of a figure of eight can start it, but not cook. The cook's count (`PotStirTurns`) is the same number.
- From 0.42 of a turn on they go to the middle, by how far the spoon has gone and not by the clock: there after `PotStirSwirl`
  turns (1), beside each other as long as they show, carried round a little (`PotStirFollow`). From three quarters of that way on they go under,
  the nearest to the middle first, the last just before the cook (`PotStirTurns`). Where the spoon passes, it presses them under a little.
  Stopped, or the spoon let go, they come up and go back to their places in 1.25 s and the count begins at 0.
- The spoon takes them out (`Backpack.Pot.Scoop.cs`; rules in `ScoopRule`). In the soup it only pushes them about. Only a real
  lift takes one, decided as the bowl leaves the soup: going up, not sideways, its hollow at least 17 degrees up from
  sideways, and one within `PotScoopWithin`. Not while stirring. In the pot up to 10 cm over the soup; beyond, it is out as
  if taken by hand. It falls off when the hollow is under 7 degrees for a quarter of a second: over the crate or the pot into
  it, else it flies back. The other hand can take it. The spoon let go: back into the pot. Only what has a place in the crate
  is scooped.
- A flick throws it off the spoon (`Flick.cs`): the bowl whips round the hand at 1.6 m/s or more, towards its hollow, and then stops or
  turns off. Carried quickly, the bowl goes with the hand: no flick. One that points at the crate or the pot,
  within 70 degrees times `PotFlickHelp`, flies as steep as it was thrown and only as fast as it takes to land inside, however
  strong it was. Of two goals the one it points at more exactly. Nearly straight up is no direction: it lands where it falls or
  flies back to the crate, as every miss does.
- The spoon's handle is bent, up to 2.7 cm beside its straight line. The hand grips the drawn handle (`SpoonLine`, read from
  the mesh). At rest its hollow faces the pot's middle, so that it faces up with the handle lowered; `PotSpoonTurn` turns it.
- The hand takes what is nearest: an item's surface or the spoon's handle (from 13 cm above its bowl).

### The crate

`Backpack.Pot.Crate.cs`, `Backpack.Pot.Boxes.cs`, `Backpack.Pot.Roll.cs`, `Backpack.Pot.Spot.cs`.

- It holds each ingredient whose `GetItemAmount` with the menu's `ingredientState` is above 0, in the menu's order. That
  count covers the bag, home storage, the other inventories and the pantry. Added by item, without a bag slot: the
  game takes it from its stores when it cooks. Ingredients with no model are left out.
- Grip at one or point and grip. The card shows its name and how many are left. One taken out of the pot goes to the crate
  too. With nothing to cook with, it is empty with a note.
- Always `PotCrateWide` wide inside. One of every kind, then a second and more (`PotCrateEach`) while there is room to about
  the rim, 45 in all. If one of each doesn't fit, they are made smaller by just that much (logged).
- `PotCrateLook`: Game (the toy box), Planks (the plank box, made a little deeper than the model) or Built (our own slats, in
  browns of our own, as `docs/DESIGN_LANGUAGE.md` says nothing about wood). The game's boxes have thick boards; what
  is outside the hollow is pressed together so that a board is at most `PotCrateThick` (0.08: as the game has it).
- Rolling: a scene of its own with its own physics, stepped by us (about 90 steps a second, at most 4 a frame), in the crate's
  space and in real metres, so nothing of the game touches the items, nor they the game. Each kind has one convex hull
  of up to 72 corners from its own mesh; thin ones, or a mesh that can't be read, get a box.
- The drawn hand's palm, fingertips and half way to them push, at most `PotCratePush` fast; not while that hand holds
  something, and not for 0.35 s after it let go. Let go over the crate, an item falls in; elsewhere it flies back.
- When all lie still and no hand is near, nothing is computed. `PotCrateRoll` off, or a failure of the physics: one of each
  kind, lying still.
- Its spot (`PotCrateFree`, on): free is what the stove's grid says. Taken = off the grid, floor type Void, or layers Low,
  Medium or High there (the stove's own cells don't count), or no floor between you and it. Order: the spot set, the
  other side, closer on each side, behind you; if none is free, the least taken. With
  `[Diagnostics] PickupRecord` the `Crate: record` log lines compare that with the colliders and the walkable ground.

### The clouds

`Backpack.Pot.Clouds.cs` (material, mesh, light), `CloudShape.cs` (puffs, picture, colours; plain numbers, so it can be drawn
outside the game); `PotCloudAmount` (0: none), `PotCloudParts`, `PotCloudBright`, `PotHover` (0: still).

- One cloud under and round each thing, one mesh of soft puffs: 120 at `PotCloudParts` 1, 47 at 2, 34 at 3. Larger ones move
  in and down by what they grew, so the whole keeps its outline. Another number of them: the old cloud shrinks away while the new one grows.
  They are there as long as the cloud is and drift by slow sines.
  Why not the tool wheel's effect: its puffs are a flipbook of 25 pictures over a life of about a second, which looks choppy
  slowed down and can't be one shape. The backpack's rings still use it.
- Its look is that effect's: pinks, violets and blues in soft patches (the puffs' own colours); the picture, painted once
  on another thread, holds only light and shade.
- Its material is a copy of the effect's (`VFX/ase_vfx_unlit`) with `_ALPHASOFTPARTICLESONOFF_ON`: alpha times the distance to the
  solid thing behind over `_SoftParticles_Intensity`. The shader takes its alpha from the picture's brightness (`_AlphaMap`). The
  effect's sparkles have the same shader with an adding blend (`_Src` 1), so the blend and all else is set by us. When it
  fails: Sprites/Default, which cuts. Each way first draws one puff on a small
  picture that is read back: corners untouched, middle covered, else it isn't used; with neither there is no cloud. Vertex colours are linear. Queue 3000, no depth written.
- Puffs are turned to the eyes' place, never by the head's turn, and drawn back to front; two change places only once they are
  4 cm apart in distance, so nothing flickers.
- A puff is a flat picture turned to you, so it counts as a ball. Every ball is under the plane of the book's cover and under the
  crate's rim: from no side does one stand before the pages or the crate's opening. What reaches into the crate is cut away along
  the middle of its boards, each frame (`CloudShape.Draw`). None is near the pot.
- Light: what the sky and the sun give white paper there, never below 0.4. Lamps don't count.
- It grows and shrinks in 0.5 s. The crate goes only up and down (8 mm), the book also turns by 1 degree. A hand near one stops it where
  it is. The rolling ingredients don't notice: their physics is in the crate's own space. Failing, both float without one.

### The cook book

`Backpack.Pot.Book.cs` (what lies open, touch), `BookModel.cs` (the thing), `BookShape.cs` (its geometry), `BookLayout.cs`
(what is where on a page), `BookPress.cs` (print); `PotBook`, on.

- A book of our own, all built in code: navy cover with gold edge lines and corner caps, a block of paper on both sides that is
  as thick as the place in the book, curved pages, a ribbon, index tabs. Lit as the tablet is, solid in the world.
- A page is a texture with mip maps, printed when what it says changes. `PotBookGlow` is a faint light of its own at night.
- It floats on the side of the pot away from where the crate went, by the same check of the furniture grid
  (`PotCrateFree`), and never where it would overlap the crate.
- **Every touch does what is printed there**; nothing is held, nothing has a second meaning. List page: a touch on a recipe
  turns to its double page. Recipe page: the gold button fills the pot, "Back to the list" goes back.
- The recipe lying open is the one being cooked: a gold ring on one of each ingredient still to go in (crate and open bag),
  a tick on the page once it is in the pot. Opening a page moves nothing; after the meal the page stays.
- A touch (`BookTap.cs`) is the fingertip's way between two frames going through the paper from above, in the book's own space.
  Buttons and tabs count at contact. A recipe, where a slide can start, counts when the finger leaves (up, off the page, or
  too deep) or after 0.15 s without a sideways way. Up to 1.2 cm beside a place is still its own, the nearest one wins. What is
  close under the finger lights up. While a page turns, the arrows, the tabs and the new pages can be touched already and follow
  after; anything else says "One moment". Every touch is in the log ("Cook book touch"), a refused one with its reason.
- Turning: a slide of more than 3 cm, twice as far sideways as up and down and farther than it went deep, within 0.3 s where it
  began on a recipe (the leaf follows; let go past the middle, or with a flick, it falls over), the arrow
  in the lower corner, or the outer edge taken by the grip. Up to three leaves in the air. A tab turns three leaves at once.
- Chapters are the game's filters, "can cook now" first; those with nothing in them are left out. The recipes that can be
  cooked are also asked of `ChooseRecipe`, as a mixture may make another dish. Unknown recipes are left out.
- It opens at the page last open in this session, and closes when you leave.
- Failing, only the book goes. A crate holds 45 kinds; what the open recipe needs takes the place of another.

### Filling the pot, and cook again

`Backpack.Pot.Fill.cs`; `PotAgain`, on.

- Our own choice of items, by Autofill's rules (of equal amounts the cheapest), as Autofill itself needs the flat page.
  What is in the pot and fits stays; what doesn't belong flies back to the crate first. Something missing: a "no" that
  names it, and nothing goes in.
- The items fly from the crate 0.22 s apart and go in as dropped ones do.
- "Cook again" remembers what was in the pot at the start of the cook. It is a button on the pot's card once the meal is
  taken or has flown into the bag, while you have all of it, until something else goes in or another recipe is opened.

### Walking at the pot

`Backpack.Pot.Walk.cs`; `PotWalk`, on.

- Nothing starts before the game has walked you to the stove: `AvatarGoingSomewhere` is false and you stand still.
- Then we call `MoveWithAxes` from the stick, with the game's own speed and walls; not during the cook itself or a pop-up.
- `numberOfGoTo` is held one higher while the stick walks you, so that the legs walk, and the character turns the way it goes.
- Farther than `PotLeaveAt` from the pot, the cooking ends through the menu's own exit, with a notice. If only the headset is
  that far it waits 0.3 s, against a slip of its tracking; if the character is, it ends at once.
