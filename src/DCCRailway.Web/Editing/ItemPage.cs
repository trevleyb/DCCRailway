using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components;
using DCCRailway.Web.Shell;
using DCCRailway.Web.State;
using Microsoft.AspNetCore.Components;
using Radzen;

namespace DCCRailway.Web.Editing;

/// <summary>
/// What an item's page does, whatever the kind: opens its form on the config (or waits for one), notices a change made
/// elsewhere, says why Save cannot be pressed, saves and removes, says what was done, and goes back where it came from
/// (<c>?return=</c>, kept to this app), else to the kind's list. The page draws the form inside an <see cref="EditFrame"/>.
/// </summary>
public abstract class ItemPage : ComponentBase, IDisposable {
    private object? _opened;
    private IDisposable? _configWatch;
    private IDisposable? _linkWatch;

    [CascadingParameter] public RailwayState State { get; set; } = null!;

    /// <summary>Where to go after a save, remove or cancel (a path on this app).</summary>
    [SupplyParameterFromQuery(Name = "return")] public string? Return { get; set; }

    [Inject] protected RailwaySession Session { get; set; } = null!;
    [Inject] protected NavigationManager Navigation { get; set; } = null!;
    [Inject] protected NotificationService Notifications { get; set; } = null!;

    /// <summary>The open form; null until there is a config.</summary>
    protected ItemForm? Form { get; private set; }

    /// <summary>"Turnout t1" while editing, "Add a turnout" while adding.</summary>
    protected string Title { get; private set; } = "";

    protected bool Disposed { get; private set; }

    /// <summary>The kind in words, as "turnout".</summary>
    protected abstract string Noun { get; }

    /// <summary>The kind's list, as "/accessories/turnouts".</summary>
    protected abstract string ListPath { get; }

    /// <summary>The item's id; null to add one.</summary>
    protected abstract string? ItemId { get; }

    /// <summary>The form for this page's item on <paramref name="c"/>.</summary>
    protected abstract ItemForm NewForm(ConfigSnapshot c);

    /// <summary>After the form is (re)opened for a new address.</summary>
    protected virtual void Opened() { }

    /// <summary>After a config change has been noticed.</summary>
    protected virtual void ConfigChanged() { }

    /// <summary>After the link to the server was lost or came back.</summary>
    protected virtual void LinkChanged() { }

    /// <summary>Opens the form for <paramref name="key"/> (the address's parts), unless it is already open for it.</summary>
    protected void OpenFor(object key) {
        var full = (key, State);
        if (Equals(_opened, full)) return;
        _opened = full;
        _configWatch?.Dispose();
        _linkWatch?.Dispose();
        _configWatch = State.Watch(StateKind.Config, _ => OnConfig());
        _linkWatch = State.WatchLink(() => _ = InvokeAsync(() => {
            if (Disposed) return;
            LinkChanged();
            StateHasChanged();
        }));
        Title = ItemId is null ? $"Add a {Noun}" : $"{Cap(Noun)} {ItemId}";
        Form = null;
        Open();
        Opened();
    }

    /// <summary>Opens the form on the config as it is now; waits for a config when there is none yet.</summary>
    private void Open() {
        if (Form is not null || Chips.Snapshot(State)?.Config is not { } c) return;
        Form = NewForm(c);
    }

    private void OnConfig() => _ = InvokeAsync(() => {
        if (Disposed) return;
        if (Form is null) Open();
        else if (Chips.Snapshot(State)?.Config is { } c) Form.Refresh(c);
        ConfigChanged();
        StateHasChanged();
    });

    /// <summary>Why Save cannot be pressed now; null when it can.</summary>
    protected string? Reason(ItemForm form) {
        if (form.Editor.Busy) return "Saving";
        if (State.Link != LinkState.Live) return "Not connected to the server";
        if (string.IsNullOrWhiteSpace(form.TypedId)) return "An id is needed";
        return FormReason(form);
    }

    /// <summary>A page's own reason Save must wait (a field holding what it could not apply); null by default.</summary>
    protected virtual string? FormReason(ItemForm form) => null;

    protected async Task SaveAsync() {
        if (Form is not { } form || Reason(form) is not null) return;
        var adding = form.Editor.OriginalId is null || form.Editor.RemovedElsewhere;
        var (saved, id) = await form.SaveAsync(Session);
        if (Disposed) return;
        if (!saved) {
            Recheck(form);
            return;
        }
        Done($"{Cap(Noun)} {id} {(adding ? "added" : "saved")}", form.Editor.Result!);
    }

    protected async Task RemoveAsync() {
        if (Form is not { } form || form.Editor.OriginalId is not { } id) return;
        var removed = await form.RemoveAsync(Session);
        if (Disposed) return;
        if (!removed) {
            Recheck(form);
            return;
        }
        Done($"{Cap(Noun)} {id} removed", form.Editor.Result!);
    }

    /// <summary>
    /// After a save or removal that was not applied: a change made meanwhile (ignored while the form was busy) is noticed
    /// now, so a save that may have been applied, or an item changed or removed during it, shows as such.
    /// </summary>
    protected void Recheck(ItemForm form) {
        if (ReferenceEquals(Form, form) && Chips.Snapshot(State)?.Config is { } c) form.Refresh(c);
    }

    /// <summary>Says what was done, with the checker's warnings when there are any, and goes back.</summary>
    private void Done(string summary, EditResult result) {
        var warned = result.Warnings.Count > 0;
        Notifications.Notify(new NotificationMessage {
            Severity = warned ? NotificationSeverity.Warning : NotificationSeverity.Success,
            Summary = summary,
            Detail = warned ? string.Join("\n", result.Warnings) : "",
            Duration = warned ? 15000 : 4000
        });
        Back();
    }

    protected void LoadNewVersion() {
        if (Form is null || Chips.Snapshot(State)?.Config is not { } c) return;
        Form.LoadNewVersion(c);
    }

    protected void KeepMine() {
        if (Form is null || Chips.Snapshot(State)?.Config is not { } c) return;
        Form.KeepMine(c);
    }

    protected void Back() => Navigation.NavigateTo(BackHref());

    /// <summary>The return address when it is a safe path on this app, else the kind's list; as a path from the root.</summary>
    protected string BackHref() {
        var resolved = ReturnAddress.Resolve(Navigation.BaseUri, Return ?? ListPath);
        var relative = Navigation.ToBaseRelativePath(resolved);
        return relative.Length == 0 ? ListPath : "/" + relative;
    }

    protected static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>The layout's first connection, for a new item's defaults.</summary>
    protected static string FirstConnection(ConfigSnapshot c) => c.Connections.FirstOrDefault()?.Id ?? "";

    public virtual void Dispose() {
        Disposed = true;
        _configWatch?.Dispose();
        _linkWatch?.Dispose();
        GC.SuppressFinalize(this);
    }
}
