# Web Phase 2C: the throttle app, connecting a phone, connected throttles and the look editor

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Finish Phase 2, so that:
- a phone scans a QR code and opens a small throttle app on the throttle port, already signed in;
- the app installs to the home screen;
- Connections lists the connected throttles and can end one;
- Settings edits the throttle looks;
- Phase 2's "Ends with" is proved end to end.

**Architecture:**
- **Server.** `dcc-server` gains `GET /api/server/addresses` (main port only). The reply lists the addresses a phone could reach for the full app and for the throttle port, plus the throttle token.
- **Throttle port.** It now serves a second published app, `DCCRailway.Throttle.Wasm`, from its own web root, with the same compressed-copy and fallback rules as the main port.
- **Throttle app.** It is a small Blazor host whose router knows only two pages, the throttle and sign-in. It reuses `ThrottlePanel`, `SignIn` and a shell shared with the full app.
- **Token in the link.** A `#token=` in the address is stored and then removed from the address bar, in both apps, before the session starts.
- **Connections page.** It gains "Connected throttles", with End, and "Connect a phone", which draws QR codes with QRCoder's `SvgQRCode`.
- **Settings page.** It gains "Throttle looks", whose item pages follow the existing `ItemPage` pattern.

**Tech Stack:** .NET 11, ASP.NET Core minimal APIs, Blazor WebAssembly, Radzen 13.7, QRCoder 1.9.0 (MIT; `SvgQRCode` needs no System.Drawing), NUnit 4.2.2, bUnit 2.15.2, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`. Sections used: "Projects" (the `DCCRailway.Throttle.Wasm` row), "The throttle on its own port", "Token", and "Phase 2: Throttle" (front end and "Ends with"). The 2A plan's 2C row gives the scope: `docs/superpowers/plans/2026-12-18-web-phase-2a-throttle-sessions-and-port.md`.

## Global Constraints

**Environment and process**
- Every dotnet command is run after `export PATH=$HOME/.dotnet:$PATH`.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Concurrency: handlers only enqueue, and nothing awaits under a lock.

**Web app patterns**
- The web app uses only the public client API (`RailwaySession.RunAsync`). A server-only call casts the control to `IRailwayServer`.
- Components re-render through `InvokeAsync(StateHasChanged)`, and watch state with `State.Watch`.
- Failures are reported with a Radzen notification, as `MovingLoco` does.

**Tests**
- NUnit shares one fixture instance across its tests, so fields are reset in SetUp.
- bUnit waits use `Fakes/Eventually.cs` (`cut.Eventually`, `Act`), not `WaitForAssertion`.

**Throttle port and token**
- The throttle port refuses everything a driver does not need. `GET /api/server/addresses` is **not** served there: it answers 403 by construction.
- A token travels after `#` only (`http://<address>:<port>/#token=<token>`), never in a query string. The throttle-port code carries the throttle token, never the main one.
- The QR codes are shown only while the "Connect a phone" panel is open, and the panel says that the code is the token.
- An address offered to a phone is never a loopback address.

**Look and touch**
- Controls meet the 44 px touch size (`var(--dcc-touch)`), and nothing relies on colour alone.

## Review Focus

