# Add a signal, step by step: design (2026-12-27)

## Why

The user: setting up signals "is just hard to set up… or it feels complex". Today one signal is spread over three places,
all forms: the signal system or rule book (what each aspect looks like), the signal on Accessories (its heads, each head's
driver, connection, address and outputs, then its rules), and the Rule books page. Nothing shows the signal itself. The
user wants to see what they are building, test it, and click a part of it to set that part up.

## Goals

- **A guide, "Add a signal"**, one question per step, around a drawing of the signal that grows as the answers come in.
- **Click the drawing to set it up**: a head, a lamp. The same drawing on a signal's own page afterwards, for changes.
- **Test on the real signal before the rules**, so the wiring is known to work first.
- **Rules worked out from the panel**, so the user fixes what is wrong rather than writing them.
- **A third wiring kind, one address per aspect** (as JMRI's turnout signal mast): each aspect is an accessory address
  sent closed or thrown.

## Non-goals

- No change to how signals run: rule books, patterns and the evaluator stay as they are. The guide writes the same
  `signals.json` items as today.
- No new rule-book editor. Writing or changing a rule book stays on the Rules page.
- No programming of the signal decoder's CVs (a later piece with the Smail/Switch-It accessory programming).

## Anti-goals

- A guide that hides what it made: every step's answer is visible on the drawing and on the signal's page afterwards.
- A guide that can only make the common case: two and three heads, searchlights and all three wiring kinds must work.
- Forms removed: the full forms stay on the signal's page (folded), for keyboard users and for checking details.

## How it works today (what this builds on)

- `MastConfig(Id, System, Heads, Rules)`: `System` is a signal system (`signal-systems.json`: aspects → head → lamp →
  on/off/flash) or a rule book (`rules/*.rules`: aspects as head and lamp, plus patterns). Rules are null or a pattern and
  its slot bindings; null rules are allowed.
- `HeadConfig(Name, Driver, Connection, Address, Aspects, Lamps, FlashPeriodMs, Style)`. Drivers: `lamp-outputs` (one
  light address per lamp, flashing done by us) and `aspect-decoder` (one address, an aspect number per aspect, e.g. an NCE
  Light-It; the decoder flashes).
- `/api/signal-catalog` lists every system and rule book with its aspects, heads and lamps, and a book's patterns and
  slots. `SignalFields` already fills heads from the chosen system.
- `/api/signals/{id}/hold` and `/release` hold a saved signal at an aspect. `TrackTopology.Protects` (shown by
  `SignalPlan`) works out a signal's binding from where its piece is drawn, with "Use these".
- `AspectLamps` draws one aspect as rows of lamps.

## The approaches considered

- **A. A step-by-step guide around a clickable drawing (chosen by the user).** One question a step, test before rules,
  the same drawing on the signal's page afterwards.
- B. Drawings added to the existing system and signal pages. Prettier, but the jumping between pages stays.
- C. One signal designer page with tabs. Tidier than B, more to take in at once than A.

## The guide

Opened by **Add a signal** on Accessories › Signals (and `/add/signals`), at `/signals/new`. A step bar at the top
(Look · Wiring · Test · Where · Rules · Name); **Back** and **Next** at the bottom; the drawing on the left (on top on a
phone), the step's questions on the right. Leaving part way asks before throwing the answers away.

### The drawing

A mast: a post with its heads stacked, top head first, each head a dark backplate with its lamps in their colours (a
searchlight is one lens). Unlit lamps are dark, lit ones glow, a flashing one pulses. Under it, the aspect being shown.
Each head and lamp is a button: clicking selects it, and the step's panel shows that part's settings. It names itself
for a screen reader ("top head, lamp yellow, output 102"). Built as an SVG component, `SignalMast`, used by the guide, by
the signal's page and by the signal system page.

### 1. Look

"What does it look like?" Choose from the catalog's signal systems and rule books, each shown as a small drawing with its
heads, lamps and aspect count; a rule book says it brings rules too. The chosen one draws the mast with every lamp dark,
and an aspect list beside it lights the drawing when tapped.

If the layout has none: three built-in starting looks, **One head (red, yellow, green)**, **Two heads (red, yellow, green
each)** and **Searchlight (one lens)**, with the aspects Stop, Approach, Clear (two heads add Medium to Clear and Medium to
Approach). Choosing one adds it to the layout as a signal system on Finish. (My call: a guide with nothing to choose
from would stop at step one.)

### 2. Wiring

For each head (picked on the drawing, or the next one not done): "How is this head wired?"

- **One output per lamp** (`lamp-outputs`): the connection, then each lamp clicked on the drawing takes its light address.
  **Number them in order** fills the rest from the first (101, 102, 103).
- **One address, a number per aspect** (`aspect-decoder`): the connection and the address, then a number per aspect,
  prefilled 0, 1, 2… in the system's order (NCE's Light-It default) and changeable.
- **One address per aspect** (new driver `aspect-turnouts`): per aspect, an accessory address and closed or thrown.

A head is done when every lamp or aspect has its number. The drawing marks a head not yet wired.

### 3. Test

The guide saves the signal now (no rules yet; the step says so) and holds it at the aspect tapped in the list, showing
what the server says it shows. **Step through** holds each aspect in turn for 2 s. **Lamp by lamp** (lamp outputs only)
lights each lamp alone, to find a swapped wire. Wrong? Back to Wiring changes it and saves again. Leaving the step lets the
signal go. Without a connection it says so and lets the user carry on.

### 4. Where

"Where does it stand?" Each panel is shown (tabs as on Run trains). Tap the track the signal stands beside; the signal is
drawn there, facing the way it protects, and **Turn** flips it. If the signal is already drawn on a panel, that is shown.
**Skip** leaves it off the panels (then step 5 has nothing to work out).

### 5. Rules

Only for a rule book. "What does it watch?" The pattern and its slots from `Protects`: the block or turnout ahead, the
next signals, each with a lamp (found, or not found) and a drop-down to change it. What could not be worked out is
listed plainly. A signal system (no rule book) skips this step: it is set by routes and by hand.

### 6. Name

Id (made from where it stands, e.g. `A-end`, changeable), name, area (from the panel's), note, then **Finish**, which
saves and opens the signal's page.

## The signal's page afterwards

The same drawing at the top, beside the aspect list (tap one to see it; **Try it** holds it). Clicking a head or lamp opens
its wiring in a panel beside the drawing; the rules are a card under it, with "Use these" as now. The existing full forms
stay below, folded under **All fields**.

## The new wiring kind

`aspect-turnouts`: `HeadConfig` gains `Outputs`, aspect name → `{ "address": 12, "state": "thrown" }`. The driver sends
that accessory command with the turnout service. The checker requires an output for every aspect the head can show (as
it does for aspect numbers) and an address in the connection's range. JMRI's turnout signal mast imports to it (today it
is left out).

## Left to the builder

- Component and step names, CSS, how the step bar collapses on a phone.
- Whether the guide's answers live in one draft object or a small state machine.
- The exact copy, in the app's voice (short, plain, no jargon).

## Testing

- bUnit for each step, the drawing (clicking selects, names itself), and the signal page's drawing.
- Service tests for `aspect-turnouts` (sends, checker), and the JMRI import of a turnout signal mast.
- A browser test going through the guide on the demo layout to a working signal, and screenshots of the guide and of a
  signal's page.
