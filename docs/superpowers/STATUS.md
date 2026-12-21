# Web app build: where things stand (2026-12-21)

Read this first when picking the work up. The spec is `docs/superpowers/specs/2026-12-14-web-app-design.md`; each
phase's plan is in `docs/superpowers/plans/`.

## State

- `main` is at the 7B merge (`098eb73`) plus this note, pushed. All unit suites pass on it (`scripts/test.sh`); the full browser suite
  (`scripts/test.sh --e2e`) passed 84/84 on the 7B branch.
- No open branches or worktrees. The only local change is the user's own `DCCRailway.sln.DotSettings.user` — never commit it.

## Done

Phases 1A to 6C, then:
- **7A** (`f2a081b`): rolling stock (`stock.json`) and trains (`trains.json`) on the server — checks, renames carried
  into trains, removal refused while a train lists it, stock pictures under `images/stock/`.
- **7B** (`098eb73`): web pages — Locos / Rolling stock / Trains tabs (`/roster`, `/stock`, `/trains`), a car's page with
  picture, trains built by dragging (with Add/Up/Down/Remove buttons too), a train chosen as a block's tag on Run trains.

## Next, in order

1. **Styling pass (design agreed 2026-12-21).** The look is set in `docs/superpowers/specs/2026-12-21-web-look-design.md`,
   with the mock-up's source in `docs/superpowers/mockups/2026-12-21-look/`.
   - **Step 1 done:** style tokens and Settings › Appearance (plan `2026-12-21-web-style-1-tokens-and-appearance.md`):
     `styles.json`, four built-in styles (Cobalt the default), each device's pick, the existing palette pointed at the tokens.
   - **Step 2 done:** Run trains and the throttle (plan `2026-12-21-web-style-2-run-trains-and-throttle.md`): the grid page,
     gap-drawn turnouts with circled numbers (hideable), tap a track to see where it leads, amber for occupied, dashed and
     faint hidden track and tunnels, block ticks, tap a train to drive it, the speed dial, Reverse / Stop / Forward, toggle
     and hold keys, Emergency stop on the phone, and the throttle app's style pick.
   - **Step 3 done:** the Status board (plan `2026-12-21-web-style-3-status-board.md`): state colours (amber only for
     occupied, grey and dashed for not known, the style's colour for thrown and on, a dark outline for a set route), the
     controls in the new look, the board as a grid of cards, and the light top bar with the power lamp.
   - **Step 4 done:** the editing pages (plan `2026-12-21-web-style-4-editing-pages.md`): one button system (the main
     action in the style's colour, the rest pale, Remove in red words, never a red fill), fields alike with their labels
     above, links and check boxes in the style, every tab selected the same way, list rows and forms as cards, the panel
     editor in the style, a lit panel button in the style's colour, and no colour left from the old palette.
   - **Next, step 5:** screenshot checks. `EditingLookTests` and `StatusGridTests` already take the screenshots step 5 can
     compare against (`test/DCCRailway.Web.E2E/screenshots/edit-*.png`, `status-*.png`). Then dark mode.
2. **7C importers:** JMRI panel import; iTrain and Rocrail only if a readable file format is confirmed.
3. **Phase 8, decoder settings:** CV read/write, decoder definitions, a Decoder screen (plain-language settings, pending
   changes as a diff, saved copies and restore, programming track or main).
4. **Phase 9, more feedback:** packet analyser plugin (listen-only on Connections), turntable accessory and wheel.

## Deferred minors (from the styling step 4 review)

- The old ink survives as `rgba(23, 38, 43, …)`: `--dcc-rule` (about 17 borders) and `--rz-text-secondary-color` /
  `--rz-text-tertiary-color`; the panel editor's canvas border and grid still use the old `#D5DBD0`. Point them at
  `--dcc-line` and `--dcc-muted`, and add the rgb form to `No_colour_from_the_old_palette_is_left`.
- `--rz-form-field-label-color` does nothing in Radzen 13.7.0: field labels take `--rz-input-placeholder-color` (the old
  ink), and a focused label takes the raw accent (about 3:1 on Signal orange). Set `--rz-input-placeholder-color` and
  `--rz-form-field-label-focus-color: var(--dcc-accent-text)`.
- Hovering an unselected Accessories tab drops its top border (`--rz-tabs-tab-selected-top-border-color: transparent`);
  set it to `var(--dcc-line)`. Radzen's hairline under the tabs is still drawn.
- Connections' "Edit" links on each card are primary buttons; they go to another page, so they should be quiet.
- The file pickers' labels ("Choose a file", "Choose a picture") never look disabled when their input is.
- `EditingLookTests.The_stop_buttons_stay_red` covers Cobalt only and not a moving loco's Stop; nothing checks a primary
  button's text on a light accent in a browser.

## Deferred minors (from the styling step 3 review)

- The pressed area chip's border uses the accent (about 2.6:1 on Signal orange's soft fill); the check mark carries the state.
- "Works" in the connection test is the style's accent, which on Signal orange reads like a warning: give success its own colour.
- `.dcc-button--plain`'s border is faint (about 1.3:1), as in the mock-up.
- `ThrottleDriverTests.The_notice_clears_on_the_next_command` failed once under a full run and passed alone: flaky.

## Deferred minors (from the styling step 2 review)

- A turnout number's tap circle (r 27) reaches almost to the next row's track; on double track a tap meant for the next track
  throws the turnout. Try r 22, or keep the hit inside the piece's cell.
- A hold key pressed and dragged off leaves its press pending, so the next plain click (a desktop screen reader's) is lost.
- A tag that is not a button still catches taps, so tapping that piece's centre shows no path (`pointer-events: none`).
- Every turnout change redraws the whole deck, even with no path shown.
- Emergency stop with a refused token says nothing (the page goes to sign-in).
- A hold key held from the keyboard does not look pressed; only its word changes.
- Space on an SVG button (track, train tag) also scrolls the page.
- The all-panels grid builds the topology once per panel on each config change.
- A walk that hits the 500-piece cap reads "comes back here".

## Deferred minors (from the 7A and 7B reviews)

- Stock and trains share the global id space: a clash is refused late as "duplicate id 'x'" with no kind, and a train
  cannot take its lead loco's id. Decide whether trains/stock get their own id space.
- Stock and train lists sort ordinally ("10" before "9"); the roster sorts naturally (`Board.CompareNatural`).
- A long unbroken id in a stock or train row can overflow at 390 px.
- No top-bar item is current on `/stock` and `/trains`.
- Block tag form: the Train choice stays chosen after the tag is typed over; it does not refresh if trains change.
- The car form accepts a length of 0 or less (the server refuses it clearly).
- No live announcement after a train item moves.
- `LocoPicture`'s `LocoId` parameter also carries a car id (rename to `ItemId`); `Edits.UsesOf`'s doc comment is out of
  date; picture wording says "loco" where it means "loco or stock" (a comment in `CommandEndpoints.cs`, the README row).
- No OpenAPI test for `/api/stock/{id}/image`; a redundant folder check in `LocoImages.DeleteIfUnused`.

## How the work is run

- Each phase: write a plan in `docs/superpowers/plans/`, commit it, build it in a worktree branch task by task with
  tests written first (watched failing), keep a ledger of decisions, then one final review by a fresh reviewer, one fix
  pass for Critical/Important findings (each with a failing test first), merge `--ff-only` to main, run
  `scripts/test.sh` on main, push, remove the worktree and branch, and report the decisions and deferred minors.
- The user has authorised merging and pushing without asking each time.
- Commits end with a `Co-Authored-By:` trailer naming the model.
- The .NET 11 SDK is at `~/.dotnet`: `export PATH=$HOME/.dotnet:$PATH` before any `dotnet` command; run `dotnet test`
  with `< /dev/null`. Run the worktree's own `./scripts/test.sh`, not main's copy (main's tests main).
- A single browser test: `dotnet test test/DCCRailway.Web.E2E -e DCC_E2E=1 --filter "FullyQualifiedName~Name"`.
