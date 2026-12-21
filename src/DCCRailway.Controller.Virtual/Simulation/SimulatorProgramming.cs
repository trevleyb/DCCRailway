using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Controller.Connections.Services;

namespace DCCRailway.Controller.Virtual.Simulation;

/// <summary>A decoder on the simulator's programming track, and the CVs written on the main to each loco.</summary>
public sealed partial class SimulatorConnection : IProgrammingService {
    public const string NoDecoder = "no decoder on the programming track";

    /// <summary>A new decoder's CVs: short address 3, start and mid voltage, manufacturer 13 (DIY), long address 3, 28 steps.</summary>
    public static readonly IReadOnlyDictionary<int, byte> DefaultDecoder = new Dictionary<int, byte> {
        [1] = 3, [7] = 1, [8] = 13, [17] = 192, [18] = 3, [29] = 6
    };

    private readonly TimeSpan _programmingDelay;
    private Dictionary<int, byte>? _decoder = new(DefaultDecoder);
    private readonly Dictionary<(int Address, DCCAddressType Type), Dictionary<int, byte>> _mainCvs = new();

    public void SetProgrammingDecoder(IReadOnlyDictionary<int, byte>? cvs) {
        lock (_sync) _decoder = cvs is null ? null : new Dictionary<int, byte>(cvs);
    }

    public IReadOnlyDictionary<int, byte> MainCvs(DCCAddress loco) {
        ArgumentNullException.ThrowIfNull(loco);
        lock (_sync) {
            return _mainCvs.TryGetValue((loco.Address, loco.AddressType), out var cvs)
                ? new Dictionary<int, byte>(cvs)
                : new Dictionary<int, byte>();
        }
    }

    public Task<IReadOnlyList<CvResult>> ReadCvsAsync(IReadOnlyList<int> cvs, IProgress<CvResult>? progress, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(cvs);
        return EachAsync(cvs, cv => $"read CV {cv}", cv => {
            lock (_sync) return _decoder is null ? new CvResult(cv, null, NoDecoder) : new CvResult(cv, _decoder.GetValueOrDefault(cv), null);
        }, progress, ct);
    }

    public Task<IReadOnlyList<CvResult>> WriteCvsAsync(IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(writes);
        return EachAsync(writes, w => $"write CV {w.Cv} = {w.Value}", w => {
            lock (_sync) {
                if (_decoder is null) return new CvResult(w.Cv, null, NoDecoder);
                _decoder[w.Cv] = w.Value;
                return new CvResult(w.Cv, w.Value, null);
            }
        }, progress, ct);
    }

    public Task<IReadOnlyList<CvResult>> WriteCvsOnMainAsync(DCCAddress loco, IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress,
                                                             CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentNullException.ThrowIfNull(writes);
        var key = (loco.Address, loco.AddressType);
        return EachAsync(writes, w => $"loco {loco.Address} write CV {w.Cv} = {w.Value} on the main", w => {
            lock (_sync) {
                if (!_mainCvs.TryGetValue(key, out var cvs)) _mainCvs[key] = cvs = new Dictionary<int, byte>();
                cvs[w.Cv] = w.Value;
            }
            return new CvResult(w.Cv, w.Value, null);
        }, progress, ct);
    }

    /// <summary>Each item as its own queue item, after <c>programmingDelayMs</c> (off the queue, so other commands keep flowing).</summary>
    private async Task<IReadOnlyList<CvResult>> EachAsync<T>(IReadOnlyList<T> items, Func<T, string> describe, Func<T, CvResult> answer,
                                                             IProgress<CvResult>? progress, CancellationToken ct) {
        var results = new List<CvResult>(items.Count);
        foreach (var item in items) {
            if (_programmingDelay > TimeSpan.Zero) await Task.Delay(_programmingDelay, _time, ct).ConfigureAwait(false);
            var result = await Queue.RunAsync(describe(item), () => answer(item), ct: ct).ConfigureAwait(false);
            results.Add(result);
            progress?.Report(result);
        }
        return results;
    }
}
