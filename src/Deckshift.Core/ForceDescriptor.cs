namespace Deckshift.Core;

// USB Physical Interface Device 1.0, device-managed pool. Advertise the effects that
// LegacyEffects implements. The gamepad input layout stays independent of force reports.
internal static class ForceDescriptor
{
    public static byte[] Build()
    {
        var bytes = new List<byte>(1100);
        const byte output = 0x91, input = 0x81, feature = 0xb1;
        void Put(params ReadOnlySpan<byte> data) => bytes.AddRange(data);
        void Usage(byte id) => Put(0x09, id);
        void Begin(byte usage, byte id)
        {
            Put(0x05, 0x0f, 0x09, usage, 0xa1, 0x02, 0x85, id);
        }
        void End() => Put(0xc0);
        void Field(byte report, byte bits, byte count, int min, int max, byte flags = 2)
        {
            Put(0x16, (byte)min, (byte)(min >> 8), 0x26, (byte)max, (byte)(max >> 8),
                0x36, (byte)min, (byte)(min >> 8), 0x46, (byte)max, (byte)(max >> 8),
                0x75, bits, 0x95, count, report, flags);
        }
        void Byte(byte usage, byte report = output, byte min = 0, byte max = 255)
        {
            Usage(usage);
            Field(report, 8, 1, min, max);
        }
        void Index(byte report = output) => Byte(0x22, report, 1, LegacyEffects.Capacity);
        void Select(byte usage, byte report, params ReadOnlySpan<byte> choices)
        {
            Usage(usage);
            Put(0xa1, 2);
            foreach (byte c in choices) Usage(c);
            Field(report, 8, 1, 1, choices.Length, 0);
            End();
        }
        void EffectType(byte report) => Select(0x25, report, 0x26, 0x27, 0x30, 0x31, 0x32, 0x33, 0x34);
        void Time(params ReadOnlySpan<byte> usages)
        {
            foreach (var u in usages) Usage(u);
            Put(0x66, 0x03, 0x10, 0x55, 0xfd); // seconds * 10^-3
            Field(output, 16, (byte)usages.Length, 0, 32767);
            Put(0x65, 0, 0x55, 0);
        }
        void Angle(byte count)
        {
            Put(0x65, 0x14, 0x55, 0xff); // degrees * 10^-1
            Field(output, 16, count, 0, 3599);
            Put(0x65, 0, 0x55, 0);
        }

        Begin(0x92, LegacyEffects.State);
        Usage(0x9f); Usage(0xa0); Usage(0xa4); Usage(0xa5); Usage(0xa6);
        Field(input, 1, 5, 0, 1);
        Field(input, 3, 1, 0, 7, 3);
        Usage(0x94); Field(input, 1, 1, 0, 1);
        Usage(0x22); Field(input, 7, 1, 1, LegacyEffects.Capacity);
        End();

        Begin(0x21, LegacyEffects.Effect);
        Index(); EffectType(output);
        Time(0x50, 0x54, 0x51); // duration, trigger repeat interval, sample period
        Byte(0x52); Byte(0x53, output, 0, 13);
        Usage(0x55); Put(0xa1, 2, 0x05, 1);
        Usage(0x30); Usage(0x31);
        Field(output, 1, 2, 0, 1);
        End();
        Put(0x05, 0x0f);
        Usage(0x56); Field(output, 1, 1, 0, 1);
        Field(output, 5, 1, 0, 31, 3);
        Usage(0x57); Put(0xa1, 2, 0x05, 0x0a);
        Usage(1); Usage(2); Angle(2);
        End();
        Put(0x05, 0x0f);
        Time(0xa7); // start delay
        End();

        Begin(0x5a, LegacyEffects.Envelope);
        Index();
        Usage(0x5b); Usage(0x5d); Field(output, 16, 2, 0, 10000);
        Time(0x5c, 0x5e);
        End();

        Begin(0x6e, LegacyEffects.Periodic);
        Index();
        Usage(0x70); Field(output, 16, 1, 0, 10000);
        Usage(0x6f); Field(output, 16, 1, -10000, 10000);
        Usage(0x71); Angle(1);
        Time(0x72);
        End();

        Begin(0x73, LegacyEffects.Constant);
        Index(); Usage(0x70); Field(output, 16, 1, -10000, 10000);
        End();

        Begin(0x74, LegacyEffects.Ramp);
        Index(); Usage(0x75); Usage(0x76); Field(output, 16, 2, -10000, 10000);
        End();

        Begin(0x77, LegacyEffects.Operation);
        Index(); Select(0x78, output, 0x79, 0x7a, 0x7b); Byte(0x7c);
        End();
        Begin(0x90, LegacyEffects.Free);
        Index(); End();
        Begin(0x95, LegacyEffects.Control);
        Select(0x96, output, 0x97, 0x98, 0x99, 0x9a, 0x9b, 0x9c);
        End();
        Begin(0x7d, LegacyEffects.Gain);
        Byte(0x7e); End();

        // Windows DirectInput returns E_FAIL from GetForceFeedbackState when these
        // two-byte HID maxima are 0xffff. The pool needs just 2048 bytes.
        const int poolLimit = short.MaxValue;
        Begin(0xab, LegacyEffects.Create);
        EffectType(feature);
        Put(0x05, 1); Usage(0x3b); Field(feature, 16, 1, 0, poolLimit);
        End();
        Begin(0x89, LegacyEffects.Load);
        Index(feature);
        Select(0x8b, feature, 0x8c, 0x8d, 0x8e);
        Usage(0xac); Field(feature, 16, 1, 0, poolLimit);
        End();
        Begin(0x7f, LegacyEffects.Pool);
        Usage(0x80); Field(feature, 16, 1, 0, poolLimit);
        Byte(0x83, feature);
        Usage(0xa9); Usage(0xaa); Field(feature, 1, 2, 0, 1);
        Field(feature, 6, 1, 0, 63, 3);
        End();
        return bytes.ToArray();
    }
}
