using DCCRailway.Controller.Connections.Plugins;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Service.Config;

/// <summary>
/// Owns the running config snapshot, its folder and the <see cref="RailwayService"/> running it. Every edit, restart, save
/// and turnout reset runs one at a time, in the order called. An edit is checked (<see cref="ConfigValidator.Check"/>),
/// applied to the running service, then saved all-or-nothing (<see cref="FolderWriter"/>); if the save fails before its
/// commit point the service is reconciled back to the previous snapshot. An edit never overwrites a file changed by hand
/// since it was loaded or saved: it is refused.
/// </summary>
public sealed class ConfigStore : IAsyncDisposable {
    public const string SingleFileRefusal = "this config is a single file; run `dcc config split <file> <folder>` to edit it live";
    public const string DiskDivergedRefusal = "the files on disk fail the check; fix them and restart, or `config save` to write the running config";
    /// <summary>What an error says of a file changed by hand (it follows the file's name).</summary>
    public const string ChangedOnDiskText = "changed on disk since it was loaded; `restart` to load it, or `config save` to overwrite it with the running config";
    public const string RestartRequiredRefusal = "the running layout may not match the config after a failed apply; run `restart` to recover";

    private volatile string _path; // the folder (or single file) loaded; a switch moves it, only on success
    private readonly ConnectionPluginRegistry _plugins;
    private readonly ILogger _logger;
    private readonly TimeProvider? _time;
    private readonly IFileSystemSteps? _steps;
    private readonly SemaphoreSlim _gate = new(1, 1); // one edit, restart, save or reset at a time
    private RailwayConfig _current;
    private Dictionary<string, (string? Old, string? New)> _pending = []; // the files of a save left incomplete: text before and after (null: no file)
    private Dictionary<string, string> _files; // the text of each config file (folder-relative name) as last loaded or saved; a missing file has no entry
    private RailwayService _service;
    private volatile bool _diskDiverged;
    private volatile bool _restartRequired;
    private volatile string? _restartFailure;
    private volatile bool _restarting;
    private int _disposed;
    private long _version;

    private ConfigStore(string path, ConnectionPluginRegistry plugins, ILogger logger, TimeProvider? time, IFileSystemSteps? steps,
                        RailwayConfig config, Dictionary<string, string> files, RailwayService service) {
        _path = Path.GetFullPath(path);
        _plugins = plugins;
        _logger = logger;
        _time = time;
        _steps = steps;
        _current = config;
        _files = files;
        _service = service;
        ReadOnly = !config.IsFolder;
        Throttles = new Throttles.ThrottleSessions(() => Service, time ?? TimeProvider.System, logger);
    }

    /// <summary>The throttle sessions. They outlive edits and restarts; a switch ends them all.</summary>
    public Throttles.ThrottleSessions Throttles { get; }

    /// <summary>The full path of the folder (or single file) loaded. A successful <see cref="SwitchAsync"/> changes it.</summary>
    public string Folder => _path;

    /// <summary>The service running the current snapshot. Replaced by <see cref="RestartAsync"/>.</summary>
    public RailwayService Service => Volatile.Read(ref _service);

    /// <summary>
    /// The current snapshot: what is running and (unless <see cref="DiskDiverged"/>) on disk. It holds the text of every
    /// running rule book (<see cref="RailwayConfig.RuleBookTexts"/>), so a book edited by hand takes effect at a restart only.
    /// </summary>
    public RailwayConfig Config => Volatile.Read(ref _current);

    /// <summary>
    /// Raised by a restart, once the new service has started and the old one is disposed. Raised while the store is busy:
    /// a handler must not wait for another store operation.
    /// </summary>
    public event EventHandler<RailwayService>? ServiceReplaced;

    /// <summary>
    /// Raised by a restart that failed once the old service was stopped: no service runs until a restart succeeds
    /// (<see cref="RestartRequired"/> is set). The argument is the refusal's first error (<c>restart failed: ...</c>). Raised
    /// while the store is busy: a handler must only enqueue.
    /// </summary>
    public event EventHandler<string>? RestartFailed;

