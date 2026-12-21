# 8B: Decoder definitions and saved copies Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Read the user's own JMRI decoder definition files into plain-language settings, turn a setting into CV values and
back, and keep saved copies of a loco's decoder values. All of it reaches the app through the API and the typed client, ready
for the Decoder screen (8C).

**Architecture:**
- **Api project** (loads in the browser):
  - the records: decoder, setting, choice, saved copy;
  - `DecoderValues`, which reads a setting's value from CVs and gives the CV values that write one. Masks, choices, short and
    long addresses, and values split over two CVs.
- **Service project:**
  - `DecoderFileReader` reads one decoder file. It follows `xi:include` inside the folder only, and keeps the variables the
    chosen model has.
  - `DecoderLibrary` lists every decoder in the folder (cached) and identifies one from CV 8 and CV 7.
  - `CvSnapshots` keeps saved copies as files in the layout's `cv-snapshots/` folder.
- **Server:**
  - `--decoders <folder>`, else the usual JMRI install places;
  - endpoints on the main port only;
  - client methods.

**Tech Stack:** .NET 11, `System.Xml.Linq`, NUnit.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`. It covers:
- Goal 6: "using decoder definition files the user brings".
- The non-goal: "Shipping JMRI's decoder definition files. They are GPL v2; the user points the app at their own copy".
- The config table:
  - `decoders/` ("folder, not checked into the layout"), the path to the user's own files;
  - `cv-snapshots/` ("one file per loco per save").
- The back-end table: "Decoder definition reader for JMRI's XML format".
- Phase 8.
- The roadmap's design question "Should a CV snapshot be kept per roster loco?" is answered here: yes. Each saved copy belongs
  to one loco.

## Global Constraints

- **No JMRI file goes into the repo.** Test fixtures under `test/fixtures/jmri/` are written for this plan in JMRI's format,
  with our own wording. A test that reads a real JMRI install runs only when one is found, and is ignored otherwise.
- **Nothing is fetched from the network.**
  - An include `http://jmri.org/xml/decoders/<path>` is read from `<folder>/<path>`.
  - A relative include is read from beside the including file.
  - An include that resolves outside the folder is not read. Its variables are left out and counted.
- **What is read:**

  | Element | Kind | Values |
  |---|---|---|
  | `decVal` | `number` | `min`/`max` attributes; default 0 to the mask's largest |
  | `hexVal` | `hex` | as `number` |
  | `enumVal` | `choice` | each `enumChoice`'s `value`, else its position from 0; `enumChoiceGroup` flattened in order |
  | `shortAddressVal` | `short-address` | 1 to 127 |
  | `longAddressVal` | `long-address` | CV n and n+1; value (CVn − 192) × 256 + CVn+1; 1 to 10239 |
  | `splitVal` | `split` | low CV `CV`, high CV `highCV`, `upperMask` (default `VVVVVVVV`); value = high bits above low bits |

- **Left out (counted in `LeftOut`, never an error):**
  - any other value element;
  - a `CV` that is not a plain number (`16.4.(258,257)`, `6332.61`);
  - a mask that is not 8 `X`/`V` characters with its `V`s together;
  - a `splitVal` with `factor` or `offset` not 1 and 0;
  - a variable with no CV.
- **Strings:**
  - a label is the `<label>` without `xml:lang`, else the `item`;
  - a comment is the `<comment>` without `xml:lang`, else the `comment` attribute.
- **Model filter:** a variable or include with `include="A,B"` is kept only for models A and B. One with `exclude="A,B"` is
  dropped for them.
- **Decoder id:** `"<file name without .xml>:<model>"`, such as `"NCE_D102EU:N103"`.
- **Saved copies:**
  - **Where:** `cv-snapshots/<safe-loco-id>-<yyyyMMdd-HHmmss>[-<n>].json` in the layout folder.
  - **What a file holds:** `{ name, loco, address, savedAt, decoder, note, cvs: [{cv, value}] }`.
  - **Limits:**
    - 1 to 1024 CVs, each 1 to 1024 and listed once;
    - a note of at most 200 characters;
    - otherwise 400.
