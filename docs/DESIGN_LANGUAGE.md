# Design language of the VR UI

This is the single source for how every VR UI piece of the mod looks and behaves. The rule: **the VR UI looks like the
game's own flat UI.** Every value below was read from the game's assets (Unity 6000.0.62f1 build, exported with
AssetRipper with the game's IL2CPP script data, `.decomp/ui/out3`, local and git-ignored). Each value names its
source: a sprite (its pixels), a prefab (`Image.m_Color`, TextMeshPro `m_fontColor`) or a component field.
Reference pictures: `dist/ui-rework/design/` (`palette.png`, `frame-sprites.png`, `energy-sprites.png`,
`energy-bar-flat.png`, `energy-bar-upright.png`, `toast-composed.png`, `buttons-composed.png`).

This replaces the mod's earlier look (the tool wheel's lavender, deep indigo faces, purple accents). Those
colours are not in the game's flat UI and are no longer used.

## 1. Colour theory of the game's UI

The flat UI is built on one cool / warm pair:

- **Cool base:** a desaturated navy, for panels, dark buttons and dark text, with a pale lavender-white for light
  surfaces and light text. These are a blue of about 225°, with low saturation in the dark tones and very low
  saturation in the light ones. Contrast comes from lightness, not from hue.
- **Warm accent:** gold to amber (about 40°), for whatever is selected, highlighted or precious: selected buttons
  and tabs, decorative lines, stars, the friendship bar. Gold on navy is the complementary pair that the whole UI
  rests on.
- **Signal colours:** each one belongs to one meaning, at full saturation, and appears only there. Energy is cyan,
  well-fed (over-full) energy is yellow, low energy is a soft red glow, a new notification is orange-red, and the new
  quest mark is violet.

There is no magenta or purple in panels, frames or text. The one violet in the game's UI is the "new quest" icon
(`icon_quest_new`). The menu's top band (`bg_menu_top`) is a slate blue (#5F629F), not purple.

## 2. Palette

All hex values are sRGB. "@a" is alpha. Everything a VR UI draws takes its colour from this table; a colour not in
it is a bug.

