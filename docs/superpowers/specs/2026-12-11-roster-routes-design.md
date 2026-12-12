# Phase 2 — Roster and routes (short design)

Part of [the backend roadmap](2026-12-09-backend-roadmap-design.md), Phase 2. Builds on Phase 1 (live config).

## Why

Phase 3 (server and API) and Phase 4 (WiThrottle) need a roster to show throttles and routes to offer. Phase 2 makes
both exist as live-editable config with `dcc` commands, so the later phases only expose them.

## Decided with Trevor

- Routes set turnouts only. Signals and lights react to the turnout changes through the rule books, as they do today.
- No occupancy lock. Turnouts are normally not in a block, so a route (or a single turnout command) is never refused
  because a train might be on the points.
- Build the roster and routes now; Phase 1 try-out happens next week.

## Roster (`locos.json`)

`LocoConfig` grows; existing files keep loading unchanged (all new fields optional).

| Field | Meaning |
|---|---|
| `id`, `address`, `long`, `connection`, `note` | As today. |
| `name` | Display name, e.g. "Royal Hudson". |
| `road`, `number` | Railroad and road number, e.g. "CP", "2860". |
| `functions` | List of `{ "number": 0–28, "label": "Bell", "momentary": false }`. Numbers unique per loco. |
| `image` | Path to an image, relative to the config folder. Stored and shown only; a missing file is a warning, not an error. |

- `roster` lists locos (id, address, name, road/number, connection). `roster <id>` shows one with its function labels.
- `loco <id> fn <n|label> on|off` accepts a function label as well as a number. Momentary is stored for the throttles
  of Phases 3–4; the CLI does not time a press.
- Live edits work as for any `loco` edit today; a loco being driven keeps running.

## Routes (`routes.json`)

A new kind, edited live like the others and listed in the reference map.

```json
{ "id": "yard-in", "name": "Yard inbound", "turnouts": [ { "turnout": "t1", "position": "thrown" },
                                                         { "turnout": "t2", "position": "normal" } ] }
```

- **Checks:** each turnout id must exist and appear once; position is `normal` or `thrown`; at least one turnout.
  Renaming a turnout updates routes through the reference map; removing a turnout a route uses is refused, like any
  other dangling reference.
- **Setting:** `SetRouteAsync(id)` commands each turnout in list order, with a gap between commands so solenoid
  supplies can recharge. The gap is `routeStepMs` in `railway.json` (default 250), optional per route as `stepMs`.
  Commands go through the normal turnout path, so the moving-turnout guard and feedback work unchanged.
  Setting a route that is already setting restarts it; setting another route that shares turnouts just runs.
- **State**, worked out from turnout positions, never remembered:
  - `active`: every turnout's known position matches;
  - `setting`: the service is sending its commands;
  - `inactive`: anything else, including any turnout unknown.
- **Event:** `RouteStateChanged(id, state)`, printed at the prompt like block and signal changes.
- **CLI:** `routes` (id, name, state), `route <id> set`, `route <id>` (its turnouts, wanted vs known position).
- An edit to a route never moves hardware; a route being set when it is edited finishes with the turnouts it started
  with.

## Not in this phase

Route-triggered signals or lights (Phase 6 event logic), occupancy locking, JMRI roster import (Phase 5), images
served over HTTP (Phase 3).

## Left to the builder

Internal names, where route setting lives in the service, test layout.