- **Unknown names:** an unknown loco is 404, and so is an unknown copy, including any name with `/`, `\`, `..` or a character
  outside `[A-Za-z0-9._-]`.

## Review Focus

- **A real JMRI folder of ~900 files:** every file reads without an exception, with no network access, in reasonable time.
  Test: Task 2, `Every_decoder_in_a_real_jmri_install_reads`, ignored when no install is found.
- **A variable for one model only:** it is not offered for the family's other models. Test: Task 2,
  `A_variable_for_one_model_is_not_offered_for_another`.
- **Changing one bit of CV 29:** the other bits keep their values. Test: Task 1,
  `Writing_a_masked_setting_keeps_the_other_bits`.
- **A loco renamed after a save:** its saved copies still show. Test: Task 3,
  `A_copy_saved_before_a_rename_is_listed_under_the_new_id`.
- **A copy name that tries to leave the folder (`..%2Frailway`):** 404, with nothing read. Test: Task 4,
  `A_copy_name_with_a_path_is_404`.

---

### Task 1: The decoder records and `DecoderValues`

**Files:**
- Create:
  - `src/DCCRailway.Api/Service/Api/DecoderBodies.cs` (namespace `DCCRailway.Service.Api`);
  - `src/DCCRailway.Api/Service/Decoders/DecoderValues.cs` (namespace `DCCRailway.Service.Decoders`).
- Test: `test/DCCRailway.Api.Test/DecoderValuesTests.cs`

**Interfaces:**
- Produces:

```csharp
public sealed record DecoderChoice(int Value, string Label);
public sealed record DecoderSetting(string Item, string Label, string Kind, IReadOnlyList<int> Cvs, string Mask, int Min, int Max,
    int? Default, IReadOnlyList<DecoderChoice> Choices, string? Comment, string? HighMask = null, bool ReadOnly = false) {
    public const string Number = "number", Hex = "hex", Choice = "choice", ShortAddress = "short-address",
                        LongAddress = "long-address", Split = "split";
}
public sealed record DecoderInfo(string Id, string Manufacturer, int? ManufacturerId, string Family, string Model, int? LowVersion, int? HighVersion);
public sealed record DecoderDefinition(DecoderInfo Decoder, IReadOnlyList<DecoderSetting> Settings, int LeftOut);
public sealed record DecodersReply(string? Folder, string? Problem, IReadOnlyList<DecoderInfo> Decoders);
public sealed record CvSnapshotRequest(IReadOnlyList<CvValue> Cvs, string? Decoder = null, string? Note = null);
public sealed record CvSnapshot(string Name, string Loco, int Address, DateTimeOffset SavedAt, string? Decoder, string? Note, IReadOnlyList<CvValue> Cvs);
public sealed record CvSnapshotSummary(string Name, DateTimeOffset SavedAt, string? Decoder, string? Note, int Count);

