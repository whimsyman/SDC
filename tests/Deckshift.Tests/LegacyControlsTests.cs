using System.Numerics;
using System.Text.Json;

public sealed class LegacyControlsTests
{
    [Fact]
    public void PS3AnalogTriggersRespectTheConfiguredDigitalThreshold()
    {
        var p = ViceCityProfiles.Create(VicePreset.PS3);
        p.LeftTrigger.Press = 80;
        p.RightTrigger.Press = 40;
        var report = new byte[9];
        new LegacyReport(p.Output).Encode(new Mapper().Map(new DeckState { LeftTrigger = .6f, RightTrigger = .6f }, p, .004f), report);
        Assert.Equal(32, report[0]);
        Assert.Equal(report[7], report[8]);
        Assert.InRange(report[7], (byte)150, (byte)155);
    }

    [Theory]
    [InlineData(OutputKind.PlayStation2, 7)]
    [InlineData(OutputKind.PlayStation3, 9)]
    public void ClassicGamepadsHaveIndependentAxesAndPov(OutputKind output, int length)
    {
        var p = new Profile { Output = output };
        Assert.True(p.PlayStation && p.Virtual && p.ClassicPad && !p.Touchpad);
        Assert.Equal(PadMode.Off, p.EffectivePad(true));
        Assert.Equal(PadMode.Off, p.EffectivePad(false));
        p.GuardPadTouches = false;
        Assert.Equal(PadMode.DPad, p.EffectivePad(true));
        Assert.Equal(PadMode.RightStick, p.EffectivePad(false));
        Assert.Equal(ActionId.L3, p.Binding(DeckButton.LeftPadClick));
        Assert.Equal(ActionId.R3, p.Binding(DeckButton.RightPadClick));
        var legacy = new LegacyReport(output);
        Assert.Equal(length, legacy.Length);
        Assert.Equal(41, legacy.Descriptor(2, 0).Length);
        Assert.Equal(legacy.Descriptor(0x22, 0).Length, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(legacy.Descriptor(0x21, 0)[7..]));
        var report = new byte[legacy.Length];
        legacy.Encode(default, report);
        Assert.Equal(new byte[] { 0, 0, 8, 128, 128, 128, 128 }, report[..7]);
        var frame = new MappedFrame
        {
            Buttons = PadButtons.Guide | PadButtons.View | PadButtons.Menu | PadButtons.Left | PadButtons.Up,
            LeftTrigger = .5f, RightTrigger = .1f,
            LeftStick = new(-1, 1), RightStick = new(1, -1)
        };
        legacy.Encode(frame, report);
        Assert.Equal(new byte[] { 16, 19, 7, 0, 0, 255, 255 }, report[..7]);
        if (length == 9) Assert.Equal(new byte[] { 128, 26 }, report[7..]);
    }

    [Theory]
    [InlineData(DeckButton.B, 1)]
    [InlineData(DeckButton.A, 2)]
    [InlineData(DeckButton.X, 3)]
    [InlineData(DeckButton.Y, 4)]
    [InlineData(DeckButton.L2, 5)]
    [InlineData(DeckButton.R2, 6)]
    [InlineData(DeckButton.L1, 7)]
    [InlineData(DeckButton.R1, 8)]
    [InlineData(DeckButton.View, 9)]
    [InlineData(DeckButton.Menu, 10)]
    [InlineData(DeckButton.L3, 11)]
    [InlineData(DeckButton.R3, 12)]
    public void JoypadIndicesMatchClassicBindingOrder(DeckButton button, int ordinal)
    {
        foreach (var preset in new[] { VicePreset.PS2, VicePreset.PS3 })
        {
            var profile = ViceCityProfiles.Create(preset);
            var encoder = new LegacyReport(profile.Output);
            var packet = new byte[encoder.Length];
            var state = new DeckState { Buttons = button, LeftTrigger = button == DeckButton.L2 ? .8f : 0,
                RightTrigger = button == DeckButton.R2 ? .9f : 0 };
            encoder.Encode(new Mapper().Map(state, profile, .004f), packet);
            Assert.Equal(1 << (ordinal - 1), packet[0] | packet[1] << 8);
        }
    }

    [Fact]
    public void ViceCityProfilesRoundTripAndLinkTheRightEdition()
    {
        var settings = new AppSettings();
        settings.Validate();
        var normal = settings.Selected;
        var original = ViceCityProfiles.Create(VicePreset.PS2);
        var definitive = ViceCityProfiles.Create(VicePreset.Definitive);
        settings.Profiles.AddRange([original, definitive]);
        settings = SettingsFile.Clone(settings);
        settings.Validate();
        Assert.Equal(original.Id, settings.ForGame("GTA-VC.EXE").Id);
        Assert.Equal(definitive.Id, settings.ForGame("ViceCity.exe").Id);
        Assert.Equal(OutputKind.Xbox360, settings.ForGame("PlayGTAViceCity.exe").Output);
        Assert.Equal(normal.Id, settings.ForGame("explorer.exe").Id);
        settings.LinkGames = false;
        Assert.Equal(normal.Id, settings.ForGame("gta-vc.exe").Id);
        Assert.Equal(InputLayout.SteamDeck, settings.Source.Layout);
    }

