using System.Xml;
using System.Xml.Linq;
using DCCRailway.Service.Api;
using Serilog;

namespace DCCRailway.Service.Decoders;

/// <summary>
/// The decoders in the user's own JMRI decoder folder (<c>xml/decoders</c> of a JMRI install; JMRI's files are GPL and never ship
/// with the app). Each top-level <c>*.xml</c> holding a <c>&lt;decoder&gt;</c> is a decoder file; manufacturer ids come from
/// <c>../decoderIndex.xml</c> when it is there. The list is cached until the folder's files change.
/// </summary>
public sealed class DecoderLibrary {
    public const string NoFolder = "no decoder folder: start the server with --decoders <your JMRI xml/decoders folder>";

    /// <summary>Where a JMRI install keeps its decoder files, in the order they are tried (<c>~</c> is the home folder).</summary>
    public static readonly IReadOnlyList<string> UsualPlaces = [
        "/Applications/JMRI/xml/decoders", "~/JMRI/xml/decoders", "/opt/JMRI/xml/decoders", "/usr/local/JMRI/xml/decoders",
        @"C:\Program Files\JMRI\xml\decoders"
    ];

    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly Lock _building = new(); // one build at a time: the first lists asked for together share it
    private (long Stamp, DecodersReply Reply, IReadOnlyDictionary<string, int> Ids)? _cache;

    public DecoderLibrary(string? folder, ILogger? logger = null) {
        Folder = folder is null ? null : Path.GetFullPath(folder);
        _logger = logger ?? Serilog.Core.Logger.None;
    }

    public string? Folder { get; }

    /// <summary>How often the list has been built (for tests).</summary>
    internal int Builds => Volatile.Read(ref _builds);

    private int _builds;

    /// <summary>The folder given (null when it does not exist), else the first of <see cref="UsualPlaces"/> that exists; null when none.</summary>
    public static string? Find(string? given) {
        if (given is not null) return Directory.Exists(given) ? Path.GetFullPath(given) : null;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var place in UsualPlaces) {
            var path = place.StartsWith('~') ? home + place[1..] : place;
            if (Directory.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>Every decoder, sorted by manufacturer, family, model; a file that cannot be read is skipped (logged).</summary>
    public DecodersReply List() => Current().Reply;

    /// <summary>Those whose manufacturer id is <paramref name="manufacturerId"/> and whose version range holds <paramref name="version"/> (or has none).</summary>
    public IReadOnlyList<DecoderInfo> Identify(int manufacturerId, int? version) =>
        List().Decoders.Where(d => d.ManufacturerId == manufacturerId &&
                                   (version is not { } v || d.LowVersion is not { } low || (v >= low && v <= (d.HighVersion ?? low)))).ToList();

    /// <exception cref="UnknownEntityException">no such decoder id (or no folder).</exception>
    public DecoderDefinition Definition(string id) {
        ArgumentNullException.ThrowIfNull(id);
        var (_, reply, ids) = Current();
        if (Folder is null) throw new UnknownEntityException(reply.Problem ?? NoFolder);
        var info = reply.Decoders.FirstOrDefault(d => d.Id == id) ?? throw new UnknownEntityException($"no decoder '{id}'");
        var stem = id[..id.IndexOf(':', StringComparison.Ordinal)];
        try {
            return DecoderFileReader.Read(Path.Combine(Folder, stem + ".xml"), Folder, info.Model, ids);
        } catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) {
            // Broken or gone since the list was made (the list is rebuilt when the folder's files change).
            throw new UnknownEntityException($"the decoder file {stem}.xml could not be read: {ex.Message}");
        }
    }

    private (long Stamp, DecodersReply Reply, IReadOnlyDictionary<string, int> Ids) Current() {
        if (Folder is null) return (0, new DecodersReply(null, NoFolder, []), new Dictionary<string, int>());
        if (!Directory.Exists(Folder)) return (0, new DecodersReply(Folder, $"the decoder folder {Folder} is not there", []), new Dictionary<string, int>());
        var files = Directory.GetFiles(Folder, "*.xml", SearchOption.TopDirectoryOnly);
        var stamp = files.Length + files.Select(f => File.GetLastWriteTimeUtc(f).Ticks).DefaultIfEmpty().Max();
        lock (_gate) {
            if (_cache is { } cached && cached.Stamp == stamp) return cached;
        }
        lock (_building) {
            lock (_gate) {
                if (_cache is { } built && built.Stamp == stamp) return built; // built by the list asked for alongside this one
            }
            return Build(Folder, files, stamp);
        }
    }

    private (long Stamp, DecodersReply Reply, IReadOnlyDictionary<string, int> Ids) Build(string folder, string[] files, long stamp) {
        Interlocked.Increment(ref _builds);
        var ids = ManufacturerIds();
        var decoders = new List<DecoderInfo>();
        foreach (var file in files) {
            try {
                decoders.AddRange(DecoderFileReader.Models(file, folder, ids));
            } catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) {
                _logger.Warning(ex, "Decoder file {File} could not be read; left out", file);
            }
        }
        var sorted = decoders.OrderBy(d => d.Manufacturer, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Family, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(d => d.Model, StringComparer.OrdinalIgnoreCase).ToList();
        var reply = new DecodersReply(Folder, sorted.Count == 0 ? $"no decoder files in {Folder}" : null, sorted);
        var fresh = (stamp, reply, (IReadOnlyDictionary<string, int>)ids);
        lock (_gate) _cache = fresh;
        return fresh;
    }

    private Dictionary<string, int> ManufacturerIds() {
        var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var index = Path.Combine(Path.GetDirectoryName(Folder!.TrimEnd(Path.DirectorySeparatorChar)) ?? Folder, "decoderIndex.xml");
        if (!File.Exists(index)) return ids;
        try {
            using var reader = XmlReader.Create(index, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            foreach (var m in XDocument.Load(reader).Descendants().Where(e => e.Name.LocalName == "manufacturer")) {
                if ((string?)m.Attribute("mfg") is { Length: > 0 } name && int.TryParse((string?)m.Attribute("mfgID"), out var id)) ids.TryAdd(name, id);
            }
        } catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) {
            _logger.Warning(ex, "The decoder index {File} could not be read; manufacturers are not identified", index);
        }
        return ids;
    }
}
