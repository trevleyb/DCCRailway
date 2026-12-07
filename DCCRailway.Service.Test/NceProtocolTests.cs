using DCCRailway.Common.Types;
using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.NCE;
using DCCRailway.Controller.NCE.Actions.Commands;
using DCCRailway.Controller.NCE.Connections;
using DCCRailway.Service.Test.Fakes;
using Serilog;

namespace DCCRailway.Service.Test;

[TestFixture]
public class NceProtocolTests {
    private FakeAdapter _fake = null!;
    private NcePowerCab _cab = null!;

    [SetUp]
    public void SetUp() {
        _fake = new FakeAdapter();
        _cab = new NcePowerCab(Serilog.Core.Logger.None) { Adapter = _fake };
    }

    private static readonly DCCAddress Loco = new(3, DCCAddressType.Short);

    [Test]
    public void Speed_Forward128() {
        var cmd = (NCELocoSetSpeed)_cab.CreateCommand<ICmdLocoSetSpeed>()!;
        cmd.Address = Loco; cmd.Speed = new DCCSpeed(50); cmd.Direction = DCCDirection.Forward; cmd.SpeedSteps = DCCProtocol.DCC128;
        cmd.Execute();
        Assert.That(_fake.Sent.Single(), Is.EqualTo(new byte[] { 0xA2, Loco.HighAddress, Loco.LowAddress, 0x04, 50 }));
    }

    [Test]
    public void Speed_Reverse128() {
        var cmd = (NCELocoSetSpeed)_cab.CreateCommand<ICmdLocoSetSpeed>()!;
        cmd.Address = Loco; cmd.Speed = new DCCSpeed(50); cmd.Direction = DCCDirection.Reverse; cmd.SpeedSteps = DCCProtocol.DCC128;
        cmd.Execute();
        Assert.That(_fake.Sent.Single(), Is.EqualTo(new byte[] { 0xA2, Loco.HighAddress, Loco.LowAddress, 0x03, 50 }));
    }

    [Test]
    public void EStop_Forward() {
        var cmd = (NCELocoStop)_cab.CreateCommand<ICmdLocoStop>()!;
        cmd.Address = Loco; cmd.Direction = DCCDirection.Forward;
        cmd.Execute();
        Assert.That(_fake.Sent.Single(), Is.EqualTo(new byte[] { 0xA2, Loco.HighAddress, Loco.LowAddress, 0x06, 0x00 }));
    }

    [Test]
    public void Function_F0On() {
        var cmd = (NCELocoSetFunction)_cab.CreateCommand<ICmdLocoSetFunction>()!;
        cmd.Address = Loco; cmd.Function = 0; cmd.State = true;
        cmd.Execute();
        Assert.That(_fake.Sent.Single(), Is.EqualTo(new byte[] { 0xA2, Loco.HighAddress, Loco.LowAddress, 0x07, 0x10 }));
    }

    private byte[] SendTurnout(DCCTurnoutState state) {
        var cmd = (NCETurnoutSet)_cab.CreateCommand<ICmdTurnoutSet>()!;
        cmd.Address = new DCCAddress(12, DCCAddressType.Accessory); cmd.State = state;
        cmd.Execute();
        return _fake.Sent.Single();
    }

    [Test] public void Turnout_Closed_Sends03() => Assert.That(SendTurnout(DCCTurnoutState.Closed)[^2], Is.EqualTo(0x03));
    [Test] public void Turnout_Thrown_Sends04() => Assert.That(SendTurnout(DCCTurnoutState.Thrown)[^2], Is.EqualTo(0x04));

    // NCE: 03 = normal, 04 = reverse. DCCAccessoryState.Off == Normal == 0, On == Reversed == 1.
    // (Brief's test name said On->03/Off->04; the brief's Step 3 and the enum values require Off->03, On->04.)
    [Test]
    public void Accessory_Off_Sends03_On_Sends04() {
        var cmd = (NCEAccySetState)_cab.CreateCommand<ICmdAccySetState>()!;
        cmd.Address = new DCCAddress(12, DCCAddressType.Accessory);
        cmd.State = DCCAccessoryState.Off; cmd.Execute();
        cmd.State = DCCAccessoryState.On; cmd.Execute();
        Assert.Multiple(() => {
            Assert.That(_fake.Sent[0][^2], Is.EqualTo(0x03));
            Assert.That(_fake.Sent[1][^2], Is.EqualTo(0x04));
        });
    }

    [Test]
    public void SignalAspect5() {
        var cmd = (NCESignalSetAspect)_cab.CreateCommand<ICmdSignalSetAspect>()!;
        cmd.Address = new DCCAddress(12, DCCAddressType.Accessory); cmd.Aspect = 5;
        cmd.Execute();
        var a = cmd.Address;
        Assert.That(_fake.Sent.Single(), Is.EqualTo(new byte[] { 0xAD, a.HighAddress, a.LowAddress, 0x05, 5 }));
    }

    [Test]
    public void PowerOn_Sends89() {
        _cab.CreateCommand<ICmdPowerSetOn>()!.Execute();
        Assert.That(_fake.Sent.Single(), Is.EqualTo(new byte[] { 0x89 }));
    }

    [Test]
    public void PowerOff_Sends8B() {
        _cab.CreateCommand<ICmdPowerSetOff>()!.Execute();
        Assert.That(_fake.Sent.Single(), Is.EqualTo(new byte[] { 0x8B }));
    }

    [Test]
    public void AiuRead_SendsCab() {
        _fake.Reply = _ => [0x3F, 0xFF];
        var cmd = (NCEAIURead)_cab.CreateCommand<ICmdAiuRead>()!;
        cmd.Cab = 4;
        var result = cmd.Execute();
        Assert.Multiple(() => {
            Assert.That(_fake.Sent.Single(), Is.EqualTo(new byte[] { 0x9B, 4 }));
            Assert.That(result.Success, Is.True);
            Assert.That(result.Data, Is.EqualTo(new byte[] { 0x3F, 0xFF }));
        });
    }

    [Test] public void AiuDecoder_NoneActive() => Assert.That(AiuDecoder.Decode([0x3F, 0xFF]), Is.EqualTo(new bool[14]));

    [Test]
    public void AiuDecoder_Pin5() {
        var d = AiuDecoder.Decode([0x3F, 0xEF]);
        Assert.That(Enumerable.Range(0, 14).Where(i => d[i]), Is.EqualTo(new[] { 4 }));
    }

    [Test]
    public void AiuDecoder_Pin12() {
        var d = AiuDecoder.Decode([0x37, 0xFF]);
        Assert.That(Enumerable.Range(0, 14).Where(i => d[i]), Is.EqualTo(new[] { 11 }));
    }

    [Test] public void AiuDecoder_ShortReply_Throws() => Assert.Throws<ArgumentException>(() => AiuDecoder.Decode([0x3F]));
}
