# The web app rebuilt to the prototype: design (2026-12-23)

Agreed with the user on 2026-12-23, after a day of mock-ups in the visual companion. **The prototype is the
reference for every screen:** `docs/superpowers/mockups/2026-12-23-refresh/prototype.html` (open it in a browser; the
style picker at the top switches between the four styles, and the contents list jumps to each page). Where this
document and the prototype disagree, the prototype's look wins and this document's behaviour wins. Section numbers
below (§1, §2b …) are the prototype's.

This replaces the look spec `2026-12-21-web-look-design.md`. What that spec said about fonts, contrast, touch targets
and derived colours still holds unless this document says otherwise. The user's first concept,
`/Users/trevor/Desktop/DCCRailway web app concept.html` (5 MB, kept outside the repo), was the starting point for the
prototype. The build drifted from it once, which is why it is named here; when a screen is not in the prototype, check
it against the concept's spacing.

## Why

The user built the app's look once (the 2026-12-21 pass) and does not like the result: lists too loose, edges that do
not line up, a track drawing with gaps that do not flow. The prototype fixes that and is what the user wants: "it's
important it looks, works, feels, acts like the prototype we just built". The app is not in use yet, so there is no one
to protect from a half-finished look and no saved data to migrate.

## Approaches

- **A. Restyle in place, page group by page group,** merging each to main. Always working, small steps, but a mixed
  look between steps.
- **B. A new look built alongside the old behind a switch,** then the old removed. No mixed look, but two looks to keep
  working.
- **C. Rebuild the interface in one go to the prototype.** **Chosen by the user:** "this is not running yet, we are still
  building so the reasons for A & B don't hold. I just want this built."

