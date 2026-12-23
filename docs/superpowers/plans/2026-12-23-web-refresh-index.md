# The web app rebuilt to the prototype: the plan's parts

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md` (approved 2026-12-23).
**Prototype:** `docs/superpowers/mockups/2026-12-23-refresh/prototype.html`. Section numbers (§1, §2b …) are the
prototype's.

The spec covers about ten separate pieces of work. Each part below gets its own detailed plan, written when the part
before it is merged (as the earlier phases were). Each part ends with `./scripts/test.sh` green, STATUS updated, and a
fast-forward merge to main and a push (merging and pushing are authorised). Parts later in the list may use what
earlier parts produce; the "Produces" line is that contract.

| Part | Plan | What it builds | Produces for later parts |
|------|------|----------------|--------------------------|
| R1 | `2026-12-23-web-refresh-r1-frame.md` | The new style values, the shared parts (buttons, lamps, tiles, chips, tables, cards, fields, segments, switches, the no-wrap strip), the logo, the heading bar, the sidebar, the phone tab bar, the search row, the page title, and the measuring check | `dcc.css` classes and the components `Lamp`, `SectionTile`, `Logo`, `Strip`, `PageHeader`, `Toggle`, `Segments`; `Sections` (one list of every page's section); the E2E `LayoutRules` check |
| R2 | `…-r2-plan-drawing.md` | The track plan drawn as agreed (breaks, round markers, block tags, end pieces, panel links, route band, occupied glow, signals, legend and its switches, many-panel strip), the new piece types in the config, checker and tracing (curve, diagonal, crossing, wye, 3-way, slip, tunnel mouth, bridge, switch, light, tree, building, platform, water, text), the hidden flag, the old piece types replaced, samples and the JMRI importer moved over | `PanelView` drawing every piece; `PieceTypes` final list; tracing through every track piece |
| R3 | `…-r3-styles.md` | Built-in style values to the prototype, words for states per style (§6), the set-route look per style (§7), the Appearance and Words tabs | `StateWords` lookup used by every chip and table |
| R4 | `…-r4-lists.md` | Run trains (§1, §1b), Accessories (§2, §2b), Roster (§2c), Routes and the yard ladder (§11), Connections (§8), Status (§3), Layouts and the switcher (§4b) with the server no longer needing `--layouts`, and the unmocked list pages (Trains, Stock, Lines, Signal systems, Rule books) | The table-and-details-panel page pattern |
| R5 | `…-r5-details.md` | Editing a loco (§2d), Decoder settings (§9), a connection's page with the AIU row (§4), Settings and its tabs (§7), and the unmocked item pages | The item-page pattern |
| R6 | `…-r6-quick-actions.md` | The quick-actions bar (⌘K): find a loco, turnout, route, block or setting and act right there | — |
| R7 | `…-r7-throttles.md` | Throttle plug-ins (simple, functions, diesel cab), all 290 px with ⚙ and ⤢, functions in pages of 8 (§1c), the diesel cab and its mapping (§1d), full screen on a phone and in landscape (§5b), momentum and the brake on the server, the phone view (§5); the separate throttle app removed (the throttle port serves the main app's driver view) | `IThrottleKind` |
| R8 | `…-r8-turntables.md` | Turntable stopping positions (§10c): steps, used ranges, joins by setting, both ends or one, the page, the piece's stubs, tracing, samples rewritten | — |
| R9 | `…-r9-panel-editor.md` | The panel editor (§10, §10b): palette with Not placed, drag, turn, flip, resize, the modes, the right-hand panel, the plan check | — |
| R10 | `…-r10-final-look.md` | Every page measured against the prototype at 1300 × 900 and iPhone size; old CSS (`fascia.css`) and unused components removed; E2E screenshot baselines remade; the screenshot set for the user | — |

## Rules for every part

- Every dotnet command starts with `export PATH=$HOME/.dotnet:$PATH`; `dotnet test` runs with `< /dev/null`.
- Work in `.claude/worktrees/<part>`; TDD; STATUS updated; `./scripts/test.sh`; commit; `git merge --ff-only` on main;
  test; push; remove the worktree and delete the branch.
- Never commit `DCCRailway.sln.DotSettings.user`. Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Look checks are made in a browser by measuring (the `LayoutRules` check from R1), never by eye.
- Never rebuild while an E2E run is going; E2E needs `DCC_E2E=1`.
- A part may leave pages it has not reached in the old look; R10 removes what is left of it.
