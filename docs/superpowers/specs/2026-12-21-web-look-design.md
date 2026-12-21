# The web app's look: agreed design (2026-12-21)

Agreed with the user on 2026-12-21 ("lets lock in the design"). This replaces the old black-and-grey prototype, which
the user did not like. The working mock-up is the Design canvas https://claude.ai/artifact/FXMBsRFHozbwb6A5J256rQ
(private to the user). A copy of its source is in `docs/superpowers/mockups/2026-12-21-look/`:
`Main.dc.html` is Run trains, `Throttle.dc.html` is the phone throttle, and `Studio.dc.html` is the Appearance screen.
Read the source for exact values. This note records the decisions and the reasons behind them.

## Principles

- **No black.** Text is slate `#15202E`, muted text `#526072`.
- **Fonts:** Barlow for body text, Barlow Semi Condensed for headings, numbers and labels.
- **Use the full width.** No large side margins.
- **A grid layout.** Panels share rows and columns, so their edges line up. For example, the throttle's bottom lines up
  with the track plan's bottom. Below 1100 px the grid becomes one column.
- **Red is kept for stopping.** Red `#D42F1E` is used only for Stop, Stop all and Emergency stop.
- **Amber marks an occupied block.** Amber `#F2B230` shows that a detector sees a train, with the train's tag on it.
- **Readable everywhere.** Every touch target is at least 44 px and text is at least 13 px. Text has a contrast of at
  least 4.5:1, and the colour of text on the accent is picked to meet that.
- **Selected states** are a soft fill with a 2 px accent border. Don't use underlines, or tabs whose sides curve up.
- **Free and simple.** The user wants the app to stay simple: LocoLink is the example of what feels too complex.

## Styles, chosen and edited by the user

- **Built-in styles:** Signal orange (`#F26B1D`), Cobalt (`#2952E3`), Heritage (railway green `#1E6B4A` on warm cream,
  with capital headings) and Transit (teal `#0B7480`, flat, with the track plan drawn as a metro map: westbound
  `#C2255C`, eastbound `#0B7480`). The user likes all four, so none is the only look.
- **The Appearance screen** lives under Settings. It lists the styles with their swatches and lets the user edit:
  - name, accent and background colours;
  - track plan as lines or a metro map;
  - corner radius from 0 to 20;
  - glow, shadows and capital headings.

  It also shows a contrast check for text on the accent, with a live preview of Run trains. The user can save changes,
  save as a new style, or undo their edits.
- **Derived colours:** everything else (ink, text, soft fill, panels, lines and track colours) is worked out from the
  user's choices (`styleFrom` in the mock-up). That way a style can't end up unreadable.
- **Where styles are kept:** with the layout. Each device picks its own style.
- **Dark mode** is a setting on each style: off, on, or follow the device (plan `2026-12-21-web-dark-mode.md`). The dark
  colours are worked out from the style's own two, like the light ones; the four built-in styles follow the device.

## Track plan

- **Turnouts are drawn by gaps.** The track is drawn in pieces between turnouts. A turnout's unset leg stops short of
  the junction, leaving a clean gap, and the set path runs through unbroken. Don't draw circles or bars at junctions.
  A crossover's two ends throw together.
- **Turnout numbers** sit in small white circles just off the turnout, never on a line. The circle's border is darker
  when the turnout is diverging. Tapping the number throws the turnout. A button hides or shows the numbers.
- **Routes:** tapping a route throws its turnouts, and the gaps then show the path. Don't recolour the route. The route's
  button gets a dark outline while all its turnouts lie that way.
- **Tap any track** to see the path a train there would take in both directions, following the turnouts as they lie.
  The path lights up faintly, and a sentence says where each way ends: round the loop, at a turnout set against it,
  or at a buffer stop.
- **Hidden track and tunnels** are drawn dashed and fainter. A tunnel has a portal at each end, and a train inside it
  is shown faded. The mock-up has a double-track tunnel and a hidden siding.
- **Signals** show a lamp with the aspect in words.
- **Detectors** are small ticks across the track at block boundaries.

## Trains on the plan

- **Tap a train to drive it:** the throttle switches to that loco.
- **Following trains:** a detector says which block a train is in, and that is certain. Between detectors, the app
  estimates where the train is from its speed and the block's length, so each block needs a length. When the next
  detector trips, the estimate snaps to the truth.
- **Trains that can't be followed:** where there are no detectors, a train's place on the plan can be wrong. The user
  expects that a train may need a mark saying whether it can be followed. How that works is still open; see how it
  goes when building.
- **The mock-up's trains** go round the two loops and don't follow the turnouts. That's accepted for a mock-up; the
  real app must follow the turnouts.

## Throttle

- **Layout:** a speed dial (out of 126, with mph), a speed slider, and Reverse / Stop / Forward buttons.
- **Function keys come in two kinds:**
  - toggle keys show a lamp and ON or OFF;
  - hold (momentary) keys, such as the horn or whistle, show a ring and HOLD. They read SOUNDING only while
    pressed (pointer or keyboard).

  Most DCC functions are toggles; some, like the horn, are momentary. The decoder definition says which.
- **The phone throttle** (390 × 844) has the same parts and adds Emergency stop.
- **Reduced motion:** when the device asks for it, trains don't animate.

## Building it

Build order:
1. Shared style tokens, and the Settings › Appearance page.
2. Restyle Run trains and the throttle.
3. Restyle the Status board.
4. Restyle the editing pages.
5. Add screenshot checks to the browser tests.

Then dark mode. Each step gets its own plan.