    /// <summary>
    /// Increases by one on every applied edit and every restart, so a client can tell its copy of the config is stale. Read
    /// without blocking. Bumped after the new <see cref="Config"/> is in place: a reader that reads this first never sees a
    /// config older than its version.
    /// </summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>True when opened from a single file: it runs and restarts, but edits and saves are refused.</summary>
    public bool ReadOnly { get; }

    /// <summary>True after a restart refused because the files on disk fail the check; edits are refused until a good restart or <see cref="SaveAllAsync"/>.</summary>
    public bool DiskDiverged => _diskDiverged;

    /// <summary>
    /// True after applying a config to the service (an edit, or its rollback) threw: the running layout may be partly
    /// changed, so it may not match <see cref="Config"/>. Edits and saves are refused until a successful <see cref="RestartAsync"/>.
    /// </summary>
    public bool RestartRequired => _restartRequired;

    /// <summary>
    /// The reason <see cref="RestartFailed"/> gave, while no service runs because of it (until a restart succeeds); null
    /// otherwise. Set before the event is raised, so a client that connects after it can still be told; cleared before a
    /// succeeded restart publishes its new <see cref="Service"/>, so whoever reads that service never reads the old failure.
    /// </summary>
    public string? RestartFailure => _restartFailure;

    /// <summary>True while <see cref="RestartAsync"/> is running (it holds the store), so a caller can answer at once instead of waiting.</summary>
    public bool Restarting => _restarting;

    /// <summary>Awaited inside <see cref="RestartAsync"/> once it holds the store. A test seam, to hold a restart open.</summary>
    internal Func<Task>? RestartHook { get; set; }

    /// <summary>Runs a config on the service. A test seam, to make an apply fail.</summary>
    internal Func<RailwayService, RailwayConfig, IReadOnlyList<RenameRecord>, IdentityMap, Task> ApplyConfig { get; set; } =
        (service, config, renames, identity) => service.ApplyConfigAsync(config, renames, identity, CancellationToken.None);

    /// <summary>Stops the old service of a restart. A test seam, to make it fail.</summary>
    internal Func<RailwayService, Task> StopService { get; set; } = service => service.StopAsync(CancellationToken.None);

    /// <summary>Starts the new service of a restart. A test seam, to make it fail.</summary>
    internal Func<RailwayService, Task> StartService { get; set; } = service => service.StartAsync(CancellationToken.None);

    /// <summary>Loads the config folder or single file at <paramref name="path"/>, checks it, and creates and starts its service.</summary>
    /// <exception cref="InvalidOperationException">the config fails the check; the message lists every error.</exception>
    public static Task<ConfigStore> OpenAsync(string path, ConnectionPluginRegistry plugins, ILogger logger, TimeProvider? time = null,
                                              CancellationToken ct = default) =>
        OpenAsync(path, plugins, logger, null, time, ct);

