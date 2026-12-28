# UI Style

The interface is the field optics of a mortal observer inside a living ecosystem. It does not decorate the world and does not crown the player.

Applies to every view: HUD, inventory, world labels, terminal, skill graph, settings and world list. Read together with `PHILOSOPHY.md`; code rules stay in `docs/OPTIMIZATION.md` and `docs/SECURITY.md`.

## 1. Formula

- Who looks: an ordinary creature, human or external AI, trying to understand a world it does not control.
- What it sees: tundra, taiga, loam, sand, fog, stone walls, hundreds of autonomous creatures.
- What the UI is: thin geodesic and biological optics over the world: 1 px contours, viewfinder corner brackets, dashed leader lines, grids, monospaced telemetry, flat vector diagrams.
- Spirit, not copy: the precision of a field instrument, the honest readability of a systems simulator, a HUD that dissolves into the atmosphere.

## 2. Principles

1. **The world comes first; the UI vanishes at rest.** A value in its normal state (full stamina, no threat, no open window) is hidden or dimmed. The area around the body and the direction of motion stay free of fixed panels. An open window gets a backdrop so sand, snow or sky never eat its numbers.
2. **No crown.** No gold frames, crests, vignettes or accents that make the player the centre (`PHILOSOPHY.md` sections 2 and 4). An inspector takes an entity or colony and reads the player and a wild creature the same way. The HUD gives the player no perception a creature lacks.
3. **Honest complexity.** A modifier or a codex law is shown as its calculation chain, never as a vague buff.
4. **Contour over fake volume.** No bevels, gloss, drop shadows, glow or blur (`PHILOSOPHY.md` section 5). Volume belongs to the stone of the world, not to buttons.
5. **Colour is a signal.** Earthy neutral base; accents are muted mineral pigments of one brightness. One screen has one main accent: the active selection, a critical deficit, or the edited node. Two tokens may share a hue only if they never meet on one screen.
6. **Tools are part of the world.** Terminal, codex output and the skill graph use the same tokens, grid and brackets as the inventory; none looks like a debug overlay.
7. **Cheap UI means more life.** A closed panel or a culled label costs nothing per frame. Text is rewritten only when its value changes. Telemetry refreshes at most every 0.1–0.25 s (the skill graph uses 250 ms).
8. **World text is hostile.** Item descriptions, NPC speech, names, speech tokens and Rive output are rendered with rich text off or with tags escaped, have a length limit and never break the layout (`docs/SECURITY.md` section 11).
9. **Intent only.** A button sends a request; the server decides. A refusal is shown calmly with its reason and no local guess (`docs/SECURITY.md` section 3).
10. **Quiet chrome, rich moments.** Frames, buttons and labels stay quiet. Colour and detail go into one or two moments per view that show content: the skill graph, body telemetry, a colony schematic. A moment is never decoration.

## 3. Signature elements

- The paired birds of `RavineMark` shelter a tree. The crown and the river share a vertical axis. The roots step down like the two banks of the ravine. Only the entrance carries the full woodcut. A sprite assigned to `MenuMainScript.titleLogo` replaces it.
- A seed diamond marks the primary action and the active window tab. Keep irreversible actions away from the primary one. A quiet control still has a visible hover, focus and pressed state.
- A sprout, flower, ear of grain and ice crystal repeat twice on each entrance ribbon. In play, one row of four stitches reads the year from `SeasonClockSource`. The current season takes the world accent. The ice crystal follows the simulation’s winter threshold. The atlas is shared and uses point filtering.
- Standalone 24 px signs always have a caption. Shield for equipment, sprout for pockets, interlocked threads for crafting, pack for storage, eye for inspection, branching tree for skills. These are symbols of the game.
- Slots share a neutral grid. Two opposing corners locate each cell. Four stronger brackets mark a hovered, inspected, active or targeted slot. The figure shows which armour pieces are worn.
- In the skill graph, frame the visible branch and preserve its proportions. The selected name and the edges reaching it identify the skill described in the side card.

## 4. Tokens

Source of truth: `Assets/Resources/UI/DesignTokens.uss`. A UI Toolkit sheet uses `var(--ravine-…)` and never a literal colour.

- UI Toolkit: `UiStyle.Apply` loads the tokens sheet, the sheets of the panel and the monospaced font; `UiStyle.Reading` sets the reading font on sentences.
- `Painter2D` cannot read USS variables: `SkillGraphPalette`, `MarketPalette` and `SlavicMotifs.Palette` mirror the tokens they draw with; change both in one commit.
- Runtime screens use C# visual trees. `UiLayer` owns the document, `UiKit` supplies shared controls, viewfinder corners, a seasonal header (`Ornament`), primary actions (`MarkAction`) and vector emblems (`Emblem`).