    [Fact]
    public void ExistingProfilesStayOnDeckAfterUpgrade()
    {
        var old = JsonSerializer.Deserialize<AppSettings>("""{"Profiles":[{"Name":"My old profile","Output":1}]}""")!;
        old.Validate();
        Assert.False(old.Source.External);
        Assert.Equal(OutputKind.DualShock4, old.Selected.Output);
        Assert.Empty(old.Selected.Driving);
        Assert.False(old.Selected.ViceKeys);
    }

    [Fact]
    public void TriangleTogglesOnceAndR5CorrectsModeWithoutPressingF()
    {
        var p = ViceCityProfiles.Create(VicePreset.PcKeys);
        var mapper = new Mapper();
        MappedFrame Map(DeckButton button) => mapper.Map(new DeckState { Buttons = button }, p, .004f);
        var foot = Map(DeckButton.A | DeckButton.X | DeckButton.B | DeckButton.R1);
        Assert.True(foot.Keys.Has(16) && foot.Keys.Has(32) && foot.Keys.Has(1) && foot.Keys.Has(2));
        var entering = Map(DeckButton.Y);
        Assert.True(entering.Driving && entering.Keys.Has('F'));
        Assert.True(Map(DeckButton.Y).Driving);
        var driving = Map(DeckButton.A | DeckButton.X | DeckButton.L1 | DeckButton.R1);
        Assert.True(driving.Driving && driving.Keys.Has('W') && driving.Keys.Has('S') && driving.Keys.Has('R') &&
            driving.Keys.Has(32) && !driving.Keys.Has(16) && !driving.Keys.Has('F'));
        var reset = Map(DeckButton.R5);
        Assert.False(reset.Driving || reset.Keys.Has('F'));
        Assert.Equal(default, Map(DeckButton.None).Keys);
    }

    [Fact]
    public void TriggersCycleOnceOnFootAndLookWhileDriving()
    {
        var p = ViceCityProfiles.Create(VicePreset.PcKeys);
        var mapper = new Mapper();
        var state = new DeckState { LeftTrigger = .8f, LeftStick = new(.6f, .7f) };
        var foot = mapper.Map(state, p, .004f);
        Assert.True(foot.Keys.Has('W') && foot.Keys.Has('D'));
        Assert.Equal(1, foot.Wheel);
        Assert.Equal(0, mapper.Map(state, p, .004f).Wheel);
        mapper.Map(new DeckState { Buttons = DeckButton.Y }, p, .004f);
        var vehicle = mapper.Map(state with { RightTrigger = 1 }, p, .004f);
        Assert.True(vehicle.Keys.Has('Q') && vehicle.Keys.Has('E') && vehicle.Keys.Has('D'));
        Assert.False(vehicle.Keys.Has('W'));
        Assert.Equal(0, vehicle.Wheel);
    }

    [Theory]
    [InlineData(InputLayout.PS2Triangle, 3, 2, 4, 1)]
    [InlineData(InputLayout.PS2Square, 2, 3, 1, 4)]
    [InlineData(InputLayout.PS2Circle, 2, 1, 3, 4)]
    [InlineData(InputLayout.PS3Buttons, 15, 14, 16, 13)]
    public void PhysicalControllersTranslateFaceButtons(InputLayout layout, int a, int b, int x, int y)
    {
        foreach (var (number, button) in new[] { (a, DeckButton.A), (b, DeckButton.B), (x, DeckButton.X), (y, DeckButton.Y) })
        {
            var frame = ExternalInput.FromHid(layout, 1u << (number - 1), 3, Vector2.UnitX, default);
            Assert.Equal(button | DeckButton.Right | DeckButton.Down, frame.Buttons);
            Assert.Equal(Vector2.UnitX, frame.LeftStick);
        }
    }

    [Fact]
    public void WiredPs3DecodesButtonsAndAnalogTriggerPressure()
    {
        var data = new byte[49];
        Assert.False(ExternalInput.TryPs3Usb(data, out _));
        data[0] = 1;
        Assert.False(ExternalInput.TryPs3Usb(data.AsSpan(0, 20), out _));
        data[2] = 0x30; data[3] = 0x46; data[4] = 1;
        data[6] = 0; data[7] = 255; data[8] = data[9] = 128;
        data[18] = 45; data[19] = 255;
        Assert.True(ExternalInput.TryPs3Usb(data, out var state));
        Assert.Equal(DeckButton.Up | DeckButton.Right | DeckButton.R2 | DeckButton.L1 | DeckButton.A | DeckButton.Steam, state.Buttons);
        Assert.Equal(new Vector2(-1, -1), state.LeftStick);
        Assert.Equal(Vector2.Zero, state.RightStick);
        Assert.Equal(45 / 255f, state.LeftTrigger);
        Assert.Equal(1f, state.RightTrigger);
        data[2] = 0x09;
        Assert.True(ExternalInput.TryPs3Usb(data, out state) && state.Has(DeckButton.QuickAccess));
        Assert.False(state.Has(DeckButton.Menu));
    }
}
