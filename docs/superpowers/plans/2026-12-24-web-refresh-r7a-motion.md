# Web refresh R7a: Momentum and the brake on the server; the throttle app removed — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The server eases a loco's speed toward the notch a cab asks for, at the cab's momentum, and each brake position from REL to EMERG slows it at its own rate until released; it keeps going when the phone sleeps, and any stop (Stop, Stop all, e-stop, a plain speed) ends it at once. The separate throttle app goes: the main app has a bare driver page, `/drive`, which the throttle port serves.

**Architecture:** `Service/Throttles/LocoMotion.cs` holds each eased loco (target, momentum, brake, speed so far) and one timer (the service's `TimeProvider`, every 100 ms) that steps them and sends the speed through the service's own speed path. `RailwayService` owns it: every plain speed, stop, e-stop and Stop all for a loco cancels its easing first. A throttle session drives it with `POST /api/throttles/{session}/locos/{loco}/drive`; the client gains `ThrottleDriveAsync`. R7b's cabs use it. `Pages/Drive.razor` (bare, no frame) is what the throttle app showed; the throttle port serves the main web root and sends `/` to `/drive`.

**Tech Stack:** .NET 11, ASP.NET minimal APIs, Blazor WASM, NUnit, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md` (Throttles: "Momentum and the brake run on the server"; "The separate phone throttle app is removed").

## Global Constraints

- Stop all still stops at once: an e-stop never waits for a ramp, and no ramp step is sent after it.
- The browser sends notch and brake positions; the server owns the ramp.
- Speeds are 0–126; a step is sent only when the whole speed changes.
- The throttle port still refuses everything but a driver's API.

## Review Focus

1. Stop all while a loco is easing up: no later step is sent. Test: `LocoMotionTests.Stop_all_ends_every_ease_and_nothing_follows` (Task 1).
2. A plain speed from another client (the Run trains slider) while easing: the plain speed wins and easing ends. Test: `LocoMotionTests.A_plain_speed_ends_the_ease` (Task 1).
3. The send fails (connection gone): easing for that loco stops, no busy loop. Test: `LocoMotionTests.A_failed_send_ends_the_ease` (Task 1).
4. The session that drove it ends or releases the loco: the server stops it as before and easing ends. Test: `ThrottleDriveTests.Releasing_ends_the_ease` (Task 2).
5. The throttle port's `/` opens the driver page and the full app's pages are not reachable there by API. Test: `ThrottlePortTests.The_throttle_port_serves_the_driver_page` (Task 3).

---

### Task 1: LocoMotion

**Files:** Create `src/DCCRailway.Service/Throttles/LocoMotion.cs`; modify `RailwayService.cs`; test `test/DCCRailway.Service.Test/Throttles/LocoMotionTests.cs`.

**Interfaces (produces):**
```csharp
public enum BrakePosition { Release, Minimum, Service, Full, Emergency }
public sealed record MotionState(string Loco, int Target, int Momentum, BrakePosition Brake, int Speed);
// in RailwayService:
public Task DriveLocoAsync(string loco, int target, DCCDirection? dir, int momentum, BrakePosition brake, CancellationToken ct = default, EventCause? cause = null);
public MotionState? Motion(string loco);
```
- Momentum 0–10: 0 sends the target at once; m takes `2 × m` seconds from 0 to 126, up or down (126 / (2m) steps a second).
- Brake rates in steps a second: Release 0, Minimum 6, Service 15, Full 35; Emergency is an e-stop at once (and ends easing).
- While braked the speed only falls (at the brake's rate, or momentum's if that is faster toward a lower target); released, it eases to the target again.
- A step every 100 ms; sent only when the whole speed changes; finished (removed) when speed equals target and the brake is released.
- `SetLocoSpeedAsync`, `StopLocoAsync`, `EmergencyStopLocoAsync`, `EmergencyStopAllAsync` end the loco's (all locos') easing before they send.

### Task 2: The drive endpoint and the client

**Files:** `src/DCCRailway.Api/Service/Api/CommandBodies.cs` (`LocoDriveRequest(int Speed, string? Direction, int Momentum, string Brake)`, `LocoDriveReply(string Loco, int Speed, int Momentum, string Brake)`), `Endpoints/ThrottleEndpoints.cs`, `IRailwayServer.ThrottleDriveAsync(session, loco, speed, direction, momentum, brake, ct)`, `RailwayApiClient`, `FakeControl`; tests `ThrottleDriveTests` (server), client test.

- Brake words in the API: `release`, `minimum`, `service`, `full`, `emergency`. A wrong word or momentum outside 0–10 is 400. Not held: as the speed endpoint.
- On the throttle port as well as the main port.

### Task 3: The driver page; the throttle app removed

**Files:** Create `src/DCCRailway.Web/Pages/Drive.razor` (bare); modify `MainLayout` (bare for `/drive`), `ThrottleListener.cs` (main web root, `/` → `/drive`), `ServerHost.cs`, `ServerOptions.cs` (`--throttle-web-root` removed, usage text), `scripts/_common.sh`, `DCCRailway.sln`, `test/DCCRailway.Web.E2E/E2ERun.cs`, `ThemeTests`; delete `src/DCCRailway.Throttle.Wasm`.

- `/drive`: one throttle the width of the screen with Emergency stop at its foot and the style picker below (what the throttle app showed); the sign-in comes back to `/drive`.
- STATUS: R7a done, Next: R7b.
