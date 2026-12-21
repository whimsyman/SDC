using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;

public class ProtocolTests
{
    private static byte[] Report()
    {
        byte[] data = new byte[64];
        data[0] = 1; data[2] = 9; data[3] = 64;
        return data;
    }

    public static TheoryData<DeckButton, int> PhysicalButtons => new()
    {
        { DeckButton.R2,0 }, { DeckButton.L2,1 }, { DeckButton.R1,2 }, { DeckButton.L1,3 },
        { DeckButton.Y,4 }, { DeckButton.B,5 }, { DeckButton.X,6 }, { DeckButton.A,7 },
        { DeckButton.Up,8 }, { DeckButton.Right,9 }, { DeckButton.Left,10 }, { DeckButton.Down,11 },
        { DeckButton.View,12 }, { DeckButton.Steam,13 }, { DeckButton.Menu,14 },
        { DeckButton.L5,15 }, { DeckButton.R5,16 }, { DeckButton.LeftPadClick,17 }, { DeckButton.RightPadClick,18 },
        { DeckButton.LeftPadTouch,19 }, { DeckButton.RightPadTouch,20 }, { DeckButton.L3,22 }, { DeckButton.R3,26 },
        { DeckButton.L4,41 }, { DeckButton.R4,42 }, { DeckButton.LeftStickTouch,46 }, { DeckButton.RightStickTouch,47 },
        { DeckButton.QuickAccess,50 }
    };

    [Theory, MemberData(nameof(PhysicalButtons))]
    public void SinglePhysicalBitDoesNotLightOtherControls(DeckButton expected, int offset)
    {
        var bytes = Report();
        bytes[8 + offset/8] = (byte)(1 << offset%8);
        Assert.True(DeckProtocol.TryRead(bytes,out var state));
        Assert.Equal(expected, state.Buttons);
        Assert.True(DeckProtocol.TryRead([0,..bytes], out var windows));
        Assert.Equal(state,windows);
        Assert.True(Profile.DefaultButtons().ContainsKey(expected));
    }

    [Fact]
    public void RejectsTruncatedOversizedAndForeignInput()
    {
        var bytes = Report();
        for (int i=0; i<64; i++) Assert.False(DeckProtocol.TryRead(bytes.AsSpan(0,i),out _));
        Assert.False(DeckProtocol.TryRead([1,..bytes],out _));
        Assert.False(DeckProtocol.TryRead([0,0,..bytes],out _));
        for (int i=0; i<4; i++)
        {
            var invalid = Report();
            invalid[i]++;
            Assert.False(DeckProtocol.TryRead(invalid,out _));
        }
    }