    /// <summary>As the public overload, saving through <paramref name="steps"/> (a test seam for failures).</summary>
    internal static async Task<ConfigStore> OpenAsync(string path, ConnectionPluginRegistry plugins, ILogger logger, IFileSystemSteps? steps,
                                                      TimeProvider? time = null, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(logger);
        var (config, files, errors, warnings) = Load(path, plugins);
        foreach (var w in warnings) logger.Warning("Config: {Warning}", w);
        if (errors.Count > 0) throw new InvalidOperationException($"the config has errors:\n{string.Join("\n", errors.Select(e => $"  {e.Text}"))}");

        var service = new RailwayService(config!, plugins, logger, time);
        try {
            await service.StartAsync(ct).ConfigureAwait(false);
        } catch {
            await service.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return new ConfigStore(path, plugins, logger, time, steps, config!, files, service);
    }

    /// <summary>
    /// Applies <paramref name="batch"/> as one checked snapshot (see <see cref="ConfigEdits.Apply"/>), runs it, and saves the
    /// changed files. Refused, with nothing changed, when the store is <see cref="ReadOnly"/>, <see cref="RestartRequired"/> or <see cref="DiskDiverged"/>,
    /// when an edit can't be applied, when the result fails the check, or when a file it would write or delete was changed,
    /// created or deleted by hand since it was loaded or saved (other files aren't compared). If the save fails before its commit point, the
    /// running config is reconciled back and the error is returned; if it fails after it, the new config stands (the next
    /// load completes the save) and the failure is a warning. If applying to the service (or rolling back) throws, the
    /// layout may be half applied: the edit is refused and <see cref="RestartRequired"/> is set.
    /// <paramref name="ct"/> only cancels waiting for the store: once begun, an edit runs to the end.
    /// </summary>
    public Task<EditResult> EditAsync(IReadOnlyList<ConfigEdit> batch, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(batch);
        return EditAsync(_ => batch, ct);
    }

    /// <summary>
    /// As the other overload, with the batch made by <paramref name="make"/> from the config as it is once the store is held:
    /// an edit of one field of an item (a loco's picture, say) then keeps every change made to it meanwhile. A
    /// <see cref="ConfigEditException"/> from <paramref name="make"/> (the item is gone, say) refuses with its message.
    /// </summary>
    public async Task<EditResult> EditAsync(Func<RailwayConfig, IReadOnlyList<ConfigEdit>> make, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(make);
        await EnterAsync(ct).ConfigureAwait(false);
        try {
            if (ReadOnly) return EditResult.Refused([SingleFileRefusal]);
            if (_restartRequired) return EditResult.Refused([RestartRequiredRefusal], failure: EditFailure.RestartRequired);
            if (_diskDiverged) return EditResult.Refused([DiskDivergedRefusal], failure: EditFailure.DiskChanged);

            var previous = _current;
            EditOutcome outcome;
            try {
                outcome = ConfigEdits.Apply(previous, make(previous));
            } catch (ConfigEditException ex) {
                return EditResult.Refused([ex.ToMessage()], failure: ex.Failure);
            }
            var check = ConfigValidator.Check(outcome.Next, _plugins);
            if (check.ErrorItems.Count > 0) return EditResult.Refused(check.ErrorItems, check.Warnings);
            var warnings = check.Warnings.ToList();
            foreach (var w in warnings) _logger.Warning("Config edit: {Warning}", w);

            var (writes, deletes) = EditFiles(previous, outcome);
            var changed = ChangedByHand([.. writes.Keys, .. deletes]);
            if (changed.Count > 0) return EditResult.Refused(changed, warnings, ChangeFailure(changed));

            var service = Service;
            try {
                await ApplyConfig(service, outcome.Next, outcome.Renames, outcome.Identity).ConfigureAwait(false);
            } catch (Exception ex) {
                // Connections may already be closed and the old engine disposed: the layout may be half applied.
                _logger.Error(ex, "Config edit: apply failed: {Reason}", ex.Message);
                _restartRequired = true;
                return EditResult.Refused([$"apply failed: {ex.Message}", RestartRequiredRefusal], warnings, EditFailure.RestartRequired);
            }

            try {
                Writer().Commit(writes, deletes);
            } catch (CommitIncompleteException ex) {
                _logger.Warning(ex, "Config edit: {Reason}", ex.Message);
                Volatile.Write(ref _current, outcome.Next); // committed: the next edit, save or load completes it
                Interlocked.Increment(ref _version);
                RecordIncomplete(writes, deletes);
                Throttles.Follow(outcome.Next, outcome.Identity);
                warnings.Add($"save: {ex.Message}");
                return EditResult.Done(warnings);
            } catch (Exception ex) {
                _logger.Error(ex, "Config edit: save failed, rolling back: {Reason}", ex.Message);
                try {
                    await ApplyConfig(service, previous, Reversed(outcome.Renames), outcome.Identity.Reversed()).ConfigureAwait(false);
                } catch (Exception rollback) {
                    _logger.Error(rollback, "Config edit: rollback failed: {Reason}", rollback.Message);
                    _restartRequired = true;
                    return EditResult.Refused([$"save failed: {ex.Message}", $"rollback failed: {rollback.Message}", RestartRequiredRefusal], warnings, EditFailure.RestartRequired);
                }
                return EditResult.Refused([$"save failed: {ex.Message}"], warnings);
            }
            Volatile.Write(ref _current, outcome.Next);
            RecordSaved(writes, deletes);
            Interlocked.Increment(ref _version);
            Throttles.Follow(outcome.Next, outcome.Identity);
            return EditResult.Done(warnings);
        } finally {
            _gate.Release();
        }
    }

    /// <summary>
    /// Reloads the config from disk (a folder, or the single file it was opened from) and checks it. On errors it is refused,
    /// the running layout is untouched, and <see cref="DiskDiverged"/> is set. Otherwise the service is stopped (each
    /// connection's <c>stopOnDisconnect</c> applies) and disposed, holds are dropped, and a new service is started (turnouts
    /// get their start-up set); then <see cref="ServiceReplaced"/> is raised and <see cref="DiskDiverged"/> and <see cref="RestartRequired"/> cleared.
    /// If stopping or starting throws, both services are disposed, the restart is refused and <see cref="RestartRequired"/> is set: run it again.
    /// <paramref name="ct"/> only cancels waiting for the store.
    /// </summary>
    public Task<EditResult> RestartAsync(CancellationToken ct) => ReplaceAsync(null, ct);

    /// <summary>
    /// Loads another layout folder in place of this one, as <see cref="RestartAsync"/> reloads this one, except: a target that
    /// fails its check is refused with nothing changed (<see cref="DiskDiverged"/> is not set); every loco is e-stopped (track
    /// power left as it is) before the old service is stopped; and <see cref="Folder"/> becomes <paramref name="folder"/> only
    /// on success, so after a failure once the old service stopped, <see cref="RestartAsync"/> brings the old layout back.
    /// Refused for a single-file config, and for the folder already loaded. <paramref name="ct"/> only cancels waiting for the store.
    /// </summary>
    public Task<EditResult> SwitchAsync(string folder, CancellationToken ct) {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return ReplaceAsync(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), ct);
    }

