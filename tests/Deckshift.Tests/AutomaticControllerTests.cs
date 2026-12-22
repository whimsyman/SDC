using System.Buffers.Binary;
using System.Text;
using Deckshift.Core;
using Xunit;

namespace Deckshift.Tests;

public class AutomaticControllerTests
{
    // Builds a file in the layout Steam uses today.
    private static byte[] SteamFile(params (uint App, string Name, string Folder, string Support, int[] Categories)[] games)
    {
        string[] keys = ["appinfo", "appid", "common", "name", "type", "controller_support", "category", "config", "installdir",
            .. games.SelectMany(g => g.Categories).Distinct().Select(c => "category_" + c)];
        var names = new List<byte>();
        foreach (var key in keys) { names.AddRange(Encoding.UTF8.GetBytes(key)); names.Add(0); }
        var trees = new List<byte>();
        void Number(uint value) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, value); trees.AddRange(b); }
        void Key(byte type, string key) { trees.Add(type); Number((uint)Array.IndexOf(keys, key)); }
        void Text(string key, string value) { Key(1, key); trees.AddRange(Encoding.UTF8.GetBytes(value)); trees.Add(0); }
        foreach (var game in games)
        {
            trees.AddRange(new byte[20]);
            Key(0, "appinfo"); Key(2, "appid"); Number(game.App);
            Key(0, "common"); Text("name", game.Name); Text("type", "Game");
            if (game.Support.Length > 0) Text("controller_support", game.Support);
            Key(0, "category");
            foreach (int c in game.Categories) { Key(2, "category_" + c); Number(1); }
            trees.Add(8); trees.Add(8);
            Key(0, "config"); Text("installdir", game.Folder); trees.Add(8);
            trees.Add(8); trees.Add(8);
        }
        var file = new List<byte>();
        void Head(uint value) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, value); file.AddRange(b); }
        Head(0x0756442A); file.AddRange(new byte[16]);
        Head(8); Head((uint)keys.Length); Head((uint)names.Count);
        file.AddRange(new byte[12 + 8]);
        file.AddRange(names); file.AddRange(trees);
        return [.. file];
    }

    private static readonly byte[] Sample = SteamFile(
        (304930, "Unturned", "Unturned", "", [1, 2]), (10, "Xbox only", "XboxOnly", "full", [28]),
        (20, "Both pads", "Both", "full", [28, 55, 57]), (30, "PS4 only", "Four", "full", [28, 55]), (40, "Through Steam", "Api", "full", [28, 57, 59]));

    [Fact]
    public void ReadsSteamsOwnListOfControllerSupport()
    {
        var games = SteamGames.Read(Sample).ToDictionary(g => g.App);
        Assert.Equal(5, games.Count);
        Assert.Equal((PadSupport.None, "Unturned"), (games[304930].Pads, games[304930].Folder));
        Assert.Equal((PadSupport.Full, false, false), (games[10].Pads, games[10].PS4, games[10].PS5));
        Assert.True(games[20].PS4 && games[20].PS5);
        Assert.True(games[30].PS4 && !games[30].PS5);
        Assert.False(games[40].PS5);
    }

    [Fact]
    public void DamagedListsNeverHangOrCrash()
    {
        Assert.Empty(SteamGames.Read([]));
        var random = new Random(7);
        for (int i = 0; i < 3000; i++)
        {
            var copy = Sample.ToArray();
            for (int j = 0; j < 1 + i % 5; j++) copy[random.Next(copy.Length)] = (byte)random.Next(256);
            if (i % 3 == 0) copy = copy[..random.Next(copy.Length)];
            try { SteamGames.Read(copy); } catch (InvalidDataException) { }
        }
    }

    [Theory]
    [InlineData(OutputKind.DualSense, 304930u, OutputKind.KeyboardMouse)]
    [InlineData(OutputKind.Xbox360, 304930u, OutputKind.KeyboardMouse)]
    [InlineData(OutputKind.XboxOne, 304930u, OutputKind.KeyboardMouse)]
    [InlineData(OutputKind.DualSense, 10u, OutputKind.Xbox360)]
    [InlineData(OutputKind.DualShock4, 10u, OutputKind.Xbox360)]
    [InlineData(OutputKind.DualSense, 30u, OutputKind.DualShock4)]
    [InlineData(OutputKind.DualSense, 40u, OutputKind.Xbox360)]
    [InlineData(OutputKind.DualSense, 20u, null)]
    [InlineData(OutputKind.DualShock4, 20u, null)]
    [InlineData(OutputKind.XboxOne, 10u, null)]
    [InlineData(OutputKind.XboxOne, 20u, null)]
    [InlineData(OutputKind.PlayStation2, 304930u, null)]
    [InlineData(OutputKind.KeyboardMouse, 10u, null)]
    public void EveryGameGetsAControllerItCanUse(OutputKind selected, uint app, OutputKind? expected)
    {
        var settings = new AppSettings();
        var profile = settings.Selected;
        profile.Output = selected;
        var game = SteamGames.Read(Sample).Single(g => g.App == app);
        var choice = AutoController.Choose(settings, profile, game, "game.exe", false);
        Assert.Equal(expected, choice?.Output);
        if (choice is { } made)
        {
            var built = AutoController.Build(settings, profile, made);
            built.Validate();
            Assert.Equal(made.Output, built.Output);
            Assert.Equal(profile.Rumble, built.Rumble);
            Assert.Equal(selected, profile.Output);
        }
        settings.AutoController = false;
        Assert.Null(AutoController.Choose(settings, profile, game, "game.exe", false));
    }

    [Fact]
    public void GamesOutsideSteamUseTheirOwnFilesAsAHint()
    {
        var settings = new AppSettings();
        settings.Selected.Output = OutputKind.DualSense;
        Assert.Equal(OutputKind.Xbox360, AutoController.Choose(settings, settings.Selected, null, "game.exe", false)?.Output);
        Assert.Null(AutoController.Choose(settings, settings.Selected, null, "game.exe", true));
        Assert.Equal(KeyLayout.Unturned, AutoController.Choose(settings, settings.Selected, null, "Unturned_BE.exe", false)?.Keys);
        // No driver for the replacement, so the selected controller stays.
        Assert.Null(AutoController.Choose(settings, settings.Selected, null, "game.exe", false, _ => false));
    }

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\Unturned\Unturned.exe", "Unturned")]
    [InlineData(@"d:\GAMES\SteamApps\Common\My Game\bin\win64\game.exe", "My Game")]
    [InlineData(@"C:\Windows\explorer.exe", "")]
    [InlineData(@"C:\x\steamapps\common\loose.exe", "")]
    public void FindsTheSteamFolderOfAGame(string path, string folder) => Assert.Equal(folder, InputRouting.SteamFolder(path));

    [Fact]
    public void TheMouseTicksWhileItMovesUnlessSwitchedOff()
    {
        int Count(bool on, bool moving)
        {
            var profile = Profile.Desktop();
            profile.Haptics.PointerTicks = on;
            var mixer = new HapticMixer();
            int ticks = 0;
            for (int i = 0; i < 400; i++)
            {
                var state = new DeckState { Buttons = DeckButton.RightPadTouch, RightPad = new(moving ? MathF.Sin(i / 20f) * .8f : .1f, 0) };
                var frame = new MappedFrame { Pointer = PointerSource.RightPad };
                if (mixer.Step(HapticDevice.SteamDeck, profile, default, state, frame, 1000 + i * 4, true).Levels.Active) ticks++;
            }
            return ticks;
        }
        Assert.InRange(Count(true, true), 5, 200);
        Assert.Equal(0, Count(true, false));
        Assert.Equal(0, Count(false, true));
    }
}

