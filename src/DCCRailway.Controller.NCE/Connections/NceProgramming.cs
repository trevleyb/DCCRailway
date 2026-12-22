using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Controllers;
using DCCRailway.Controller.NCE.Actions.Commands;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>
/// CV reading and writing. On the programming track each call is one session: enter programming mode (<c>9E</c>, which on
/// the PowerCab takes the main's power off), each CV as its own queue item, then back to the main (<c>9F</c>) unless the app
/// had turned the power off (a PowerCab's main is on unless someone turned it off, so a power not known counts as on). When the
/// connection fails mid-session and cannot be told, the main is put back as soon as it reconnects. On the main: ops-mode
/// writes (<c>AE</c>).
/// </summary>
public sealed partial class NceConnection : IProgrammingService {
    public const string NoAnswer = "the decoder did not answer: is a loco on the programming track?";
    public const string NoAcknowledge = "the decoder did not acknowledge the write";
    public const string Refused = "the command station refused it: it is not in programming mode, or its firmware cannot read CVs";
    public const string Stopped = "not sent: the trains were stopped or the power turned off while programming";

    private readonly SemaphoreSlim _programming = new(1, 1);

    /// <summary>
    /// How long a programming-track command may take to answer: a decoder read (and entering or leaving the track) is far slower
    /// than an ordinary command, and must not fault the connection for it.
    /// </summary>
    public static readonly TimeSpan ProgrammingAnswerTime = TimeSpan.FromSeconds(10);

    private TimeSpan ProgrammingWait => ProgrammingAnswerTime > Queue.DefaultTimeout - QueueTimeoutMargin ? ProgrammingAnswerTime : Queue.DefaultTimeout - QueueTimeoutMargin;

    /// <summary>The power this connection last set (null: not known since it started).</summary>
    private bool? _power;

    /// <summary>A session could not put the main back (the connection failed): sent first thing on the next open.</summary>
    private bool _owesMain;

    /// <summary>
    /// A programming-track session is running, and whether an e-stop or a power off was asked for during it: either ends it once
    /// the CV in flight answers (the command station answers that one before it can act on anything else), and a power off
    /// also leaves the main off. Guarded by <c>_sync</c>.
    /// </summary>
    private bool _inSession, _halted, _offDuringSession;

    /// <summary>An e-stop or (<paramref name="powerOff"/>) a power off is being sent: a running programming-track session stops.</summary>
    private void HaltSession(bool powerOff) {
        lock (_sync) {
            if (!_inSession) return;
            _halted = true;
            _offDuringSession |= powerOff;
        }
    }

    private sealed record CvStep(int Cv, string Description, Func<ICommandStation, ICmdResult> Send, Func<ICmdResult, byte> Value);

    public Task<IReadOnlyList<CvResult>> ReadCvsAsync(IReadOnlyList<int> cvs, IProgress<CvResult>? progress, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(cvs);
        var steps = new List<CvStep>(cvs.Count);
        foreach (var cv in cvs) {
            steps.Add(new CvStep(cv, $"read CV {cv}", station => {
                var cmd = Create<ICmdCVRead>(station);
                if (cmd is NCECVRead nce) nce.CV = cv;
                cmd.ProgrammingMode = DCCProgrammingMode.Direct;
                return cmd.Execute();
            }, result => result.Data[0]));
        }
        return OnProgrammingTrackAsync(steps, NoAnswer, progress, ct);
    }

    public Task<IReadOnlyList<CvResult>> WriteCvsAsync(IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(writes);
        var steps = new List<CvStep>(writes.Count);
        foreach (var (cv, value) in writes) {
            steps.Add(new CvStep(cv, $"write CV {cv} = {value}", station => {
                var cmd = Create<ICmdCVWrite>(station);
                if (cmd is NCECVWrite nce) nce.CV = cv;
                cmd.ProgrammingMode = DCCProgrammingMode.Direct;
                cmd.Value = value;
                return cmd.Execute();
            }, _ => value));
        }
        return OnProgrammingTrackAsync(steps, NoAcknowledge, progress, ct);
    }

    public Task<IReadOnlyList<CvResult>> WriteCvsOnMainAsync(DCCAddress loco, IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress,
                                                             CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentNullException.ThrowIfNull(writes);
        var steps = new List<CvStep>(writes.Count);
        foreach (var (cv, value) in writes) {
            steps.Add(new CvStep(cv, $"loco {loco.Address} write CV {cv} = {value} on the main", station => {
                var cmd = Create<ICmdLocoOpsProg>(station);
                if (cmd is NCELocoOpsProg nce) {
                    nce.LocoAddress = loco;
                    nce.CVAddress = new DCCAddress(cv, DCCAddressType.CV);
                }
                cmd.Address = loco;
                cmd.Value = value;
                return cmd.Execute();
            }, _ => value));
        }
        return RunStepsAsync(steps, NoAcknowledge, progress, ct);
    }