    /// <summary>
    /// The errors loading the folder (or single file) at <paramref name="path"/> would refuse with; none when it would load. It
    /// only reads: an unfinished save in the folder is left for its owner (the store saving to it, or the next load) to finish.
    /// </summary>
    public static IReadOnlyList<ConfigMessage> CheckFolder(string path, ConnectionPluginRegistry plugins) {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(plugins);
        return Load(path, plugins, recover: false).Errors;
    }

    /// <summary>A folder's config as far as it loads (null when it does not) and its errors, without loading it: for the layouts list.</summary>
    public static (RailwayConfig? Config, IReadOnlyList<ConfigMessage> Errors) Inspect(string path, ConnectionPluginRegistry plugins) {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(plugins);
        var result = Load(path, plugins, recover: false);
        return (result.Config, result.Errors);
    }

    /// <summary>
    /// Runs <paramref name="work"/> while holding the store, as an edit, save or restart does: never during one, so it sees the
    /// loaded folder's files whole (a copy of the loaded layout, say). The work must be quick and must not wait on anything.
    /// </summary>
    public async Task<T> ExclusiveAsync<T>(Func<T> work, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(work);
        await EnterAsync(ct).ConfigureAwait(false);
        try {
            return work();
        } finally {
            _gate.Release();
        }
    }

