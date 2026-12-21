using static System.Buffers.Binary.BinaryPrimitives;

public sealed class LegacyEffectTests
{
    private readonly LegacyEffects _effects = new();

    private byte[] Feature(byte code)
    {
        var result = new byte[5];
        Assert.Equal(result.Length, _effects.Feature(code, result));
        return result;
    }

    private byte Create(int type, int duration = 500, int delay = 0, int trigger = 0)
    {
        Assert.True(_effects.Write([LegacyEffects.Create, (byte)type, 0, 0], 0));
        var response = Feature(LegacyEffects.Load);
        Assert.Equal(1, response[2]);
        var id = response[1];
        byte[] parameters = [LegacyEffects.Effect, id, (byte)type, 0, 0, 0, 0, 0, 0, 255, (byte)trigger, 4, 0, 0, 0, 0, 0, 0];
        WriteUInt16LittleEndian(parameters.AsSpan(3), (ushort)duration);
        WriteUInt16LittleEndian(parameters.AsSpan(16), (ushort)delay);
        Assert.True(_effects.Write(parameters, 0));
        return id;
    }

    private void Start(byte id, int loops = 1, byte mode = 1) =>
        Assert.True(_effects.Write([LegacyEffects.Operation, id, mode, (byte)loops], 0));

    [Fact]
    public void PoolIsBoundedAndReleasesSlots()
    {
        var pool = Feature(LegacyEffects.Pool);
        Assert.Equal(1, pool[4]);
        for (int i = 1; i <= pool[3]; i++) Assert.Equal(i, Create(1));
        _effects.Write([LegacyEffects.Create, 3], 0);
        Assert.Equal(new byte[] { LegacyEffects.Load, 0, 2, 0, 0 }, Feature(LegacyEffects.Load));
        _effects.Write([LegacyEffects.Free, 7], 0);
        Assert.Equal(7, Create(4));
        _effects.Write([LegacyEffects.Control, 4], 0);
        Assert.Equal(1, Create(1));
        Assert.False(_effects.Write([LegacyEffects.Constant, 32, 0, 0], 0));
        Assert.False(_effects.Write([LegacyEffects.Effect, 1], 0));
        Assert.False(_effects.Write([LegacyEffects.Operation], 0));
    }

    [Fact]
    public void DirectInputStateExposesPowerSwitchesAndFollowsDeviceCommands()
    {
        Span<byte> state = stackalloc byte[3];
        Assert.True(_effects.StateReport(state, true));
        Assert.Equal(0x1e, state[1]);
        _effects.Write([LegacyEffects.Control, 5], 10);
        Assert.True(_effects.StateReport(state));
        Assert.Equal(0x1f, state[1]);
        _effects.Write([LegacyEffects.Control, 6], 20);
        _effects.Write([LegacyEffects.Control, 2], 30);
        Assert.True(_effects.StateReport(state));
        Assert.Equal(0x1c, state[1]);
        _effects.Write([LegacyEffects.Control, 1], 40);
        Assert.True(_effects.StateReport(state));
        Assert.Equal(0x1e, state[1]);
    }

    [Fact]
    public void WindowsStyleConstantForceGatesAndExpiresCorrectly()
    {
        byte id = Create(1, 300, 80);
        Assert.True(_effects.Write([LegacyEffects.Constant, id, 0x10, 0x27], 0));
        Start(id, 2);
        Assert.False(_effects.Read(79).Active);
        Assert.Equal(new MotorLevels(255, 255), _effects.Read(80));
        _effects.Write([LegacyEffects.Gain, 100], 140);
        Assert.Equal(new MotorLevels(100, 100), _effects.Read(150));
        _effects.Write([LegacyEffects.Control, 5], 160);
        Assert.False(_effects.Read(400).Active);
        _effects.Write([LegacyEffects.Control, 6], 560);
        Assert.True(_effects.Read(1079).Active);
        Assert.False(_effects.Read(1080).Active);
        Span<byte> state = stackalloc byte[3];
        Assert.True(_effects.StateReport(state));
        Assert.Equal(0, state[2] & 1);
        Assert.False(_effects.StateReport(state));
    }

    [Fact]
    public void EnvelopeRampTriggerSoloAndDeviceMuteAreIndependent()
    {
        var a = Create(2, 1000);
        _effects.Write([LegacyEffects.Ramp, a, 0, 0, 0x10, 0x27], 0);
        _effects.Write([LegacyEffects.Envelope, a, 0, 0, 0, 0, 0, 0, 200, 0], 0);
        Start(a);
        Assert.Equal(128, _effects.Read(500).Left);
        Assert.Equal(115, _effects.Read(900).Left);
        var b = Create(1, 100, trigger: 2);
        _effects.Write([LegacyEffects.Constant, b, 0x88, 0x13], 0);
        Start(b, mode: 2);
        Assert.False(_effects.Read(910).Active);
        Assert.Equal(128, _effects.Read(911, 2).Right);
        Assert.False(_effects.Read(1011, 2).Active);
        _effects.Read(1100, 0);
        Assert.Equal(128, _effects.Read(1120, 2).Right);
        _effects.Write([LegacyEffects.Control, 2], 1121);
        Assert.False(_effects.Read(1122, 2).Active);
    }

    [Fact]
    public void UnrefreshedInfiniteEffectCannotStickAfterAGameStopsResponding()
    {
        byte id = Create(1, 65535);
        _effects.Write([LegacyEffects.Constant, id, 0x10, 0x27], 0);
        Start(id);
        Assert.True(_effects.Read(11000).Active);
        _effects.Write([LegacyEffects.Constant, id, 0x55, 0x19], 11500);
        Assert.True(_effects.Read(13000).Active);
        Assert.False(_effects.Read(23500).Active);
    }

    [Theory]
    [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    public void FastPeriodicEffectsDoNotAliasToSilence(int type)
    {
        byte id = Create(type);
        _effects.Write([LegacyEffects.Periodic, id, 0x88, 0x13, 0, 0, 0, 0, 20, 0], 0);
        Start(id);
        for (int i = 0; i < 500; i += 50) Assert.Equal(128, _effects.Read(i).Left);
        _effects.Stop();
        Assert.False(_effects.Read(451).Active);
    }
}