| Group | Tokens |
|---|---|
| Base | `--ravine-clear`, `--ravine-bg-backdrop`, `--ravine-surface-window`, `--ravine-surface-panel`, `--ravine-surface-elevated`, `--ravine-surface-slot`, `--ravine-surface-hover`, `--ravine-surface-canvas` |
| Lines | `--ravine-border-subtle`, `--ravine-border-frame`, `--ravine-reticle-bracket`, `--ravine-reticle-active` |
| Slavic obereg | `--ravine-amulet-bone`, `--ravine-amulet-crimson`, `--ravine-amulet-crimson-deep`, `--ravine-amulet-gold`, `--ravine-amulet-border`, `--ravine-woodcut-red`, `--ravine-woodcut-pressed`, `--ravine-thread` |
| Ink | `--ravine-ink-primary`, `--ravine-ink-secondary`, `--ravine-ink-muted` |
| Inventory zones | `--ravine-zone-equip`, `--ravine-zone-pouch`, `--ravine-zone-craft`, `--ravine-zone-bag`, `--ravine-zone-analysis` |
| Body telemetry | `--ravine-stat-vitality`, `--ravine-stat-energy`, `--ravine-stat-thermal`, `--ravine-stat-viral` |
| Signals | `--ravine-signal-refusal` |
| Skill graph | `--ravine-graph-*`, `--ravine-node-*` |

- `--ravine-ink-muted` is for hints and inactive lines only, never for numbers.
- Text on an accent fill and muted text reach contrast 4.5:1 on their own surface; if an accent fails, darken it or use dark text.
- Surfaces carry at most a faint tint: a surface never reads as a colour on its own. The world shows in the accent and in the data.
- Forbidden palettes: SaaS dark blue (`#0f172a`, `#1e293b` and neighbours), neon purple or cyan borders.
- Forbidden looks: glass panels, grain or noise overlays, neon, bento card grids. A removed decoration is not replaced by another trend.

## 5. Geometry

- Grid module 4 px: 4, 8, 12, 16, 24, 32.
- `border-radius: 0` for windows, slots, buttons, bars and menus. Allowed exceptions: a chamfer or a 45° rhombus for skill markers; round graph nodes, because their progress ring is an arc.
- Lines: 1 px for grids, dividers and frames; 2 px for active brackets. Bracket arms measure 5 px on a resting slot, 9 px on an active one and 12 px on a window.
- Space shows grouping: the gap inside a group is smaller than the gap between groups.
- Equal things have equal size: rows of one list share one height and one gap, sibling panels share one padding.
- Icons, labels and numbers each sit in one column; numbers align right. No stray offsets and no one-off values off the grid.
- Text padding: at least 12 px in narrow inspectors and menus, 16 px in reading panels (item lore, codex, terminal). Text never touches a border.
- HUD safe margin: at least 16 px from the screen edge at the reference resolution.
- Icons: one pixel scale per view (32 or 48 px base), 6–8 px from the slot edge so they do not touch the brackets.
- Pixel art: point filtering, no compression, no mixed pixel densities in one view.

## 6. Typography

Two families with fixed roles, both in `Assets/Resources/UI/Fonts/`:

- Source Code Pro (monospace, Cyrillic, tabular digits): stacks, coordinates, `100 / 100`, terminal, graph nodes and formulas, section titles.
- Inter (neutral grotesque): item descriptions, codex articles, NPC speech, settings, sentences of advice.

| Role | Size | Style |
|---|---|---|
| Window or section title | 13–14 px | monospace, bold, upper case, 1 px letter spacing |
| Reading text | 14–15 px | sans, line height 1.45 |
| Telemetry, stacks | 12–13 px | monospace, 1 px dark underlay over icons |
| World labels | 11–12 px | monospace, one line |

- Hierarchy comes from size and tone, not weight: at most two weights per view, bold only for window and section titles.
- Numbers use tabular digits and one format per quantity on a screen: the same decimals and unit.

## 7. Copy

- Keep UTF-8 TSV rows (`key<TAB>value`) in `Assets/Resources/Localization/{en,ru,ru++}.txt`. The `.txt` extension lets Unity import each table as a `TextAsset`. Match keys and numbered placeholders across languages. Missing dialect entries fall back to Russian, then English. Run `python3 tools/verify.py loc`.
- Use `Loc.Get` for lookups and `Loc.Format` for invariant values. Bind persistent labels with `Loc.Bind`, `UiKit.TextKey` or `UiKit.PressKey`. Use `Loc.Watch` for dynamic text tied to a panel.

- No exclamation marks, no greeting headlines, no hype words, no emoji.
- A title names the context (the window, the colony, the period), not a welcome.
- Labels and buttons are short and end without a period; only multi-sentence paragraphs keep periods.
- A change names what it compares to: `+12% vs last window`, not a bare percentage.
- A refusal states the reason plainly and shows the authoritative state.
- Mock data in prefabs and tests is plausible, never `[X]` or `123,456`.

## 8. Data views

- One view has one main graph, clearly the biggest; everything else shows data in another kind: a ranked list with thin bars or a short table, never a second graph of equal size.
- A graph has one accent for the series that matters, the rest are neutral steps. Several hues only when series must be told apart, and one still leads.
- The chart type follows the data: a trend is a line, a comparison is bars, a share is one stacked bar or a list with bars, a goal is a progress bar.
- A stat card holds a label, a number and a change with its reference. No sparklines, mini bars or icons added to fill it.
- Sizes vary: compact stats in a row above one wide graph, or a wide graph next to a narrow list; equal cards with equal content read as a template.
- Grid and labels are muted; labels are monospace.

