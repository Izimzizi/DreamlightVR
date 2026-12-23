# The game's 2D HUD in VR

Goal: no flat UI in front of the VR view. Every piece of information the HUD gives is reachable through a VR
interaction instead, in the look of `docs/DESIGN_LANGUAGE.md` (each VR piece copies its flat counterpart).

## 1. Proposed changes

In order of work. Decisions taken by Izimzizi are marked **(decided)**.

0. **The arm display is the fitted watch again (decided, watch48): the slate below was set aside (armband-slate
   branch). Since watch50 the same pages are on the screen of a phone that hangs in front of the chest (ChestPhone), taken in either hand and touched with the other, which no sleeve, armour or glove can hide.** Earlier: the armband slate (watch41). Sleeves hid the watch; a small slate floats over
   the back of the left forearm, clear of the outermost cloth measured there on every outfit change, floating (watch43:
   no strap, no watch choice; tipped to follow the forearm's taper, [UI] ArmbandTilt / ArmbandSpin to fine-tune). Everything below that names the watch is on it: the
   energy bar (lying along its top), the pages (always shown, turned by sliding along the arm), notes, the missed-note
   badge, the pick-up list and the projected timer. Its text is never under 4 mm tall (watch45): pages slide up and down
   for what doesn't fit; sideways slides turn pages, one per touch. Not built: a "wrapping" page (the watch has none to carry over).

1. **Energy on the watch, as the flat bar.** The watch shows the HUD's energy bar stood upright: the same
   sprites, colours, icon joined at its end, and the same states (low, empty, over-full, refill "+", "not enough"
   shake, 2 s change tween). The quest "!" stays at its top. (watch11)
2. **The look of every VR UI switched to the game's palette** (navy, lavender-white, gold), in `UiLook`, one
   place. (watch11)
3. **A wallet page on the watch**, after the active effects: star coins, Dreamlight, moonstones and the event
   tokens the HUD shows, with the game's icons and number format. Replaces the HUD's currency list and
   CurrencyNotification totals. (watch13: star coins always, every other currency while you have some, read with
   ProfilePlayer.GetCurrencyAmount as the HUD does, verified in the game's code; the HUD itself lists star coins only)
4. **The activity tracker** (tracked Dreamlight duty, event or collection progress) in the pop-up over the watch:
   the game's own ActivityTracker moved there, as the quest tracker is. The game tracks a quest or a duty, never
   both, so the pop-up shows whichever is tracked in its middle (watch13, centred in watch16).
5. **Missed notifications:** a badge dot on the watch (the game's `icon_notification`). The notices play when the
   wrist is raised. Covers HudNotifications, HudGainItemNotif, level-up, friendship and unlock toasts, and the
   collection reminder. **(decided)** Notices are in the game's toast look, not the cloud **(decided
   13 December)**; the backpack's notices use it already (`Toast.cs`). watch16 (`Watch.Notes.cs`, [UI] WatchNotes):
   notifications (HudNotifications.ShowNotification), the HUD's currency "+50" (CurrencyGainNotificationItem.
   PlayNotification) and new items (HudNewItem.Setup) buzz the wrist, rise from the watch when it is bright, wait
   behind a badge while it is down, and are drawn at no size on the flat screen (the game still runs them, with
   their sounds). watch17: the collection reminder (HudCollectionReminder.Show) is a note too. Everyday pick-ups
   have no HUD pop-up of their own (HudGainItemNotif covers only new clothing, furniture, critters, mount gear and
   decoration sets), and every way an item comes in takes the Item struct (not patchable) or is an inventory event
   that never reached us; so the backpack's contents are compared four times a second (`Backpack.Gains.cs`). A gain
   flies as its 3D model over the shoulder into the bag ([UI] BackpackGainFlight); pick-ups are not counted on the
   badge. Items taken from a chest count as gains too. **(decided 14 December, replacing the 13 December watch
   card)** a pick-up shows as (B) a note at the spot it came from (icon, name, "+n", 1.5 s, [UI] PickupNote) and (D)
   a pick-up list on the watch, gathered while the wrist is down and shown when it is raised, after missed notes
   ([UI] WatchPickupList); each can be switched off. Not a label on the flying item. The flight starts where the
   item came from when that is known: drops the world makes for you (AutomaticPickup.Start: mining, digging, harvest
   drops), anything you walk up to and do (PlayerTask.Execute's target: picking up, harvesting, a chest, a
   villager), the fishing line's end (FishingLine.UpdatePoints); otherwise your hand. Opening a clothing bag shows
   the game's PresentPopUp, a menu (the present opening, the items revealed with a preview, Equip and Close), not a
   notification. watch20 ([UI] PresentsInHands, `Backpack.Present.cs`): the
   menu stays hidden and the present opens in your hands (the items are already granted when it shows); its items
   rise out as 3D models; one held to the chest for 0.4 s is put on (PresentPopUp.Equip), let go it goes away (over
   the shoulder for backpack items); when all are gone the game's Close runs. Taking a worn piece back off isn't
   offered: the menu has no "unequip", only the next Equip watch22: opened from the backpack, the bag stays out (in the hand or
   floating), its own items step back (hidden) and the present's rise out of its top, coming back read again after;
   the menu is also drawn at no size (its parent PopupStack canvas drew it far off in watch21); clothing shows as the
   garment (bind pose, 28 cm), names are localised, cards don't spin. watch23 (the player's flow): from the backpack, the gift bag stays in the hand
   (its model kept), the backpack flies back to your back, the items float over the gift bag and follow it; let go
   of it and it floats; it shrinks away when the present is done. Garments get their own material
   (ClothingItemScript.materialRef, loaded apart: the prefab's meshes carry a plain white one) and colours
   (AvatarClothingColorConfig with the item's ColorSettings). Names sit on their notice back above the item. An
   outfit change rebuilds the full body as before (watch23's wait for the animation didn't help and is gone).
   watch24: the backpack flies back the moment the trigger hold on a gift bag completes. Items gripped from the bag
   stay in the hand when the bag is put away (over the shoulder, flown back): eat, use, throw to drop, or let go and
   they fly over the shoulder into the bag; a game menu takes them back. The full body's arm chains (game and copy),
   new bones and what the hands hold are recorded around every rebuild ("Full body record"), and [Body] Rebuild
   body in the VR settings builds it again by hand. watch25: the cause, from that record: the copy's mesh is baked in the
   pose at build time, and in play the game's hand bones are where the mod last put them (0.6-0.8 m from the
   forearm instead of 0.283), so a build outside a menu froze a stretched wrist into it; the bake now puts the hands
   and feet at their rest place (from the mesh's bind poses) first.
6. **Timers** (timed events, obstacle course, guardian trials) are projected from the watch like a hologram that
   stays on until the timer runs out, even when not looked at. **(decided)** watch27 (`Watch.Timer.cs`, [UI] WatchTimer, WatchTimerSize):
   the only timer the HUD shows over play is the obstacle course's (HudMenu._obstacleCourseHud: 3-2-1-GO, the time
   gauge, the collected count, fed by its view model; it stays 7 s after the finish). Guardian trials put no timer on
   the HUD (only notifications). The game's piece itself is taken onto a small canvas over the watch (as the quest
   tracker), so it stays live and the flat one is gone; it floats 6 cm over the face, upright, facing you, slightly
   see-through, with a faint light cone from the face, whatever the wrist does; the wrist buzzes when it goes. A
   "show a test timer" row runs 30 s through the HUD's own calls (OnShowCountdown, Finish).
