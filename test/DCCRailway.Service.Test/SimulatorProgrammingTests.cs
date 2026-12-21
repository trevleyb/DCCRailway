using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>The simulator's decoder on its programming track, and the CVs it keeps per loco on the main.</summary>
[TestFixture]
public class SimulatorProgrammingTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);
    private const string NoDecoder = "no decoder on the programming track";

    private static async Task<SimulatorConnection> Connected() {
        var sim = new SimulatorConnection(new ConnectionConfig { Name = "sim", Plugin = "Simulator" }, Logger.None, new CountingTimeProvider());
        await sim.ConnectAsync();
        return sim;
    }

    private static IProgrammingService Programming(SimulatorConnection sim) => sim.GetService<IProgrammingService>();

    [Test]
    public async Task The_default_decoder_reads_address_3() {
        await using var sim = await Connected();

        var results = await Programming(sim).ReadCvsAsync([1, 29, 500], null).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(1, 3, null), new CvResult(29, 6, null), new CvResult(500, 0, null) }));
    }

    [Test]
    public async Task A_write_is_read_back() {
        await using var sim = await Connected();

        var written = await Programming(sim).WriteCvsAsync([new CvValue(1, 44)], null).WaitAsync(Wait);
        var read = await Programming(sim).ReadCvsAsync([1], null).WaitAsync(Wait);

        Assert.That(written, Is.EqualTo(new[] { new CvResult(1, 44, null) }));
        Assert.That(read, Is.EqualTo(new[] { new CvResult(1, 44, null) }));
    }

    [Test]
    public async Task With_no_decoder_each_cv_says_so() {
        await using var sim = await Connected();
        sim.GetService<ISimulatorControl>().SetProgrammingDecoder(null);

        var read = await Programming(sim).ReadCvsAsync([1], null).WaitAsync(Wait);
        var written = await Programming(sim).WriteCvsAsync([new CvValue(1, 5)], null).WaitAsync(Wait);

        Assert.That(read, Is.EqualTo(new[] { new CvResult(1, null, NoDecoder) }));
        Assert.That(written, Is.EqualTo(new[] { new CvResult(1, null, NoDecoder) }));
    }

    [Test]
    public async Task A_decoder_put_on_the_track_is_the_one_read() {
        await using var sim = await Connected();
        sim.GetService<ISimulatorControl>().SetProgrammingDecoder(new Dictionary<int, byte> { [1] = 17 });

        var read = await Programming(sim).ReadCvsAsync([1, 29], null).WaitAsync(Wait);

        Assert.That(read, Is.EqualTo(new[] { new CvResult(1, 17, null), new CvResult(29, 0, null) }));
    }

    [Test]
    public async Task A_main_write_lands_on_that_loco() {
        await using var sim = await Connected();
        var control = sim.GetService<ISimulatorControl>();

        var results = await Programming(sim).WriteCvsOnMainAsync(new DCCAddress(3, DCCAddressType.Short), [new CvValue(3, 12)], null).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(3, 12, null) }));
        Assert.That(control.MainCvs(new DCCAddress(3, DCCAddressType.Short))[3], Is.EqualTo(12));
        Assert.That(control.MainCvs(new DCCAddress(4, DCCAddressType.Short)), Is.Empty);
        Assert.That(control.MainCvs(new DCCAddress(3, DCCAddressType.Long)), Is.Empty);
    }

    [Test]
    public async Task Programming_does_not_change_the_simulators_power() {
        await using var sim = await Connected();
        await sim.SetPowerAsync(true).WaitAsync(Wait);

        await Programming(sim).ReadCvsAsync([1], null).WaitAsync(Wait);

        Assert.That(sim.PowerOn, Is.True);
    }

    [Test]
    public async Task Progress_hears_every_cv_in_order() {
        await using var sim = await Connected();
        var heard = new List<int>();

        await Programming(sim).ReadCvsAsync([8, 7, 1], new Collect(heard)).WaitAsync(Wait);

        lock (heard) Assert.That(heard, Is.EqualTo(new[] { 8, 7, 1 }));
    }

    [Test]
    public void The_default_decoder_is_a_typical_new_decoder() =>
        Assert.That(SimulatorConnection.DefaultDecoder, Is.EquivalentTo(new Dictionary<int, byte> {
            [1] = 3, [7] = 1, [8] = 13, [17] = 192, [18] = 3, [29] = 6
        }));

    private sealed class Collect(List<int> into) : IProgress<CvResult> {
        public void Report(CvResult value) {
            lock (into) into.Add(value.Cv);
        }
    }
}