    [Fact]
    public void DecodesBothSticksPadsPressureMotionAndAnalogTriggers()
    {
        var bytes = Report();
        void Set(int index, short value) => BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(index), value);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 0xF1234567);
        Set(16,32767); Set(18,-32768); Set(20,0); Set(22,32767);
        Set(24,16384); Set(26,-8192); Set(28,-16384);
        Set(30,-16384); Set(32,8192); Set(34,16384);
        Set(44,32767); Set(46,16384);
        Set(48,-32768); Set(50,32767); Set(52,32767); Set(54,-32768);
        Set(56,8192); Set(58,32767);
        Assert.True(DeckProtocol.TryRead(bytes,out var state));
        Assert.Equal(0xF1234567u,state.Sequence);
        Assert.Equal(new Vector2(1,-1),state.LeftPad);
        Assert.Equal(Vector2.UnitY,state.RightPad);
        Assert.Equal(new Vector3(1,-1,.5f),state.Accel);
        Assert.Equal(new Vector3(-1000,1000,-500),state.Gyro);
        Assert.Equal(1,state.LeftTrigger);
        Assert.Equal(.5f,state.RightTrigger,3);
        Assert.Equal(new Vector2(-1,1),state.LeftStick);
        Assert.Equal(new Vector2(1,-1),state.RightStick);
        Assert.Equal(.25f,state.LeftPressure,3); Assert.Equal(1,state.RightPressure);
    }

    [Fact]
    public void WatchdogCommandsArePaddedAndReversible()
    {
        Assert.Equal(0x81,DeckProtocol.ClearDesktopButtons()[1]);
        Assert.Equal(0x85,DeckProtocol.RestoreDesktopButtons()[1]);
        Assert.Equal(0x8e,DeckProtocol.RestoreDesktopSettings()[1]);
        var bytes = DeckProtocol.DisableDesktopMouse();
        Assert.Equal(65,bytes.Length);
        Assert.Equal(new byte[]{0,0x87,9,24,0,0,7,7,0,8,7,0},bytes[..12]);
        Assert.All(bytes[12..],x=>Assert.Equal(0,x));
        var rumble = DeckProtocol.Rumble(0x1234,0xabcd);
        Assert.Equal(new byte[]{0,0xeb,9,0,0,0,0x34,0x12,0xcd,0xab,2,0},rumble[..12]);
        Assert.All(rumble[12..],x=>Assert.Equal(0,x));
    }

    [Fact]
    public void NativeGamepadLayoutsMatchWindowsX64Abi()
    {
        static int At<T>(string name) => Marshal.OffsetOf<T>(name).ToInt32();
        Assert.Equal(20, Marshal.SizeOf<XboxReport>());
        Assert.Equal(6, At<XboxReport>("LX")); Assert.Equal(12, At<XboxReport>("RY"));
        Assert.Equal(34, Marshal.SizeOf<DualShockReport>());
        Assert.Equal(10, At<DualShockReport>("X1")); Assert.Equal(16, At<DualShockReport>("X2"));
        Assert.Equal(22, At<DualShockReport>("GX")); Assert.Equal(32, At<DualShockReport>("AZ"));
        Assert.Equal(36, Marshal.SizeOf<DualSenseReport>());
        Assert.Equal(12, At<DualSenseReport>("X1")); Assert.Equal(17, At<DualSenseReport>("Track1"));
        Assert.Equal(23, At<DualSenseReport>("Track2")); Assert.Equal(24, At<DualSenseReport>("GX"));
    }

    [Theory]
    [InlineData(DeckButton.X,0x4000,0x10)]
    [InlineData(DeckButton.A,0x1000,0x20)]
    [InlineData(DeckButton.B,0x2000,0x40)]
    [InlineData(DeckButton.Y,0x8000,0x80)]
    [InlineData(DeckButton.R3,0x80,0x8000)]
    [InlineData(DeckButton.L3,0x40,0x4000)]
    [InlineData(DeckButton.Menu,0x10,0x2000)]
    [InlineData(DeckButton.View,0x20,0x1000)]
    [InlineData(DeckButton.L4,0x4000,0x10)]
    [InlineData(DeckButton.R4,0x1000,0x20)]
    [InlineData(DeckButton.L5,0x8000,0x80)]
    [InlineData(DeckButton.R5,0x2000,0x40)]
    public void FacePositionIsPreserved(DeckButton key, int xbox, int ps)
    {
        var frame = new Mapper().Map(new DeckState { Buttons = key }, new Profile(), .004f);
        var reports = new PlayStationReports();
        Assert.Equal((uint)xbox,XboxReport.From(frame).Buttons);
        Assert.Equal((uint)ps,reports.DualSense(frame).Buttons);
        Assert.Equal(ps,reports.DualShock(frame).Buttons);
        Assert.Equal(Vector2.Zero,frame.RightStick);
    }

    [Theory]
    [InlineData(0,8)] [InlineData(1,0)] [InlineData(9,1)] [InlineData(8,2)]
    [InlineData(10,3)] [InlineData(2,4)] [InlineData(6,5)] [InlineData(4,6)] [InlineData(5,7)]
    public void PsDirectionsMatchNativeBitmaskAndUsbHat(int buttons, int hat)
    {
        var f = new MappedFrame {Buttons=(PadButtons)buttons | PadButtons.A};
        var reports = new PlayStationReports();
        Assert.Equal(buttons,reports.DualSense(f).DPad);
        Assert.Equal(buttons,reports.DualShock(f).DPad);
        var raw = new byte[63];
        reports.WriteDualShockUsb(f,raw,.004f);
        Assert.Equal(hat | 0x20,raw[4]);
        Assert.Equal(new byte[]{128,128,128,128},raw[..4]);
    }

    [Fact]
    public void EndpointsYDirectionAnalogTriggersAndMotion()
    {
        var f = new MappedFrame
        {
            LeftStick = new(-1,1), RightStick = new(1,-1), LeftTrigger = .5f,RightTrigger=1,
            Accel = new(1,0,-1), Gyro = new(2,-4,3000), TouchClick = true, Mic = true, Buttons=PadButtons.Guide
        };
        var xbox = XboxReport.From(f);
        Assert.Equal(-32768,xbox.LX); Assert.Equal(32767,xbox.LY);
        Assert.Equal(32767,xbox.RX); Assert.Equal(-32768,xbox.RY);
        Assert.Equal(128,xbox.LT); Assert.Equal(255,xbox.RT);
        var reports = new PlayStationReports();
        var ds = reports.DualSense(f);
        Assert.Equal(-128,ds.LY); Assert.Equal(127,ds.RY);
        Assert.Equal(32,ds.GX); Assert.Equal(-64,ds.GY); Assert.Equal(32767,ds.GZ);
        Assert.Equal(8192,ds.AX); Assert.Equal(-8192,ds.AZ);
        Assert.Equal(0x70c00u,ds.Buttons); Assert.Equal(0xc03,reports.DualShock(f).Buttons);
        var raw = new byte[63];
        reports.WriteDualShockUsb(f,raw,.004f);
        Assert.Equal(750, BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(9)));
        Assert.Equal(-64,BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan(14)));
        Assert.Throws<ArgumentException>(()=>reports.WriteDualShockUsb(f,new byte[64],.004f));
    }

    [Fact]
    public void ContactsAreDistinctAndPersistUntilReleased()
    {
        var reports = new PlayStationReports();
        var frame = new MappedFrame {LeftTouch=Vector2.Zero, RightTouch=Vector2.One};
        var a=reports.DualSense(frame); var b=reports.DualSense(frame);
        Assert.Equal(a.Track1,b.Track1); Assert.Equal(a.Track2,b.Track2);
        Assert.NotEqual(a.Track1,a.Track2); Assert.Equal(1919,a.X2); Assert.Equal(1079,a.Y2);
        var bytes=new byte[63]; reports.WriteDualShockUsb(frame,bytes,.004f);
        Assert.Equal(1,bytes[32]);
        Assert.Equal(0,bytes[34]&128); Assert.Equal(0,bytes[38]&128);
        Assert.Equal(1919,bytes[39]|((bytes[40]&15)<<8));
        Assert.Equal(941,(bytes[40]>>4)|(bytes[41]<<4));
        reports.WriteDualShockUsb(default,bytes,.004f);
        Assert.Equal(128,bytes[34]&128); Assert.Equal(128,bytes[38]&128);
        var c=reports.DualSense(frame); Assert.NotEqual(a.Track1,c.Track1);
    }
}