public class XboxOneTests
{
    private static byte[] Report(in XboxReport state)
    {
        var report = new byte[XboxOneProtocol.ReportLength];
        Array.Fill(report, (byte)0xaa);
        XboxOneProtocol.Encode(state, report);
        return report;
    }

    [Theory]
    [InlineData(PadButtons.A, 3, 0x10)] [InlineData(PadButtons.B, 3, 0x20)] [InlineData(PadButtons.X, 3, 0x40)] [InlineData(PadButtons.Y, 3, 0x80)]
    [InlineData(PadButtons.Up, 2, 0x01)] [InlineData(PadButtons.Down, 2, 0x02)] [InlineData(PadButtons.Left, 2, 0x04)] [InlineData(PadButtons.Right, 2, 0x08)]
    [InlineData(PadButtons.L1, 3, 0x01)] [InlineData(PadButtons.R1, 3, 0x02)]
    public void ButtonsUseTheXboxOrder(PadButtons button, int at, int bit)
    {
        var report = Report(XboxReport.From(new MappedFrame { Buttons = button }));
        Assert.Equal((0, 20, bit), (report[0], report[1], report[at]));
        Assert.All(report.Where((_, i) => i > 1 && i != at), value => Assert.Equal(0, value));
    }

    [Fact]
    public void SticksAndTriggersKeepTheirFullRange()
    {
        var p = Report(new XboxReport { LT = 255, RT = 128, LX = short.MinValue, LY = short.MaxValue, RX = 1234, RY = -1234 });
        Assert.Equal((255, 128), (p[4], p[5]));
        Assert.Equal([short.MinValue, short.MaxValue, 1234, -1234], Enumerable.Range(0, 4).Select(i => (int)BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(6 + 2 * i))));
    }

    [Fact]
    public void OnlyVibrationMessagesMoveTheMotors()
    {
        Assert.True(XboxOneProtocol.Vibration([0, 8, 0, 200, 90, 0, 0, 0], out var motors));
        Assert.Equal((200, 90), (motors.Left, motors.Right));
        Assert.True(XboxOneProtocol.Vibration([0, 8, 0, 0, 0, 0, 0, 0], out motors));
        Assert.False(motors.Active);
        Assert.False(XboxOneProtocol.Vibration([1, 3, 6], out _));
        Assert.False(XboxOneProtocol.Vibration([], out _));
        Assert.False(XboxOneProtocol.Vibration([0, 8, 0], out _));
    }

    [Fact]
    public void DescribesItselfTheWayWindowsNeeds()
    {
        var device = XboxOneProtocol.Device;
        Assert.Equal((XboxOneProtocol.Vendor, XboxOneProtocol.Product, XboxOneProtocol.Release),
            (BinaryPrimitives.ReadUInt16LittleEndian(device.AsSpan(8)), BinaryPrimitives.ReadUInt16LittleEndian(device.AsSpan(10)), BinaryPrimitives.ReadUInt16LittleEndian(device.AsSpan(12))));
        // Windows' newer driver claims these. It only shows licensed hardware to games.
        Assert.DoesNotContain(XboxOneProtocol.Product, new ushort[] { 0x02d1, 0x02d2, 0x02dd, 0x02e3, 0x02ea, 0x0b00, 0x0b06, 0x0b0a, 0x0b12 });
        var all = XboxOneProtocol.Configuration;
        Assert.Equal(all.Length, BinaryPrimitives.ReadUInt16LittleEndian(all.AsSpan(2)));
        int at = 0, parts = 0;
        for (; at < all.Length; at += all[at]) parts++;
        Assert.Equal((all.Length, 5), (at, parts));
        Assert.Equal(40, XboxOneProtocol.Compatible.Length);
        Assert.Equal("XUSB10", Encoding.ASCII.GetString(XboxOneProtocol.Compatible, 18, 6));
        Assert.Equal(XboxOneProtocol.Name, Encoding.Unicode.GetString(XboxOneProtocol.Descriptor(3, 2, 1).AsSpan(2)));
        Assert.Equal(XboxOneProtocol.VendorCode, XboxOneProtocol.Descriptor(3, 0xee, 1)[16]);
    }
}
