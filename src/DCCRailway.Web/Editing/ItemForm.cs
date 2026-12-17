using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Editing;

/// <summary>One open item form, whatever its kind: what an item page needs without knowing the item's type.</summary>
public abstract class ItemForm {
    public abstract IItemEditor Editor { get; }

    /// <summary>The id as typed so far.</summary>
    public abstract string TypedId { get; }

    /// <summary>The ids that are the item's own: as opened, and as typed.</summary>
    public abstract IReadOnlyCollection<string> Ids();

    /// <summary>Saves the item as typed (tidied); whether it was applied, and the id it was saved under.</summary>
    public abstract Task<(bool Saved, string Id)> SaveAsync(RailwaySession session);

    public abstract Task<bool> RemoveAsync(RailwaySession session);

    /// <summary>Replaces the typing with the item as it is now.</summary>
    public abstract void LoadNewVersion(ConfigSnapshot now);

    /// <summary>The new version becomes the one opened, so a later change elsewhere is noticed again; the typing stays.</summary>
    public abstract void KeepMine(ConfigSnapshot now);

    public abstract void Refresh(ConfigSnapshot now);
}

/// <summary>A form for items of <typeparamref name="T"/>: the editor, and the item as typed.</summary>
public sealed class ItemForm<T> : ItemForm where T : class {
    private readonly ItemEditor<T> _editor;
    private readonly Func<T, string> _idOf;
    private readonly Func<T, T> _clean;

    /// <param name="kind">The kind of item.</param>
    /// <param name="id">The item's id; null to add one.</param>
    /// <param name="opened">The config as the form opens.</param>
    /// <param name="find">Finds an item of this kind by id.</param>
    /// <param name="newItem">A new item's defaults, from the config.</param>
    /// <param name="idOf">An item's id.</param>
    /// <param name="clean">The item as it is sent: the id trimmed, blank optional texts absent.</param>
    public ItemForm(ConfigKind kind, string? id, ConfigSnapshot opened, Func<ConfigSnapshot, string, T?> find, Func<ConfigSnapshot, T> newItem,
                    Func<T, string> idOf, Func<T, T> clean) {
        _editor = new ItemEditor<T>(kind, id, find, opened);
        _idOf = idOf;
        _clean = clean;
        Item = _editor.Original ?? newItem(opened);
    }

    /// <summary>The item as typed so far.</summary>
    public T Item { get; set; }

    public override IItemEditor Editor => _editor;

    public override string TypedId => _idOf(Item);

    public override IReadOnlyCollection<string> Ids() =>
        new[] { _editor.OriginalId, _idOf(Item).Trim() }.OfType<string>().Where(s => s.Length > 0).Distinct().ToList();

    public override async Task<(bool Saved, string Id)> SaveAsync(RailwaySession session) {
        var item = _clean(Item);
        var id = _idOf(item);
        return (await _editor.SaveAsync(session, id, item, CancellationToken.None), id);
    }

    public override Task<bool> RemoveAsync(RailwaySession session) => _editor.RemoveAsync(session, CancellationToken.None);

    public override void LoadNewVersion(ConfigSnapshot now) {
        _editor.TakeNewVersion(now);
        if (_editor.Original is { } fresh) Item = fresh;
    }

    public override void KeepMine(ConfigSnapshot now) => _editor.TakeNewVersion(now);

    public override void Refresh(ConfigSnapshot now) => _editor.Refresh(now);
}