**The separate phone throttle app (`src/DCCRailway.Throttle.Wasm`) is removed** (the user's choice): the main app's
phone view (§5) and full-screen throttles (§5b) do its job. Anything that serves or links to it goes too.

C covers the Razor pages, components and stylesheet of `src/DCCRailway.Web`, and the server, API and config changes the
prototype's features need (listed under "Features"). Work still happens in a worktree with tests, and it may be merged
in several steps (my call: one plan, several merges, so a long branch never drifts from main), but no step has to keep
the old look working.

## Goals

- Every screen in the prototype is built, and looks, works and feels like it at 1300 px wide and on an iPhone.
- Every feature the prototype shows works for real (see "Features"), not only its look.
- Screens the prototype does not show (Trains, Stock, Lines, Signal systems, Rule book, Import, Add range, Route
  suggest, Plan settings, Look and Style items) are rebuilt with the same parts and patterns, so nobody can tell which
  screens were mocked.

## Non-goals

- Testing an AIU by clicking an input and watching the layout react (STATUS backlog; not in the prototype).
- More command stations, more decoder work, or server behaviour beyond what the features below need.
- Styles changing how signals, turnout markers and buttons look. The prototype says "later"; only the set-route look
  is in.

## Anti-goals (failure even if it works)

- Anything that wraps onto a second line: tab rows, legends, button rows, panel tabs.
- Edges that do not line up, or two things of the same kind with different shapes or sizes.
- Loose lists. The density is the concept's and the prototype's: rows about 42 px, tight but not cramped.
- White centre lines on track ("equal signs"), big gaps at turnouts, rounded track ends.
- Amber for anything except an occupied block; red for anything except stop, off and problems.
- A copy of LocoLink, of the ProtoThrottle's face, or of any other product's look. Ours, in our style.

## Rules for every screen

These are the user's rules ("I am a consistency freak"), and the builder checks them by measuring in the browser
(`getBoundingClientRect`), never by eye:

1. **Same kind, same shape.** Every card of a kind has the same rows in the same order (a dash where a fact does not
   apply), the same height and the buttons on its bottom line. Every table of a kind has the same column widths
   (`table-layout: fixed`; the widths are in the prototype's CSS, e.g. the accessory tables share 21/11/24/11/12/11%
   and 132 px).
2. **Edges line up.** The search box's left edge lines up with the boxes below it. The sidebar's first item's top lines
   up with the search box's top. Every page's boxes start on the same line.
3. **Beside fields:** anything placed beside a group of fields (a photo, a preview) starts on the first field's top line,
   ends on the last field's bottom line, and has a label like a field.
4. **No wrapping.** A row that may not fit gets a fade at its edge plus ‹ › buttons, and for panels an "All N ▾" menu
   (§1b). Long names end in "…" with the full name on hover.
5. **Lamps for state:** green on, red off, grey dashed not known. Amber only for occupied.
6. **Buttons are tinted:** a light inside, a darker edge of the same colour, dark text. The primary button uses the
   accent. Stop all is solid red. Selected is the soft accent fill with the accent edge.
7. **Section icons** are coloured rounded-square tiles with fixed colours (they do not change with the style); each
   page title carries its section's tile.
8. **Lists are tables with a details panel** on the right (Accessories, Roster, Routes, Layouts).

## The frame (every page)

- **Heading bar** across the very top, dark: the logo and "DCCRailway"; the layout switcher ("Demo layout ▾"); the
  connection lamps; the clock; Power on; Stop all. With more than four connections the lamps become a count
  ("● 5 linked ● 1 not") that opens Connections (my call, told to the user, not objected to).
- **Sidebar** on a computer: Run trains, Status, Throttle, Routes, Accessories, Roster; then "Set up": Connections,
  Layouts, Settings. Rows 36 px, each with its section tile.
- **Search box** at the top of the content column, with ⌘K. It is the **quick-actions bar**: type a loco, turnout,
  route, block or setting and act right there (drive, throw, set, open) without leaving the page.
- **Phone:** a tab bar at the bottom instead of the sidebar (§5); the heading bar keeps Stop all.
- **Logo** (§0): a turnout drawn like the plan's (square ends, angled leg, round marker on the points), white on the
  green tile (`#1BB673` to `#0B7A8A`). Fixed colours. Used as the favicon, the app icon and in the heading bar.

## Drawing the track plan (§1, §1b, "three ways")

- Solid lines, square ends, straight diagonal legs. **No centre lines.**
- **A corner is angled or curved,** chosen per piece (§10b). Run trains shows one of each.
- **Turnouts:** the turnout's number in a small dark round marker on the points. A short **break** just past the points
  on the way it is **not** set: closed puts the break on the diverging leg just above the marker; thrown puts it on the
  straight just past the turnout, on the side that makes sense.
- **Block names** in a square-cornered tag, white with a track-coloured edge, as wide as the real name up to a limit,
  then "…" with the full name on hover. Turnout numbers and block names each have a switch in the legend.
- **End of track:** a small T or a dot. These are two pieces the user places, not a style setting.
- **To another panel:** an arrow in the track colour plus a blue button ("Yard ›", accent tint, dark accent edge) that
  goes to that panel.
- **Set route:** drawn per the style's setting (below): a soft band under the track (the default), a dark line, or
  not shown.
- **Occupied:** a yellow glow along the block with the train's tag.
- **Signals** stand just before each turnout on every way in.
- **Bridge:** parapets on both sides with flared ends. **Tunnel mouth:** a bracket across the track. **Hidden track**
  (a switch on any track or turnout piece): faint and dashed; a train on it still lights up. Inside a tunnel the track
  is hidden.
- **Legend** in one line, hidden or shown by a Legend button in the plan's header (remembered per device).
- **Many panels** (§1b): panel tabs in one line with a fade, ‹ ›, and "All N ▾".

## Screens

Each item names the prototype section; its layout, sizes and words are in the prototype.

- **§1 Run trains:** the plan with its header (panel tabs, the occupied count, Legend, Full screen, Edit) and throttles
  beside it.
- **§1c, §1d, §5b Throttles:** see "Throttles".
- **§2, §2b Accessories:** one tab per kind (Turnouts, Lights, Sensors, Signals, Blocks, Turntables), each a table of
  the same widths with a details panel. Words for states come from the style (§6).
- **§2c, §2d Roster and editing a loco:** the roster table (its own widths, headings never wrap); the edit page with the
  photo box aligned per rule 3 and F0–F28 in two tables.
- **§3 Status board.**
- **§4 A connection's page:** facts, buttons, and each AIU as a row: cab, read every, its 14 inputs as small cells on
  the same line, Remove. On a phone, 14 small lamps that open the full strip in a popup (Close or Escape shuts it).
- **§4b Layout sets:** the switcher menu in the heading bar and the Layouts table. A set with problems shows "See
  problems". **The server no longer needs `--layouts`** (STATUS backlog item, now in): with no flag it uses a folder of
  layout sets beside the given layout (the builder picks the default location and writes it in the plan); the old
  single-folder start still works.
- **§5 Phone.**
- **§6 Words for states** (Settings › Appearance): see "Styles".
- **§7 Settings:** tabs Layout, Appearance, Words, Throttles, Plan, Panels, Import and backup. Appearance has the
  styles table, the preview, dark mode, and "How <style> draws the plan" (the set-route look).
- **§8 Connections:** a count at the top (n linked, n not), filter tabs (All, Command stations, Feedback, Listeners),
  one card per connection three to a row, and always an **Add a connection** card last (one button per kind, plus
  "look for hardware"); then the live log and Phones and tablets.
- **§9 Decoder settings:** programming track / on the layout; groups from the JMRI decoder file on the left; each
  setting as a row (plain name, help, slider or segments, value, CV); changed rows tinted with an accent bar (not
  amber); on the right the changes waiting (Write / Put them back), Try it while you tune, Saved copies.
- **§10, §10b Editing a panel:** see "The panel editor".
- **§10c Turntable:** see "Turntables".
- **§11 Routes:** the list (area, what it sets, Now lamp, Set), the plan with the route drawn and its turnouts ringed,
  what it sets in order (Set this route, Rehearse, Edit), what can set it, clashes. "Add a trigger" adds another place
  that can set it, such as a route button on a panel (my call: no new server behaviour; a sensor setting a route is
  not in scope). Routes that share a start become
  one grid (the yard ladder): a row per track, a column per way in.

## Throttles

- **All throttles are 290 px wide**, each with ⚙ (set up) and ⤢ (full screen).
- **Functions in pages of 8** (2 × 4) with ‹ ›, swipe and dots: Favourites, F0–F7, F8–F15, F16–F23, F24–F28.
- **Diesel cab** (§1d), laid out like a real diesel handset in our own style: horn handle and aux button at the top
  with a link lamp; small round function buttons beside an LCD; horizontal notches 8…IDLE; bell with the reverser
  beside it; brake REL…EMERG; rear and front light rotaries OFF/DIM/BRT/DITCH; an FN key for "More functions" (the
  pages of 8). Its ⚙ maps each control to a function, and sets the notches and momentum.
- **Momentum and the brake run on the server** (the user's choice): the server eases speed up and down to the cab's
  momentum setting, and each brake position from REL to EMERG slows the train at its own rate until released. It keeps
  going if the phone sleeps or the tab goes quiet, and Stop all still stops at once. The browser sends the notch and
  brake positions; the server owns the ramp. New server behaviour, API and tests.
- **Full screen** (§5b): on an iPhone it really fills the screen, edge to edge, with STOP ALL and exit in the corners;
  a landscape layout too.
- **Throttles are plug-ins** (STATUS backlog item, now in): each kind (simple, functions, diesel cab) is one unit with
  its code, its settings page and its computer, phone and full-screen views, registered in one place, so a new kind is
  added without touching the others. The builder designs the interface.

## Styles

- **Cobalt, Signal orange, Heritage, Transit** stay, plus dark mode, and user copies ("Club night (yours)").
- **Words for states** are set per style (§6): turnouts Closed/Thrown, Normal/Reverse or Straight/Diverging; sensors
  On/Off or Occupied/Free (Occupied/Free takes the block colours); and the other kinds in the table. Every screen,
  chip and phone view uses the style's words.
- **The existing style settings stay** (my call; the prototype's style picker changes corner radius and capital
  headings per style, and the user likes Transit's metro map): accent, background, map (lines or metro), radius,
  glow, shadows, capital headings. "Same shape" means same shape within a style.
- **Set-route look** per style (§7): Soft band, Dark line or Not shown. Built-in styles are fixed; copy one to change.

## The panel editor (§10, §10b)

A panel is a grid, as it is stored today (`PieceConfig`: type, column, row, width, height, rotation in 45° steps).

- **Palette** on the left, searchable, in groups: Track (straight, corner, curve, diagonal, crossing); Tunnels and
  bridges (tunnel mouth, bridge); Ends and links (end T, end dot, to a panel); Turnouts (right, left, wye, 3-way,
  slip); Turntable; Controls (route button, switch, button, light); Signals; Scenery (tree, building, platform, water,
  text). Plus, at the top, **Not placed**: things set up in the layout but not drawn on any panel (§10), to drag on.
- **Drag** a piece onto a cell (the landing cell shows green); drag a placed piece to move it.
- **Turn** 45° at a time (round handle, R, ⟲ ⟳) and **flip** (F). **Resize** by corner handles for platform,
  building, water, text and turntable; track and turnouts are always one cell.
- **Modes:** Select and move, Draw track (drag across cells to lay straights and corners), Paint blocks, Trace a route,
  Erase. Undo, Redo, zoom, Fit. Every change is saved as you make it.
- **Right panel:** the picked piece: what it is tied to (turnout, route, light, sensor, signal), line and block,
  Angled or Curved for a corner, Hidden, Show its number, Copy, Remove.
- **Plan check** under the drawing lists problems with a fix button each (e.g. a signal piece not tied to a signal).
- **3-way turnouts and slips tie to two turnouts** (my call): a 3-way has two (three ways); a slip (single or double,
  chosen on the piece) has two (three or four ways). Routes list each of the two turnouts as today; the break and
  marker rules apply to each.
- **The new palette replaces the old piece types** (my call; nothing saved is in use): `label`, `rectangle`, `circle`,
  `line`, `turnout-button` and the `straight` variants (`arrow`, `terminator`, `platform`, `bridge`, `tunnel`) become
  the new types. The samples are rewritten, and the JMRI panel importer produces the new types.
- **New piece types** need drawing, saving, checking and, for track, tracing routes and blocks through them: curve,
  diagonal, crossing, wye, 3-way, slip, tunnel mouth, bridge, turntable, switch, light, tree, building, platform,
  water; and the hidden flag on track pieces.

## Turntables (§10c)

- Set **the number of stopping positions** around the circle (e.g. 18, one every 20°) and **which have a track**,
  typed as ranges ("1–6, 10–12, 15–18") or clicked on the circle. The angle follows from the step.
- Each step with a track has a name, its command (accessory address and state, or a route, as today), joins a track on
  the plan, and a Turn to it button.
- **The bridge has two ends:** a setting says whether both ends line up at a step (the far end of step k is k + N/2)
  or one end only. The table shows each step's far end and whether a track is there.
- **Joins are a setting, not drawn geometry** (my call): each step with a track names the block or track it joins, and
  tracing routes and blocks goes through those settings. On the panel the turntable piece (resizable) draws a radial
  stub to its edge at each step with a track, at the step's true angle; ordinary track pieces are drawn up to the
  piece's edge for the look. The check lists any step with a track whose join is not set.
- This replaces each bay's own angle. The sample layouts are rewritten; no converter is needed (nothing saved is in
  use; my call).

## Testing

- The existing suites (`./scripts/test.sh`) stay green; tests that assert the old markup are rewritten to the new.
- New behaviour (quick actions, words per style, route look, turntable steps, new pieces and their tracing, the diesel
  mapping, throttle plug-ins, layout sets without the flag, the panel editor's drag, turn, flip and resize) gets tests
  first.
- **Looks are checked in a browser against the prototype,** page by page, at 1300 × 900 and at iPhone size: the rules
  above measured with a script (edges, column widths, nothing wider than its box, nothing wrapping), and a screenshot
  set beside the prototype's for the user.

## Left to the builder

- The component breakdown, the stylesheet's structure, and how the style settings map to CSS variables.
- The plug-in interface for throttles; the default folder for layout sets.
- The order of work and where the merges fall.
- Exact dark-mode colours (derived as today).
- Layout and words for screens not in the prototype, using its parts.

## Calls I made (for the user to check)

1. One plan, merged to main in several steps rather than one giant merge.
2. More than four connections in the heading bar become a count that opens Connections.
3. The panel editor combines §10 and §10b: §10b's palette and handles, plus §10's "Not placed" list, Paint blocks and
   Trace a route.
4. Turntable bays are rewritten in the new form without a converter.
5. The three backlog items: layout sets without `--layouts` and throttles as plug-ins are in (the prototype shows
   them); testing an AIU by clicking stays in the backlog.
6. Turntable steps join blocks by a setting; the piece draws stubs at true angles.
7. 3-way turnouts and slips each tie to two turnouts.
8. The new palette replaces the old piece types; the JMRI importer moves onto them.
9. All existing style settings stay (map, radius, glow, shadows, capital headings).
10. "Add a trigger" on a route adds another place that can set it; no new server behaviour.