public static class DecoderValues {
    /// <summary>The setting's value from <paramref name="cvs"/>; null when a CV it needs is not there.</summary>
    public static int? Read(DecoderSetting setting, IReadOnlyDictionary<int, byte> cvs);
    /// <summary>The CV values that make the setting <paramref name="value"/>, each CV once, the others' bits kept from <paramref name="current"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">value outside Min..Max (or not a choice's value).</exception>
    /// <exception cref="InvalidOperationException">a partly masked CV not in <paramref name="current"/>: "read CV {n} first".</exception>
    public static IReadOnlyList<CvValue> Write(DecoderSetting setting, int value, IReadOnlyDictionary<int, byte> current);
}
```

- **Masks:** a mask's first character is bit 7. Its `V`s are this setting's bits, and the value is those bits shifted down to
  bit 0.

- [ ] **Step 1: Write the failing tests** (`DecoderValuesTests`), with settings built in the test
  - `A_whole_cv_number_reads_and_writes`: number on CV 3, mask `VVVVVVVV`, 0 to 254.
    - `Read` with {3: 25} gives 25.
    - `Write(..., 40, {})` gives `[(3, 40)]`.
  - `Writing_a_masked_setting_keeps_the_other_bits`: choice on CV 29, mask `XXVXXXXX`.
    - `Read` with {29: 0b0010_0110} gives 1.
    - `Write(..., 0, {29: 0b0010_0110})` gives `[(29, 0b0000_0110)]`.
    - `Write(..., 1, {29: 6})` gives `[(29, 38)]`.
  - `A_masked_write_without_the_cv_says_read_it_first`: the same setting with `current` empty throws
    `InvalidOperationException("read CV 29 first")`.
  - `A_value_out_of_range_is_refused`: 255 for 0 to 254 throws `ArgumentOutOfRangeException`. So does choice value 5 when
    the choices are 0 and 1.
  - `A_long_address_spans_two_cvs`: long-address on CVs [17, 18].
    - `Read` with {17: 196, 18: 210} gives 1234.
    - `Write(..., 1234, {})` gives `[(17, 196), (18, 210)]`.
  - `A_short_address_is_one_cv`: short-address on CV 1, 1 to 127.
    - {1: 3} gives 3.
    - Writing 128 throws `ArgumentOutOfRangeException`.
  - `A_split_value_puts_the_high_bits_above_the_low`: split on CVs [61, 62], mask `VVVVVVVV`, `HighMask` `XXXXXVVV`.
    - Read with {61: 0x34, 62: 0xFA} gives `0x234` (2 × 256 + 0x34).
    - `Write(..., 0x523, {62: 0xF8})` gives `[(61, 0x23), (62, 0xFD)]`.
  - `A_setting_missing_a_cv_reads_null`: a number on CV 3 read with {} gives null.

- [ ] **Step 2: Run and watch them fail**

Run: `dotnet test test/DCCRailway.Api.Test --filter FullyQualifiedName~DecoderValuesTests < /dev/null`
Expected: build FAIL, `DecoderValues` not defined.

- [ ] **Step 3: Implement the records and `DecoderValues`**

- [ ] **Step 4: Run and watch them pass**

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Api test/DCCRailway.Api.Test/DecoderValuesTests.cs
git commit -m "decoders: setting values to and from CVs, masks, choices, addresses and split values"
```

### Task 2: Reading the decoder folder

**Files:**
- Create:
  - `src/DCCRailway.Service/Decoders/DecoderFileReader.cs`;
  - `src/DCCRailway.Service/Decoders/DecoderLibrary.cs`.
- Create fixtures under `test/fixtures/jmri/xml/`, written for this plan in JMRI's format:
  - `decoderIndex.xml`: manufacturers `Test Works` (`mfgID="77"`) and `NMRA` (999);
  - `decoders/nmra/address.xml`: short address CV 1, long address CV 17, address format on CV 29 `XXVXXXXX`;
  - `decoders/nmra/momentum.xml`: CV 3 and CV 4, `decVal max="254"`;
  - `decoders/Test_Works_Sounder.xml`:
    - family `Sounder` of mfg `Test Works`, `lowVersionID="10" highVersionID="12"`, models `S1` and `S2`;
    - it includes both nmra files by their `http://jmri.org/xml/decoders/...` URL;
    - variables:
      - CV 2 `decVal`;
      - CV 9 `hexVal`;
      - CV 49 `enumVal` (choices with and without `value`);
      - CV 61/62 `splitVal`;
      - CV 50, only `include="S2"`;
      - CV 51, `exclude="S2"`;
      - `CV="16.4.(258,257)"` with `splitEnumVal`;
      - a `compositeVal`;
      - an include of `../../outside.xml`;
  - `decoders/Test_Works_Lights.xml`: family `Lights`, model `L1`, no version range.
- Copy `test/fixtures/jmri` to the test output (as `fixtures/*` already is: check the test csproj).
- Test: `test/DCCRailway.Service.Test/Decoders/DecoderLibraryTests.cs`

**Interfaces:**
- Consumes: Task 1's records.
- Produces:

