# The web refresh (R2–R10): every decision made unattended, and every item deferred

Built overnight 2026-12-23/24 under the standing instruction to build every part without asking, following the prototype (docs/superpowers/mockups/2026-12-23-refresh/prototype.html). Each **ruling** is a call made instead of asking, with what it costs if it was wrong. Each **deferred minor** is a final-review finding left for later. Copied word for word from each part's ledger.

## R2

### Rulings

- Task 1: Ruling: the DCCPanelController importer, PieceFields and the editor's tool list were moved to the final types in Task 1 (not only enough to compile) — the compile fix was the same size as the final mapping — cost: Task 4/8 tests for them are written after the code, so they cannot be watched failing.
- Task 1: Ruling: PieceConfigTests sits in Api.Test (TrackLegsTests.cs), not Service.Test's PanelConfigTests — PieceConfig lives in the Api library — cost: none.
- Task 1: Ruling: a 3-way's or slip's needs treat "Unknown" the same as no state (SetWays null) — the server reports Unknown for a turnout never set — cost: none.
- Task 2: Ruling: the topology code was written before its new tests (the tests were then written and run, all passing first time but two whose fixture geometry was wrong) — the Task 1 compile fix had already forced the shape of the code — cost: the new tests were never seen failing against the old code; they do pin the plan's rules.
- Task 2: Ruling: an end piece's one leg joins its neighbour and is listed in Buffers (not LooseEnds); a walk into it stops Buffer — the old terminator had a separate end leg; the new end piece has one leg — cost: none found (Suggest still treats it as a siding end).
- Task 2: Ruling: a link's far end that is not joined (no partner, a count mismatch, or a panel that does not exist) is listed in LooseEnds — Review Focus 1 — cost: none.
- Task 2: Ruling: a path's needs at its first or last piece are the needs shared by every way with that end — the old rule (toe gives none, a leg gives its state) generalised — cost: none.
- Task 2: Ruling: PathWords.Traced and RouteTrace leave out the Away end when lighting legs — Away is never drawn — cost: none.
- Task 2: Ruling: PathWordsTests (Web) moved to State, but cannot run until Task 6 makes the Web tests compile — cost: a fault there shows late.
- Task 3: Ruling: the demo samples (main-line, yard) and rules-demo.json's panels were rewritten in Task 3, not Task 4 — the checker tests load the demo and the old fields no longer read — cost: none; Task 4 checks them.
- Task 3: Ruling: in the route band, a plain piece with no block after the band has entered a block counts as a block change and ends the band — "keep adding while the block stays the same" — cost: a gap of unblocked track inside a block cuts the band short.
- Task 3: Ruling: the checker test layout adds a light "yard-lamp" (the demo has none) — the switch and light rules need one — cost: none.
- Task 4: Ruling: JMRI slip attribute names were read from /Applications/JMRI/xml/schema/types/editors.xsd (EditorLayoutSlipType: slipType, xcen/ycen, xa/ya, xb/yb, child elements turnout and turnoutB; ends SLIP_A..D, C and D the opposites of A and B) — nothing copied — cost: none.
- Task 4: Ruling: an imported single slip is laid at the lowest rotation whose legs match; which of the two curves JMRI's single slip has is not read — the grid's slip has one fixed curve — cost: a single slip may show its curve on the wrong diagonal; the user flips it in the editor.
- Task 4: Ruling: GridTrack lays straights and diagonals only square to the grid (rotations 0/90/180/270) — a straight at 45° is a diagonal — cost: none.
- Task 4: Ruling: a DCCPanelController turnout button that names no turnout becomes a button named "Turnout button" (numbered when taken) — the checker needs every button named — cost: none.
- Task 4: Ruling: the importer tests for the DCCPanelController end pieces and old shapes passed when first run — the mapping was written in Task 1 (see its ruling) — cost: those two were never seen failing.
- Task 5: Ruling: the Web tests that drew the old pieces (tunnel style portals, turnout buttons, old scenery, arrow/terminator legs) were deleted in Task 5 so the Web tests compile; Task 6 adds their replacements — cost: until Task 6 the old cases have no cover (nothing draws them now).
- Task 5: Ruling: a 3-way's or slip's two markers are 22 round with words of 2 characters (cut to 1 and "…"), not 26–44 wide — two markers 24 apart cannot both be 26+ wide and not overlap (the plan's own Review Focus asks for a gap ≥ 0) — cost: a two-turnout piece's numbers show only 2 characters; the full number is in the marker's hover title.
- Task 5: Ruling: bars, parapets and brackets are written with L commands, not H/V — a turned piece's H/V would go the wrong way — cost: none.
- Task 5: Ruling: NumberAt stays until Task 6 rewrites PanelTrack, its only user — cost: none.
- Task 5: Ruling: Marker gained a Height (26, or 22 for a two-turnout piece) — the drawing needs it — cost: none.
- Task 6: Ruling: the drawing was written before most of its tests (the new PanelPiecesTests passed on first run) — the volume of old-markup tests made a strict RED pass impractical; every named test exists and passes — cost: a test that never failed may assert too little.
- Task 6: Ruling: block glows and route bands are drawn by PanelView in their own layers under every piece (PanelGlow, data-under; bands and traces as one path per piece, data-band / data-trace), not inside each piece — so no glow can cover a neighbour's track — cost: tests find glows and traces by data-under / data-trace, not inside the piece.
- Task 6: Ruling: the route band includes the blocks at the route's ends (RouteBand from Task 3 walks into them), as the plan's "on every A and C piece" says; the test fixture's band is A, t1, the piece between, t2 and B — cost: none.
- Task 6: Ruling: DisplayConfig.UnsetLeg is kept as "not drawn, kept so old files load" (as RouteColor is), and only its form field and drawing go — removing it would refuse a user's old railway.json — cost: a dead field.
- Task 6: Ruling: with Numbers off a turnout's marker stays (it shows the state), without its number — the legend toggle hides numbers, not turnouts' state — cost: none.
- Task 6: Ruling: a route button is as wide as its words (at least 40), since 4 characters and "…" at 16 units do not fit 40 — cost: route buttons differ in width.
- Task 6: Ruling: the switch shows "changing" only while its call is out (no wait for the light's event, unlike LightChip) — cost: a slow light flips back for a moment.
- Task 6: Ruling: the unused turnout look (PieceLook.Turnout, TurnoutLook, Lit) and PanelGeometry.NumberAt were deleted with their tests — nothing draws them now — cost: none.
- Task 6: Ruling: the block tag shows the block's name (else its id) only when its label shows (PanelLabels.Block) — cost: none.
- Task 7: Ruling: the "N occupied" count is R1's amber pill (dcc-pill dcc-pill--amber), not the old dcc-chip — the pill is the refresh's chip — cost: none.
- Task 7: Ruling: the deck tests' FakeDeviceStore is made new for each test — NUnit keeps one fixture instance, so a hidden legend leaked into the next test — cost: none.
- Task 7: Ruling: the Strip's Current/CurrentChanged are used (R1 named them so; the plan said OnPick) — cost: none.
- Task 7: Ruling: the all-panels grid's small drawings show no block names — cost: none.
- Task 8: Ruling: five of the named tests passed on first run (the slip's fields, the old tools gone, the tray's turnout piece, the platform width, the link not loose) — Task 1 had already moved those to the final types — cost: those tests were never seen failing.
- Task 8: Ruling: one leg makes an end-t, and legs at corners make a diagonal (no longer a straight at 45°): two old TrackShapes cases (legs 3,7 a straight; one leg null) were dropped; a drag's diagonal cell is now a diagonal piece — cost: none; the round-trip test covers every type.
- Task 8: Ruling: a piece being replaced keeps its type when that type has the same legs (bridge, tunnel mouth, curve, slip, end-dot, link), with its second turnout, double and panel — the plan's "keep" carried only fields — cost: a stroke over a bridge leaves a bridge.
- Task 8: Ruling: Flipped shows only for turnouts and slips; plain track has no Flipped — cost: none.
- Task 8: Ruling: new track placed by a tool takes the "Line for new track" choice — cost: none.
- Task 9: Ruling: the yard link takes block C (demo and rules-demo) — a link with no block made the suggestion read "10,2 to A"; the link is part of C's track — cost: a layout whose link has no block still gets a cell-named suggestion.
- Task 9: Ruling: LayoutRules rule 4 skips what is inside a box that scrolls or clips sideways — a panel wider than a phone scrolls in its box by design — cost: something really sticking out inside such a box is not caught.
- Task 9: Ruling: the switch (.dcc-toggle) is position: relative — its hidden checkbox escaped the legend and widened the page by 345 px — cost: none known.
- Task 9: Ruling: route buttons are at most 44 wide, name cut to 3 + "…" past 4 — two routes side by side overlapped at 55 — cost: route names show less.
- Task 9: Ruling: the legend's keys scroll sideways in their own part and the two switches always show — the card is 650 px at 1300 wide and the legend needs ~860 — cost: keys past the edge need a swipe; there is no fade to show more.
- Task 9: Ruling: below 700 px the plan header drops the strip's ‹ › (menu and swipe still change panel) and Full screen is ⤢ with its name as aria-label — the strip's menu sat on the Legend button — cost: no arrows on a phone.
- Task 9: Ruling: the baselines changed on pages R2 does not touch — R1 never remade them; they now hold R1's frame too — cost: none; viewed run-trains (all styles), panel editor, connections.
- Final: Ruling: re-graded Minor 11 (a piece's second turnout may be its first) to Important — such a 3-way can never take its side ways and nothing says why — fixed: PanelCheckTests.A_three_ways_two_turnouts_must_differ RED→GREEN — cost: none.
- Final: Ruling: the legend keys' fade is spec rule 4, not a minor — a scroll-driven mask fades the edge only while there are more keys — PlanRulesTests.The_legend_keys_fade_at_the_edge_only_while_there_are_more RED→GREEN — cost: a browser without scroll-driven animations shows no fade (keys still scroll).
- Final: Ruling: ruling 36 (route button grows with its words) is replaced by ruling 55 (capped at 44) — the reviewer noted the conflict.

### Deferred minors

- 6 tag height 20 vs drawn 24 — a tag pushed below the track at the panel's bottom edge loses half its edge line.
- 7 a link's button can fall back over its own arrow in row 0 at the right edge.
- 8 two-turnout markers show 2 characters, so T12 and T13 both read "T…".
- 9 the editor's plan check does not say a 3-way or slip has no second turnout.
- 10 route bands in the editor come from the saved panel but are drawn on the draft.
- 12 the JMRI importer gives no notice that a single slip's curve may be on the wrong diagonal.
- 13 LayoutRules rule 4 also skips overflow-x: hidden boxes (clipping, not scrolling).
- 14 on a two-turnout piece naming no second turnout, tapping the second marker throws the first.

## R3

### Rulings

- Ruling: built-in words copy the prototype's Cobalt table (sensor occupied-free) — the prototype shows it; spec only names Heritage — cost: sensor chips change from active/inactive to occupied/free.
- Ruling: per-sensor words are a new SensorConfig.Words field, not SensorConfig.Kind — Kind is free text no code reads — cost: one more optional field.
- Ruling: chips keep their lower-case look in R3; R4's tables use the capitalised words — chips are rebuilt in R4 — cost: none.
- Ruling: copied shades are dropped when a copy's accent or background changes — they would not suit the new colours — cost: a copy that changes only its accent loses the prototype's exact shades for worked-out ones.
- Task 1: Ruling: ConfigEditTests' reference walk exempts StyleWords.Turnout and .Block — they name a choice of words, not an item — cost: none.
- Task 1: Ruling: WordChoices also has Find(key, list) (the whole choice) beside the plan's Pick — StateWords needs the words, not just the key — cost: none.
- Task 2: Ruling: Transit's other track on a metro map is the prototype's tracksoft #E39AB4 (was #A9B4C4) — the shade replaces the worked-out soft track everywhere — cost: Transit's branch lines read pink, as the prototype draws them.
- Task 2: Ruling: the 16 'comes close to the prototype' cases became one exact test per style; fascia.css's Cobalt defaults and two palette tests take the prototype's values — the shades make them exact — cost: none.
- Task 3: Ruling: LampState gains Occupied (amber, .dcc-lampdot--occupied) for occupied/free sensors — the plan allowed it when the enum had none — cost: none.
- Task 3: Ruling: StyleChoice.Words(config) beside Current(config) — every component builds its words the same way in one call — cost: none.
- Task 4: Ruling: the words reach components through a cascade (Shell/StyleWordsScope round both shells); a part with none uses Cobalt's with the layout's sensors (Chips.Words) — one place follows the device's pick, as StyleSheet does — cost: none.
- Task 4: Ruling: Cobalt's words change the default chips: sensors say occupied/free (were active/inactive), blocks free (were clear); four tests updated — the prototype's table — cost: none.
- Task 4: Ruling: a panel button's on/off stays 'on/off' (it is not one of §6's kinds); its not-known follows the style — cost: none.
- Task 4: Ruling: the plan-words test checks lamps and switches by their not-known word only (the fixture has no lights or sensors); StateWordsTests covers their on/off words — cost: a lamp wired to the wrong words method would not be caught by a component test.
- Task 5: Ruling: the style reaches the plan by the same scope (a second cascade, StyleConfig); PanelView's cascade is DeviceStyle (its old Style() became SizeStyle) — the name was taken — cost: none.
- Task 5: Ruling: the dark line is drawn inside each track piece after its legs (PanelTrack.RouteLine), not as a layer of its own — so it sits over the track and under the piece's own marker, as the plan asks — cost: none.
- Task 6: Ruling: SettingsTabs now draws the page head (Settings tile and title) above the seven tabs, so Settings, Plan, Import and Appearance drop their own h1 (Import's 'Import a file' becomes an h2) — the prototype titles every tab 'Settings' — cost: those pages lose their own h1 words.
- Task 6: Ruling: the Appearance preview is one card (StylePreviewCard) with a dark-mode select, not R1's Light and Dark pair; StylePreview stays for the style editor — the prototype's §7 — cost: a device-following style no longer shows its dark set on this page.
- Task 6: Ruling: in use on this device is a soft chip (no button) as in the prototype; the old aria-pressed tests now read the chip — cost: none.
- Task 6: Ruling: route look and dark mode save at once on a pick (no Save button); the Words page has Save / Cancel as the prototype draws it — the prototype has no Save on §7 — cost: a pick by mistake is saved.
- Task 6: Ruling: the Words page header reads 'Words for states · <name>' and Put back says 'Put back Cobalt's words' (yours only) — the prototype's — cost: none.
- Task 6: Ruling: the Words draft resets when the style in use changes in the config (an edit from another device drops unsaved picks) — cost: rare lost picks.
- Task 6: Ruling: a sensor's own words are a plain select labelled Words ('The style's' then the four choices) on the sensor form — cost: none.
- Task 7: Ruling: a style that follows the device previews in the page's own colours (no inline tokens), so in dark it is dark; an always-light or always-dark style carries its set — screenshots showed a white preview on a dark page — cost: none.
- Task 7: Ruling: on a phone the styles table drops Kind and the copy/edit column and lays out from its cells (table-layout auto) — a fixed layout kept the hidden columns' places — cost: copy and edit are reached on a wider screen or from the style's page.
- Task 7: Ruling: StatusGridTests' heading-bar colour is Cobalt's prototype #17202B (was the worked-out #1E2634) — cost: none.
- Final: Ruling: the throttle's speed dial and function buttons keep "not known" — R7 rebuilds the throttle and its words — cost: a "?" style still reads "not known" on the throttle until R7.
- Final: Ruling: the quick-actions search understanding style words ("reverse t1") is left to R6 (quick actions) — not in R3's plan — cost: until R6, searching in a style's words finds nothing.
- Final: Ruling: log lines keep fixed words — the event log records what happened, the spec does not name it — cost: the log says thrown where Heritage chips say reverse.
- Final: Ruling: the dark route line uses --dcc-accent-edge in dark mode too — it follows the token like every other part — cost: may read dark on a dark plan; R10 (final look) can tune.
- Final: Ruling: two look checks failed by 0.01% (turntable, loco) and passed on the next run with unchanged baselines; connections.png remade — rendering noise — cost: none.

### Deferred minors

- StyleWordsScope redraws the shell on config wakes that changed nothing (StyleWordsScope.razor:61).
- the dark route line is solid and full strength over hidden (faint, dashed) track (PanelTrack.razor:46).
- no round-trip test that a style or sensor saved before R3 saves back byte for byte, nor for a shades object missing a field.
- Appearance and Words save from the style as last drawn; another device's edit in between is overwritten.

## R4A

### Rulings

- Ruling: R4 split into R4a and R4b — the part covers seven pages and a server change; two reviewable parts — cost: one more merge.
- Ruling: Run trains (§1) left out of R4a — R2 built the plan and header, R7 builds the throttles — cost: none.
- Ruling: Roster Decoder column backed by a new optional LocoConfig.Decoder — no loco records its decoder today — cost: empty column until people fill it.
- Ruling: Status keeps its area/search/attention/reset controls — the prototype does not show them but they are existing features — cost: a toolbar the prototype lacks.
- Task 2: Ruling: the Now column draws each kind's existing chip with a new AsLamp look (LampWord) — the chips already watch their item and pick the style's words — cost: none if right; chips carry a second look.
- Task 2: Ruling: signal lamps: red for an aspect naming stop/danger, green for clear/proceed, a caution yellow (#F5C542, as the prototype) for any other known aspect — the prototype colours by aspect; no aspect→colour table exists — cost: an oddly named aspect shows yellow.
- Task 2: Ruling: a row action's refusal and "Not connected to the server" moved from text under the buttons into the switch's title, a red edge, and a screen-reader alert — a 42px row has no room for a line — cost: a sighted user must hover to read why.
- Task 2: Ruling: area and kind tabs are real links that the page also handles on tap (Picked callback) — keeps open-in-new-tab and the address logic — cost: none.
- Task 2: Ruling: "Hold at stop" holds at the system's aspect named stop (or danger), else "stop" — no stop-aspect field exists — cost: a system without such a name gets a refused hold, said in the title.
- Task 2: Ruling: the page and picking tests were written alongside the page rather than strictly before it (seen failing only as compile errors) — the rewrite replaced markup the old tests read — cost: a test that could pass without the feature; each asserts markup only the new page draws.
- Task 3: Ruling: "Read a loco on the programming track" left off the Roster title — no page reads a loco without one yet; R5's decoder page (§9) adds it — cost: a prototype button missing until R5.
- Task 3: Ruling: Runs through shows the connection only, without "128 steps" — no speed-step setting exists — cost: less than the prototype shows.
- Task 3: Ruling: Drive opens the throttle with ?loco= (new), which makes that loco the phone throttle's remembered loco before it starts — the throttle had no way to open on a loco — cost: replaces the loco the phone throttle last held.
- Task 3: Ruling: the roster's Trains tab is now "Consists" (prototype) and all three roster tabs carry counts — cost: the word changes on the stock and trains pages too.
- Task 3: Ruling: badge colours come from a fixed six-colour list by the loco's place in the roster — the prototype colours badges; locos have no colour field — cost: colours shift when locos are reordered.
- Task 3: Ruling: the status filter stays as a select beside the sort — the prototype shows only tag filters, but status is an existing feature — cost: one more control than the prototype.
- Task 4: Ruling: the Status title is "Status" (prototype), no longer "Layout status" — cost: a word change on the page and in tests.
- Task 4: Ruling: card headings keep their h2 and count markup; ", N" and ", N thrown" are drawn by CSS and a small span, and area headings carry their count in data-count — keeps 50 behaviour tests intact — cost: the comma before the count is CSS, so a screen reader hears "Turnouts 4".
- Task 4: Ruling: the old one-row rules (connections or trains moving taking the whole row) and their three tests are gone — the prototype puts both down the side — cost: none.
- Task 4: Ruling: connections down the side stay chips (state and power words), not the prototype's lamp line with "· AIU cab 4" — the chip already carries live state and words; AIU facts are R5's connection page — cost: the side card looks busier than the prototype.
- Task 5: Ruling: a card's buttons are Open, Test and (simulators) Drop the link for practice — there is no call to connect or disconnect one connection, so the prototype's Disconnect / Connect are left out — cost: a hardware card has two buttons, not three.
- Task 5: Ruling: "Look for hardware on this computer" opens the add page (which lists the serial ports) — no separate hardware search exists — cost: same page as Add a connection.
- Task 5: Ruling: AIUs reads the cabs from the connection's settings (aiu list: "Cab 4 · Cab 6"), without "1 input on" — input counts are R5's connection page — cost: less than the prototype shows.
- Task 5: Ruling: groups: listen-only plugins are Listeners, plugins with throttle or power are Command stations, the rest Feedback — the plugins report services, not a group — cost: a sensor-and-power plugin counts as a command station.
- Task 5: Ruling: "Add a practice connection" moved into the add card as one more kind button — the prototype's title has no such button — cost: one more button in the add card.
- Task 5: Ruling: the add page takes ?plugin= so each kind button opens it on that kind (new) — cost: none.
- Task 6: Ruling: the Status search has a placeholder ("Name or area") with its label said to screen readers only — keeps the controls on one row — cost: none.
- Task 6: Ruling: Status squares are one fixed width (132 px; the prototype's 76 px holds an id only, ours an id and name, cut short with the full text in the tooltip) — keeps the rule that a state change never resizes the board — cost: long names are cut.
- Task 6: Ruling: "Reset all turnouts" keeps its old words (not the shorter "Reset turnouts") — otherwise it reads the same as the confirm button — cost: none.
- Task 6: Ruling: on a phone the title row keeps the tile, title and the main action; pills and other actions (Import from JMRI, Add several, Look for hardware) are hidden — the title row must stay one line (LayoutRules) — cost: those actions need a computer, or the add card on Connections.
- Task 6: Ruling: on a phone Accessories shows Name, Now and the action (Wired to hidden too) — Now was cut short — cost: no wiring on a phone list; it is on the item page.
- Task 6: Ruling: area headings carry their count through CSS, so their accessible name is "Main line, 1"; E2E helpers accept the count — cost: a screen reader hears the count (useful).
- Task 6: Ruling: the Run trains and panel editor baselines were restored after the remake (rendering noise only, the pages untouched) — cost: none.
- Final: Ruling: refusals shown in the switch's title (hover) and an sr alert, plus a red edge — reviewer noted sighted users must hover to read why — the red edge says something went wrong, the words are in the title — cost: a tap-only user does not read the reason.
- Final: Ruling: JMRI import does not fill Decoder — not in the plan; the importer moves in R9 — cost: imported locos show "—" for decoder until edited.

### Deferred minors

- LocoNow, SignalHold and TurntableTurn re-subscribe only on a new State, not a new id (@key protects them today)
- aria-selected on a plain table row is not announced; picked row needs role=grid or a button with aria-current
- a sensor's lamp ignores an invalid address (green or red while the word says address not valid)
- AccessoryRows says "sim, input " with no number, and "Show on connection" links to connections/ with no connection
- a Connections filter tab with no matches shows only the add card, no "Nothing here matches"; group counts can jump once the plugin list arrives
- Connections.razor What() is dead code
- the Throttle page stays blank if setting the picked loco throws (no try/finally)
- the connection reason line shows the raw state ("Faulted: …") instead of the style's words

## R4B

### Rulings

- Ruling: "Trace a new route on the plan" is R9's panel editor; R4b's Routes title has "+ Add a route" instead — cost: the prototype's button waits for R9.
- Task 1: Ruling: the default layouts root is the given folder's parent, worked out in Resolve (Parse stays off the disk); the server still starts on the folder given — cost: the parent gets a .last-layout file and any sibling folder that looks like a layout is listed.
- Task 1: Ruling: the reply carries plugins and an AIU count, not a worded summary; the web page words them ("2 simulators") with its plugin names — Service has no display names — cost: none.
- Task 1: Ruling: LayoutInfo gains Problems (all of them) for "See problems"; Problem stays the first for old clients — cost: none.
- Task 2: Ruling: plugin names come from SystemNames ("NCE Power Cab", as the rest of the app says it) not the prototype's "NCE PowerCab"; a plugin used twice reads "2 × NCE Power Cab", simulators "2 simulators" as drawn — cost: a word differs from the mock.
- Task 2: Ruling: the New and Copy forms stay closed until their title button opens them (Copy starts from the loaded layout) — the prototype draws no form — cost: one click more to make a layout.
- Task 2: Ruling: a layout with problems is shown in the switcher with its red lamp but disabled, its problems as the hover text — switching to it would fail — cost: none.
- Task 2: Ruling: the one-layout note moved to the table's foot and says a folder whose name can name a layout keeps several (Task 1) — cost: none.
- Task 3: Ruling: the "Tap a route to edit it" switch and ?edit= are gone: each route's details have Edit, and ladder chips always set — the prototype has no switch — cost: an old bookmarked ?edit=1 shows the plain list.
- Task 3: Ruling: "What can set it" lists each panel with the route's button and the Status board, with no lamp column (every row would be On) and no "Phone throttles" row (R7 removes the throttle app) or "Add a trigger" (no triggers exist) — cost: two of the prototype's rows are left out.
- Task 3: Ruling: Rehearse opens the existing rehearsal (what it would move, what it would unset) in place under the details; it sends nothing — the prototype's button has no drawn result — cost: none.
- Task 3: Ruling: the toolbar's "Reset all points" is left on the Status board, where its confirm lives — cost: one button fewer on Routes.
- Task 3: Ruling: the plan is a still preview (PanelView Traced, inert) of the panel holding most of the route, the turnouts it moves ringed; a route on no panel says "Not on a panel" — cost: none.
- Task 3: Ruling: the search also matches a route's turnout ids, as the placeholder "Route or turnout number" says — cost: none.
- Task 4: Ruling: the unmocked pages are tables in a list card without a details panel: a row's name opens the item page, which already shows everything — their facts are few — cost: they differ from Accessories by having no right-hand card.
- Task 4: Ruling: Trains and Rolling stock take the roster's title ("Roster") and tabs, as the Locos tab does, so the three tabs are one page shape; the browser tab still says Trains / Rolling stock — cost: the h1 no longer names the list.
- Task 4: Ruling: the stock type select became filter buttons with counts, like the area filters; "used by N signals" reads "N signals" under a Used by heading — cost: none.
- Task 4: Ruling: a line's swatch keeps its inline colour (it is the layout's own data, not a theme colour) — cost: none.
- Task 5: Ruling: no new LookChecks baselines for Routes and Layouts; their layout is held by ListRulesTests (rules at 1300 and 390, the route details beside the list) — cost: a colour change on those pages would not be caught by a picture.

### Deferred minors

- M1 the parent folder gets .last-layout and every switcher open loads each sibling layout (usage text now says so)
- M2 one-layout mode leaves the AIU count out of Connections
- M3 Rehearse stays open when the shown route falls back to the first row
- M4 a route whose band is empty (positions unreadable, half of a double slip) says Not on a panel though its turnouts are drawn
- M5 Enter/Space on a row's Set button also picks the row; Space on a row scrolls
- M6 See problems buttons share one name; a disabled switcher row says why only on hover
- the Routes plan card leaves blank space under a wide, short panel

## R5

### Rulings

- Ruling: decoder groups are worked out from each setting's first CV (NMRA meanings), not read from the JMRI file, which names no groups the reader keeps — cost: a maker's own CVs fall in Other.
- Ruling: Behaves as offers On and off / While held only; One press has no meaning the app can send yet — cost: one of the prototype's three choices waits.
- Task 1: Ruling: EditFrame works out the title's tile from the item's noun, so no page passes a Section; a form with no sections is one card (CSS :has) — cost: none.
- Task 2: Ruling: Address kind is Long / Short segments with Short disabled from 128 (the old 'Use a long address' box) — the prototype's segment, the old rule — cost: none.
- Task 2: Ruling: the ★ uses the accent, not the prototype's yellow — amber means occupied only (the spec) and the theme test forbids fixed fills — cost: a less golden star.
- Task 2: Ruling: a key with no name, not held and no ★ is left out of the loco, so F0–F28 are listed without writing 29 rows — cost: none; Favourite is a new optional field, omitted when false.
- Task 3: Ruling: the groups are the prototype's (Address and basics, Speed and motion, Lights, Sound, Function keys, Consist, Advanced) worked out from the first CV and the words; the prototype's 'Every CV by number' is left out — cost: a maker's own CVs sit in Advanced.
- Task 3: Ruling: the small throttle on the right is the existing TryItStrip (on when the loco is on the layout); the find box stays above the settings, not in the title — cost: none.
- Task 4: Ruling: the old look checks gave way to the prototype: Save is the soft primary with the accent edge, buttons are 32 px beside 36 px fields, Remove has the lamp-off edge (only its fill must not be stop red); a segment's label is its touch target — cost: none.
- Final: Ruling: Favourites on the throttle is not read yet — the spec puts it on the throttle page (R7) — cost: the ★ has no effect until R7.

### Deferred minors

- a second row of one function number is kept but not shown or editable (the server refuses such files anyway)
- no JSON round-trip test for LocoFunction.Favourite
- the picked group stays lit while a search looks in every group
- the Address kind label's id is referenced by nothing
- group words match inside other words (Flash, light)

## R6

### Rulings

- Ruling: with no verb, Enter opens the first result rather than acting — the bar never moves anything on the layout unless an action is named or pressed — cost: one more key for 'act now'.
- Ruling: Open goes to the item's list page with it picked (?item=), not its edit page — the prototype's lists show the details beside — cost: none.
- Task 1: Ruling: only the current style's words and the plain verbs are verbs, and a style word alone is searched for ("main" with Main / Turnout) — cost: none.
- Task 2: Ruling: the search row is given the railway state as a parameter (it sits outside the page's cascade) — cost: none.
- Task 2: Ruling: a plain verb alone lists what it acts on, then the word's own matches ('set' with no routes finds Settings) — cost: none.
- Task 2: Ruling: what was sent is said under the bar for 6 s rather than as a pop-up notification — it sits where the user is looking — cost: none.

### Deferred minors

- an HttpClient timeout (TaskCanceledException) escapes the bar's action handler
- result rows are role=option holding buttons, and the 'nothing matches' text sits in the listbox
- the said line is added only when needed, so it may not be announced
- Up and Down move the caret in the input
- results are not worked out again when the style or layout changes while open
- Say never disposes old CancellationTokenSources
- with the token refused the bar briefly says the action was sent

## R7A

### Rulings

- Ruling: R7 is split into R7a (server momentum and brake, the driver page, the throttle app removed) and R7b (web throttles) — one part was too big for one review — cost: none.
- Ruling: momentum is 0–10 (2 s per unit from 0 to full) and the brake rates are Minimum 6, Service 15, Full 35 steps a second; Emergency is an e-stop at once — the spec gives no numbers — cost: the feel may want tuning.
- Task 1: Ruling: eases are keyed by connection and address, so a loco named by id or by connection:address is one ease — cost: none.
- Task 1: Ruling: a direction given with a drive is sent at once at the present speed, then the ease runs — the reverser is locked while moving in the cab — cost: none.
- Task 3: Ruling: /drive uses the existing ThrottleLayout (compact bar: power, Stop all, sign out) rather than the bare MainLayout the plan named — it is what the throttle app showed and what its E2E tests pin — cost: low; R7b may restyle it to the prototype's phone view.
- Task 3: Ruling: the main index.html gains the throttle app's home-screen tags (mobile-web-app-capable, apple-mobile-web-app-capable, theme colours) but not viewport-fit=cover, whose notch insets the full frame does not handle — the install test's viewport-fit check is dropped — cost: low; on a notched phone the installed driver page keeps the browser's safe margins.
- Task 3: Ruling: the throttle port's front door is a 302 from / to /drive (query kept; a #token fragment survives the redirect in the browser) — cost: low.
- Final: Ruling: on a restart a loco easing up is left at the speed it reached, not taken to its notch — nobody is easing it any more, so speeding it up unattended is the worse failure — cost: low; the cab re-sends its notch on the next move.

### Deferred minors

- the 100 ms timer keeps ticking after Tick itself removes the last ease (stops on the next End)
- End then a quick DriveAsync can leave an old timer callback, stepping a loco twice in one tick
- an ease started before a programming session keeps raising speed during it (as a moving train does today)
- the session cause is expected once per drive, so late steps of a long ease may lose it
- the _eased map is never pruned (bounded by the number of locos)
- an installed driver page is named "DCCRailway" (the one manifest), not "Throttle", with no portrait orientation
- README still says the E2E run publishes "the throttle app" (line ~1541) and calls the driver page "the throttle app" in two places

## R7B

### Rulings

- Ruling: R7 split again — R7b the card, kinds, pages of 8, full screen, phone, driver bar; R7c the diesel cab §1d with its ⚙ mapping, server drive, full-screen cab and landscape — one plan was too large to review well — cost: none.
- Ruling: the look is picked in ⚙ only; the prototype's Simple | Diesel cab segments on the §1d card are not drawn (§1c's cards have none; one place to pick) — cost: low; add the segments if wanted.
- Ruling: a key is lit when on (prototype .fk.on), the lamp and ring on keys go — the prototype's key — cost: low.
- Ruling: the − / + buttons beside the speed slider go (not in the prototype) — cost: low; one tap of the slider does the same.
- Ruling: a "functions" kind is a throttle of only Stop this train and the key pages (spec names three kinds: simple, functions, diesel cab) — cost: low.
- Task 2: Ruling: function icons stay in the config and the loco page but keys no longer draw them (the prototype's key is number, name, HOLD) — cost: low.
- Task 3: Ruling: the ⚙ settings stay in the page with hidden until ⚙ is pressed (not removed), so the look and name keep their state and the older tests reach them — cost: none.
- Task 5: Ruling: Stop this train is the prototype's 'b danger' (pale red fill, red edge), not solid red; RF1's two browser checks now check its red edge — the prototype is the authority — cost if wrong: a CSS class swap to dcc-b--stop.
- Task 5: Ruling: the card's old Emergency stop block (and its Emergency parameter) is gone: the prototype's card has none and Stop all is in the heading bar on /throttle and /drive, and in the card at full screen; the look checks for a red stop now check the bar's Stop all — cost if wrong: re-add a block under the card.
- Final: Ruling: the link banner sits under the full-screen overlay (the card itself shows the link down: controls disabled, Stop all and ⤡ live; toasts show) — cost if wrong: raise the banner above z-index 90

### Deferred minors

- a wake-lock request pending at leave is now released (fixed in passing with the throttle.js rewrite for I1)
- a 40 px mouse drag on one key both turns the page and presses the key; a swipe from a HOLD key sounds it briefly
- _page is clamped only for drawing; a loco edited down to fewer pages lights no dot until ‹ is pressed twice
- with more than four connections the driver bar's count links to the main-only Connections page
- the key number is aria-hidden, so a screen reader hears "Horn off" without "F2"
- unnamed keys use the fixed --dcc-lamp-unknown as text colour; the slider knob shadow is a literal rgba
- the card's @onkeydown re-renders the panel on every key press (harmless in WASM)

## R7C

### Rulings

- Ruling: the diesel setup lives on the device (IDeviceStore, as ThrottlePrefs), not in the layout's config — the prototype's ⚙ is the driver's own choice, and the layout config has no per-driver data — cost if wrong: move the JSON into throttles.json.
- Ruling: the LCD shows the speed step with STEP, not mph — the app has no scale-speed calibration — cost if wrong: add a scale and a step→mph table.
- Ruling: N drives the target to 0 (the loco coasts down under momentum) without changing direction; REV/FWD lock while moving — a real reverser in neutral takes the power off — cost if wrong: N could cut speed at once.
- Ruling: momentum presets None 0, Light 2, Medium 4, Heavy freight 7, Unit train 10 (server scale 0–10); default Medium — the prototype names Heavy freight but gives no values — cost if wrong: retune the numbers.
- Ruling: the look's BrakeRate no longer drives anything in the cab (the server's brake positions have fixed rates, R7a) — cost if wrong: send a rate with the drive.
- Task 2: Ruling: five old ThrottlePanelTests diesel tests (the notch lever, the held brake timed in the browser, the brake on link loss, horn/bell via FunctionButtons, the header direction chip) are deleted; DieselCabTests covers the same behaviour through the new handles and server drive — the browser no longer times the brake (R7a) — cost if wrong: none beyond the test names.
- Task 2: Ruling: the diesel card's header direction chip is gone; the cab display shows FWD/REV/N — the prototype's card head has no chip — cost if wrong: re-add the chip.
- Task 2: Ruling: the cab panel uses fixed instrument colours (light labels, knob grey, rail near-black) on var(--dcc-topbar), as the heading bar does with its fixed white text; "on" is color-mix of the style's accent with white; the LCD is a fixed green instrument in every style — the prototype draws it so, and --dcc-topbar is dark in every style — cost if wrong: add panel tokens to StyleTokens.
- Task 2: Ruling: CabHandle's Chosen is an EventCallback (not a Func), so the owning cab redraws after a choice — a plain Func left the handle's checked stop stale — cost: none.

### Deferred minors

- the reverser lock reads the reported speed, so a REV within ~100 ms of a first notch is allowed
- momentary side buttons send off twice (pointerup and pointerleave), have no pointercancel, and the horn and momentary buttons cannot be worked from the keyboard
- the LCD is aria-live and announces every easing step
- the light switches read the loco's states only when the loco changes; a switch with dim/ditch but no base cannot show BRT
- full-screen side buttons are 40 px and landscape stops 40 px tall; 9+ notch stops are narrow on a phone (32 notches unusable)
- the setup JSON has no version, its key is diesel:<id> (not dcc.*), and a loco's own setup cannot be removed to fall back to every diesel
- the notch can move while the brake is at EMERG; REL then starts to that notch

## R8

### Rulings

- Ruling: TurntableBay.Number becomes the step number (not renamed to Step) — keeps the API, CLI, tracker and snapshot unchanged — cost if wrong: a rename later.
- Ruling: tracing does not pass through a turntable: a route sets only turnouts, so a traced path stops at the turntable piece; the joins are settings shown on the page and in the check, and track against the piece counts as joined (not loose) — cost if wrong: add turntable steps to routes and trace through the joins.
- Ruling: the per-step command stays as today (address and state, or a route); the prototype's "accessory 301 onwards, one per step" line is not a separate setting — new steps take the next address — cost if wrong: add a turntable-wide address base.
- Ruling: defaults Steps 24, BothEnds true — the prototype's example is 18; 24 (15°) is a common indexer count — cost if wrong: change the default.
- Task 1: Ruling: the demo turntable is the prototype's (Roundhouse, 18 steps, both ends, tracks 1–6, 10–12, 15–18, one accessory per step from 301); ten Yard blocks with no sensors (stall-1…9, coal-road) are added so the steps join as the prototype shows, Ash pit left unjoined so the check shows its one thing — cost if wrong: ten more blocks in the demo's lists.
- Task 1: Ruling: the old angle tests (0–359, two bays at one angle) are deleted — angles no longer exist — cost if wrong: none.
- Task 1: Ruling: an unknown "angle" in an old turntables file is still ignored (TurntableBay keeps its handling, as the plan says) — cost if wrong: an old file's angles vanish silently on save.
- Task 1: Ruling: the new tests were written first but their RED was a compile failure (TurntableSteps, Steps, Join absent) — counted as RED — cost if wrong: none.
- Task 2: Ruling: the web says "step" where it said "bay" (wheel words and labels, TurntableAt, the list's Now) to match the prototype; the server, CLI and validator keep "bay" — cost if wrong: a word sweep.
- Task 2: Ruling: "When the bridge is at a step" uses the existing Segments component (radios), not new aria-pressed buttons — same-kind controls share one shape — cost if wrong: none.
- Task 2: Ruling: "Add a bay" and per-row Remove go; the ranges field and the circle add and remove steps; the step number is not typed — cost if wrong: a step cannot be renumbered except by removing and adding.
- Task 2: Ruling: the check is worked out on the page from the form (unjoined steps, steps beyond the circle), live as the form changes, not read from the server's warnings; it has no "Open the panel" link (the prototype's) — cost if wrong: add the link once the piece names its panel.
- Task 2: Ruling: new steps take the highest address in use + 1, closed — the prototype's "301 onwards, one per step" — cost if wrong: a turntable-wide address base.
- Task 3: Ruling: a turned turntable piece turns its circle with it (Rotation added to every step's angle), so the demo's step 1 can face the yard lead coming in from the west — not in the plan — cost if wrong: a turned piece draws steps off their true compass angle (by design).
- Task 3: Ruling: the demo's yard panel widens from 8 to 10 columns; its end-of-track at (6,1) becomes plain track running into a 3×3 turntable at (7,0), turned 270° — cost if wrong: the Yard plan looks different in screenshots.
- Task 3: Ruling: the panel editor's tool list gains "Turntable" (3×3, the first turntable) now, ahead of R9's palette — cost if wrong: R9 reworks it anyway.
- Task 3: Ruling: stubs are drawn in the plain track ink and width (dashed and faded while a step joins nothing), not the joined block's line colour — cost if wrong: a stub's colour differs from the track it meets.
- Task 4: Ruling: the phone wheel test measured square bounding boxes; the bays are round and hit-tested round, so it now measures centre distance (as the unit test does) — at 20° spacing the 44 px circles' boxes meet at their corners — cost if wrong: two taps a hair apart could be read as overlap by a different browser.
- Task 4: Ruling: the old fascia .dcc-bays/.dcc-bay rules (for the editor replaced here) are deleted, not overridden — cost if wrong: none, nothing else used them.
- Task 4: Ruling: the steps table becomes cards on a phone (≤640 px), and "Turned by" reads Accessory/Route so all seven columns fit at 1300 px — cost if wrong: words differ from the old editor.
- Task 4: Ruling: two browser tests that counted the demo (dashed pieces on Yard, Yard blocks on the Status board) take the turntable's stub and the ten stalls — cost if wrong: none.

### Deferred minors

- a path into a turntable is worded "runs to the end of the drawn track" (TrackWalk returns LooseEnd)
- .dcc-tt-check uses --dcc-amber-ink with no fallback (text takes the inherited colour)
- while editing with the default 24 steps the circle's step buttons are about 34 px, under 44 (the ranges field is the alternative)
- a block's "used by" does not list turntable steps that join it, nor a turntable the panel pieces naming it (the server still refuses the removal)
- a turntable piece naming no turntable is labelled "Turntable Turntable"
- the steps field ignores text that is not a whole number without a word
- ledger said the Yard panel widened to 10 columns; it is 11 (widened again so the stubs clear the edge)

## R9

### Rulings

- Task 1: Ruling: four PanelItemTests assumed one Save press (one batch for add+name, rename+resize; no save until Save; Undo leaves the server alone) — rewritten to save-as-you-go: each change its own batch, Undo/Redo save — the spec says "every change is saved as you make it" — cost if wrong: a user who wanted Cancel to throw away edits now has Undo for that, nothing more
- Task 2: Ruling: piece tools stay a plain "Pieces" toolbar in the palette column until Task 3 replaces it; Rotate/Delete show only with a picked piece (in the side column, as the prototype) — old tests updated — cost if wrong: none past Task 3
- Task 2: Ruling: Draw track hint uses the prototype words verbatim ("Track joins itself, and a turnout appears wherever one line leaves another") — Sketch.Stroke does join and make turnouts — cost if wrong: none
- Task 3: Ruling: piece tools become one Place mode plus a piece type, so the palette holds every piece (straight, corner, curve, diagonal included); search matches a name or its group title ("turnout" shows the group) — cost if wrong: a search shows more than asked
- Task 3: Ruling: Escape to put down is left to Task 4 keys; a drag dropped off the drawing leaves the piece picked up (click it again to put down) — cost if wrong: one extra click
- Task 3: Ruling: the tray keeps its keyboard "Place at column/row + Place here" in the palette — the prototype has no keyboard route — cost if wrong: three small fields under the palette
- Task 4: Ruling: the "Flipped" checkbox and the Width/Height number boxes go: Flip (F) in the turn row (turnouts only, where flipping shows) and the Size in cells −/+ row with the corner handle replace them, as the prototype draws — cost if wrong: flipping a non-turnout piece is no longer offered (it drew no differently)
- Task 4: Ruling: with a piece picked in Select and move, a finger on the drawing drags (touch-action none) instead of scrolling; tapping empty grid unpicks and scrolling returns — the prototype says "press and drag" on an iPad — cost if wrong: one tap to unpick before scrolling a big panel by finger
- Task 4: Ruling: the editor's own outer form card is dropped (.dcc-form:has(> .dcc-pe)) so the editor's cards sit on the page as the prototype draws — cost if wrong: none
- Task 5: Ruling: blockless track and an untied signal go in a separate PlanCheck.Advice (one summary line for all blockless track, at the first piece) so Check's pinned rules stay; rows without a named fix get "Show it" — cost if wrong: a panel with much blockless track shows one line, not one per run as the prototype's "The track to B"
- Task 5: Ruling: the editor's trace words say "closed" for a route's "normal" (the prototype's word); "Make it a route" opens /add/routes with the panel and both ends traced, and the person presses Use this way — cost if wrong: one extra press
- Task 5: Ruling: on a computer the palette scrolls in its own sticky column, so a drag from far down the palette reaches the plan without the page scrolling (found in the browser: the drag picked up another item) — cost if wrong: none
- Task 5: Ruling: on a phone the tool card stacks (tabs row, modes row, the rest) — the first phone baseline showed the modes squeezed into a column — cost if wrong: none
- Final: Ruling: Flush on leaving does not report a refused save (sent without waiting) — the checker's words would show on a page already gone; Done waits and shows them — cost if wrong: a refused last change, made within 0.7 s of clicking away, is lost without a word

### Deferred minors

- after renaming the panel id the address, tab highlight, heading fallback and Not placed still use the old id; a reload shows "no panel" (navigating would reopen the form and lose undo)
- the JS pointer capture and palette drag data are installed once; a remount of the editor markup loses them (strokes ending off the drawing, Firefox palette drag)
- Escape works only while the drawing has focus, and does not cancel a move or resize under way
- above 760 px the editor's buttons are 28 px (iPad), the turn handle 18 px; the hint line (refusals) has no role=status
- dragging the picked piece off the grid clamps it to the edge instead of refusing
- Fit ignores the canvas's 10 px padding (a scrollbar at the boundary)
- palette drag untested in Firefox/Safari (button draggable, offsetX on drop)

## R10

### Rulings

- Task 1: Ruling: fascia.css was pruned in place (comments and order kept) by a class-use scan of src (razor, cs, js, html): 78 dead rules + 3 emptied @media went, 17 selector lists trimmed; most of the old file (≈3,400 lines) is still used by the pages and now sits at the top of dcc.css under a marker, before the refresh's rules — cost if wrong: a class only built at run time from parts the scan cannot see loses its rule (the 36 look checks matched the old baselines exactly, so none on those pages)
- Task 1: Ruling: tests read dcc.css's two halves (Repo.BaseCss before the marker, Repo.RefreshCss after) so every theme assertion keeps its old meaning; the roster-tab lines left Every_tab_is_selected_the_same_way (the roster tabs are gone, and so are their rules); Every_shell_links_dcc_css_after_fascia_css gave way to There_is_one_stylesheet — cost if wrong: none
- Task 2: Ruling: the scan found one unused component, Shell/TopBar.razor (the first look's top strip, replaced by HeadingBar in R1), and no unused C# type in DCCRailway.Web; it went with TopBarSectionTests (Sections.Of keeps its own SectionsTests), StatusPageTests' Stop-all check now renders HeadingBar, and The_top_bar_is_light_and_the_current_page_is_filled went (the old light bar) — cost if wrong: none
- Task 2: Ruling: Tasks 1 and 2 share one commit — the second prune (22 more rules: the old bar's brand, nav and power lamp) needs TopBar gone — cost if wrong: none
- Task 3: Ruling: on a phone a words row stacks (kind, choices wrapping, what it looks like); every fieldset.dcc-field is border-box with min-width 0 — cost if wrong: none (look checks unchanged 36/36)
- Task 3: Ruling: the page test waits for the page's first h1 or h2 (the throttle has no h1); links inside running text, checkboxes, radios and the drawing's SVG are not held to 44 px — cost if wrong: a small inline link on a phone is not caught
- Task 4: Ruling: the screenshot set is JPEG (quality 82, phone at 2×), 98 pictures, 11 MB, committed under docs/superpowers/screenshots/2026-12-24-refresh with index.html — PNG would be about three times the size — cost if wrong: slight compression blur
- Task 4: Ruling: looking through the set found the words choices clipped on a phone (a list cell's fixed 42 px height) and 26 px high; the phone test now holds segment labels to 44 px too, and the words choices are whole pills, 44 px — cost if wrong: none
- Final: Ruling: M3 (the phone 44 px check narrower than Forms.AssertFitsAPhoneAsync) was re-graded as possibly Important (R10's promise "every control ≥ 44 px" unmeasured for check rows, a.dcc-button, tabs, chips); the check now takes those too and passes on all 49 pages, so no control was too small: back to Minor, the wider check kept — cost if wrong: none
- Final: Ruling: M1 the Task 3 ruling said a words row shows what it looks like on a phone; an older rule hides that column on a phone (before R10 too); the comment is corrected, the column stays hidden — cost if wrong: no preview of the words on a phone

### Deferred minors

- EveryPageTests leaves out /settings/looks/{Id}, /settings/styles/{Id}, /signal-systems/{Id} (the demo layout has none to open) and /sign-in (outside the frame); /drive is measured by ThrottleLookTests
- .dcc-topbar's rules (and its phone block) survive in dcc.css because the scan matched --dcc-topbar; the reset comment near the new bar may now guard nothing
- one end-of-line comment (.dcc-fn-state's) was lost with its pruned neighbours
- a built-in style's disabled word choices look tappable (no disabled look), more noticeable as pills on a phone (before R10)
