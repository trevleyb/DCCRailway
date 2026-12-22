using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.NCE.Actions.Commands;
using DCCRailway.Controller.NCE.Api;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>
/// Finding what is on the cab bus, read only, from each cab's page: bytes 32–37 hold the loco it runs, and its flags byte says
/// whether the cab has answered and what it is. Over serial the command station's memory is read directly (0x9D, 0x8F; page
/// 0x8800 + cab × 0x100, flags at 101, cabs 2 to 63). Over USB the board's own view of a cab is read through its pointer
/// (0xB3 cab offset, 0xB5 n): flags at 70, cabs 2 to 10, as JMRI's Show Cabs does over USB (<c>UsbCmdStationMemory</c>).
/// Reading byte 101 over USB found no cab at all (Trevor's PowerCab, 2026-12-23). Each read is its own queue item, so
/// throttles and pollers go on between them.
/// </summary>
public sealed partial class NceConnection : IConnectionCheck {
    private const int CabPages = 0x8800, PageSize = 0x100, FlagsOffset = 101, UsbFlagsOffset = 70, LocoOffset = 32, FirstCab = 2, UsbLastCab = 10;
    private readonly bool _usb;
    private readonly SemaphoreSlim _scan = new(1, 1);

    /// <summary>The cabs, computer interfaces and AIUs that have answered on the cab bus.</summary>
    /// <remarks>
    /// One scan at a time on a connection (over USB a read is two commands, and another scan's pointer between them would
    /// read the wrong page). A read that fails says so and does not fault the connection: the next ordinary command would.
    /// </remarks>
    /// <exception cref="PluginRefusedException">the firmware or command station cannot be read, an answer was cut short or
    /// did not come, or a scan is already running.</exception>
    public async Task<NceCabBusReply> ReadCabBusAsync(CancellationToken ct = default) {
        if (!_scan.Wait(0)) throw new PluginRefusedException("a cab bus scan is already running");
        try {
            return await ScanAsync(ct).ConfigureAwait(false);
        } finally {
            _scan.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<string> CheckAsync(CancellationToken ct = default) => $"the command station answered ({await VersionAsync(ct).ConfigureAwait(false)})";

    /// <inheritdoc/>
    public async Task<string> VersionAsync(CancellationToken ct = default) {
        byte[]? version;
        try {
            version = await ReadVersionAsync(ct).ConfigureAwait(false);
        } catch (Exception ex) when (Unanswered(ex)) {
            throw new PluginRefusedException($"the command station did not answer ({ex.Message})");
        }
        if (version is not { Length: 3 }) throw new PluginRefusedException("the command station did not answer (its answer was cut short)");
        return Link(version);
    }

    private async Task<byte[]?> ReadVersionAsync(CancellationToken ct) =>
        (await RunCommandAsync("version", station => Create<ICmdStatus>(station).Execute(), reportFailure: false, ct: ct,
            faultOnFailure: false).ConfigureAwait(false)).Data;

    /// <summary>How the command station was reached, with its version: "USB interface 7.3.4: a Power Cab 1.65 or later".</summary>
    private string Link(byte[] version) => _usb ? $"{UsbInterface(version)}{UsbSystem(version)}" : $"serial, version {version[0]}.{version[1]}.{version[2]}";

    private static string UsbInterface(byte[] version) => $"USB interface {version[0]}.{version[1]}.{version[2]}";

    /// <summary>
    /// What the USB interface's version says it is set for. Only 7.3.4 is named: it is what a Power Cab 1.65 reports (Trevor's,
    /// 2026-12-22); the other 7.3.x codes are not named here until seen on a known system.
    /// </summary>
    private static string UsbSystem(byte[] version) => version is [7, 3, 4] ? ": a Power Cab 1.65 or later" : "";

    private string? _scanLink; // the running scan's USB interface ("USB interface 7.3.4"), for what a refusal says

    private async Task<NceCabBusReply> ScanAsync(CancellationToken ct) {
        byte[]? version;
        try {
            version = await ReadVersionAsync(ct).ConfigureAwait(false);
        } catch (Exception ex) when (Unanswered(ex)) {
            throw new PluginRefusedException($"the command station did not answer the version request ({ex.Message}): try again");
        }
        if (version is not { Length: 3 }) throw new PluginRefusedException("the command station did not answer the version request (its answer was cut short): try again");
        // The board's version alone does not stop the scan (a PowerCab 1.65 was seen reporting 7.3.4): a board that cannot read
        // the command station's memory refuses the first read, and that is said with the version it reported.
        var link = Link(version);
        _scanLink = UsbInterface(version);

        var devices = new List<NceDevice>();
        for (var cab = FirstCab; cab <= (_usb ? UsbLastCab : MaxCab); cab++) {
            var flags = (await ReadPageAsync(cab, _usb ? UsbFlagsOffset : FlagsOffset, 1, ct).ConfigureAwait(false))[0];
            if ((flags & 0x02) == 0) continue;
            var kind = ((flags & 0x80) != 0, (flags & 0x01) != 0) switch {
                (false, false) => NceDeviceKinds.CabWithDisplay,
                (false, true)  => NceDeviceKinds.CabWithoutDisplay,
                (true, false)  => NceDeviceKinds.Computer,
                (true, true)   => NceDeviceKinds.Aiu
            };
            if (kind == NceDeviceKinds.Aiu) {
                byte[] aiu;
                try {
                    aiu = (await RunCommandAsync($"AIU read cab {cab}", station => {
                        var cmd = Create<ICmdAiuRead>(station);
                        cmd.Cab = (byte)cab;
                        return cmd.Execute();
                    }, reportFailure: false, ct: ct, faultOnFailure: false).ConfigureAwait(false)).Data ?? [];
                } catch (Exception ex) when (Unanswered(ex)) {
                    throw ScanNoAnswer(cab, ex);
                }
                if (aiu is not { Length: >= 2 }) throw CutShort(cab);
                var on = AiuDecoder.Decode(aiu).Select((v, i) => (v, Input: i + 1)).Where(x => x.v).Select(x => x.Input).ToList();
                devices.Add(new NceDevice(cab, kind, false, null, on));
            } else if (kind == NceDeviceKinds.Computer) {
                devices.Add(new NceDevice(cab, kind, false, null, null));
            } else {
                devices.Add(new NceDevice(cab, kind, false, Loco(await ReadPageAsync(cab, LocoOffset, 6, ct).ConfigureAwait(false)), null));
            }
        }
        // Over USB this computer is on the cab bus as a computer: when there is just one, it is this one.
        if (_usb && devices.Count(d => d.Kind == NceDeviceKinds.Computer) == 1) {
            var i = devices.FindIndex(d => d.Kind == NceDeviceKinds.Computer);
            devices[i] = devices[i] with { ThisComputer = true };
        }
        return new NceCabBusReply(link, devices);
    }

    /// <summary>The loco in bytes 32–37 of a cab's page: speed, address high and low, flags (bit 2 forward).</summary>
    private static NceCabLoco Loco(byte[] page) {
        var isLong = (page[1] & 0xC0) == 0xC0;
        return new NceCabLoco((page[1] & 0x3F) * 256 + page[2], isLong, page[0], (page[3] & 0x04) != 0);
    }

    /// <summary><paramref name="count"/> bytes (1 or 6) from <paramref name="offset"/> in cab <paramref name="cab"/>'s page.</summary>
    private async Task<byte[]> ReadPageAsync(int cab, int offset, int count, CancellationToken ct) {
        if (_usb) {
            var pointer = await ReadAsync(cab,
                adapter => new NCEUsbMemoryPointer { Cab = (byte)cab, Offset = (byte)offset }.Send(adapter), ct).ConfigureAwait(false);
            if (pointer is [(byte)'0']) {
                throw new PluginRefusedException($"the {_scanLink} refused to read the cab bus: an NCE USB interface does that when its jumpers " +
                                                 "are set for 1.28 firmware, or when the command station does not allow it");
            }
            if (pointer is not [(byte)'!']) throw CutShort(cab);
            var bytes = new List<byte>(count);
            foreach (var part in count == 1 ? [1] : new[] { 4, 2 }) {
                var data = await ReadAsync(cab, adapter => new NCEUsbMemoryRead { Count = (byte)part }.Send(adapter), ct).ConfigureAwait(false);
                if (data.Length < part) throw CutShort(cab);
                bytes.AddRange(data.Take(part));
            }
            return bytes.ToArray();
        }
        var address = CabPages + cab * PageSize + offset;
        var read = count == 1
            ? await ReadAsync(cab, adapter => new NCEReadMemory1 { Address = address }.Send(adapter), ct).ConfigureAwait(false)
            : await ReadAsync(cab, adapter => new NCEReadMemory16 { Address = address }.Send(adapter), ct).ConfigureAwait(false);
        if (read.Length < (count == 1 ? 1 : 16)) throw CutShort(cab);
        return read.Take(count).ToArray();
    }

    private async Task<byte[]> ReadAsync(int cab, Func<IAdapter, ICmdResult> send, CancellationToken ct) {
        try {
            return (await RunCommandAsync($"cab {cab} memory", station => send(station.Adapter ?? throw new IOException("no adapter")),
                reportFailure: false, ct: ct, faultOnFailure: false).ConfigureAwait(false)).Data ?? [];
        } catch (Exception ex) when (Unanswered(ex)) {
            throw ScanNoAnswer(cab, ex);
        }
    }

    /// <summary>A read that failed on the way (no answer, an answer refused, the port gone), not the scan being cancelled.</summary>
    private static bool Unanswered(Exception ex) => ex is NceCommandException || IsAdapterFailure(ex);

    private static PluginRefusedException ScanNoAnswer(int cab, Exception ex) => new($"the command station did not answer for cab {cab} ({Innermost(ex).Message}): try again");

    private static Exception Innermost(Exception ex) => ex is NceCommandException || ex.InnerException is null ? ex : Innermost(ex.InnerException);

    private static PluginRefusedException CutShort(int cab) => new($"the command station's answer for cab {cab} was cut short: try again");
}