    private static readonly StringComparison PathComparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>A restart (<paramref name="switchTo"/> null) or a switch to the folder <paramref name="switchTo"/> (a full path).</summary>
    private async Task<EditResult> ReplaceAsync(string? switchTo, CancellationToken ct) {
        await EnterAsync(ct).ConfigureAwait(false);
        _restarting = true;
        var switching = switchTo is not null;
        var dropStops = false; // a switch made: its e-stop covered every loco of the layout left, so the stops that waited are moot
        Throttles.Pause(switching); // a stop due meanwhile goes to whichever service runs afterwards
        try {
            if (RestartHook is { } hook) await hook().ConfigureAwait(false);
            var what = switching ? "Layout switch" : "Config restart";
            if (switching) {
                if (ReadOnly) return EditResult.Refused([SingleFileRefusal]);
                if (string.Equals(switchTo, Path.TrimEndingDirectorySeparator(_path), PathComparison)) {
                    return EditResult.Refused([$"'{Path.GetFileName(switchTo)}' is already loaded; use restart to load it again"]);
                }
            } else {
                WarnPendingOverwrites();
            }
            var path = switchTo ?? _path;
            var (config, files, errors, warnings) = Load(path, _plugins);
            foreach (var w in warnings) _logger.Warning("{What}: {Warning}", what, w);
            if (errors.Count > 0) {
                foreach (var e in errors) _logger.Error("{What} refused: {Error}", what, e.Text);
                if (!switching) _diskDiverged = true;
                return EditResult.Refused(errors, warnings);
            }
            if (switching && !config!.IsFolder) return EditResult.Refused([$"'{Path.GetFileName(switchTo)}' is not a layout folder"]);

            var next = new RailwayService(config!, _plugins, _logger, _time); // runs nothing yet
            var old = Service;
            try {
                if (switching) {
                    Throttles.EndAll(Api.ThrottleSessionChanged.Switched); // before the e-stop: no session survives into the new layout
                    await StopLocosAsync(old).ConfigureAwait(false);
                }
                await StopService(old).ConfigureAwait(false);
                await old.DisposeAsync().ConfigureAwait(false);
                await StartService(next).ConfigureAwait(false);
            } catch (Exception ex) { // the caller's token doesn't reach here, so a cancellation is a failure too
                _logger.Error(ex, "{What} failed: {Reason}", what, ex.Message);
                _restartRequired = true;
                // Neither may keep a port open: it would block the next restart.
                await DisposeQuietlyAsync(next).ConfigureAwait(false);
                await DisposeQuietlyAsync(old).ConfigureAwait(false);
                var reason = $"restart failed: {ex.Message}";
                // Set before the event: an event stream that starts before this has its first snapshot queued by the time the
                // event reaches it, so the event tells it; one that starts after reads this.
                _restartFailure = reason;
                RestartFailed?.Invoke(this, reason);
                return EditResult.Refused([reason, RestartRequiredRefusal], warnings, EditFailure.RestartRequired);
            }

            // Cleared before the new service is published: an event stream that finds the new service must never also find the
            // old failure (it would report a restart required while a service runs, and its ServiceReplaced is then skipped).
            // One that reads the cleared failure but still the old service is moved on by ServiceReplaced.
            _restartFailure = null;
            if (switching) {
                _path = path; // before the service: whoever finds the new service finds its folder
                _pending = []; // an incomplete save of the old folder is finished when that folder is next loaded
            }
            Volatile.Write(ref _service, next);
            Volatile.Write(ref _current, config!);
            _files = files;
            Interlocked.Increment(ref _version);
            _diskDiverged = false;
            _restartRequired = false;
            ServiceReplaced?.Invoke(this, next);
            if (!switching) Throttles.Follow(config!, null);
            dropStops = switching;
            return EditResult.Done(warnings);
        } finally {
            Throttles.Resume(dropStops);
            _restarting = false;
            _gate.Release();
        }
    }

    /// <summary>
    /// E-stops every loco of the service a switch leaves, track power left as it is. A failure is logged and does not block the
    /// switch: the service is disposed next, which ends every send.
    /// </summary>
    private async Task StopLocosAsync(RailwayService old) {
        try {
            await old.EmergencyStopAllAsync(cutPower: false, CancellationToken.None).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger.Warning(ex, "Layout switch: stopping the locos failed: {Reason}", ex.Message);
        }
    }