| Role | Name in code | Hex | Source |
|---|---|---|---|
| Panel, dark button, dark slot | `Navy` | #2A344F | `btn_common_dark_104` pixels; tint of dark `btn_common_circle_120` / `label_gamepad_round` (HudMenu); `btn_tab_menu_unselect` pixels |
| Panel, second tone (headers, dark ink on gold) | `Navy2` | #3B486D | TMP colour (443 uses: StorageMenu, BlueprintMenu, prompts); Image tints |
| Dark text on light surfaces | `InkDark` | #2A354F | TMP colour of the quest label, buff time `999 / 999` (HudQuestTracker, BuffItem) |
| Notice / toast band | `Band` | #4C5B9A @0.90 | `bg_popup_384` pixels (HudNotificationItem, BuffDetailList) |
| HUD quest backdrop | `Backdrop` | #030525 over `bg_hud_quest` (#29334E @0.5, soft edges) | HudQuestTracker `Background` tint and sprite |
| Light surface, light text (the main text colour) | `Lavender` | #E8EAFA | TMP colour (1583 uses, 115 in HudMenu); `progressbar_bg`, `btn_common_text_104`, `btn_dialog_white` pixels; IconBg tint (HudNotificationItem) |
| Brightest text | `OffWhite` | #F2F3FF | TMP colour (popups, policy prompts) |
| Pure white (icons, values on dark) | `White` | #FFFFFF | buff title and time text (BuffItem) |
| Light-blue panel (tooltip) | `Periwinkle` | #97B4FF @0.95 | `bg_tooltip` pixels |
| Choice / unselected list item | `ChoiceBlue` | #85A3F1 @0.89 | `bg_inventory_choices`; `btn_crafting_unselect` #A0B0F0 |
| Secondary text on navy | `SoftInk` | #A2B3F3 | TMP colour (Mount, ExpansionPurchase) |
| Gold decorative line | `GoldLine` | #FFE799 | `deco_line`, `deco_corner_long`, `deco_bottom_middle`, `bg_popup_384` edge |
| Selected, gradient top | `GoldHi` | #F8C060 | `btn_common_text_104_select`, `btn_dialog_choice_selected`, `btn_tab_menu_select` (top) |
| Selected, gradient bottom | `GoldLo` | #FFE199 | the same sprites (bottom) |
| Highlight cream (tab text, highlight tint) | `Cream` | #FCF2C6 | TMP in MainMenuFrame; tint of `btn_tab_menu_highlight_main_nav` |
| Quest label / portrait | `QuestGold` | #F1DA9A / #FFE29B | HudQuestTracker `LabelContainer`, `Portrait` tints |
| Inventory accent text | `Blush` | #FFE4FD | TMP in InventoryMenu (8 uses) |
| Energy fill | `Energy` | #36C7FE (gradient #5BE0FF → #1EA5FF) | `img_hud_stamina_full` (ManaBar `Fill1/Normal`) |
| Energy icon | n/a | #B9F9FF → #3ED3FE, white rim | `icon_energie_256` |
| Well-fed (over-full) fill | `EnergyBonus` | #FAFD1A, soft yellow glow | `progressbar_energie_bonus` (ManaBar `Fill2`) |
| Low energy | `EnergyLow` | glow #FEA5A5 round the fill; empty fill #A091A7 | `bg_hud_stamina_empty`, `progressbar_energie_warning`, `progressbar_energie_empty` |
| Bar track | `Lavender` | #E8EAFA | `progressbar_bg` |
| Friendship fill | `Friendship` | #FFC560 | `img_hud_best_friendship` (BuffItem progress bar) |
| Accent blue (round HUD icons) | `AccentBlue` | #49B7E8 | tint of `gameloft_white` / `hud_icon_circle` (HudMenu) |
| Notification dot | `Notify` | #FE7544 in a #E3E6FF ring | `icon_notification` |
| Star / rarity gold | `Star` | #E8C878 | `icon_star_76` |
| New quest mark | `QuestNew` | #B860F8 (icon only) | `icon_quest_new` |
| Disabled / locked | `Locked` | outline #8090C8 on clear | `btn_bg_inventory_locked`; `deco_line_blue_losange` |
| Screen dim behind menus | n/a | #000028, up to @0.4 at the corners | `bg_menu_corner` (MainMenuFrame) |

## 3. Typography

- **Font:** Josefin Sans, as TextMeshPro SDF assets.
  - `JosefinSans-SemiBold SDF`, the default: 4049 texts.
  - `JosefinSans-Regular SDF`: 920.
  - `JosefinSans-Bold SDF`: 331 (numbers, "+" marks).
  - `JosefinSans-MediumItalic SDF`: 99.
- **Materials (presets):**
  - `... Atlas Material`: plain, no outline. This is nearly all text.
  - `JosefinSans-SemiBold SDF-Glow`: 64 texts.
  - `CutsceneText_...`: cutscenes.
  - `LevelUp_...`: level-up.
- **Shadow:** a second copy of the text in #2A344F @0.5, offset (1, -1) (ManaBar `PlusIcon/Shadow`). The game
  doesn't use an outline.
- **Sizes on the HUD** (canvas units, 1080 tall):
  - 22 for body text (135 HUD texts).
  - 16–18 for small labels.
  - 24 for buff titles.
  - 28–30 for headers.
  - 52 for big "+" marks.
- **Colour:** Lavender #E8EAFA on navy, InkDark #2A354F on light or gold surfaces.
- **Casing:** as the localisation gives it (sentence case). The game adds no upper-casing.

For VR: load the game's TMP font assets at run time (they're loaded while the HUD is). Keep the colours above. Scale
the sizes so a body line is about 1° of view at reading distance or larger.

## 4. Shapes and frames

Sprites are 200 px per unit on a 100-units canvas, so a sliced border is drawn at half its pixel size.

