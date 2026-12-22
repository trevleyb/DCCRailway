# AIU view (design, short)

**Intent.** Trevor asked (2026-12-23) for a view of each AIU on a connection: the state of each of its 14 inputs and the
numbers against them, so he can see what each detector is doing while wiring and testing his layout. Built before the
visual refresh (a separate, larger design), in today's styles.

**What it shows.** For each AIU in an NCE connection's settings (`aiu: [{ cab, intervalMs }]`), a strip:
"AIU · cab 6 · sensors 80–93", then the 14 inputs, each with its input number (1–14), its sensor number, the configured
sensor using it (its name, else its id) when there is one, and its state: on (lit), off (hollow), not read yet (grey: also
after the connection is lost). Live: an input's change shows as it is heard. No AIUs set up: no strip.

**Where.** On the connection's page (under the devices panel) and, smaller, under the connection's card on Connections
(Trevor, earlier: "the AIUs should be a list underneath the command station").

**Numbers.** Input n of the AIU at cab c is sensor (c − 1) × 16 + (n − 1), as `AiuPoller.SensorNumber` counts.

**How (Claude's call; Trevor talks outcomes).** The browser's state gains every numbered sensor reading per connection
(`RailwaySnapshot.Readings`: connection, number, active), from the server's `StateStore` at connect and from each
`SensorChanged` after; a lost connection's readings become not known. The NCE web plugin draws the strip from them.

**Approaches considered.** (1) Readings in the snapshot and the mirror, updated by events: live, no new polling (chosen).
(2) The page polls a new endpoint every second: simpler, but a second late, and load for every open page. (3) Only
configured sensors (today's state): inputs not set up as sensors would never show, which defeats checking the wiring.

**Non-goals.** Editing sensors from the strip; the scan's snapshot of AIUs not in the settings (the scan already lists them).