```csharp
public static class DecoderFileReader {
    /// <summary>The decoder families and models a file holds (it reads no variables).</summary>
    public static IReadOnlyList<DecoderInfo> Models(string file, string folder, IReadOnlyDictionary<string, int> manufacturerIds);
    /// <summary>Every setting <paramref name="model"/> has, in file order (includes in place).</summary>
    public static DecoderDefinition Read(string file, string folder, string model, IReadOnlyDictionary<string, int> manufacturerIds);
}
public sealed class DecoderLibrary(string? folder) {
    public static readonly IReadOnlyList<string> UsualPlaces; // see below
    /// <summary>The folder given, else the first of <see cref="UsualPlaces"/> that exists; null when none.</summary>
    public static string? Find(string? given);
    public string? Folder { get; }
    /// <summary>Every decoder, sorted by manufacturer, family, model; a file that cannot be read is skipped (logged). Cached until the folder's files change.</summary>
    public DecodersReply List();
    /// <summary>Those whose manufacturer id is <paramref name="manufacturerId"/> and whose version range holds <paramref name="version"/> (or has none).</summary>
    public IReadOnlyList<DecoderInfo> Identify(int manufacturerId, int? version);
    /// <exception cref="UnknownEntityException">no such decoder id.</exception>
    public DecoderDefinition Definition(string id);
}
```

- **`UsualPlaces`**, in order:
  - `/Applications/JMRI/xml/decoders`
  - `~/JMRI/xml/decoders`
  - `/opt/JMRI/xml/decoders`
  - `/usr/local/JMRI/xml/decoders`
  - `C:\Program Files\JMRI\xml\decoders`

  `~` is the home folder.
- **Manufacturer ids** come from `<folder>/../decoderIndex.xml` (`<manufacturer mfg="..." mfgID="n"/>`), when it is there.
  Without it, `ManufacturerId` is null, and `Identify` finds nothing.
- **No folder found:** `List()` gives `Problem`, `"no decoder folder: start the server with --decoders <your JMRI xml/decoders folder>"`.
  An empty list also has a problem: `"no decoder files in {folder}"`.
- **Reading XML safely:** use `XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }`. Includes are
  followed by our own code, at most 8 deep; a deeper one is left out and counted.

- [ ] **Step 1: Write the failing tests**
  - `The_folder_lists_every_model`:
    - `List()` gives 3 decoders: ids `Test_Works_Lights:L1`, `Test_Works_Sounder:S1` and `Test_Works_Sounder:S2`;
    - the manufacturer is `Test Works` with id 77;
    - S1's versions are 10 to 12.
  - `Includes_are_read_from_the_folder_in_place`:
    - S1's settings start with the address include's three, in their order. The labels are the fixture's English ones, and
      the CVs are [1], [17, 18] and [29].
    - Momentum CV 3 has `Max` 254.
  - `A_variable_for_one_model_is_not_offered_for_another`: S1 has CV 51 and not CV 50; S2 has CV 50 and not CV 51.
  - `What_cannot_be_shown_is_counted_not_failed`: S1's `LeftOut` is 3 (the indexed CV, the composite, and the outside include's
    variables counted as 1 when the file is not read).
  - `Choices_take_their_value_or_their_place`: CV 49's choices are as the fixture gives them.
  - `An_include_outside_the_folder_is_not_read`: also give the fixture `test/fixtures/jmri/outside.xml` a variable on CV 99.
    No setting of S1 is on CV 99.
  - `Identify_finds_by_manufacturer_and_version`:
    - `Identify(77, 11)` gives S1, S2 and L1 (L1 has no range);
    - `Identify(77, 13)` gives L1;
    - `Identify(5, null)` gives none.
  - `An_unknown_id_is_said`: `Definition("Nope:X")` throws `UnknownEntityException`.
  - `No_folder_says_how_to_give_one`: `new DecoderLibrary(null)` on a machine with no usual place (test via
    `DecoderLibrary.Find` given a folder that does not exist: null) gives `Problem` starting `"no decoder folder"`.
  - `Every_decoder_in_a_real_jmri_install_reads`:
    - `Assume.That(DecoderLibrary.Find(null), Is.Not.Null)` (inconclusive when not found);
    - every listed decoder's `Definition` reads without an exception;
    - more than 500 decoders are listed;
    - the whole run takes under 60 s.

