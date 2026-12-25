using System.Globalization;
using System.Text;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using Serilog;

namespace DCCRailway.Controller.Esu;

/// <summary>
/// An ESU ECoS (or a Märklin Central Station 1, which shares its PC interface) on the network.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Opening asks the ECoS's information and status, and asks to hear its status change; then lists its S88 feedback
/// modules, reads each and asks to hear its changes.</item>
/// <item>A loco is the ECoS's loco object for its address, found in its list (or added to it, as DCC 128 steps), and taken
/// under control with force; control is handed back when the connection closes.</item>
/// <item>Turnouts and lights are switched through the switching manager (<c>set(11, switch[DCC12r])</c>, r thrown or on, g
/// closed or off). The ECoS interface has no signal aspects.</item>
/// <item>Sensors are S88 ports, numbered from 1 across the modules in order.</item>
/// <item>A reply that ends in an error (<c>&lt;END 25 (NERROR_NOCONTROL)&gt;</c>) refuses the command with the ECoS's words.</item>
/// </list>
/// </remarks>
public sealed class EsuConnection : StreamConnection<EcosMessage>,
    IPowerService, IThrottleService, ITurnoutService, ILightService, ISensorService {
    private const int Base = 1, Locos = 10, Switches = 11, Feedback = 26;

    private readonly Lock _sync = new();
    private readonly SemaphoreSlim _locoGate = new(1, 1);
    private readonly Dictionary<int, int> _locos = new();             // loco address → ECoS object id
    private readonly Dictionary<int, (int First, int Ports)> _modules = new(); // S88 module object id → first sensor, ports
    private readonly Dictionary<int, bool> _sensors = new();
    private readonly Dictionary<int, int> _directions = new();          // object id → 0 forward, 1 reverse
    private bool? _power;

    public EsuConnection(ConnectionConfig config, ILogger logger, Func<CancellationToken, Task<Stream>> open, TimeSpan answerTime, TimeProvider? time = null)
        : base(config, logger, open, new EcosFramer(), answerTime, time) {
        RegisterService<IPowerService>(this);
        RegisterService<IThrottleService>(this);
        RegisterService<ITurnoutService>(this);
        RegisterService<ILightService>(this);
        RegisterService<ISensorService>(this);
    }

    protected override string Station => "the ECoS";

    public bool? Power { get { lock (_sync) return _power; } }

    /// <summary>Sends <paramref name="command"/> and waits for its reply.</summary>
    /// <exception cref="PluginRefusedException">no reply, or the reply is an error.</exception>
    private async Task<EcosMessage> CommandAsync(string command, CancellationToken ct) {
        var reply = await RequestAsync(Encoding.ASCII.GetBytes(command + "\n"), m => !m.IsEvent && m.Head == command, command, ct).ConfigureAwait(false);
        if (!reply.Ok) throw new PluginRefusedException($"the ECoS refused {command}: {reply.Text.Trim()} ({reply.Code})");
        return reply;
    }

    protected override async Task OnOpenedAsync(CancellationToken ct) {
        lock (_sync) {
            _locos.Clear();
            _modules.Clear();
        }
        Raise(new ConnectionVersionRead(Name, await VersionAsync(ct).ConfigureAwait(false)));
        var status = await CommandAsync($"get({Base}, status)", ct).ConfigureAwait(false);
        if (status.Value(Base, "status") is { } s) SetPower(s.Equals("GO", StringComparison.OrdinalIgnoreCase));
        await CommandAsync($"request({Base}, view)", ct).ConfigureAwait(false);

        var modules = await CommandAsync($"queryObjects({Feedback}, ports)", ct).ConfigureAwait(false);
        var first = 1;
        foreach (var (id, value) in modules.Values("ports").OrderBy(v => v.Id)) {
            var ports = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p > 0 ? p : 16;
            lock (_sync) _modules[id] = (first, ports);
            first += ports;
            var state = await CommandAsync($"get({id}, state)", ct).ConfigureAwait(false);
            ModuleState(id, state);
            await CommandAsync($"request({id}, view)", ct).ConfigureAwait(false);
        }
    }

    public override async Task<string> VersionAsync(CancellationToken ct = default) {
        var info = await CommandAsync($"get({Base}, info)", ct).ConfigureAwait(false);
        var name = info.Lines.Select(l => l.Split(' ', 2)).FirstOrDefault(p => p.Length == 2 && !p[1].Contains('['))?[1] ?? "ECoS";
        var version = info.Value(Base, "ApplicationVersion");
        return version is null ? name : $"{name} {version}";
    }

    protected override async Task OnStoppingAsync(CancellationToken ct) {
        int[] objects;
        lock (_sync) objects = [.. _locos.Values];
        foreach (var id in objects) {
            try {
                if (Config.StopOnDisconnect) await CommandAsync($"set({id}, stop)", ct).ConfigureAwait(false);
                await CommandAsync($"release({id}, control)", ct).ConfigureAwait(false);
            } catch (PluginRefusedException ex) {
                Logger.Warning("Connection {Connection}: {Reason}", Name, ex.Message);
            }
        }
    }

    protected override void OnMessage(EcosMessage m) {
        if (!m.IsEvent || !int.TryParse(m.Head, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) return;
        if (id == Base && m.Value(Base, "status") is { } status) SetPower(status.Equals("GO", StringComparison.OrdinalIgnoreCase));
        else ModuleState(id, m);
    }

    private void ModuleState(int id, EcosMessage m) {
        if (m.Value(id, "state") is not { } text) return;
        var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits)) return;
        (int First, int Ports) module;
        lock (_sync) if (!_modules.TryGetValue(id, out module)) return;
        for (var port = 0; port < module.Ports; port++) {
            var number = module.First + port;
            var active = (bits & (1 << port)) != 0;
            lock (_sync) {
                if (_sensors.TryGetValue(number, out var was) && was == active) continue;
                _sensors[number] = active;
            }
            Raise(new SensorChanged(Name, number, active));
        }
    }

    private void SetPower(bool on) {
        lock (_sync) {
            if (_power == on) return;
            _power = on;
        }
        Raise(new PowerChanged(Name, on));
    }

    // ---- services ----------------------------------------------------------------------------

    public Task SetPowerAsync(bool on, CancellationToken ct = default) => CommandAsync($"set({Base}, {(on ? "go" : "stop")})", ct);

    public async Task SetSpeedAsync(DCCAddress loco, int speed, DCCDirection direction, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(speed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, 126);
        var id = await LocoAsync(loco, ct).ConfigureAwait(false);
        var dir = direction == DCCDirection.Reverse ? 1 : 0;
        bool turn;
        lock (_sync) {
            turn = !_directions.TryGetValue(id, out var was) || was != dir;
            _directions[id] = dir;
        }
        if (turn) await CommandAsync(string.Create(CultureInfo.InvariantCulture, $"set({id}, dir[{dir}])"), ct).ConfigureAwait(false);
        await CommandAsync(string.Create(CultureInfo.InvariantCulture, $"set({id}, speed[{speed}])"), ct).ConfigureAwait(false);
    }

    public async Task SetFunctionAsync(DCCAddress loco, int function, bool on, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(function);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(function, 31);
        var id = await LocoAsync(loco, ct).ConfigureAwait(false);
        await CommandAsync(string.Create(CultureInfo.InvariantCulture, $"set({id}, func[{function}, {(on ? 1 : 0)}])"), ct).ConfigureAwait(false);
    }

    public async Task EmergencyStopAsync(DCCAddress loco, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        var id = await LocoAsync(loco, ct).ConfigureAwait(false);
        await CommandAsync(string.Create(CultureInfo.InvariantCulture, $"set({id}, stop)"), ct).ConfigureAwait(false);
    }

    public async Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        await SwitchAsync(address, state == DCCTurnoutState.Thrown, ct).ConfigureAwait(false);
        Raise(new TurnoutChanged(Name, address, state));
    }

    public async Task SetLightAsync(int address, bool on, CancellationToken ct = default) {
        await SwitchAsync(address, on, ct).ConfigureAwait(false);
        Raise(new LightChanged(Name, address, on));
    }

    private Task SwitchAsync(int address, bool red, CancellationToken ct) {
        if (address is < 1 or > 2048) throw new ArgumentOutOfRangeException(nameof(address), address, "An accessory address is 1 to 2048.");
        return CommandAsync(string.Create(CultureInfo.InvariantCulture, $"set({Switches}, switch[DCC{address}{(red ? 'r' : 'g')}])"), ct);
    }

    public IReadOnlyDictionary<int, bool> Sensors { get { lock (_sync) return new Dictionary<int, bool>(_sensors); } }

    public bool? GetSensor(int number) { lock (_sync) return _sensors.TryGetValue(number, out var on) ? on : null; }

    /// <summary>The ECoS's object for the loco, found or added, and under this connection's control.</summary>
    private async Task<int> LocoAsync(DCCAddress loco, CancellationToken ct) {
        lock (_sync) if (_locos.TryGetValue(loco.Address, out var known)) return known;
        await _locoGate.WaitAsync(ct).ConfigureAwait(false);
        try {
            lock (_sync) if (_locos.TryGetValue(loco.Address, out var known)) return known;
            var address = loco.Address.ToString(CultureInfo.InvariantCulture);
            var list = await CommandAsync($"queryObjects({Locos}, addr)", ct).ConfigureAwait(false);
            int? id = list.Values("addr").Where(v => v.Value == address).Select(v => (int?)v.Id).FirstOrDefault();
            if (id is null) {
                var made = await CommandAsync($"create({Locos}, addr[{address}], protocol[DCC128], name[\"Loco {address}\"], append)", ct).ConfigureAwait(false);
                id = made.Value(Locos, "id") is { } text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n
                    : throw new PluginRefusedException($"the ECoS did not say which loco it added for address {address}");
            }
            await CommandAsync($"request({id}, control, force)", ct).ConfigureAwait(false);
            lock (_sync) _locos[loco.Address] = id.Value;
            return id.Value;
        } finally {
            _locoGate.Release();
        }
    }
}
