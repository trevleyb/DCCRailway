using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Decoders;

/// <summary>
/// Saved copies of a loco's decoder values: one file per save, <c>cv-snapshots/&lt;safe-loco-id&gt;-&lt;yyyyMMdd-HHmmss&gt;[-n].json</c> in the
/// layout folder. A copy belongs to its loco; a copy whose loco is no longer in the roster shows under the loco that now has its
/// address (a renamed loco keeps its copies).
/// </summary>
public sealed partial class CvSnapshots(string layoutFolder, TimeProvider time) {
    public const string Folder = "cv-snapshots";
    public const int MaxNote = 200, MaxCvs = 1024;

    /// <summary>One save at a time picks its name and puts its file there (two in one second took the same name, and one was lost).</summary>
    private static readonly Lock Saving = new();

    private string Dir => Path.Combine(layoutFolder, Folder);

    /// <exception cref="UnknownEntityException">no such loco.</exception>
    /// <exception cref="FormatException">1 to 1024 CVs, each 1 to 1024 and once; a note of at most 200 characters.</exception>
    public CvSnapshot Save(RailwayConfig config, string loco, CvSnapshotRequest request) {
        ArgumentNullException.ThrowIfNull(request);
        var owner = Loco(config, loco);
        Check(request);
        Directory.CreateDirectory(Dir);
        var now = time.GetUtcNow();
        var stem = $"{Safe(owner.Id)}-{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
        lock (Saving) {
            var name = stem;
            for (var n = 2; File.Exists(PathOf(name)); n++) name = $"{stem}-{n}";
            var snapshot = new CvSnapshot(name, owner.Id, owner.Address, now, request.Decoder, string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                request.Cvs.ToList());
            var temp = Path.Combine(Dir, $".{name}.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, ApiJson.Options));
            File.Move(temp, PathOf(name), overwrite: false);
            return snapshot;
        }
    }

    /// <summary>Newest first: the loco's own, and those of a loco no longer in the roster that had the same address.</summary>
    /// <exception cref="UnknownEntityException">no such loco.</exception>
    public IReadOnlyList<CvSnapshotSummary> List(RailwayConfig config, string loco) {
        var owner = Loco(config, loco);
        if (!Directory.Exists(Dir)) return [];
        return Directory.GetFiles(Dir, "*.json")
                        .Select(Read)
                        .OfType<CvSnapshot>()
                        .Where(s => Belongs(config, owner, s))
                        .OrderByDescending(s => s.SavedAt).ThenByDescending(s => s.Name, StringComparer.Ordinal)
                        .Select(s => new CvSnapshotSummary(s.Name, s.SavedAt, s.Decoder, s.Note, s.Cvs.Count))
                        .ToList();
    }

    /// <exception cref="UnknownEntityException">no such loco or copy (or a name that is not a plain file name).</exception>
    public CvSnapshot Get(RailwayConfig config, string loco, string name) {
        var owner = Loco(config, loco);
        return Find(config, owner, name);
    }

    /// <exception cref="UnknownEntityException">no such loco or copy.</exception>
    public void Delete(RailwayConfig config, string loco, string name) {
        var owner = Loco(config, loco);
        var snapshot = Find(config, owner, name);
        File.Delete(PathOf(snapshot.Name));
    }

    private CvSnapshot Find(RailwayConfig config, LocoConfig owner, string name) {
        if (!PlainName().IsMatch(name ?? "") || name!.Contains("..", StringComparison.Ordinal)) throw Unknown(owner, name);
        var path = PathOf(name);
        if (!File.Exists(path) || Read(path) is not { } snapshot || snapshot.Name != name || !Belongs(config, owner, snapshot)) throw Unknown(owner, name);
        return snapshot;
    }

    private static bool Belongs(RailwayConfig config, LocoConfig owner, CvSnapshot s) =>
        s.Loco == owner.Id || (s.Address == owner.Address && config.Locos.All(l => l.Id != s.Loco));

    private static UnknownEntityException Unknown(LocoConfig owner, string? name) => new($"loco '{owner.Id}' has no saved copy '{name}'");

    private static LocoConfig Loco(RailwayConfig config, string loco) {
        ArgumentNullException.ThrowIfNull(config);
        return config.Locos.FirstOrDefault(l => string.Equals(l.Id, loco, StringComparison.Ordinal))
               ?? throw new UnknownEntityException($"no loco '{loco}'");
    }

    private static void Check(CvSnapshotRequest request) {
        if (request.Cvs is null || request.Cvs.Count is < 1 or > MaxCvs) throw new FormatException($"a saved copy holds 1 to {MaxCvs} CVs");
        var seen = new HashSet<int>();
        foreach (var cv in request.Cvs) {
            if (cv is null) throw new FormatException("each CV is { \"cv\": n, \"value\": 0 to 255 }");
            if (cv.Cv is < 1 or > 1024) throw new FormatException($"a CV is 1 to 1024, got {cv.Cv}");
            if (!seen.Add(cv.Cv)) throw new FormatException($"CV {cv.Cv} is listed twice");
        }
        if (request.Note is { Length: > MaxNote }) throw new FormatException($"a note is at most {MaxNote} characters");
    }

    private string PathOf(string name) => Path.Combine(Dir, name + ".json");

    private static CvSnapshot? Read(string path) {
        try {
            return JsonSerializer.Deserialize<CvSnapshot>(File.ReadAllText(path), ApiJson.Options) is { Name.Length: > 0, Loco.Length: > 0, Cvs: not null } s ? s : null;
        } catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) {
            return null;
        }
    }

    private static string Safe(string id) => UnsafeChars().Replace(id, "_");

    [GeneratedRegex("[^A-Za-z0-9._-]")]
    private static partial Regex UnsafeChars();

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex PlainName();
}