- [ ] **Step 2: Run and watch them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~DecoderLibraryTests < /dev/null`
Expected: build FAIL.

- [ ] **Step 3: Implement the reader and the library**

- [ ] **Step 4: Run and watch them pass** (on this Mac the real-install test runs: JMRI is in `/Applications/JMRI`)

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Service/Decoders test/fixtures/jmri test/DCCRailway.Service.Test
git commit -m "decoders: read the user's JMRI decoder folder into plain-language settings"
```

### Task 3: Saved copies

**Files:**
- Create: `src/DCCRailway.Service/Decoders/CvSnapshots.cs`
- Test: `test/DCCRailway.Service.Test/Decoders/CvSnapshotsTests.cs`

**Interfaces:**
- Consumes: Task 1's records; `RailwayConfig.Locos` (`LocoConfig` id and address).
- Produces:

```csharp
public sealed class CvSnapshots(string layoutFolder, TimeProvider time) {
    public const string Folder = "cv-snapshots";
    public const int MaxNote = 200;
    /// <exception cref="UnknownEntityException">no such loco.</exception>
    /// <exception cref="FormatException">limits (Global Constraints).</exception>
    public CvSnapshot Save(RailwayConfig config, string loco, CvSnapshotRequest request);
    /// <summary>Newest first: the loco's own, and those of a loco no longer in the roster that had the same address (a rename).</summary>
    public IReadOnlyList<CvSnapshotSummary> List(RailwayConfig config, string loco);
    /// <exception cref="UnknownEntityException">no such loco or copy (or a name that is not a plain file name).</exception>
    public CvSnapshot Get(RailwayConfig config, string loco, string name);
    public void Delete(RailwayConfig config, string loco, string name);
}
```

- **Writing:** write to a temporary file in the folder, then move it into place. A file that cannot be read as a copy is
  skipped when listing.

- [ ] **Step 1: Write the failing tests** (a temp layout folder; a config with locos `gp9` at 3 and `rs3` at 4)
  - `A_save_is_listed_and_read_back`:
    - save 2 CVs with decoder `Test_Works_Sounder:S1` and note `"before the sound swap"`;
    - `List` gives one, with `Count` 2;
    - `Get` gives the CVs, `loco` `gp9`, `address` 3;
    - the name starts `gp9-` and the file is in `cv-snapshots/`.
  - `Two_saves_in_one_second_get_different_names`: with the fake clock stopped, the second name ends `-2`.
  - `List_is_newest_first_and_only_that_locos`: saves for `gp9` at t and t+1 min, one for `rs3`. `List(gp9)` gives 2, newest
    first.
  - `A_copy_saved_before_a_rename_is_listed_under_the_new_id`: save for `gp9`, then rename `gp9` to `geep` in the config, at
    the same address. `List(geep)` gives it.
  - `Limits_are_refused` (`[TestCase]`): no CVs; CV 0; CV 3 twice; a 201-character note. Each throws `FormatException`.
  - `An_unknown_loco_is_said`: `UnknownEntityException`.
  - `A_name_that_is_not_a_plain_file_name_is_unknown` (`[TestCase("../railway")]`, `[TestCase("gp9-x/../../y")]`,
    `[TestCase("a\\b")]`): `Get` throws `UnknownEntityException`.
  - `Delete_removes_it`.
  - `A_broken_file_is_skipped_when_listing`.