    private async Task<IReadOnlyList<CvResult>> OnProgrammingTrackAsync(IReadOnlyList<CvStep> steps, string failure,
                                                                       IProgress<CvResult>? progress, CancellationToken ct) {
        await _programming.WaitAsync(ct).ConfigureAwait(false);
        lock (_sync) (_inSession, _halted, _offDuringSession) = (true, false, false);
        try {
            bool? before;
            lock (_sync) before = _power;
            await RunCommandAsync("enter the programming track", station => Create<ICmdTrackProg>(station).Execute(), _ => {
                lock (_sync) _power = false;
                Raise(new PowerChanged(Name, false));
            }, ct: ct, answerTime: ProgrammingWait).ConfigureAwait(false);
            try {
                return await RunStepsAsync(steps, failure, progress, ct, ProgrammingWait).ConfigureAwait(false);
            } finally {
                bool off;
                lock (_sync) off = _offDuringSession;
                if (before != false && !off) await LeaveProgrammingTrackAsync().ConfigureAwait(false);
            }
        } finally {
            lock (_sync) _inSession = false;
            _programming.Release();
        }
    }

    /// <summary>Back to the main with its power on. A failure here is reported (CommandFailed) but does not hide the CVs' results.</summary>
    private async Task LeaveProgrammingTrackAsync() {
        try {
            await RunCommandAsync("leave the programming track", station => Create<ICmdTrackMain>(station).Execute(), _ => {
                lock (_sync) _power = true;
                Raise(new PowerChanged(Name, true));
            }, ct: CancellationToken.None, answerTime: ProgrammingWait).ConfigureAwait(false);
        } catch (Exception ex) {
            lock (_sync) _owesMain = true;
            Logger.Warning(ex, "NCE {Connection}: could not leave the programming track; will when it reconnects", Name);
        }
    }

    /// <summary>
    /// On open, before anything else is sent: a session cut off by a fault left the PowerCab in programming mode, so put the
    /// main back. Runs on the opening thread, ahead of the queue; a failure leaves it owed for the next open.
    /// </summary>
    private void PutMainBackIfOwed() {
        lock (_sync) {
            if (!_owesMain) return;
        }
        try {
            var result = Create<ICmdTrackMain>(_station).Execute();
            if (!result.Success) {
                Logger.Warning("NCE {Connection}: could not put the main back after reconnecting: {Reason}", Name, result.Message);
                return;
            }
            lock (_sync) {
                _owesMain = false;
                _power = true;
            }
            Raise(new PowerChanged(Name, true));
        } catch (Exception ex) {
            Logger.Warning(ex, "NCE {Connection}: could not put the main back after reconnecting", Name);
        }
    }

    /// <summary>
    /// Each step as its own queue item. A step the decoder refuses gets <paramref name="failure"/> and the next is still tried;
    /// once the connection itself fails, that step and the rest get its message and nothing more is sent.
    /// </summary>
    private async Task<IReadOnlyList<CvResult>> RunStepsAsync(IReadOnlyList<CvStep> steps, string failure, IProgress<CvResult>? progress,
                                                              CancellationToken ct, TimeSpan? answerTime = null) {
        var results = new List<CvResult>(steps.Count);
        string? broken = null;
        foreach (var step in steps) {
            CvResult result;
            bool halted;
            lock (_sync) halted = _inSession && _halted;
            if (broken is not null) {
                result = new CvResult(step.Cv, null, broken);
            } else if (halted) {
                result = new CvResult(step.Cv, null, Stopped);
            } else {
                try {
                    var reply = await RunCommandAsync(step.Description, step.Send, reportFailure: false, ct: ct, answerTime: answerTime).ConfigureAwait(false);
                    result = new CvResult(step.Cv, step.Value(reply), null);
                } catch (NceCommandException ex) {
                    result = new CvResult(step.Cv, null, ex.Reason == Actions.Validators.NCEDataReadValidation.NotInProgrammingMode ? Refused : failure);
                } catch (Exception ex) when (ex is not OperationCanceledException) {
                    broken = ex.Message;
                    result = new CvResult(step.Cv, null, broken);
                }
            }
            results.Add(result);
            progress?.Report(result);
        }
        return results;
    }
}