    /// <summary>
    /// Writes the whole running snapshot over the folder, all-or-nothing: every list file, <c>railway.json</c> and every rule
    /// book, and deletes any other <c>rules/*.rules</c> file. Files changed by hand are overwritten. Clears <see cref="DiskDiverged"/>. Refused when <see cref="ReadOnly"/> or <see cref="RestartRequired"/>.
    /// </summary>
    public async Task<EditResult> SaveAllAsync(CancellationToken ct) {
        await EnterAsync(ct).ConfigureAwait(false);
        try {
            if (ReadOnly) return EditResult.Refused([SingleFileRefusal]);
            if (_restartRequired) return EditResult.Refused([RestartRequiredRefusal], failure: EditFailure.RestartRequired);
            var current = _current;
            var writes = new Dictionary<string, string>(ConfigFolder.Serialise(current), StringComparer.Ordinal);
            foreach (var book in current.RuleBooks) {
                if (current.RuleBookTexts.TryGetValue(book, out var text)) writes[book] = text;
                else return EditResult.Refused([$"rule book '{book}': its text is not known; restart to reload it"]);
            }
            var rules = Path.Combine(current.BaseDirectory, ConfigKinds.RulesFolder);
            var deletes = Directory.Exists(rules)
                ? Directory.GetFiles(rules, "*.rules").Select(f => $"{ConfigKinds.RulesFolder}/{Path.GetFileName(f)}")
                    .Where(f => !writes.ContainsKey(f)).ToList()
                : [];
            var panels = Path.Combine(current.BaseDirectory, ConfigKinds.PanelsFolder);
            if (Directory.Exists(panels)) {
                deletes.AddRange(Directory.GetFiles(panels, "*.json").Select(f => $"{ConfigKinds.PanelsFolder}/{Path.GetFileName(f)}")
                    .Where(f => !writes.ContainsKey(f)));
            }

            var warnings = new List<string>();
            WarnPendingOverwrites();
            try {
                Writer().Commit(writes, deletes);
            } catch (CommitIncompleteException ex) {
                _logger.Warning(ex, "Config save: {Reason}", ex.Message);
                warnings.Add($"save: {ex.Message}");
                RecordIncomplete(writes, deletes);
                _diskDiverged = false;
                return EditResult.Done(warnings);
            } catch (Exception ex) {
                _logger.Error(ex, "Config save failed: {Reason}", ex.Message);
                return EditResult.Refused([$"save failed: {ex.Message}"]);
            }
            RecordSaved(writes, deletes);
            _diskDiverged = false;
            return EditResult.Done(warnings);
        } finally {
            _gate.Release();
        }
    }

    /// <summary>
    /// The checker's errors and warnings for the running config, and one message for each file whose text on disk is not the one
    /// last loaded or saved (a hand edit). Changes nothing.
    /// </summary>
    public async Task<ConfigCheck> CheckAsync(CancellationToken ct) {
        await EnterAsync(ct).ConfigureAwait(false);
        try {
            var result = ConfigValidator.Check(_current, _plugins);
            var names = _files.Keys.Concat(ConfigKinds.ListKinds.Select(ConfigKinds.FileName))
                .Concat(_current.Panels.Select(p => ConfigKinds.PanelFile(p.Id))).Append(ConfigKinds.RailwayFile).Distinct(StringComparer.Ordinal);
            var diverged = _current.IsFolder ? Diverged(names) : [];
            return new ConfigCheck(result.Errors, result.Warnings, diverged, _diskDiverged) { ErrorItems = result.ErrorItems };
        } finally {
            _gate.Release();
        }
    }

    /// <summary>Runs <see cref="RailwayService.ResetTurnoutsAsync"/> on the current service, never during an edit or restart.</summary>
    /// <exception cref="Controller.Connections.Exceptions.UnknownEntityException">not a configured connection.</exception>
    public async Task ResetTurnoutsAsync(string? connection, CancellationToken ct, Controller.Connections.Events.EventCause? cause = null) {
        await EnterAsync(ct).ConfigureAwait(false);
        try {
            await Service.ResetTurnoutsAsync(connection, ct, cause).ConfigureAwait(false);
        } finally {
            _gate.Release();
        }
    }

