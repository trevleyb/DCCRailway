# Look fixes and the AIU loop Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Make the web app look and behave like the agreed design (`docs/superpowers/specs/2026-12-21-web-look-design.md`
and the mock-ups in `docs/superpowers/mockups/2026-12-21-look/`), fixing what Trevor found on 2026-12-22, and stop an AIU
that does not answer from faulting the NCE connection over and over.

**Architecture:** Shared look first (one stylesheet, `src/DCCRailway.Web/wwwroot/css/fascia.css`), then page layouts, then
the parts that change behaviour (accessory row actions, the throttle). Built on branch `web-8c`, before 8C's final review,
at Trevor's ask, so one review covers both.

**Spec:** the look design above; Trevor's feedback of 2026-12-22 (in the conversation, summarised per task here). Agreed:
"rest of the plan is fine so lets make those changes".

## Global Constraints

- Every field (text, number, select, search) is one height (36 px), one corner radius (6 px), one border, the label above.
- Buttons are 36 px high (the throttle's driving buttons excepted); tabs are underlined tabs with space below their line.
- Pages use the width of the window: forms flow into columns; nothing is capped at half the screen.
- Nothing moves when a state changes: chips keep their size.
- Screenshot baselines are updated only for pages a task changed, each diff looked at.
- Commands as in the other plans (`export PATH=$HOME/.dotnet:$PATH`, `< /dev/null`, `./scripts/test.sh`, `--e2e`).

## Review Focus

1. A phone-width window: every changed page still fits (no sideways scroll).
2. Dark mode and the four styles: the new field and tab styles use the style tokens, not fixed colours.
3. An AIU that answers again after not answering: its sensors come back on the next good read.
4. Accessory row actions while the link is down or the connection is faulted: the button says why it can't, nothing claims success.
5. The throttle on Run trains (two side by side) as well as the phone page.

---

### Task 1: An AIU that does not answer

- A poll with no answer (a timeout) or a command station refusal does not fault the connection; an adapter failure (the
  port gone) still does. Tests in `test/DCCRailway.Service.Test/NceConnectionTests.cs`:
  `AiuPoll_NoAnswer_LeavesTheConnectionConnected` (RED first), `AiuPoll_AdapterIOException_FaultsConnection` (kept).
- After a bad reply the AIU is polled every 5 s (`AiuPoller.QuietAfterBadReply`) until a good reply: test
  `AiuPoller_AfterABadReply_PollsEveryFiveSeconds`.
- Commit `nce: an AIU that does not answer no longer faults the connection, and is polled less often`.

### Task 2: Fields, buttons, tabs, chips

- `fascia.css`: fields 36 px / 6 px; select drawn as the input; buttons 36 px with less padding; `--quiet` buttons the same
  size; area filter chips 30 px; the tab row (`RosterTabs`, Accessories kinds, Connections) an underline tab strip with
  12 px below it; state chips a fixed minimum width with the state text truncated, so a state change does not resize.
- Check: bUnit suite; e2e screenshots updated for each changed page, diffs looked at.
- Commit `look: one field height, smaller buttons, real tabs, chips that keep their size`.

### Task 3: Full-width pages

- The edit frame (`EditFrame`, `dcc-form-layout`): the form uses the page width, fields in an auto-fill grid (min 260 px);
  the aside a narrow right column only when there is one; the loco page in sections (Identity, Roster, Functions, Note) with
  headings; the panel editor's canvas the full width.
- Check: e2e screenshot baselines (loco, turnout, panel editor) updated and looked at; a phone-width screenshot.
- Commit `look: edit pages use the whole width, the loco page in sections`.

### Task 4: Settings as tabs

- `/settings` gets the tab strip the Roster uses: one tab per section, the address keeping the tab (`/settings/{tab}`).
- Test in `SettingsPageTests`: `Each_section_is_a_tab_with_its_own_address` (RED first).
- Commit `settings: one tab per section`.

### Task 5: Actions in accessory rows

- Accessories list and the Status board: a turnout row has Close / Throw, a light On / Off, a signal Hold at… / Let go;
  sensors and blocks none. Each action uses the existing control calls; a refusal shows its reason in the row.
- Tests (RED first) in `AccessoriesPageTests`: `A_turnout_row_closes_and_throws`, `A_light_row_switches`,
  `A_refused_action_says_why_in_the_row`; in `StatusPageTests`: `A_turnout_chip_offers_close_and_throw`.
- Commit `accessories: try them from the list and the Status board`.

### Task 6: The throttle like the mock-up

- Layout from `Throttle.dc.html`: header (loco name, road/number), the speed readout (direction word, speed step "of
  126"), − slider +, Reverse / Stop / Forward (56 px), the function keys as lamp buttons, Emergency stop. Same component
  on the phone page and twice on Run trains; the picker unchanged in function.
- Existing throttle tests stay green; new test `The_speed_readout_shows_the_step_and_direction` (RED first).
- Commit `throttle: the mock-up's driving card`.

### Task 7: The Decoder page styled

- The settings table, the changes panel, saved copies and the try-it strip in the design's card style.
- Check: a screenshot looked at, wide and phone width.
- Commit `decoders: the page in the design's style`.

### Task 8: Run everything

- `./scripts/test.sh` and `./scripts/test.sh --e2e`; STATUS notes; then 8C's final review covers this branch.