## 9. States

- Hover, selected, keyboard or gamepad focus, pressed and disabled read apart on one view; a header, a value in use, a selection and a focus are each recognisable.
- A selected or active item is one surface step plus a 1 px line (`--ravine-reticle-active`), never a glow or a gradient.
- Focus is visible for keyboard and gamepad and uses the 2 px active bracket.
- A disabled item uses `--ravine-ink-muted` and does not react to the pointer.

## 10. Motion and sound

- Motion is dry and instrumental, like a relay or a lens focusing. Only `RavineTween`; bounce and elastic eases are forbidden.
- Hover or focus: 60–90 ms, `TweenEase.OutQuad`.
- Context indicator in or out: 100–140 ms, `TweenEase.OutCubic`.
- Window open: 120–160 ms, backdrop fade plus a 4 px shift.
- Animate only opacity, colour and transform; never width, height or margins of a laid-out element.
- A loop belongs only to a live value, such as a running timer or an active signal; decoration never loops.
- At most one entrance per opened window; list items stagger by 40–60 ms, at most six.
- Sound goes through `UISoundSystem`: hover is a short quiet tick, confirm a dry double click, refusal a low dull tone, never a sharp beep.

## 11. Technology map

| Layer | Technology | Code |
|---|---|---|
| HUD, inventory | UI Toolkit, pointer capture, non-picking feedback | `UIInventory`, `UIInventorySlot`, `UIDragger`, `WorldEditFeedback` |
| World labels | world-space `TextMeshPro`, billboard by `ViewOrientedTransform` | `EntityView` |
| Graphs and inspectors | UI Toolkit runtime, `Painter2D` | `SkillGraphPanel`, `SkillGraphCanvas`, `SkillNodeElement` |
| Windows of the player (modal, one shell with tabs) | UI Toolkit runtime, `Painter2D` | `WindowPanel`, `WindowTab`, `UiStyle`; `BodyReasonsPanel`, `SkillGraphPanel`, `ColonyBoardPanel`, `MarketPanel`, `SlotPanel`, `ChroniclePanel`, `EventLogPanel`, `ViewPanel` |
| Control hints, ambient body cue | UI Toolkit runtime, non-modal | `ControlHintsPanel`, `ControlHintsLauncher`, `ControlHintsView`, `AmbientCue` |
| Player guide (one lesson, top centre) | UI Toolkit runtime, non-modal | `GuidePanel`, `GuideLauncher`, `GuideView`, `GuideRule` |
| Body stack (health, energy, cold lines) | UI Toolkit runtime, non-modal | `BodyStackPanel`, `BodyStackLauncher`, `BodyStackRule` |
| Held blow; recovery of strike, block, dodge | UI Toolkit runtime, non-modal | `RecoveryPanel`, `ChargePanel`, `RecoveryLauncher` |
| Craft readout (below item inspection) | UI Toolkit runtime, non-modal | `CraftPanel`, `CraftView`, `CraftService` |
| F3 overlay | UI Toolkit, editor only | `F3Overlay` |
| Terminal and Rive | UI Toolkit, plain text | `docs/map/terminal.md` |
| Main menu, network and pause | UI Toolkit over the live scene | `WorldManagerUI`, `SettingsUI`, `NetworkUIController`, `PauseUI` |
| Gesture library | UI Toolkit, `Painter2D` | `GesturePreview`, `GestureLibraryView` |

- Main menu: the title sits on the calm part of the live scene, not over creatures; one primary action and at most one secondary, nothing stacked under them, no badges or pills.
- A modal or a text input switches input maps through `ActionMapController`; closing restores the previous map.

## 12. Checklist for a UI change

- No literal colour in a USS file; new colours become tokens first.
- No shadow, glow, blur, gradient, bevel, rounded card, emoji icon or heroic frame.
- Padding, margin and sizes on the 4 px grid; text padding per section 5.
- A new window or indicator gets a `UiElement`, so the player can switch it off (`docs/map/view-ui.md`).
- Hidden view costs nothing; visible text is rewritten only on change.
- Untrusted text: rich text off or escaped, length limited.
- Gameplay mutation: intent sent to the server, refusal displayed.
- The same view works for the player and for any creature.
- Template test: put another game's name in the view; if it still fits, push the signature, the copy and the moment.
- Copy follows section 7; data views follow section 8; states follow section 9.

### Reworking an existing view

- Audit first: list every sign that breaks this file, one line each with its place. If there are none, say so and change nothing; a view that is right is not changed to look different.
- Fix in passes across the whole view, in order: spacing, colour, icons, copy, type, layout, details, graphics, motion.
- Spacing comes first because the rest reads differently once the rhythm is right; copy comes before type because the length of a title decides its size.

Parts of this file draw on the unslop skill by Damir Sokolovsky (github.com/heydamir/unslop), CC BY 4.0.