| Shape | Sprite (9-slice border L, B, R, T) | Look |
|---|---|---|
| Pill button, light | `btn_common_text_104` (50, 50, 50, 50) | Lavender, fully round ends, no border |
| Pill button, selected | `btn_common_text_104_select`, `btn_dialog_choice_selected` (58, 56, 58, 54) | gold gradient GoldHi → GoldLo, top to bottom |
| Pill button, dark | `btn_common_dark_104` (50, 50, 50, 50) | Navy, flat |
| Round button | `btn_common_circle_120` / `_select` / `_248_select` | Lavender, or the gold gradient |
| Circle | `bg_circle_r32`, `label_gamepad_round` | white, tinted |
| Rounded rectangle | `bg_rect_r5` (15 on each side), `bg_rect_r10` (21 on each side) | white, tinted: icon backdrops, labels |
| Notice band | `bg_popup_384` (254, 10, 16, 12), used as left half and mirrored right half | Band blue, fading out at its outer ends, a gold line along the edge |
| Decorative line | `deco_line` (160, 0, 4, 0) | 4 px gold line fading in from one end, used in pairs around a title |
| Corner ornament | `deco_corner_long`, `deco_bottom_middle` | gold, at a menu frame's corners and bottom middle |
| Tab | `btn_tab_menu_unselect` (navy strip), `btn_tab_menu_select` / `_main_nav` (gold with a gold diamond), `btn_tab_menu_hover` (warm grey) | the main menu's tabs |
| Side tab marker | `icon_tab_side_select` | gold bar with a diamond |
| List / crafting item | `btn_crafting_unselect` (ChoiceBlue), `_select` (white with gold edge), `_hover` (gold) | a tab with a small notch |
| Inventory slot frame | `btn_bg_inventory` (white), `_select` (gold), `_locked` (outline only) | tall rounded strip |
| Tooltip | `bg_tooltip` | Periwinkle panel with gold line ornaments |
| Bar track | `progressbar_bg` (1, 0, 29, 0) | Lavender, round right end |
| Bar fill | `img_hud_stamina_full`, `img_hud_best_friendship` (17, 0, 17, 0) | round both ends, vertical gradient |
| Filter chip | `btn_filter_default` (navy-grey), `_selected` (ChoiceBlue with gold rim), `_hold`, `_mouseover` | rounded rectangle |

There are no hard outlines. Edges are anti-aliased, and glow is baked into the sprites: the warning and bonus
fills, and the HUD quest backdrop. Dividers are the gold `deco_line`. Corners are fully round (pills, circles) or
r5 / r10.

## 5. Components

- **Panel (menu):**
  - The screen is dimmed at the corners (`bg_menu_corner`).
  - A navy header band, `bg_menu_top`: slate #5F629F, darker at its edge.
  - Gold lines above and below the header, and gold corner ornaments.
  - The content sits on the dimmed world: no opaque panel, apart from the navy strips.
- **Button:**
  - Normal: Lavender pill with InkDark text.
  - Selected / hovered: the gold gradient pill with InkDark text.
  - Dark variant: navy pill with Lavender text.
  - Colour transitions fade in 0.1 s (`m_FadeDuration: 0.1`, HudNotificationItem).
- **Slot:** a white rounded frame (`btn_bg_inventory`) holding the item icon. Selected: the gold frame. Locked: an
  outline only. Counts are in Bold, InkDark on a Lavender label or Lavender on navy.
- **Badge / notification:** an orange-red dot in a lavender ring (`icon_notification`, 48 px).
- **Info panel / card:** Periwinkle tooltip (`bg_tooltip`) or a navy panel with Lavender text and gold line
  ornaments.
- **Toast (HudNotificationItem, 400 × 100):**
  - Left and right halves of the `bg_popup_384` band, with a gold top border.
  - A 72 px icon on a Lavender r5 backdrop at the left, and text in Lavender.
  - It fades in and out over 1 s (`_fadeInOutDuration: 1`). Its content tween lasts 1 s, ease type 21 (likely
    "out circ").
