using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Editing;

/// <summary>What <see cref="EditFrame"/> reads of a form's life, whatever the kind of item.</summary>
public interface IItemEditor {
    ConfigKind Kind { get; }

    /// <summary>The id the item had when opened; null while adding.</summary>
    string? OriginalId { get; }

    /// <summary>The id was not found when the form was opened: there is nothing to edit.</summary>
    bool Missing { get; }

    /// <summary>The item was changed by someone else after the form was opened.</summary>
    bool ChangedElsewhere { get; }

    /// <summary>The item was removed by someone else after the form was opened; saving adds it again.</summary>
    bool RemovedElsewhere { get; }

    /// <summary>A save or remove is on its way.</summary>
    bool Busy { get; }

    /// <summary>What the last save or remove got back; null before the first.</summary>
    EditResult? Result { get; }

    /// <summary>Who refers to the item, as text for people (<see cref="Edits.UsesOf"/>).</summary>
    IReadOnlyList<string> Uses { get; }
}

/// <summary>
/// One form's life: the item as opened, a change or removal made elsewhere while the form is open, and its save and remove,
/// each sent as one batch of edits. It holds no typing: that is the form's, and nothing here ever replaces it.
/// </summary>
public sealed class ItemEditor<T> : IItemEditor where T : class {
    private readonly Func<ConfigSnapshot, string, T?> _find;
    private readonly Func<T, T> _compareAs;
    private bool _done; // an applied save or remove: what follows is our own change arriving

    /// <param name="kind">The kind of item.</param>
    /// <param name="id">The item's id; null to add one.</param>
    /// <param name="find">Finds an item of this kind by id in a config.</param>
    /// <param name="opened">The config as the form opens.</param>
    /// <param name="compareAs">Applied to both sides when comparing the item as opened with the config, so a difference it removes
    /// (a field the form leaves alone) is not "changed elsewhere"; none compares the items whole.</param>
    public ItemEditor(ConfigKind kind, string? id, Func<ConfigSnapshot, string, T?> find, ConfigSnapshot opened, Func<T, T>? compareAs = null) {
        _find = find ?? throw new ArgumentNullException(nameof(find));
        _compareAs = compareAs ?? (x => x);
        ArgumentNullException.ThrowIfNull(opened);
        Kind = kind;
        OriginalId = id;
        if (id is null) return;
        Original = find(opened, id);
        Missing = Original is null;
        Uses = Edits.UsesOf(opened, kind, id);
    }

    public ConfigKind Kind { get; }
    public string? OriginalId { get; private set; }
    public bool Missing { get; private set; }
    public bool ChangedElsewhere { get; private set; }
    public bool RemovedElsewhere { get; private set; }
    public bool Busy { get; private set; }
    public EditResult? Result { get; private set; }
    public IReadOnlyList<string> Uses { get; private set; } = [];

    /// <summary>The item as opened (or as last loaded with <see cref="TakeNewVersion"/>); null while adding or when missing.</summary>
    public T? Original { get; private set; }

    /// <summary>
    /// The config changed: notes whether the item now differs from <see cref="Original"/> or is gone. Nothing while
    /// <see cref="Busy"/> (our own save's change may arrive before the save returns), or after an applied save or remove.
    /// </summary>
    public void Refresh(ConfigSnapshot now) {
        ArgumentNullException.ThrowIfNull(now);
        if (Busy || _done || OriginalId is null || Missing) return;
        var current = _find(now, OriginalId);
        RemovedElsewhere = current is null;
        ChangedElsewhere = current is not null && (Original is null || !Edits.Same(_compareAs(current), _compareAs(Original)));
        Uses = Edits.UsesOf(now, Kind, OriginalId);
    }

    /// <summary>
    /// After an applied save, carries on editing (a page that saves as each change is made): the item saved under
    /// <paramref name="id"/> becomes the one opened, so the next save updates it, and changes elsewhere are noticed again.
    /// </summary>
    public void Continue(string id, T item) {
        ArgumentNullException.ThrowIfNull(item);
        OriginalId = id;
        Original = item;
        Missing = false;
        ChangedElsewhere = false;
        RemovedElsewhere = false;
        _done = false;
    }

    /// <summary>Takes the item as it is now as the one opened, and clears both notices.</summary>
    public void TakeNewVersion(ConfigSnapshot now) {
        ArgumentNullException.ThrowIfNull(now);
        if (OriginalId is not null) {
            Original = _find(now, OriginalId);
            Uses = Edits.UsesOf(now, Kind, OriginalId);
        }
        ChangedElsewhere = false;
        RemovedElsewhere = false;
    }

    /// <summary>
    /// Sends the save of <paramref name="item"/> under <paramref name="newId"/> as one batch: an add, an update, or a rename
    /// then an update; an add too when the item was removed elsewhere. True when applied.
    /// </summary>
    public Task<bool> SaveAsync(RailwaySession session, string newId, T item, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(item);
        var original = Missing ? null : OriginalId;
        return SendAsync(session, Edits.Save(Kind, original, newId, item, exists: !RemovedElsewhere), ct);
    }

    /// <summary>Sends the removal of the item as opened. True when applied.</summary>
    public Task<bool> RemoveAsync(RailwaySession session, CancellationToken ct) {
        if (OriginalId is null) throw new InvalidOperationException("there is nothing to remove while adding");
        return SendAsync(session, [new ConfigEdit.Remove(Kind, OriginalId)], ct);
    }

    /// <summary>One <c>EditAsync</c>: its result is kept; a thrown call becomes a refusal with its message, never "saved".</summary>
    private async Task<bool> SendAsync(RailwaySession session, IReadOnlyList<ConfigEdit> edits, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(session);
        if (Busy) return false;
        Busy = true;
        Result = null;
        try {
            EditResult? result = null;
            await session.RunAsync(async c => result = await c.EditAsync(edits, ct));
            // No result: the server refused the token, and the session has gone to sign in.
            Result = result ?? EditResult.Refused([RailwaySession.RefusedText]);
        } catch (Exception ex) {
            Result = EditResult.Refused([ex.Message]);
        } finally {
            Busy = false;
        }
        if (Result.Applied) _done = true;
        return Result.Applied;
    }
}