    /// <summary>Waits for any operation in progress, then disposes the service.</summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Throttles.Dispose();
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try {
            await Service.DisposeAsync().ConfigureAwait(false);
        } finally {
            _gate.Release();
        }
    }

    private async Task EnterAsync(CancellationToken ct) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        if (Volatile.Read(ref _disposed) != 0) {
            _gate.Release();
            throw new ObjectDisposedException(nameof(ConfigStore));
        }
    }

    private FolderWriter Writer() => new(_current.BaseDirectory, _steps);

    /// <summary><see cref="EditFailure.DiskChanged"/> when every error is a file changed by hand, else <see cref="EditFailure.Rejected"/> (a file could not be read or saved).</summary>
    private static EditFailure ChangeFailure(IReadOnlyList<string> errors) =>
        errors.All(e => e.Contains(ChangedOnDiskText, StringComparison.Ordinal)) ? EditFailure.DiskChanged : EditFailure.Rejected;

    /// <summary>
    /// One error for each of <paramref name="names"/> whose text on disk isn't the one last loaded or saved, or that can't be
    /// read. An earlier save left incomplete is finished first: until then the disk still holds the files it replaces.
    /// </summary>
    private List<string> ChangedByHand(IEnumerable<string> names) {
        WarnPendingOverwrites();
        try {
            Writer().FinishPending();
        } catch (Exception ex) {
            _logger.Error(ex, "Config edit: an earlier save can't be completed: {Reason}", ex.Message);
            return [$"save failed: {ex.Message}"];
        }

        return Diverged(names);
    }

    /// <summary>As <see cref="ChangedByHand"/>, without finishing an earlier save: reads only.</summary>
    private List<string> Diverged(IEnumerable<string> names) {
        var errors = new List<string>();
        foreach (var name in names) {
            string? disk;
            try {
                disk = File.ReadAllText(Path.Combine(_current.BaseDirectory, name));
            } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
                disk = null;
            } catch (Exception ex) {
                _logger.Error(ex, "Config edit: cannot read {File}: {Reason}", name, ex.Message);
                errors.Add($"cannot read {name}: {ex.Message}");
                continue;
            }
            if (disk == _files.GetValueOrDefault(name)) continue;
            // Where file names ignore case, a book replaced by one named in another case is read here under its new name.
            if (disk is not null && !_files.ContainsKey(name)
                && _files.Any(f => string.Equals(f.Key, name, StringComparison.OrdinalIgnoreCase) && f.Value == disk)) continue;
            errors.Add($"{name} {ChangedOnDiskText}");
        }
        return errors;
    }

    /// <summary>
    /// Before a save left incomplete is finished (by an edit, a save or a restart), logs a warning for each of its files
    /// whose disk text is neither its old nor its new text: a hand edit that finishing the committed save will replace.
    /// </summary>
    private void WarnPendingOverwrites() {
        if (_pending.Count == 0) return;
        if (File.Exists(Path.Combine(_current.BaseDirectory, FolderWriter.ManifestName))) {
            foreach (var (name, (old, @new)) in _pending) {
                string? disk;
                try {
                    disk = File.ReadAllText(Path.Combine(_current.BaseDirectory, name));
                } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
                    disk = null;
                } catch (Exception) {
                    continue; // finishing the save reports it
                }
                if (disk != old && disk != @new) {
                    _logger.Warning("Config: {File} was changed by hand after a save was left incomplete; finishing the save replaces it", name);
                }
            }
        }
        _pending = []; // what follows finishes the save, or fails and leaves it to the next load
    }

    /// <summary>As <see cref="RecordSaved"/>, for a save committed but left incomplete: also notes each file's text before and after it.</summary>
    private void RecordIncomplete(IReadOnlyDictionary<string, string> writes, IReadOnlyCollection<string> deletes) {
        var pending = new Dictionary<string, (string? Old, string? New)>(StringComparer.Ordinal);
        foreach (var name in deletes) pending[name] = (_files.GetValueOrDefault(name), null);
        foreach (var (name, text) in writes) pending[name] = (_files.GetValueOrDefault(name), AsReadBack(text));
        RecordSaved(writes, deletes);
        _pending = pending;
    }

    /// <summary>Records what a committed save left on disk.</summary>
    private void RecordSaved(IReadOnlyDictionary<string, string> writes, IEnumerable<string> deletes) {
        foreach (var name in deletes) _files.Remove(name);
        foreach (var (name, text) in writes) _files[name] = AsReadBack(text);
    }

    /// <summary><paramref name="text"/> as reading its saved file returns it: without a leading BOM, and with invalid characters replaced.</summary>
    private static string AsReadBack(string text) {
        using var reader = new StreamReader(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)));
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Loads and checks <paramref name="path"/>. A load failure is an error. <c>Files</c> is the text of each file of a folder,
    /// from the same read the config was built from. The text of each rule book of a folder is
    /// read here, once, into <see cref="RailwayConfig.RuleBookTexts"/>: what is checked is what runs, whatever happens to
    /// the files, and <see cref="SaveAllAsync"/> writes it.
    /// </summary>
    private static (RailwayConfig? Config, Dictionary<string, string> Files, IReadOnlyList<ConfigMessage> Errors, IReadOnlyList<string> Warnings)
        Load(string path, ConnectionPluginRegistry plugins, bool recover = true) {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        try {
            var config = Directory.Exists(path) ? ConfigFolder.Load(path, files, recover) : ConfigLoader.Load(path);
            if (config.IsFolder) {
                var books = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var book in config.RuleBooks) {
                    var file = Path.Combine(config.BaseDirectory, book);
                    if (File.Exists(file)) books[book] = File.ReadAllText(file);
                }
                config = config with { RuleBookTexts = books };
                foreach (var (book, text) in books) files[book] = text;
            }
            var check = ConfigValidator.Check(config, plugins);
            return (config, files, check.ErrorItems, check.Warnings);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            // Any failure to read or judge the files (bad JSON, a null item the checker trips on) refuses: never throws past here.
            return (null, files, [ConfigMessage.Plain($"cannot load '{path}': {ex.Message}")], []);
        }
    }

    /// <summary>
    /// The files one edit writes and deletes: the changed lists, <c>railway.json</c> if a setting changed, and the changed
    /// books; a book file of <paramref name="previous"/> that <c>Next</c> no longer has is deleted (even when a book of the
    /// same name, in another case, is written to another file).
    /// </summary>
    internal static (Dictionary<string, string> Writes, List<string> Deletes) EditFiles(RailwayConfig previous, EditOutcome outcome) {
        var next = outcome.Next;
        var writes = new Dictionary<string, string>(ConfigFolder.Serialise(next, outcome.ChangedKinds), StringComparer.Ordinal);
        if (outcome.SettingsChanged) writes[ConfigKinds.RailwayFile] = ConfigFolder.Serialise(next)[ConfigKinds.RailwayFile];
        var deletes = new List<string>();
        if (outcome.ChangedKinds.Contains(ConfigKind.Panels)) {
            // One file per panel: write only the panels whose file changed, and delete the file of a panel that is gone or moved.
            var panelKinds = new HashSet<ConfigKind> { ConfigKind.Panels };
            var before = ConfigFolder.Serialise(previous, panelKinds);
            foreach (var (file, text) in before) {
                if (!writes.ContainsKey(file)) deletes.Add(file);
                else if (writes[file] == text) writes.Remove(file);
            }
        }
        foreach (var path in outcome.BookFiles.Values) {
            if (next.RuleBooks.Contains(path, StringComparer.Ordinal)) writes[path] = next.RuleBookTexts[path];
            else deletes.Add(path); // FolderWriter skips a file that never existed
        }
        foreach (var path in previous.RuleBooks) {
            if (!next.RuleBooks.Contains(path, StringComparer.Ordinal) && !deletes.Contains(path, StringComparer.Ordinal)) deletes.Add(path);
        }
        return (writes, deletes);
    }

    private async Task DisposeQuietlyAsync(RailwayService service) {
        try {
            await service.DisposeAsync().ConfigureAwait(false);
        } catch (Exception ex) {
            _logger.Warning(ex, "Config restart: dispose failed: {Reason}", ex.Message);
        }
    }

    /// <summary>The renames that undo <paramref name="renames"/>: in reverse order, each from its new id back to its old one.</summary>
    private static List<RenameRecord> Reversed(IReadOnlyList<RenameRecord> renames) =>
        renames.Reverse().Select(r => r with { OldId = r.NewId, NewId = r.OldId }).ToList();
}