1. **A server started on `localhost` only.** No address a phone can reach. "Connect a phone" says so and how to fix it (start it on all addresses with `--urls http://0.0.0.0:<port>`), and shows no QR code. (Task 1 test of the reply; Task 4 test of the panel.)
2. **No throttle port** (`--throttle-port 0`, or `--urls` without `--throttle-urls`). The throttle code is replaced by "The throttle port is off", and the full-app code is still offered. (Task 4 test.)
3. **A `#token=` link opened while a different token is stored.** The link's token wins and replaces the stored one. The address bar ends with no `#token=` in it, and a reload does not need it. (Task 2 test.)
4. **Ending a throttle from Connections while it holds a loco that another throttle also holds.** The loco keeps moving, and only the ended session goes from the list. (Task 4 test against the fake's release echo.)
5. **Removing a look that a phone still remembers.** Removing is allowed, and the phone falls back to Simple with no error (2B already does this). The look's page says what removing does. (Task 5 test.)

---

## File Structure

| File | What it is |
|---|---|
| `src/DCCRailway.Api/Service/Api/ServerAddresses.cs` | `ServerAddressesReply` record (wire type). |
| `src/DCCRailway.Server/ServerAddresses.cs` | Works out the reachable addresses from the listening URLs and the machine's network interfaces. |
| `src/DCCRailway.Server/Endpoints/SystemEndpoints.cs` | Maps `GET /api/server/addresses`. |
| `src/DCCRailway.Server/WebFiles.cs` | Gains `Serve(app, files, contentTypes)` and `MapFallback(app, files)`, shared by both ports. |
| `src/DCCRailway.Server/ServerOptions.cs` | `--throttle-web-root`. |
| `src/DCCRailway.Server/ServerHost.cs`, `ThrottleListener.cs` | Use the shared serving. The throttle port serves the throttle web root. |
| `src/DCCRailway.Client/IRailwayServer.cs`, `RailwayApiClient.cs` | `ServerAddressesAsync`. |
| `src/DCCRailway.Web/State/AddressToken.cs` | Takes `#token=` from the address into the token store. |
| `src/DCCRailway.Web/Shell/ShellBase.cs` | The session start and sign-in logic, out of `MainLayout`. |
| `src/DCCRailway.Web/Shell/ThrottleLayout.razor` | The throttle app's shell: a compact top bar, the link banner, the page. |
| `src/DCCRailway.Web/Shell/TopBar.razor`, `SignIn.razor`, `MainLayout.razor` | Compact top bar; sign-in's `Home`; the layout on `ShellBase`. |
| `src/DCCRailway.Throttle.Wasm/` | The throttle app host: `Program.cs`, `App.razor`, `Pages/Drive.razor`, `Pages/ThrottleSignIn.razor`, `wwwroot/index.html`, `manifest.webmanifest`, icons. |
| `src/DCCRailway.Web/Components/ConnectedThrottles.razor` | The list of sessions, with End. |
| `src/DCCRailway.Web/Components/ConnectPhone.razor`, `State/PhoneLinks.cs` | The QR panel, and its links (pure). |
| `src/DCCRailway.Web/Pages/LookItem.razor`, `Editing/LookFields.razor` | The throttle-look editor. |
| `src/DCCRailway.Web/Pages/Connections.razor`, `Settings.razor` | Host the new sections. |
| `scripts/_common.sh`, `server.sh`, `demo.sh`, `package.sh` | Publish and serve the throttle app. |
| `test/...` | Tests per task, named in each task. |

---

### Task 1: The server's addresses, and the throttle app served on the throttle port

**Files:**
- Create: `src/DCCRailway.Api/Service/Api/ServerAddresses.cs`, `src/DCCRailway.Server/ServerAddresses.cs`
- Modify:
  - `src/DCCRailway.Server/Endpoints/SystemEndpoints.cs`, `WebFiles.cs`, `ServerOptions.cs`, `ServerHost.cs`, `ThrottleListener.cs`
  - `src/DCCRailway.Client/IRailwayServer.cs`, `RailwayApiClient.cs`
  - `test/DCCRailway.Web.Test/Fakes/FakeControl.cs`
- Test:
  - `test/DCCRailway.Server.Test/ServerAddressesTests.cs`
  - additions to `ThrottlePortTests.cs`, `ServerOptionsTests.cs`, `HostTests.cs`
  - `test/DCCRailway.Server.Test/ServerClientTests.cs` for the client call (the client is tested against a real server there)

**Interfaces:**
- Produces:
  - `public sealed record ServerAddressesReply(IReadOnlyList<string> App, IReadOnlyList<string> Throttle, string? ThrottleToken)`, namespace `DCCRailway.Service.Api`. Each entry is a base URL ending in `/`, such as `http://192.168.1.20:8080/`.
  - `IRailwayServer.ServerAddressesAsync(CancellationToken ct) → Task<ServerAddressesReply>`.
  - `FakeControl.Addresses` (settable, default: one app address `http://192.168.1.20:8080/`, one throttle address `http://192.168.1.20:8081/`, token null).
  - `ServerOptions.ThrottleWebRoot` (`--throttle-web-root`). Default: `throttle-wwwroot` beside the server (`AppContext.BaseDirectory`).

- [ ] **Step 1: Write the failing tests.**
  - `ServerAddressesTests` (pure; `ServerAddresses.Reachable(IEnumerable<string> listening, IEnumerable<IPAddress> machine) → IReadOnlyList<string>`):
    - `A_wildcard_listener_is_offered_on_every_non_loopback_IPv4_address`: `http://0.0.0.0:8080` with machine `[127.0.0.1, 192.168.1.20, 10.0.0.5, fe80::1]` gives `["http://192.168.1.20:8080/", "http://10.0.0.5:8080/"]`. The same holds for `http://*:8080`, `http://+:8080` and `http://[::]:8080`.
    - `A_listener_on_one_address_is_offered_as_is`: `http://192.168.1.20:8080` gives `["http://192.168.1.20:8080/"]`.
    - `A_loopback_listener_is_never_offered`: `http://127.0.0.1:8080` and `http://localhost:8080` give `[]`.
    - `Duplicates_are_given_once_in_the_order_found`.
  - In `HostTests` (or a new `AddressesEndpointTests`):
    - `Addresses_need_the_token`: with token `t`, no bearer gives 401.
    - `Addresses_answer_app_throttle_and_the_throttle_token`: on `ServerFixture.StartAsync(token: "t", throttle: true, throttleToken: "tt")` the reply's `throttleToken` is `"tt"`. The fixture listens on 127.0.0.1, so `app` and `throttle` are `[]`.
    - The OpenAPI guard lists (`Every_api_route_describes_its_bodies`, `RequestBodyTests`) gain the new bodyless GET.
  - In `ThrottlePortTests`:
    - `The_throttle_port_does_not_give_out_addresses`: 403 with "not available on the throttle port".
    - `The_throttle_port_serves_the_throttle_app_with_a_fallback`: with a temp throttle web root holding `index.html` ("throttle app") and `app.css`:
      - `GET /` and `GET /anything` give the index, `text/html`, `no-cache`;
      - `GET /app.css` gives the file;
      - `GET /missing.js` gives 404;
      - `GET /api/config` stays 403.
    - `With_no_throttle_web_root_the_throttle_port_serves_only_the_api`: `GET /` gives 404, and the start log says "No throttle app at …".
  - `ServerOptionsTests`: `--throttle-web-root <folder>` is parsed, `ToString` shows it, and the usage line mentions it.
  - Client: `ServerAddressesAsync` GETs `api/server/addresses` and parses the reply.

- [ ] **Step 2: Run them.**
  Run: `dotnet test test/DCCRailway.Server.Test --filter "FullyQualifiedName~Addresses|FullyQualifiedName~ThrottlePortTests|FullyQualifiedName~ServerOptionsTests"`
  Expected: build fails (`ServerAddresses` not defined).

- [ ] **Step 3: Implement.**
  - `ServerAddresses.Reachable` as the tests pin.
  - `ServerAddresses.Machine()` returns the IPv4 unicast addresses of every network interface that is `Up` and not loopback, from `NetworkInterface.GetAllNetworkInterfaces()`.
  - The endpoint `GET /api/server/addresses` on the main app (`SystemEndpoints`):
    - `App` comes from the main app's `IServer` addresses (`IServerAddressesFeature`).
    - `Throttle` comes from `ThrottleListener.Urls` (empty when there is no throttle port).
    - `ThrottleToken` is the throttle `TokenAuth`'s token.
  - Move the static-file and SPA-fallback wiring out of `ServerHost` into:
    - `WebFiles.Serve(WebApplication app, PhysicalFileProvider files, FileExtensionContentTypeProvider types)`, which does the copy pick, `UseStaticFiles` and dispose-on-stop;
    - `WebFiles.MapFallback(WebApplication app, PhysicalFileProvider files)`, the existing middleware.
  - `ThrottleListener`:
    - calls `Serve` before routing and `MapFallback` after its gate, when `Parts.WebRoot` exists;
    - the gate's 404 for non-API paths still applies when there is none;
    - with no web root it logs "No throttle app at {Root}: the throttle port serves the API only".
  - `ServerOptions`: `--throttle-web-root`, parsed like `--web-root`.

- [ ] **Step 4: Run them, then the Server and Web suites.** Expected: all pass.

- [ ] **Step 5: Commit** `server: the addresses a phone can reach, and the throttle app served on the throttle port`.

---

### Task 2: A token in the link, a shared shell, and the throttle layout

**Files:**
- Create: `src/DCCRailway.Web/State/AddressToken.cs`, `src/DCCRailway.Web/Shell/ShellBase.cs`, `src/DCCRailway.Web/Shell/ThrottleLayout.razor`
- Modify: `src/DCCRailway.Web/Shell/MainLayout.razor`, `TopBar.razor`, `SignIn.razor`
- Test: `test/DCCRailway.Web.Test/Throttle/ThrottleLayoutTests.cs`, `test/DCCRailway.Web.Test/AddressTokenTests.cs`, a `ShellTests` case

**Interfaces:**
- Produces:
  - `AddressToken.TakeAsync(NavigationManager nav, ITokenStore tokens) → Task<bool>`:
    - with a `token=` parameter in the address's fragment, it stores its unescaped value and navigates to the same address without the fragment (`replace: true`), returning true;
    - otherwise it returns false and changes nothing;
    - an empty `token=` is ignored.
  - `ShellBase : LayoutComponentBase, IDisposable`. It holds `MainLayout`'s logic: `OnSignIn`, `Ready`, `Waiting`, start, and go to sign-in. It calls `AddressToken.TakeAsync` before `Session.StartAsync`, and has a `protected virtual string Home => "status"`.
  - `ThrottleLayout : ShellBase` with `Home => ""`. It renders `<TopBar Compact="true"/>`, `LinkBanner` and `NewerAppBar`, then the page, all inside the same status region and `<main>` as `MainLayout`.
  - `TopBar.Compact` (bool, default false). When true:
    - there is no page nav;
    - the layout name is plain text, not a link;
    - the bar keeps power, Stop all and Sign out.
  - `SignIn.Home` (string, default `"/status"`) is where it goes with no `?return=`.

- [ ] **Step 1: Write the failing tests.**
  - `AddressTokenTests`:
    - `A_token_in_the_fragment_is_kept_and_taken_off_the_address`: `http://h/throttle#token=a%2Bb` stores `a+b`, leaves the address as `http://h/throttle`, and returns true.
    - `The_link_token_replaces_a_stored_one`: the store holds `old`, and `#token=new` makes it `new`.
    - `No_fragment_or_an_empty_token_changes_nothing`: `#token=` and `#other=1` leave the store and the address alone.
  - `ThrottleLayoutTests` (bUnit, `FakeControl`):
    - `The_throttle_shell_has_power_and_stop_all_but_no_pages`: no `.dcc-topbar nav`; `.dcc-stop-all` is present; the layout name is not a link.
    - `A_link_token_signs_the_throttle_app_in`: the server needs token `tt`, the address is `…/#token=tt`, and the page renders with `NeedsToken` never shown. The `FakeServerHandler` accepts `tt`.
  - `ShellTests`: `The_full_shell_still_takes_a_link_token` (the same as above through `MainLayout`), and the existing nav-order test is unchanged.
  - `SignIn`'s Home: with `Home="/"` and no return, a successful sign-in goes to `/`.

- [ ] **Step 2: Run them.** Expected: build fails (`AddressToken` not defined).

- [ ] **Step 3: Implement**, then run the whole Web suite. Expected: all pass, including the existing `ShellTests` and `SignInTests`.

- [ ] **Step 4: Commit** `web: a token in the link signs in; a shell shared by the full app and the throttle app`.

---

### Task 3: The throttle app, installable, published and served

**Files:**
- Create in `src/DCCRailway.Throttle.Wasm/`:
  - `DCCRailway.Throttle.Wasm.csproj`, `Program.cs`, `App.razor`, `_Imports.razor`;
  - `Pages/Drive.razor`, `Pages/ThrottleSignIn.razor`;
  - `wwwroot/index.html`, `wwwroot/manifest.webmanifest`, `wwwroot/favicon.svg`, `wwwroot/icon-180.png`, `wwwroot/icon-192.png`, `wwwroot/icon-512.png`.
- Modify:
  - `DCCRailway.sln`;
  - `scripts/_common.sh`, `server.sh`, `demo.sh`, `package.sh`;
  - `test/DCCRailway.Web.E2E/E2ERun.cs`, `ServerProcess.cs`.
- Test: `test/DCCRailway.Web.E2E/ThrottleAppTests.cs` (first two cases; the rest in Task 6).

**Interfaces:**
- Consumes: `ThrottleLayout`, `SignIn.Home`, `ThrottlePanel` (2B) and `AddressToken` (Task 2).
- Produces:
  - `E2ERun.Built.ThrottleRoot`, the published throttle app's `wwwroot`.
  - `ServerProcess.StartAsync(..., bool throttle = false, string? throttleToken = null)`. With `throttle`, it adds `--throttle-urls http://127.0.0.1:<free port>` and `--throttle-web-root <ThrottleRoot>`, and exposes `ThrottleUrl`.
  - The script variable `THROTTLE_OUT="$ROOT/publish/throttle"`. `publish_web` publishes both apps, emptying each folder first with the same guard as today.

- [ ] **Step 1: Write the failing e2e tests** in `ThrottleAppTests` (viewport 390 × 844):
  - `The_throttle_app_opens_on_the_throttle_port_and_drives`:
    - open `ThrottleUrl`, pick `gp9`, release the lever at 30;
    - `GET /api/state` on the main port shows gp9 at 30;
    - there is no `.dcc-topbar nav`, and `.dcc-stop-all` is visible.
  - `The_throttle_app_installs_to_the_home_screen`:
    - `GET <ThrottleUrl>manifest.webmanifest` answers JSON with `display: "standalone"`, `start_url: "./"`, and icons of sizes `192x192` and `512x512` that each answer 200 as `image/png`;
    - the page has `link[rel=manifest]`, `link[rel=apple-touch-icon]` (180 px, answers 200), `meta[name=apple-mobile-web-app-capable][content=yes]` and `meta[name=mobile-web-app-capable][content=yes]`;
    - the viewport meta has `viewport-fit=cover`.

- [ ] **Step 2: Run** `scripts/test.sh --e2e`. Expected: the new tests fail (`ThrottleUrl` not defined: build error).

- [ ] **Step 3: Implement.**
  - The csproj mirrors `DCCRailway.Web.Wasm.csproj`: the same properties, the app-version target, and a reference to `DCCRailway.Web`.
  - `App.razor` is a `Router` on **its own assembly** (so only its pages route), with `ThrottleLayout` as the default and not-found layout.
  - `Drive.razor` is `@page "/"` holding `<ThrottlePanel Slot="phone"/>`. `ThrottleSignIn.razor` is `@page "/sign-in"` holding `<SignIn Home="/"/>`.
  - `Program.cs` is `DCCRailway.Web.Wasm`'s wiring, with `clientName: "throttle app"`.
  - `index.html` is the full app's, plus:
    - the title "DCCRailway throttle";
    - `viewport` gains `viewport-fit=cover`;
    - `<link rel="manifest" href="manifest.webmanifest">`;
    - `<link rel="apple-touch-icon" href="icon-180.png">`;
    - `apple-mobile-web-app-capable` yes, `mobile-web-app-capable` yes, `apple-mobile-web-app-status-bar-style` `black-translucent`, `apple-mobile-web-app-title` "Throttle";
    - `theme-color` set to the fascia ground colour.
  - `manifest.webmanifest`:
    - `name` "DCCRailway throttle", `short_name` "Throttle";
    - `start_url` "./", `scope` "./", `display` "standalone", `orientation` "portrait";
    - `background_color` and `theme_color` the fascia ground;
    - icons 192 and 512 PNG (`purpose: "any"`) and the SVG.
  - Icons: one `favicon.svg` (the full app's), rasterised once with macOS `qlmanage -t -s <size>` and committed. Being made once, they are not rebuilt by any script.
  - Scripts:
    - `server.sh` and `demo.sh` pass `--throttle-web-root "$THROTTLE_OUT/wwwroot"`;
    - `package.sh` copies it to `dcc-server/throttle-wwwroot`;
    - `demo.sh` prints the throttle address.
  - `WebFiles.AssetExtensions` already covers `.webmanifest`.

- [ ] **Step 4: Run** `scripts/test.sh` and `scripts/test.sh --e2e`. Expected: all pass.

- [ ] **Step 5: Commit** `throttle app: a small installable app on the throttle port`.

---

### Task 4: Connected throttles, and Connect a phone

**Files:**
- Create: `src/DCCRailway.Web/Components/ConnectedThrottles.razor`, `src/DCCRailway.Web/Components/ConnectPhone.razor`, `src/DCCRailway.Web/State/PhoneLinks.cs`
- Modify:
  - `src/DCCRailway.Web/Pages/Connections.razor`: the two sections go between the cards and the log.
  - `src/DCCRailway.Web/DCCRailway.Web.csproj`: `QRCoder` 1.9.0.
  - `fascia.css`.
- Test: `test/DCCRailway.Web.Test/ConnectPhoneTests.cs`, `test/DCCRailway.Web.Test/ConnectedThrottlesTests.cs`, `test/DCCRailway.Web.Test/PhoneLinksTests.cs`

**Interfaces:**
- Consumes: `IRailwayServer.ServerAddressesAsync`, `EndThrottleAsync`, `RailwaySnapshot.Throttles` and `StateKind.Throttle` (2A), and `ITokenStore`.
- Produces:
  - `PhoneLinks.Link(string baseUrl, string? token) → string`: `baseUrl` itself, or `baseUrl + "#token=" + Uri.EscapeDataString(token)`.
  - `PhoneLinks.Svg(string link) → string`: a QR code, ECC level M, from `new SvgQRCode(QRCodeGenerator.GenerateQrCode(link, ECCLevel.M)).GetGraphic(8, "#000000", "#ffffff", true, SvgQRCode.SizingMode.ViewBoxAttribute)`.

- [ ] **Step 1: Write the failing tests.**
  - `PhoneLinksTests`:
    - `A_link_carries_the_token_after_the_hash_escaped`: `("http://h:8081/", "a b")` gives `http://h:8081/#token=a%20b`; a null token gives the bare address.
    - `The_code_is_an_svg_that_holds_the_link`: the result starts with `<svg` and uses a `viewBox`. A decode is not attempted; the e2e test scans none either.
  - `ConnectedThrottlesTests` (bUnit, `FakeControl` with `EchoThrottleCommands`):
    - `Each_open_throttle_is_listed_with_its_locos`: two sessions, "Web throttle 1" holding l1 and "Kitchen phone" holding none. Rows read "Web throttle 1 — drives l1 GP9" and "Kitchen phone — no loco".
    - `None_open_says_so`: "No throttles are connected."
    - `End_asks_first_then_ends_that_session_only`:
      - End shows a `ConfirmBar` with "End Web throttle 1?" and the detail "Its locos stop unless another throttle drives them." Confirm calls `EndThrottleAsync(session)`.
      - When the other session also holds l1, l1's speed is unchanged and only "Kitchen phone" is left. (Review Focus 4.)
    - `A_failed_end_says_why` (notification).
  - `ConnectPhoneTests`:
    - `The_codes_show_only_while_the_panel_is_open`: there is no `svg` until "Connect a phone" is pressed, and "Close" removes them again.
    - `The_throttle_code_carries_the_throttle_token_and_the_app_code_the_signed_in_token`:
      - the `FakeControl.Addresses` throttle token is `tt`, and the token store holds `t`;
      - each code's caption shows its address without the token;
      - the markup contains `PhoneLinks.Svg(PhoneLinks.Link("http://192.168.1.20:8081/", "tt"))` and `PhoneLinks.Svg(PhoneLinks.Link("http://192.168.1.20:8080/", "t"))` (the code is deterministic for its text);
      - neither `tt` nor `#token` appears anywhere in the page as text.
    - `It_says_the_code_is_the_token`: the panel contains "Anyone who scans a code can use the railway as you can: the code is the token."
    - `Several_addresses_offer_a_choice`: with two app addresses there is a `select` named "Address", and changing it changes both captions' host.
    - `No_reachable_address_says_how_to_fix_it`: with empty lists, the panel shows "This server listens only on this computer, so a phone cannot reach it. Start it on all addresses (for example --urls http://0.0.0.0:8080)." and no `svg`. (Review Focus 1.)
    - `No_throttle_port_says_so_and_still_offers_the_app`: the throttle list is empty and the app list is not. The panel shows "The throttle port is off." plus one code. (Review Focus 2.)

- [ ] **Step 2: Run them.** Expected: build fails.

- [ ] **Step 3: Implement.**
  - `ConnectedThrottles` watches `StateKind.Throttle`.
  - `ConnectPhone` fetches the addresses when opened (not before). It renders each code with `(MarkupString)PhoneLinks.Svg(link)` inside a `figure` with a `figcaption`: "Throttle — for drivers" or "Full app", then the address.
  - Each code has `role="img"` and an `aria-label` naming what it opens. The hosts come from the chosen address. A wrong match between an app address and a throttle address is avoided by choosing a **host**, and the port comes from each list.

- [ ] **Step 4: Run** the Web suite. Expected: all pass.

- [ ] **Step 5: Commit** `web: connected throttles with End, and Connect a phone by QR code`.

---

### Task 5: The throttle-look editor in Settings

**Files:**
- Create: `src/DCCRailway.Web/Pages/LookItem.razor`, `src/DCCRailway.Web/Editing/LookFields.razor`
- Modify: `src/DCCRailway.Web/Pages/Settings.razor` (a "Throttle looks" section after the form), `fascia.css`
- Test: `test/DCCRailway.Web.Test/LookItemTests.cs`, a `SettingsPageTests` case

**Interfaces:**
- Consumes: `ItemPage`, `ItemForm<T>`, `EditFrame`, `ConfigKind.Throttles`, `ThrottleLooks` and `ThrottleConfig`.
- Produces: routes `/settings/looks/{Id}` and `/add/looks`. Their list path is `/settings`.

- [ ] **Step 1: Write the failing tests.**
  - `SettingsPageTests`: `Settings_lists_the_looks_and_links_to_them`:
    - the built-in Simple and Diesel cab are listed as "Built in" with no Edit;
    - each configured look has its name, cab and an Edit link to `settings/looks/<id>`;
    - "Add a look" links to `add/looks`.
  - `LookItemTests`:
    - `A_new_look_is_saved_as_an_add`: id `club`, name "Club diesel", cab diesel, notches 6, brake rate 30, controls all but bell. Save sends one `Add` of `throttles` with exactly those fields.
    - `Diesel_only_fields_show_only_for_a_diesel`: with cab simple there are no Notches, Brake rate, Brake, Horn or Bell; switching to diesel shows them. Saving a simple look drops any diesel-only values.
    - `Stop_is_always_on`: the Stop checkbox is checked and disabled, and its label says "always shown".
    - `The_checker_s_refusal_is_shown` (an id of `simple` is refused by the server's checker; the fake returns its message).
    - `Remove_says_what_it_does`: the remove confirmation reads "Phones using this look go back to Simple." (Review Focus 5.)

- [ ] **Step 2: Run them.** Expected: build fails.

- [ ] **Step 3: Implement** after `ConnectionItem` and `ConnectionFields`.
  - Controls are a group of checkboxes with a legend "Controls". Leaving them all as the cab's defaults saves `controls` as null.

- [ ] **Step 4: Run** the Web suite. Expected: all pass.

- [ ] **Step 5: Commit** `web: edit the throttle looks in Settings`.

---

### Task 6: Phase 2's "Ends with", end to end, and the README

**Files:**
- Modify: `test/DCCRailway.Web.E2E/ThrottleAppTests.cs`, `README.md`

- [ ] **Step 1: Write the e2e tests.** They use two phone-sized contexts on `ThrottleUrl` of one server started with `throttle: true, throttleToken: "tt"`, and main token `t`.
  - `A_scanned_link_opens_the_throttle_app_signed_in`: open `ThrottleUrl + "#token=tt"`. The throttle shows with no sign-in. The address bar has no `#token`, and a reload still needs none.
  - `Two_phones_drive_two_locos`: phone A takes `gp9` at 40 and phone B takes `switcher` at 20, both through the throttle port. The main port's state shows both.
  - `A_phone_that_sleeps_lets_its_loco_stop`:
    - A drives gp9 at 30, then `context.SetOfflineAsync(true)`. Within 6 s the main port's state shows gp9 at 0.
    - Then `SetOfflineAsync(false)`. Within 6 s A shows the notice starting "The server stopped gp9", and gp9 is still at 0.
  - `One_loco_on_two_phones_moves_together` (through the throttle port).
  - `The_throttle_port_refuses_a_config_edit`: `POST <ThrottleUrl>api/config/edits` with bearer `tt` and a valid edit answers 403 "not available on the throttle port", and the config is unchanged.
  - `Connect_a_phone_on_a_local_only_server_says_how_to_reach_it`:
    - on the main port signed in with `t`, open Connections, then "Connect a phone";
    - the e2e server listens on 127.0.0.1 only, so the panel shows the "listens only on this computer" message and no code;
    - the codes themselves are covered by Task 4's tests.

- [ ] **Step 2: Run** `scripts/test.sh --e2e`, and fix what fails.

- [ ] **Step 3: README.**
  - Extend "Throttle sessions and the throttle port" with:
    - the throttle app;
    - `--throttle-web-root`;
    - adding it to the home screen on iOS (Share, then Add to Home Screen) and Android (menu, then Install app or Add to Home screen).
  - Extend the web app section with:
    - "Connect a phone": what each code opens, that the code is the token, and the localhost case;
    - "Connected throttles";
    - the look editor.
  - In the end-to-end paragraph, add Phase 2's end.

- [ ] **Step 4: Run every suite.** `scripts/test.sh` and `scripts/test.sh --e2e` both pass.

- [ ] **Step 5: Commit** `web: Phase 2 ends: phones on the throttle port, end to end; README`.
