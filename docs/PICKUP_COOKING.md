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
- Start is a physical action on the station **(decided)**: where the model has a knob, turn it like a gas stove
  (clicks while turning, then the flame catches); where it has none, stir the pot with the spoon. The click is one
  short sound file of our own **(decided)**; the flame uses the game's start-cooking sound.
- Result: the game puts the meal in the bag the moment cooking ends. The meal appears on the station as a 3D
  object; taken, it is a normal held bag item; left alone, it flies into the bag after a few seconds. Stars and
  "new recipe" come as a notice. The game's camera scene is skipped.
- Cook book **(decided)**: a recipe book on the station, opened to a page of known recipes. Tap a recipe = its
  ingredients get a marker in the bag and are added by hand. Hold a recipe = the pot is filled by the game's own
  Autofill.
- Cook again **(decided)**: after a meal a prompt on the pot refills the same ingredients if you still have them.
- Crafting and the other stations follow this model later **(decided)**.

## 2. What the game's code says

Read in `.decomp/`. Everything here is proven from the code unless it is in the "unproven" list of section 3.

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
  "collect" texts for dispensers: the likely form of a kitchen's free shelves (build A records both flags).
- A second shop system exists: `StoreShelf : StoreDisplay : Display` (`SlotPositions`), bought through
  `DisplaySlotData`. Which shop uses which is recorded by build A.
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

## 3. Unproven, and how build A records it

Build A is the one recording tour of this feature (`CLAUDE.md` > Test builds): it changes nothing in the game and
writes `BepInEx/dreamlightvr_pickup_record.txt` (`[Diagnostics] PickupRecord`, on in this build). Patches only on
methods that take no structs. Each block is written once per object or per change, with the time and the scene.

| Unproven | Recorded |
| --- | --- |
| What a floor item is made of, and what the pickup request needs | Every pickable object within 3 m, once: path, components, layer, item id and name, `IsBackpackItem`, grid id / grid object id as its grid script gives them, position, renderers (mesh name, readable or not, bounds), colliders. On `PickUpAction.CanQueueTask`: the target, the answer, the distance to the head and to the avatar. After it: what the bag gained. |
| Whether the item's model can be shown in the hand | For the same objects: whether `ItemDatabase` gives a prefab address for the item and whether that prefab loads with the game's loader (as the bag's `ItemModel` does). |
| Shelves: what holds the item, price, stock, refusals | Every `ShoppingStall` in the scene, once, and again when its menu opens: shop name, `AreShelvesShown`, each `shelfItems` entry (path, position, bounds, item id and name, price, amount on offer if the shop data has one), `StoreShelf` slot positions. On `OnShelfClicked` and the two shelf events: the object and the event's fields. While the amount panel shows: its item, amount, limits, price texts and whether the buy button is live. After a buy: bag and star coin change. |
| Are the free shelves of Remy's realm kitchen the same kind of shelf | On every scene load: scene name and every `Stall` (type, name, position). On every interaction (`PlayerTask.Execute`): the action's class, the target and its components. On every menu on top: its class. |
| How kitchen-only ingredients are marked | When the cooking menu opens: every bag slot (item, amount, `ItemState` case and scene), the pantry store's contents, and for each the answer of `CookingStall.GetItemAmount`; the menu's own allowed list and `ingredientState`; the station's `CookingStationInteraction` flags and `featureOverride` type. On leaving a scene: what left the bag. |
| Station parts (knob, spoon, firebox) | Every `CookingStall`, once: the full hierarchy under it and its furniture (names, meshes with bounds, readable or not, materials), `_cookingPot`, the `CookingDragAndDropSettings` numbers and spots, the `EndFlow*` spots. Then, once per session and one at a time: every cooking-station item in `ItemDatabase` has its prefab loaded, its hierarchy written, and is released (skipped if it costs frames; logged). |
| What the stall's interaction does to the player | While the cooking menu is open: avatar and head pose before and after, which control maps are on, whether walking is off, the stall's `IsBusy`, the employee, camera spots. |
| The order of a cook | Twice a second while the menu is open, on change only: `SelectedIngredientList`, `SelectedRecipe`, `GetChosenRecipeFromIngredients`, `CanStartCooking`, coal cost shown and coal held. On `OnCookingStarted` / `OnCookingCancelled`: time; then what appears at `EndFlowMealPosition`, the result pop-up's class, what the bag gained and lost, the skip-result setting. |

### Build A as built (`PickupRecord*.cs`)

Blocks in the file, by tag: SCENE, STALLS, TASK, MENU; FLOOR, FLOORMODEL (each item kind's prefab is loaded once,
never placed in the world, then released), CANPICKUP, BAG, COINS; SHOP, DISPLAY, SHELFCLICK, SHELFEVENT, SHOPPANEL,
AMOUNT; BAGALL, COOKLISTS; STATION, STATIONTREE, SURVEY / SURVEYMODEL / SURVEYEND; POSE; COOKMENU, INGREDIENT, COOK,
COOKSTART, COOKCANCEL, COOKRESULT; ERROR, SHARE, FULL. Lines in `LogOutput.log` start with "Pickup record:".

Limits: the file stops at 4 MB with a share per large block type; hierarchy work and loads take about 1.5 ms a
frame each, one load at a time; the station survey runs only while the first cooking menu of a session is open,
stops on a slow load and pauses for 20 s after a cook starts. Not recorded: `ItemAmountSelector`'s own maximum (the
shelf panel's is), the result pop-up's class by name (its asset id is), stations that are buildings unless one is in
the scene. `[Diagnostics] PickupRecord = false` and a restart turn all of it off, patches included.

### Test route for build A

Nothing here has run in the game yet: every block is unproven until the file comes back.

1. Stand beside an item lying on the ground for three seconds, then pick it up with the button.
2. Throw one item out of the bag, wait, pick it up again.
3. Goofy's stall: look at an item, change the amount, buy one. Scrooge's store: look at one item (no need to buy).
4. Remy's realm kitchen: take ingredients from a shelf (more than one).
5. Open the stove there, as the first stove of the session, and leave its menu open for a minute before touching
   anything. Then add the ingredients and cook one meal with "skip result" off. Wait 20 seconds.
6. Leave the realm and stand still for 5 seconds.
7. Home (or any valley stove): add ingredients one by one and cook one meal, wait 20 seconds. Then pick a recipe
   from the cook book, use Autofill and cook again.
8. Send `BepInEx\dreamlightvr_pickup_record.txt` and `BepInEx\LogOutput.log`.

## 4. Builds

| Build | Holds | Test |
| --- | --- | --- |
| A | Recording only (section 3) | The route above |
| B | Floor grab and shelf grab, stow to pick up or buy | Floor items and one shop |
| C | Pot: add, remove, allowed items, recipe card, fuel, start, result | One meal at home, one in Remy's realm kitchen |
| D | Cook book, cook again, fixes from the list | A few meals in a row |

Every VR form here gets a setting that brings the flat menu back, and falls back to it by itself when it fails.
