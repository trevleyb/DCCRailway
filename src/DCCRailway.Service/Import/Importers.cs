using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>Reads one kind of file into a proposal against the running config. Never changes the config.</summary>
public interface IImporter {
    /// <summary>The format's name in <c>/api/import/{format}</c>.</summary>
    string Format { get; }

    /// <summary>
    /// What <paramref name="file"/> would add to or change in <paramref name="config"/>. Hardware items use
    /// <paramref name="connection"/> (see <see cref="ImportConnection.Resolve"/>).
    /// </summary>
    /// <exception cref="ImportFormatException">the file is not of this format, or the connection cannot be used.</exception>
    ImportProposal Propose(Stream file, RailwayConfig config, string? connection);
}

/// <summary>The importers by format.</summary>
public static class Importers {
    public const string DccPanel = "dcc-panel";
    public const string JmriRoster = "jmri-roster";
    public const string JmriPanel = "jmri-panel";

    public static IReadOnlyList<IImporter> All { get; } = [new DccPanelImporter(), new JmriRosterImporter(), new JmriPanelImporter()];

    public static bool TryGet(string format, out IImporter importer) {
        importer = All.FirstOrDefault(i => string.Equals(i.Format, format, StringComparison.Ordinal))!;
        return importer is not null;
    }
}
