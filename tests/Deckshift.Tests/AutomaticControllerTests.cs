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
    private static byte[] Drain(XboxOneProtocol pad, ref long now) => pad.Next(now) ?? [];

    // Plays the part of Windows from first contact to rumble.
    [Fact]
    public void AnswersWindowsFromFirstContactToVibration()
    {
        var pad = new XboxOneProtocol(0x1234567890ab);
        long now = 1000;
        var hello = Drain(pad, ref now);
        Assert.Equal([0x02, 0x20, 0x01, 28], hello[..4]);
        Assert.Equal(32, hello.Length);
        Assert.Equal((XboxOneProtocol.Vendor, XboxOneProtocol.Product),
            (BinaryPrimitives.ReadUInt16LittleEndian(hello.AsSpan(12)), BinaryPrimitives.ReadUInt16LittleEndian(hello.AsSpan(14))));
        Assert.Null(pad.Next(now + 100));
        Assert.Equal(0x02, pad.Next(now + 500)![0]);

        pad.Receive([0x04, 0x20, 0x07, 0x00]);
        var data = new List<byte>();
        for (int i = 0; ; i++)
        {
            Assert.InRange(i, 0, 5);
            var part = pad.Next(now)!;
            Assert.Equal((0x04, 0x07), (part[0], part[2]));
            Assert.InRange(part.Length, 4, 64);
            int size = part[3] & 0x7f;
            Assert.Equal(6 + size, part.Length);
            int offset = (part[3] & 0x80) == 0 ? part[4] & 0x7f | part[5] << 7 : part[5];
            Assert.Equal(0xa0, part[1] & 0xa0);
            Assert.Equal(i == 0, (part[1] & 0x40) != 0);
            Assert.Equal(i == 0 ? 182 : data.Count, offset);
            if (size == 0) break;
            data.AddRange(part[6..]);
            if ((part[1] & 0x10) == 0) continue;
            Assert.Null(pad.Next(now));
            pad.Receive([0x01, 0x20, 0x07, 0x09, 0, 0x04, 0x20, (byte)data.Count, 0, 0, 0, (byte)(182 - data.Count), 0]);
        }
        Assert.Equal(182, data.Count);
        Assert.Equal(182, BinaryPrimitives.ReadUInt16LittleEndian([.. data[14..16]]));
        Assert.Contains("Windows.Xbox.Input.Gamepad", Encoding.ASCII.GetString([.. data]));

        // Nothing is sent before Windows switches the controller on.
        pad.Submit(new XboxReport { Buttons = 0x1000 });
        Assert.Null(pad.Next(now + 5000));
        pad.Receive([0x05, 0x30, 0x02, 0x01, 0x00]);
        Assert.True(pad.Powered);
        Assert.Equal([0x01, 0x20, 0x02, 0x09, 0x00, 0x05, 0x20, 0x01, 0, 0, 0, 0, 0], pad.Next(now));

        var input = pad.Next(now)!;
        Assert.Equal((18, 0x20, 0x00, 14, 0x10), (input.Length, input[0], input[1], input[3], input[4]));
        Assert.Equal([0x03, 0x20], pad.Next(now)![..2]);
        Assert.Null(pad.Next(now + 100));

        pad.Receive([0x09, 0x00, 0x03, 0x09, 0x00, 0x0f, 0x00, 0x00, 100, 50, 0xff, 0x00, 0xeb]);
        Assert.Equal((255, 127), (pad.Motors.Left, pad.Motors.Right));
        pad.Receive([0x09, 0x00, 0x04, 0x09, 0x00, 0x0f, 0x00, 0x00, 0, 0, 0xff, 0x00, 0xeb]);
        Assert.False(pad.Motors.Active);
        pad.Receive([0x05, 0x20, 0x05, 0x01, 0x04]);
        Assert.False(pad.Powered);
        Assert.Equal(0x02, pad.Next(now + 60000)![0]);
    }

    [Theory]
    [InlineData(PadButtons.A, 4, 0x10)] [InlineData(PadButtons.B, 4, 0x20)] [InlineData(PadButtons.X, 4, 0x40)] [InlineData(PadButtons.Y, 4, 0x80)]
    [InlineData(PadButtons.Up, 5, 0x01)] [InlineData(PadButtons.Down, 5, 0x02)] [InlineData(PadButtons.Left, 5, 0x04)] [InlineData(PadButtons.Right, 5, 0x08)]
    public void ButtonsUseTheXboxOneOrder(PadButtons button, int at, int bit)
    {
        var pad = On();
        pad.Submit(XboxReport.From(new MappedFrame { Buttons = button }));
        var packet = pad.Next(1)!;
        Assert.Equal((0x20, bit), (packet[0], packet[at]));
        Assert.Equal(0, packet[at == 4 ? 5 : 4]);
    }

    [Fact]
    public void SticksAndTriggersKeepTheirFullRange()
    {
        var pad = On();
        pad.Submit(new XboxReport { LT = 255, RT = 128, LX = short.MinValue, LY = short.MaxValue, RX = 1234, RY = -1234 });
        var p = pad.Next(1)!;
        Assert.Equal(1023, BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(6)));
        Assert.Equal(513, BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(8)));
        Assert.Equal(short.MinValue, BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(10)));
        Assert.Equal(short.MaxValue, BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(12)));
        Assert.Equal(1234, BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(14)));
        Assert.Equal(-1234, BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(16)));
        pad.Submit(new XboxReport { Buttons = 1 << 10 });
        Assert.Equal([0x07, 0x20], pad.Next(2)![..2]);
    }

    [Fact]
    public void BrokenPacketsAreIgnored()
    {
        var pad = On();
        var random = new Random(3);
        for (int i = 0; i < 20000; i++)
        {
            var packet = new byte[random.Next(70)];
            random.NextBytes(packet);
            pad.Receive(packet);
            for (int j = 0; j < 8 && pad.Next(i) is { } answer; j++) Assert.InRange(answer.Length, 4, 64);
        }
    }

    private static XboxOneProtocol On()
    {
        var pad = new XboxOneProtocol(1);
        pad.Receive([0x05, 0x20, 0x01, 0x01, 0x00]);
        while (pad.Next(1) != null) { }
        return pad;
    }
}
