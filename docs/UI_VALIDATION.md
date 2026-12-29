# UI Toolkit manual validation

Use Unity 6000.7.0f1. Record the build, device, language, profile, role, scale, screenshot and result per run. These are procedures and acceptance criteria. No runtime measurements are included.

| Viewport | Input | Profile and role | Display |
|---|---|---|---|
| 1280 × 720 | Mouse and keyboard | Clean offline | Default scale, brightest landscape |
| 1920 × 1080 | Keyboard only | Existing host | Large scale, darkest landscape |
| 2560 × 1080 | Mouse and keyboard | Existing client | Default and large scale |
| 1024 × 768 (4:3) | Keyboard and touch | Clean host | Large scale, bright and dark |
| 720 × 1280 portrait | Touch and hardware keyboard | Existing client | Both scales, bright and dark |

Repeat each row in en, ru and ru++ using maximum-length world and script names. Check focus order, pointer hit areas, scrolling to the last action, text wrapping and safe edges. Sample actual composited screenshots for 4.5:1 text and 3:1 control borders. Compare rest, hover, keyboard focus, active, selected, disabled and destructive states.

| Interaction | Procedure and expected result |
|---|---|
| Ownership | Open market during autosave, then console and Rive during background output. Only the console contains diagnostics. Run the skills command. Escape cancels pruning, closes the graph, then returns to typing. Cancel a load and switch worlds. No duplicate bindings or stale messages. |
| Entrance | Test both logo paths, empty saves, a stale UUID, a changed save, an unavailable scene and return to menu. Rapidly press Continue. Only one launch starts and a failure returns to usable navigation. Verify host, join and dedicated server separately. |
| Worlds | Browse zero, one and many saves including invalid metadata. Create, rename, save, unload, cancel deletion and confirm deletion. Replace the selected identity before confirmation. Management actions never enter a world. Select each autosave interval, reopen settings and check persistence. The expanded list must push difficulty down. Verify feature gates and persistence after reset. |
| Display | Hide all optional windows, apply, restart and press F2. Open the same editor in settings. Select preview and list entries, compare profiles, cancel, reset and apply. Check the Apply caption stays on one line beside the diamond in both editors. Locked choices retain their values. |
| Sound | Drag all three sliders to both ends and a midpoint. Check keyboard adjustment, reset and persistence after reopening. No numeric input should be visible. |
| Combat | Hold strike and jump, release at several times and compare all three views with the actual multiplier. Combine low health, shortage, colony needs, inventory, crafting refusal, drag cancellation, context menu, tooltip and damage. Check feet, target and hotbar. |
| Windows | Compare empty and dense skill, body, settlement, event and lineage data. Zoom, fit, invest, connect and cancel pruning. Filter events, open one cause and scroll to the last achievement. Each row has an emblem at left and visible title and guidance at right. Check known locations against the received packet. |
| Trade | With empty stock, reserved stock, low funds, full bag and empty book, change sides and enter three units. Confirm a full-height chart, volume legend, order book and any personal orders appear without expanding a panel. Check arithmetic, fees and unavailable sides. Move quotes, interrupt updates, submit once, partially fill and cancel. Check outside range and inspect each enabled deals tab. |
| Rive | Paste multiline Cyrillic, markup, comments, long lines and IME input. Check caret, gutter, horizontal scroll, search, undo, redo, indentation, save and run shortcuts on both platforms. Fail a write, cancel a switch and deletion, navigate to a parser error, toggle output, then reopen. Compare stored source exactly. |
| Seasons | Start in each season and cross all four boundaries with different winter thresholds. Accelerate, skip, reconnect, pause, open a modal mid-turn, trigger combat, succession and reduced motion. Check noon alignment, a single quarter turn, silent initialization and removal on detach. |
| Loading | Compare tip selection, icons and animation to the original. Stall each initialization stage and cancel. The stitched line advances only on completion and never delays activation. |
