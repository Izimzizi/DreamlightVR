# Handoff

State of the project on 29 December 2026, written so that a new local session can go on without the notes and threads
of the cloud project it comes from. "The user" is the maintainer, Izimzizi, who tests every build in the headset.

`CLAUDE.md` holds the standing rules and is right where this file differs. This file is a snapshot: trust the code, the
logs and git over it, and correct or delete it once it is out of date.

**Start here**

1. The PC's checkout (`D:\GitHub\DDV-VR`) was 117 commits behind when this was written: `git switch main`, then
   `git pull`. Until then even the `docs` folder is missing there. New work starts on a new branch from `main`.
2. Nothing is half-built. The next step is the user's: play the installed build (`review2`) along the
   [test route](#the-test-route-for-review2) and send one list of remarks. Then: read the logs, one build for the whole list.
3. Read next: `CLAUDE.md`, `CONTRIBUTING.md`, and for the area you touch `docs/PICKUP_COOKING.md`,
   `docs/DESIGN_LANGUAGE.md`, `docs/HUD_TO_VR.md`, `docs/TABLET_RESEARCH.md` or `FRAME_LAYOUT.md`.

## 1. Current state

- `main` is at `50e579b` (PR 43) plus this file. No other pull request and no GitHub issue is open.
- The GitHub repository is `Izimzizi/DreamlightVR`; the PC's remote still has the old name `DDV-VR`, which redirects.
- `Plugin.Version` is 0.2.0, the only release (30 November). Everything since is under `Unreleased` in `CHANGELOG.md`.
- The rewrite is finished: all code is our own, MIT licence, the mod is called DreamlightVR.

| Part | State |
|---|---|
| OpenXR bridge, input, rig, render fixes, settings | On main, tested |
| Full body IK, finger poses | On main, tested |
| Tools: grips, floating, two hands, reel (PR 35) | On main, tested; the floating tool that follows you (PR 43) isn't |
| Backpack, item cards, presents (PR 36, 40) | On main; the backpack is tested. Not confirmed by the user: garment textures and name labels of presents |
| Watch, tablet, touch (PR 40) | On main, used in many sessions; not confirmed in full |
| Chest phone and its camera (PR 40, 41) | On main, **paused by the user**, photos aren't saved (section 5) |
| Pick up, shop and cook by hand (PR 42) | On main, tested up to build D14 |
| Fixes of the full review (PR 43) | On main, **not tested in the headset** |

## 2. Installed build

- **review2**, md5 `def12fb49ed58252f20384f8fc8f12ec`, installed 28 December 13:11 UTC. Checked again on 29 December:
  still installed, and the game's mod log is still from 27 December, so it **has never been played**.
- It is the code of `5d5f590`, which PR 43 merged. It is the first run of three things at once: D15 (the last
  pickup/cooking build), review1 and review2.
- Beside it: `ddv_dlss.dll` md5 `a3f2321a3b3fedbf87790ae71d7f62fe`, and an old copy `DreamlightVR.dll.D15`.
- Way back, all in `D:\GitHub\DDV-VR\dist\test\`: `installed-before-review2.dll` (review1, md5 `2dff4cf1...`),
  `DreamlightVR-pickupD15.dll` (`902c0679...`, never played), `DreamlightVR-pickupD14.dll` (`c47f1073...`, the last one the user played:
  "it worked fine").
- Log, config and record from before review2: `dist\review\before-2\`.
- The user plays in first person, seated, room scale off, full body, tools hand left, MSAA 8x, SSAO off. `[Diagnostics] PerfLog` and
  `PickupRecord` are on in that config, `Recorders` is off. **Never reset a value the user tuned**, and don't edit the config
  unasked.

## 3. Build, install, test

Paths, log files and the release steps are in `CLAUDE.md` and `CONTRIBUTING.md`. Building works only on the PC (it needs
the game's interop assemblies).

**Build**

```powershell
cd DreamlightVR
dotnet build -c Release -nologo -o build
cd ..
pwsh -File tools/check.ps1 -Base origin/main
```

`.decomp\tools\missing.ps1 <dll>` (local) lists calls that end in a game method this build of the game doesn't have. Run it on a new
DLL.

**Install**

1. The game must be closed. Its process is **`ddv.exe`**; a check for "dreamlight" always says it isn't running.
2. Copy `LogOutput.log`, `config\dreamlightvr.cfg` and `dreamlightvr_pickup_record.txt` from `<game>\BepInEx` to a folder of their own
   under `dist\` first: the next start overwrites the log.
3. Compare the md5 of the installed DLL with section 2, then back it up to `dist\test\installed-before-<name>.dll`.
4. Copy the new DLL to `dist\test\DreamlightVR-<name>.dll` and to `<game>\BepInEx\plugins\DreamlightVR\`; compare the md5s.
5. Tell the user what is installed and give the test route.

The user's rule: install a finished build right away while only one session works on the game. If a second one does, ask
first, and never replace a build that is being tested.

**Test**

- The user tests in the headset. Don't start the game, and don't use the no-headset test rig (`tools/test-rig`) unless the
  user asks for it again: it was slower than testing by hand, and passed pages that couldn't be read.
- If it is ever used: it must stop before touching anything if SteamVR or the game runs, and SteamVR's settings must be
  restored and compared afterwards. Never leave SteamVR on the null headset, also not when work is cut off.
- The rules for test builds are in `CLAUDE.md` > Test builds. The test steps go in the message to the user, not in a document.

### The test route for review2

1. On the title screen, press A and load the save.
2. Pick a tool, leave it floating and turn round. It should follow slowly. Tune it with the two "follow" sliders on the Hands page.
3. Hold the left grip and turn with the stick.
4. Start the T-pose calibration and stop it with B.
5. Look at the watch, then switch it off and on in the settings.
6. Open a few menus on the tablet, and get one yes/no box.
7. Throw part of a stack twice, quickly.
8. Cook a new dish with its recipe page open. "Cook again" should stay. Also throw the spoon.
9. Take the headset off for a minute and put it back on.
10. Watch for UI that shows through things or flickers (one of two depth copies was removed to save video memory).

Least proven: 2, 9 and 10. Afterwards ask for the two follow values (`FloatFollowAngle` 45 degrees, `FloatFollowTime` 0.7 s now), make them the
defaults and remove the sliders.

## 4. Open bugs and questions

From the full review of 27 December. Numbers 1 to 23, 27 and 29 are done in review2. The rest waits for the user's
choice; the user answers with numbers. None of these were seen in the headset.

**How it should feel (the user's choice)**

| No. | What | Advice |
|---|---|---|
| 24 | Letting go of the tablet closes its menu at once, even when the grip only slips | Wait 0.3 s |
| 25 | Resting the shovel firmly on the ground digs and costs energy | Ask for a real swing |
| 26 | Cranking on for more than 1 s after a bite is answered loses the fish | More forgiving |
| 28 | With room scale off, turning swings you round the recentred spot, not round your head | Turn round the head |
| 30 | Tablet and finger can't be swapped for left-handed players | Later |
| 31 | With "tools float in front" off, the second hand can't take the reel unless the tool hand also grips | Fix |
| 32 | B at the pot takes out the last ingredient, so leaving with 5 inside takes 6 presses; nothing says so | A line on the card |
| 33 | The crate shows at most 45 kinds and doesn't say when some are left out | A note |
| 34 | The spoon can't be handed from one hand to the other | When convenient |

**Bigger or unproven (check or record first)**

| No. | What may happen | What it needs |
|---|---|---|
| 35 | If SteamVR stops or restarts, VR doesn't come back until the game restarts. The one to start with | Rebuilding the VR session, a larger piece of work |
| 36 | Room scale may hardly move the character while you stand still (on by default, off for the user) | A short walk with it on; until then ship it off |
| 37 | Room scale under water may pull the swimmer to the ground | The same test, swimming |
| 38 | After fast travel on a mount the world's size may be measured from the seated height until the next loading | One fast travel on a mount |
| 39 | On a mount the character may be turned to where you look and stay twisted | The same ride |
| 40 | Character creation and Scrooge's clothes shop may not show your character while you change it | One look at each |
| 41 | No text can be typed in the headset: join codes, search, names | A keyboard, a feature of its own |
| 42 | Quest, Index: the right stick turns the character and also flips tabs in the wardrobe, photo mode, furniture | A tester with those controllers |
| 43 | Quest, Index: X and Y can't be held for the game; some undo buttons have no control | The same tester |
| 44 | In photo mode stickers still move in steps | One try there |
| 45 | Digging or watering can step you up to 2.2 m, possibly across a fence or stream | One try at a fence |
| 46 | The first bite after entering an area can go unseen for up to 2 s | One cast right after an area change |
| 47 | On low graphics presets fog and film effects may show on the VR screens, and lamps in houses go out | A run on a low preset |
| 48 | Tools with another style may not swing or be held by the handle | Equip one |
| 49 | The Auto Cooker in Rift in Time may open our pot in place of its own menu | A save with that machine |
| 50 | A purchase answered after more than 10 s says it failed but goes through, so buying again pays twice | Clear to fix, never seen |
| 51 | A shelf item held over the open bag as the controller goes to sleep could be bought | A recording |
| 52 | A phone picture at the stove; getting the bag out for the first time there | One try of each |
| 53 | A on the title screen can also press Continue after a notice, or Play when another entry is chosen | A log of the title screen |

**Left alone on purpose:** wrongly typed config values take the first choice; a graphics failure in the UI helper after it has
loaded hides the UI; the game's waiting spinner isn't shown in play; `package.ps1` can ship an old `ddv_dlss.dll` if its source is
newer (check at a release); closing the game doesn't wait for the last frame; smart culling can bring a far object back up to 11 s late.

**Also open**

- Pickup and cooking, untested: a stove in a corner, no coal, too few coins or a full bag when buying, stoves outdoors, woks and
  alchemy pots (their wall is a guess), a villager levelling up while cooking, more than 45 kinds, an empty realm crate.
- If the game crashes at a new recipe, suspect the native hook on `CookingStall.ResultAnimation` (`Backpack.Pot.New.cs`), the first of its kind in the mod.
- The screen, tablet and watch still cancel a touch that is deeper than 6 cm or comes from the side; the cook book no longer does.
- Long sleeves hide the watch. The game merges skin and clothes into one mesh, so cloth can't be measured or told from skin there. The phone was the way round it.
- The tablet's default place at the hip was tuned seated: unproven standing.
- All the new UI is untested with Quest and Index controllers.
- Under MSAA a flat painted cloud layer shows on the sky whatever the SSAO switch says. Cause not looked into.
- World scale is about 1.2 in first person, so the drawn hand is larger than the real one. Known, not changed.

## 5. Planned features

Nothing here is started. The user decides the order.

1. **The phone, when the user takes it up again.** Notes: `dist\ui-rework\phone-next-steps.txt`, `pose-record-notes.txt`.
   - Photos from the phone aren't saved. Likely (unproven): `PhotoMenu.ActionSave` only queues the save, and our route closes the menu straight
     after. Keep it open until the file is written, and log `ShouldBlockShortcuts`, `ConfirmPicture` and the file.
   - A close that times out after 3 s can leave you in the game's own camera screen.
   - Then selfie poses and expressions (Pointing, Presenting, Scary; standing poses; faces). They need a new recording: the avatar isn't a humanoid
     `Animator`, so find bones by name, never with `GetBoneTransform`.
   - Photo tasks and the hold in the hand were never confirmed.
2. **Scrooge's store by hand.** Needs one recorded purchase there first; `PickupRecord` is already in the mod and on in the user's config.
3. **Other stoves, then crafting stations**, after the cooking model.
4. **Tidy up after tuning.** The sliders for pot, crate, book, cloud and spoon are still on the settings page. The user's places became the defaults in
   review2, so ask whether those sliders can go. `NoticeLook` (Toast or Cloud) also waits for a final choice.
5. **Tablet, the rest:** hold-to-claim for duties, drag and drop, camera and storage from its home screen (no safe call found yet).
6. **Native VR interactions not started:** dragging items out of the bag to give to a villager, a chest or a stall. (Eating at the mouth and dropping by a throw are in.)
7. **World prompts** work but need a redesign. A gesture for map and journal was asked about, never decided; the tablet opens both today.
8. **Ideas:** build mode as a table-top diorama; grabbing and moving the crate itself; spoon or held items pushing the crate's items;
   the bag as a target when flicking off the spoon; building mode at stoves "will need a rework".
9. **The next release**, only when the user says so.

## 6. Decisions so far

Rules that are already in `CLAUDE.md` aren't repeated.

**Working together**

- Never the user's real name in anything public (commits, pull requests, docs, changelog): it is Izimzizi. No emojis.
- Pull requests are merged by the user, or on the user's word. Finished branches and worktrees are deleted once merged, local and on GitHub.
- Restate how you read each remark, then answer the whole list with one build. Report results, not the steps to them.
- What the user saw in the headset outranks a recorder: ask before removing a fix because a log says it did nothing.
- New looks: show a picture or a clip first, checked offline with the game's own compiled shader. Tune on recorded movements, not made-up ones.
- When a slider's meaning changes, convert the saved value so that nothing moves.

**VR UI in general**

- It looks like the game's own flat UI: navy, lavender-white, gold; no magenta or purple of our own. (The purple cloud is the game's own tool wheel effect.)
- One look and shared settings for all of it. Cards face the player. Hands cover the UI at world depth; one anti-aliasing setting for the UI.
- No held or hidden gestures; feedback where you touch; gold pills are always buttons. (Holding the trigger to use an item, and holding clothes to the chest, stay: they show a ring.)
- What belongs to a place holds still in the world, never fixed to the head. It must look right from every side.
- No HUD element floats in front during play, and there is no emote wheel in VR.

**Body and tools**

- The body is always the character's own copy: `BodyShown` FullBody, HandsOnly or HandAndForearm. No "hide body", no left-handed switch, no near clip setting.
- Tools float in front of you in one pose. Grip to hold, let go and they float back. The hand that grabs decides the mirroring; the reel is on the other hand's side.
- Not wanted: sliding the hand along a handle, real physics colliders on tools, snapping to one fixed pose.

**Backpack**

- Taken from over the shoulder, held by its top handle; let go, it stays in the world and flies back when you walk away.
- Items are taken with the hand, not the fingertip. A quick grip takes one, half a second the stack, pulling apart with the other hand splits.
- A throw drops, the mouth eats, the trigger held uses. A held item stays in the hand when the bag goes away.
- 5 slots a row, 14 a page, companion slots as their own group. No opening bag, no categories.

**Watch, tablet, phone**

- The watch is the red fitness watch on the left wrist: energy bar as in the HUD, quest mark; tap for the tracker, slide for effects and wallet. Missed notices wait as a badge.
- Pick-ups: a note at the spot, and a list on the watch, each with its own switch.
- The tablet hangs at the left hip, is worked by finger alone and drops back at once when let go. Slate only, no storybook. Stations keep the panel.
- The phone hangs at the chest; its camera works in first person from the phone itself.
- Tried and dropped: the armband slate, the palm display, the watch over the sleeve.

**Picking up and cooking** (all of them: `docs/PICKUP_COOKING.md`, marked "decided")

- Taking something changes nothing in the game until it reaches the bag or the pot. Let go elsewhere, it goes back.
- The pot is the menu. Stirring in circles cooks after 2.5 turns; the spoon stays anchored in the soup until lifted clearly.
- A new recipe stays at the pot, without the game's camera scene. Everything has a way back to the flat menu.

## 7. Game facts and lessons not written elsewhere

**Il2Cpp, Harmony, BepInEx**

- Don't patch methods that take a struct (`Item`, `CancellationToken`): it breaks them, and once broke a confirm popup.
- The game's inventory events never reach our listeners; the bag is compared 4 times a second instead.
- BepInEx keeps a saved value when a default changes. To make a new default count, rename the key (`BackpackSlotLook2`).
- In hot loops use `System.Math` and `System.Random`; `Mathf` and `Random` are calls into the game.
- "Return to title" destroys objects that aren't on the game's keep list and replaces Rewired (`KeepOnReset.cs`).

**Loading and drawing**

- Load game assets with `Mdl.Utils.MdlAddressables`; plain Addressables fails on the `guid:` addresses. Item data: `ItemDatabase.Instance.GetItemData`.
- A clothing prefab has a white placeholder material; the real one and its colours come from the clothing piece's script.
- The game's shaders may not be loaded yet when the world is entered: try again. On the fallback shader every mesh needs white vertex colours.
- Never change URP's renderer list in the middle of the camera loop: it froze the picture. Do it once before rendering.
- UI cameras use a copy of the renderer with depth priming off, else nothing they draw writes depth.
- Register materials and meshes made for the UI with `Made.cs`, so they go with what wears them.

**Menus**

- The game's yes/no boxes (`UiRoot.GenericAlert`, `GenericSystemAlert`) are on no menu stack.
- Press button hints only through `HintTap.cs`. The hints take no clicks themselves.
- The HUD's inventory button can open wardrobe, furniture or mounts. `RedirectionType.MenuInventory` opens the inventory itself.
- A game menu switches its canvases back on and adds new ones: a hidden menu must be hidden again every frame.
- The game tracks a duty or a quest, never both. Duties, events and the collection track only through the Track hint.
- The game drops whole slots only: dropping part of a stack means splitting it first.

**Body**

- Never bake the body copy from the live, driven pose: put hands and feet at rest first. Measure fingertips in the pose that was baked.
- Eye height is measured once while idle. Following the animated eye bones made the shadows swim.
- Tool meshes can't be read at run time; they were exported to `.decomp\tools`. The game's photo in VR was 2 x 1 pixels, because it takes its size from the menu's scale.

## 8. What is where

**On GitHub**

| Branch | What |
|---|---|
| `armband-own-pages` | Side branch, never to be merged: the dropped armband's own layout for tracker and effects, on top of the state of build watch46 |
| `ui-reset` | Side branch, never to be merged: the first UI reset and a recorder of bag, item and accessory models |
| `claude/project-thread-3f79sj` | Fully in main, can be deleted |

**Only on the PC** (`D:\GitHub\DDV-VR`)

- Branches that can go: `claude/project-thread-lj8vd5`, `phone-fixes`, `remove-armband`, `ui-backpack`, `ui-reset-clean` and `ui-watch` are in main.
  `pickup-b-test` is only two merges of work that is in main. `armband-slate` and `test-rig` are earlier states whose content is in main's history.
- **Never push `ui-watch-backup`, or the PC's own `armband-own-pages`, `armband-slate` or `test-rig`:** they hold the real name in two docs. The
  `armband-own-pages` on GitHub is a cleaned copy.
- The worktree `.claude\worktrees\ui-reset` (on `phone-fixes`) has no uncommitted changes. Its `dist\test-rig` holds the rig's runs and backups. There are no stashes.
- `dist\test`: every test build. `dist\pickup`, `dist\review`, `dist\ui-rework`: logs, records and pictures per build.
- `.decomp`: the decompiled game and offline tools; several folders have a `README.txt`. `.decomp\cloud\realshader` draws with the game's real shader.
- `TODO.md` (the user's list) is old (its problems date from before the rewrite, and the armband it mentions was dropped). Its control ideas are also in `FRAME_LAYOUT.md`; go through it with the user before relying on it.
- `KEJ-TESTS.md`: headset checks of the oldest features, some still unticked.