- **Quest tracker:** a dark translucent soft-edged backdrop (`bg_hud_quest`, tint #030525). The header is a
  gold-tinted round portrait (#FFE29B) and a gold label (#F1DA9A) with InkDark text, followed by the objectives in
  Lavender.
- **Buff list:** the toast band with gold `deco_line` borders around the title. Each buff is a 76 px icon (tint
  Lavender) with a dark amount pill (`btn_common_dark_104`), a time in white and a friendship-style progress bar.
- **Energy bar (ManaBar):** see section 8.
- **Tab:** see the shapes table.

## 6. Icons

- Soft, rounded, two-tone icons with a thick white or light rim and a vertical gradient (light top, saturated bottom).
  For example `icon_energie_256` and the currency icons.
- Small HUD glyphs are flat Lavender (`hud_icon_parameters`).
- Use the game's own icon textures at run time. Don't redraw them.

## 7. Motion and sound

- **Toasts:** fade in and out over 1 s; their content tween lasts 1 s.
- **Buttons:** colour fade 0.1 s.
- **Energy bar:**
  - A change tweens over `AniDuration` 2 s.
  - "Not enough energy" shakes it: amplitude 10, every 0.08 s, 3 times.
  - Low energy shows the warning glow (`AnimateLowMana`, `AnimateWarningLowMana`).
  - A refill shows a "+" (`PlusIcon`, Josefin Sans Bold 52, Lavender with its shadow).
  - Over-full sparkles: particles, additive.
- **Friendship bar:** a glow animation (`CharacterFriendshipBarGlow` / `RemoveGlow` clips).
- **Sounds:** the game plays FMOD events for its UI (for example `HudNotifications._sfxNotif`, ObstacleCourseHud's
  countdown). Their event names weren't readable in this export. For VR, play the game's own events where a VR
  piece stands in for a flat one. Don't add new sounds.

## 8. The energy bar (reference for the watch)

From `HudMenu.prefab` > `ManaBar` (240 × 45, top-left of the HUD) and `Mdl.Ui.ManaBar`:

| Part | Sprite | Size, place | Colour |
|---|---|---|---|
| Track `Progress/Background` | `progressbar_bg`, sliced | 185 × 20, from x 29.5 | Lavender #E8EAFA |
| Low-energy halo `Background/Low` (off) | `bg_hud_stamina_empty` | round the track | red glow |
| Fill `Fill1/Normal` | `img_hud_stamina_full`, sliced | 18 tall; its width is the energy (WidthMin 178 .. WidthMax 380 as the maximum grows with level) | cyan #36C7FE gradient |
| Fill when low `Fill1/LowMana` (off) | `progressbar_energie_warning` | over the fill | cyan with a red glow |
| Fill when empty `Fill1/Empty` (off) | `progressbar_energie_empty` | | grey-mauve, red glow |
| Over-full `Fill2` | `progressbar_energie_bonus`, horizontal fill | 32 tall, after the fill | yellow #FAFD1A with glow; sparkles |
| Icon `Icon/Normal` | raw image, `icon_energie_256` (loaded at run time) | 42 × 42, its middle 25.5 from the bar's left: it overlaps the track's left end | cyan cloud with a white rim |
| Icon when empty `Icon/Low` | `icon_energie_empty_256` | | grey-mauve, pink rim |

Values: `ProfilePlayer.Mana`, `GetMaximumManaAmountForLevel(level)`, and the over-full maximum
`GetMaximumExceedingManaAmountForLevel(level)` (the game's `Refresh` uses `ManaData` field 52: maximum × it / 10).
Changes arrive through `ProfileEventDispatcher.OnManaChanged`, and a level-up through `OnPlayerLevelGained`. The
upright VR version is the same bar turned 90°, with the icon at the bottom (`energy-bar-upright.png`).

## 9. Rules for the VR UI

1. **Copy the flat counterpart.** Every VR piece that stands in for a flat one copies its look (sprites, colours,
   font, layout proportions) and its behaviour (states, tweens, sounds). It may be scaled up and turned to fit the
   VR place, keeping its proportions.
2. **No counterpart:** build from this palette, these frames and this font. Never invent a new style.
3. **Use the game's own assets** (sprites, TMP fonts, icons, sounds) at run time where they can be loaded. Redraw
   only when an asset can't be loaded, and then from the values here.
4. **No colour outside the palette.** Signal colours keep their one meaning.
5. **One design language, shared settings.** The look lives in one place in the code (`UiLook`). The look settings
   (card style, opacity, slot look, item card place, hover motion, marker place, cloud) stay shared across every
   UI, as the backpack set them up.
6. **Readable in VR:** keep the game's contrast pairs (Lavender on navy, InkDark on Lavender or gold), at least 1°
   of view for body text, and no thin lines under 1 mm at arm's length.

## 9a. Touch (watch31)

One touch behaviour for every surface a finger presses: the watch face, the tablet, the menu screen (panel or tablet).

- The touch point is the drawn index fingertip as it is once the hand points, also while the finger still stretches; a hand that
  doesn't point (it holds something, PointNearTouch off): in its current pose (measured on the drawn skin of the index's two
  outer joints; watch32 added the last one, whose few vertices were left out), the only finger you see. A free hand within 12 cm of a touch surface points (index straight, the others closed; [Hands]
  PointNearTouch), until it is 4 cm farther out for 0.2 s. [Hands] ShowTouchPoint draws a dot at the exact point (testing).
- Surfaces are solid for the drawn finger: when your finger goes under the surface the drawn hand is held back along
  its normal (eased), so the fingertip rests on the glass. Past 6 cm deep the hold lets go and the touch is cancelled.
- A touch starts only from in front of the surface, at contact; a finger that arrives from behind or from the side
  under it starts nothing.
- Look and feel: within 2 cm a thin gold ring (GoldLight) on the surface shows where the fingertip will land,
  tightening as it nears; at contact a light tick and a short gold flash; when the touch does something, a second,
  stronger tick.
- What a touch does: on the watch, a tap fires while the finger rests on the glass ([UI] WatchTapDwell 0.12 s, at
  most WatchTapTravel3 1 cm sideways), and a quicker one fires as it lifts with the same travel (watch32: his quick
  taps were 0.11 to 0.17 s); a slide of WatchSlideTravel 1.2 cm turns the page and never taps. On menus (the game's and the tablet's home), the press and its release are a click, as with a mouse; a
  slide in between is a drag or nothing.
- The tablet's action bar (watch37, `Tablet.Bar.cs`): on the chin under the screen, outside the game's picture,
  pills 140 units (about 2.4 cm) tall in Navy2 with a faded GoldLine edge, Ink bold text, our button picture
  (VrGlyphs) at the left; gold while pressed. Back (B) and Home at the left, then the menu's hints.
- The tablet's body (watch38, `Tablet.Model.cs`, [UI] TabletModel): solid, lit by the world (the game's
  PBR/PBR Clothing shader, colours from a swatch texture). Slate: navy #2A344F slab 1 cm thick, corner 1.2 cm, a
  1.5 mm gold #F8C060 line 3 mm in round the front, a 4 cm thumb rest left with an oval dimple in #3A466A, 1 cm frame
  top and right, the strip as the bottom; back: a #3A466A line 1.5 cm in, a 4 cm gold four-point star. Storybook:
  2.4 cm, navy covers 3 mm proud of a #F6F7FD page block, a round #5F629F spine 3 cm wide with three 4 mm gold bands,
  3 cm gold corner caps, a light page 1 cm round the screen; back: a gold border 1.5 cm in, a 4.5 cm gold star.
- The phone's screen (watch50, `Watch.Screens.cs`, `Watch.ScreenPages.cs`): the watch face's navy in a lavender rim,
  the HUD's energy bar along the top (icon at the left, as in the flat HUD), the pages under it, page dots at the
  bottom. The wallet is laid out in cells (icon, amount), as many to a row as fit, its text never under 4 mm capital
  height. The tracker and effects pages (watch47, `Watch.PageFit.cs`) are the game's own pieces in their own look,
  never cut at any edge: the quest or duty tracker scaled whole into the screen under the bar (it slides up or down,
  a screen at a time, only if fitting it whole would bring its text under `[UI] PhoneTrackerText`, 1.5 mm by default;
  a backdrop stretched past its panel, the duty tracker's soft glow, is measured as the panel it backs); the effects
  one at a time, each the game's own entry scaled whole to the screen (`[UI] PhoneEffectFit` % of it), a slide up or
  down moving one effect, "2 / 5" in Lavender left of the lower right corner. The game's pieces have fixed widths of
  their own (the tracker 500 px, an effect 500 x 100 px with its text auto-sized in a 370 x 100 box), so they are
  scaled, not re-wrapped.
- The VR settings box (watch39; its own world panel since watch40, the quest backdrop's deep blue in a thin gold
  line): opaque; its section column fits, sections at most 66 px and at least 2 cm on the
  panel, scrolling with the picked section and gold ▲ / ▼ cues past that.
- Hover: the game's hover (highlight, tooltip) only within [Hands] TouchHover, 1 cm, of the screen (watch35; it came
  at the 12 cm pointing distance).
- Open: the world is scaled 1.22x in first person (the character is taller than you), so the drawn hand is bigger
  than yours; not changed here. Not yet on this model: the backpack's buttons and items.

## 10. The VR pieces and what changes

| VR piece | Flat counterpart | To match |
|---|---|---|
| Backpack slots, Ring look | Inventory slot (`btn_bg_inventory`) | the ring in Lavender (empty: `Locked` outline); the selected / hovered slot gold (GoldHi → GoldLo) instead of lavender / purple |
| Backpack slots, Cloud look | (no flat counterpart: the game's own summon-cloud particles, `emitter_smokeburst`) | keep the game's particles; its tint isn't read yet, see open points |
| Item card, style A (Collectible band) | Item info panel / tooltip (`bg_tooltip`, InventoryMenu) | navy face, a gold `deco_line` band instead of a lavender frame, Lavender title, OffWhite description, values in their signal colours |
| Item card, style D (Art window) | the same | the art window on Periwinkle (`bg_tooltip`) with gold ornaments |
| Markers (quest !, gift) | Slot markers (`BackpackSlotInventoryItem._questMarker` / gift; already the game's own images) | unchanged (they are the game's sprites); fallback glyphs in QuestGold / `Notify` |
| Count labels | Slot count | Bold, InkDark on a Lavender r10 label |
| Notices (the backpack's "no" and any later notice) | Toast (HudNotificationItem) | the toast look, decided 13 December: the game's band halves and gold top line (Band + GoldLine), Lavender text, in and out over 1 s (`Toast.cs`, done). For now `[UI] NoticeLook` switches back to the cloud to compare (temporary, until Izimzizi picks one) |
| Page dots | none (built from the palette) | Lavender, the current one gold |
| Page buttons | Round button (`btn_common_circle_120` / `_select`) | Lavender circle, gold when selected, InkDark number |
| Tool ring | Tool wheel (RadialToolMenu) | its discs Lavender @low alpha, the picked one gold |
| Watch face | ManaBar + quest mark | the energy bar as section 8, upright; the face Navy with a Lavender rim (no indigo / lavender-purple); quest "!" in QuestGold |
| Quest pop-up over the watch | HudQuestTracker | the game's own piece (unchanged); its backdrop stays the game's |
| Buff page over the watch | BuffDetailList | the game's own piece (unchanged) |
| Page frame and "empty" text over the watch | none | text Lavender / SoftInk on the game's band |
| Settings menu (VR) | Settings menu (menu-settings) | navy panel, Lavender text, gold selected rows, pill buttons |
| Refusal labels | Error prompts (UIErrorMessageItem) | Lavender on Navy, the notify orange for the mark |

### Paper (cook book, pot card)

Paper is `Cream` (no paper tone of the game's was found), ink `InkDark`, second ink `Navy2`, dividers and picture frames
`Star`, the ground of a picture `OffWhite`. A gold pill (`GoldHi`, `Navy2` edge) is always a button, and nothing that isn't
one looks like it; a second, quiet button is a `Lavender` pill with a `Locked` edge. Under a finger an entry gets a `GoldHi` frame.

## 11. Open points

- The summon cloud (the tool wheel's cloud, used for the Cloud slot look) is the game's own
  particle effect (`emitter_smokeburst` with sparkles, on the hand's VFX anchor). It is purple: seen in the game and
  noted in `HandVfx.cs`. Its material and tint weren't part of this export, so there is no hex value for it. As the
  game's own effect it may be shown as it is, but its purple is not a UI colour.
- UI sound event names (FMOD) weren't readable from the prefabs.
