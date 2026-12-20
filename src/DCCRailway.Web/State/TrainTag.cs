using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>The tag a block gets for a train: a block's tag is at most <see cref="Max"/> characters.</summary>
public static class TrainTag {
    /// <summary>The longest tag a block takes.</summary>
    public const int Max = 12;

    /// <summary>The train's name when it fits, else its id when that fits, else the first <see cref="Max"/> characters of the
    /// name (or of the id, for a train with no name).</summary>
    public static string Of(TrainConfig train) {
        ArgumentNullException.ThrowIfNull(train);
        var name = string.IsNullOrWhiteSpace(train.Name) ? null : train.Name.Trim();
        if (name is { Length: <= Max }) return name;
        if (train.Id.Length <= Max) return train.Id;
        return (name ?? train.Id)[..Max].TrimEnd();
    }
}