- [ ] **Step 2: Run and watch them fail**
- [ ] **Step 3: Implement `CvSnapshots`**
- [ ] **Step 4: Run and watch them pass**
- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Service/Decoders/CvSnapshots.cs test/DCCRailway.Service.Test/Decoders/CvSnapshotsTests.cs
git commit -m "decoders: saved copies of a loco's decoder values in cv-snapshots/"
```

### Task 4: The server option, the API, the typed client and the docs

**Files:**
- Modify:
  - `src/DCCRailway.Server/ServerOptions.cs` (`--decoders <folder>`, `DecodersFolder`, in `Usage` and `ToString`);
  - `ServerHost.cs` (register a `DecoderLibrary` singleton from `DecoderLibrary.Find(options.DecodersFolder)`; map the
    endpoints).
- Create: `src/DCCRailway.Server/Endpoints/DecoderEndpoints.cs`.
- Modify:
  - `src/DCCRailway.Client/IRailwayServer.cs` and `RailwayApiClient.cs`;
  - `test/DCCRailway.Web.Test/Fakes/FakeControl.cs` (stubs throwing `NotSupportedException`);
  - `test/DCCRailway.Server.Test/RequestBodyTests.cs` (the new body);
  - `README.md` (endpoint rows; a "Decoder definitions and saved copies" section; `--decoders` in the server usage);
  - `docs/superpowers/STATUS.md`.
- Test:
  - `test/DCCRailway.Server.Test/DecoderEndpointTests.cs`;
  - `ServerOptionsTests` (where the other option tests are);
  - a `ServerClientTests` case.

**Endpoints** (main port only; `CommandEndpoints.StatusOf` maps the exceptions as elsewhere):

| Endpoint | Takes | Returns |
|---|---|---|
| `GET /api/decoders` | `?manufacturer=&version=` (both or neither; with them, `Identify`) | `DecodersReply` |
| `GET /api/decoders/definition` | `?id=` | `DecoderDefinition`; unknown id 404; no folder 404 with the problem text |
| `GET /api/locos/{id}/cv-snapshots` | | `CvSnapshotSummary[]` |
| `POST /api/locos/{id}/cv-snapshots` | `CvSnapshotRequest` | the saved `CvSnapshot`, 201 |
| `GET /api/locos/{id}/cv-snapshots/{name}` | | `CvSnapshot` |
| `DELETE /api/locos/{id}/cv-snapshots/{name}` | | 204 |

**Client methods:**
- `DecodersAsync(int? manufacturer, int? version, ct)`
- `DecoderDefinitionAsync(string id, ct)`
- `CvSnapshotsAsync(string loco, ct)`
- `CvSnapshotAsync(string loco, string name, ct)`
- `SaveCvSnapshotAsync(string loco, CvSnapshotRequest request, ct)`
- `DeleteCvSnapshotAsync(string loco, string name, ct)`

- **Test servers:** `ServerFixture` starts with `DecodersFolder` = the fixtures' `jmri/xml/decoders` (add the option to
  `StartAsync`'s `ServerOptions`). The real install is never used in server tests.

- [ ] **Step 1: Write the failing tests**
  - `ServerOptions`:
    - `--decoders /x` sets `DecodersFolder`;
    - `--decoders` with no value says it needs one.
  - `The_decoders_are_listed`: 3 decoders.
  - `A_decoder_is_identified_by_cv8_and_cv7`: `?manufacturer=77&version=13` gives L1.
  - `A_definition_answers_its_settings`: `?id=Test_Works_Sounder:S1`, whose first setting has CV 1.
  - `An_unknown_definition_is_404`.
  - `A_copy_is_saved_listed_read_and_deleted`: on the demo's `gp9`, 201 then 200 then 200 then 204, then the list is empty.
  - `A_copy_name_with_a_path_is_404`: `GET /api/locos/gp9/cv-snapshots/..%2Frailway` gives 404.
  - `A_bad_copy_is_400`: CV 0.
  - `The_throttle_port_refuses_decoders`: the list, a definition and a save are each 403.
  - `The_client_reads_definitions_and_keeps_copies` (in `ServerClientTests`).
- [ ] **Step 2: Run and watch them fail**
- [ ] **Step 3: Implement the option, the endpoints, the client, the stubs, the OpenAPI expectation and the docs**
- [ ] **Step 4: Run the full suites**

Run: `./scripts/test.sh < /dev/null`, then `./scripts/test.sh --e2e < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src test README.md docs/superpowers/STATUS.md
git commit -m "decoders: the --decoders option, definition and saved-copy endpoints, the typed client, docs"
```