7. **Menus open from a tablet taken from the hip.** It replaces the menu bar (MainMenuBar) and the inventory, map
   and other menu buttons. **(decided)** What the tablet must do, from testing the flat menus (watch14):
   - a finger tap on a duty, event or collection row tracks it (on the flat menu a row tap only selects it); watch36
     (`FingerSurvey.cs`, [Hands] TapToTrack): after the tap's click, the menu's Track hint is fired a frame later;
     "Finger survey:" lines record, per menu, the selected item's kind and every button hint with its actions;
     watch37 (`Tablet.Bar.cs`, [UI] TabletBar): the tablet's action bar, Back, Home and one button per hint of the
     open menu (fired as a tap on the hint; a hold action held on our controller while the finger rests), the map's
     zoom actions as hold buttons on our controller; logged as "Tablet bar:"; watch38 (`Tablet.Model.cs`): the
     tablet's solid body (Slate / Storybook), held by its edge on the hand's grip frame with its own finger pose;
   - the footer hints ("Track Duty", "Reset Filters"...) keep working by finger: the game's hints (Shortcut) take no
     clicks, only their button, so a tap does what the button does (FingerTouch.TapShortcut, watch14);
   - button pictures match what the buttons do. The duties menu's Track hint is a Shortcut, which our button pictures
     (VrGlyphs, for ShortcutIndicator) don't cover: it shows the game's own gamepad picture, A, while our layout had
     Track on View only. watch16 adds Track on A in "[UI] Menus In MenuNav" (View still works); the tablet should
     draw its own pictures from our layout for Shortcut hints too.
   watch30 (`Tablet.cs`, [UI] Tablet, TabletWidth 0.35, TabletTilt, TabletRight, TabletUp, TabletButtonPictures; see
   docs/TABLET_RESEARCH.md for the measurements and decisions): grip at the left hip with the off hand takes it (a
   buzz in the zone; not while that hand holds an item, the bag, a present or a tool, or the tool wheel is open);
   letting go flies it back at once, closing a menu open on it the game's way (the menu bar's exit, else the menu's
   PopSelf, until play shows). Home: map, quests, duties, collection, events, shop, community (the bar's
   HandleMainMenuRedirection / RedirectFromType), wardrobe, furniture, mounts (the HUD's own redirects), settings
   (RedirectFromType MenuSettings); greyed when the game doesn't allow it (events, shop, community, the map button).
   A menu opened from it shows on its screen (ScreenPlace Spot.Tablet) while held, with its pop-ups; our button
   pictures in it 1.5x; the button under the screen closes it to home. Stations, shops and conversations stay on the
   panel; wardrobe and mounts keep the theater. Camera and storage: no safe call found yet. Step 3 (not yet): tap to
   track, long press (the duties' hold-to-claim), drag and drop, map zoom.
   watch31: the touch model (docs/DESIGN_LANGUAGE.md 9a, `TouchStop.cs`) on the watch, the tablet and the menu
   screen: solid surfaces, contact from the front only, ring / flash / ticks, the watch's tap on the glass; the touch
   point fixed (it sat 3 to 4 cm past the drawn fingertip since watch25: the tip was measured against bones moved
   after the bake).
   watch32: quick watch taps fire on lift; the tablet's grab spot from the head (seated too; sliders and a marker);
   the tablet drawn under the VR screen (its sorting order was above the screen's, so a menu on it was hidden: the
   map black); the game's effects shortcut left out while its list is on the watch.
8. **No emote wheel in VR.** **(decided)**
9. **Button hints** (dismount, dive, rise, sprint, salvage): shown by the hands or the controller markers when they
   apply, not on the screen. watch26 (`ControllerHints.cs`, [UI] ControllerHints, ControllerHintSize): the HUD's own
   hints (HudMenu's dismount, dive, rise, sprint and salvage hints with their texts, the tool-use hint, and every
   hint in its mount and boat panels) are shown, while the game has them up, as rows beside the controller that has
   the button in our layout (left: X, Y, left stick / trigger / bumper, d-pad, View, and Menu on Quest / Index;
   right: the rest), outward of it and stacked upwards, with our button picture and the game's text and font, at
   world depth; the flat one is drawn at no size meanwhile. Hints with no VR button and the emote hint stay as they
   are; the HUD's other hints are listed in the log. The mount and boat panels' backgrounds stay on the screen (to
   plan with step 10). World prompts: their button pictures are drawn [UI] PromptPictureSize (1.8) times the
   game's size (logged with the angle they cover in your view).
10. **Mount and boat panels, online icon, player selector:** on the tablet or the watch; to plan.
11. **No HUD element floating in front of you** once all the above is in place: the HUD's screen in VR is turned off
    during play. **(decided)** watch28 (`FlatHud.cs`, [UI] FlatHudInPlay; watch33: Hidden by default, key
    FlatHudInPlay2): Hidden = the flat
    screen isn't drawn in play (no menu, pop-up, conversation or item picker up); the HUD keeps running under it for
    the watch, hints, notes and timer; menus and pop-ups come up within reach as before. It comes back while UiRoot's
    TutorialView, TutorialOverlay, Messages or CutsceneSkipVisual shows something (logged: "Flat HUD: the screen
    shows during play for ..."). Online: a dot on the watch display while the game's online icon shows
    (HudMenu._onlineIconCG, in the icon's colour). What the flat HUD still draws in play (from HudMenu's fields; to
    be checked in the headset), and where its information is in VR:
    - on the watch, and (watch33) no longer drawn flat while the watch is on, whatever FlatHudInPlay says: the energy
      bar (ManaBar, at a thousandth of its size: the watch reads it in its own space) and the currency list
      (_currencyItems, at no size); the online icon is still drawn flat (with Shown);
    - moved off the HUD (not drawn flat): quest tracker, activity tracker, active effects, obstacle course timer; drawn
      at no size: notifications, currency gains, new items, collection reminder, the button hints with a VR button;
    - no VR form needed: the tool button (the tool ring), the inventory button (the backpack), the emote button and
      hint (no emotes in VR);
    - no VR form yet: the main menu bar (MainMenuBar; the tablet, step 7), the report button and player selector
      (menus; step 10), the mount and boat panels' backgrounds (step 10), hints without a VR button.
    - watch33: the VR settings show only their own box of the screen (not the HUD round it), placed in front of you
      as they open; any recentre (ours, or SteamVR's: the OpenXR reference space change, which now recentres and
      takes the floor again) places the menu panel and the HUD screen in front of you again from the head. A screen
      at arm's reach with no game menu open is logged with its reason ("VR screen: at arm's reach ...").

## 2. Inventory of the HUD

The game's 2D UI is all in canvases under UiRoot: MenuStack (the HUD and every menu), PopupStack,
SystemPromptStack, MainMenuBar, Messages and FadeEffect. The mod draws them into one texture shown as the "VR
screen" (VrScreen). During play, with no menu open, that screen hangs further away and turns after you. The HUD is
`Mdl.Ui.HudMenu`.

"Readable" means the data can be read without the HUD being drawn.

### Always or nearly always on screen

| Element | What it shows | Game class, data | In VR today | Readable |
|---|---|---|---|---|
| Energy | energy bar, well-fed part | ManaBar (`_manaBar`); ProfilePlayer.Mana, GetMaximumManaAmountForLevel, GetMaximumExceedingManaAmountForLevel; OnManaChanged | watch (and still on the VR screen) | yes (verified) |
| Currencies | star coins, Dreamlight, moonstones, event tokens | `_currencyItems` list; CurrencyNotification (+gain, totals); currency items in the profile | watch, wallet page (watch13) | yes: ProfilePlayer.GetCurrencyAmount(item) (HudMenu.OnCurrencyItemDataHandler) |
| Quest tracker | tracked quest, objectives | HudQuestTracker (`_questTracker`); Profile.TrackedMission, MissionSlot descriptions | watch (tap) | yes (verified) |
| Activity tracker | tracked duty, event or collection progress; shortcuts | ActivityTracker (`_activityTracker`) | watch, in the pop-up where the quest goes (only one is tracked at a time): the game's own piece | it reads itself (the piece is moved, not copied) |
| Active effects | buff button, BuffTip list | BuffContent (`_buffContent`) | watch (slide) | yes |
| Tool button, emote button | equipped tool, shortcuts | `_toolButton`, `_useToolShortcut`, `_useEmoteShortcut` | tool wheel is the VR ring; hints on the VR screen | n/a |
| Button hints | dismount, dive, rise, sprint, salvage | ShortcutIndicator `_dismountShortcut` and the others | VR screen | n/a (context) |
| Inventory button | | `_inventoryButton` | VR screen; the backpack replaces it | n/a |
| Online icon, player selector, report | multiplayer | `_onlineIconCG`, `_playerSelectorMenu`, `_reportShortcut` | VR screen | yes |
| Mount and boat panels | controls while riding or boating | `_mountContent`, `_boatContent` | VR screen | n/a |
| Menu bar | map, communities, event, shop buttons, footer shortcuts, tabs | MainMenuBar | with menus on the VR panel | n/a |

The HUD has no clock and no minimap. The time is shown only on the world's clocks; the map is a menu.

### Pop-ups over play

| Element | What it shows | Game class | In VR today |
|---|---|---|---|
| Item gained | new clothing, furniture, critters, mount gear, decoration sets (title, icon) | HudGainItemNotif (`_hudItemNotif`), HudNewItem.Setup | note from the watch (watch16) |
| Notifications | level-up, friendship, quest / duty complete, unlocks; queued, with a sound | HudNotifications (`_hudNotifications`), NotificationArbiter; NotificationData (Title, SubText, icon, NotificationSFX) | note from the watch (watch16) |
| Currency gain | "+50" and the total | CurrencyNotification, CurrencyGainNotificationItem.PlayNotification | note from the watch (watch16); the wallet page |
| Collection reminder | new collection entries | HudCollectionReminder (`_collectionReminder`), Show | note from the watch (watch17) |
| Friendship bar | over a villager when friendship rises | CharacterFriendshipBar (prefab) | not checked (gizmo) |
| Progress bar over objects | level and progress | ProgressBarInfoGizmo (prefab) | probably in the world (WorldPrompts) |
| Obstacle course | countdown, gauge, collected count | ObstacleCourseHud | VR screen |
| Guardian trials | theme, timer | `_trialThemes`, `_guardianTrialsIcon` | VR screen |
| Interaction prompts | interact button, progress circle, "locked", quest marks, speech | InfoGizmo | converted: in the world (WorldPrompts) |
| Dialogue, gifting | answers, speech | dialogue menus | answers on the panel, speech bubble over the speaker |
| Popups, prompts | confirmations, rewards, reminders | PopupStack, SystemPromptStack | VR screen, brought within reach |

Fishing, mining, cooking, crafting and gardening have no HUD widgets of their own. Fishing's feedback is in the
world, and cooking and crafting are menus. Mail and other badges are notification dots on the menu bar buttons.
