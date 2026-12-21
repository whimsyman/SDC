namespace Deckshift.Core;

public enum DeckModel { Unknown, Lcd, Oled }

public static class Machine
{
    public static DeckModel Model(string manufacturer, string product, string board)
    {
        if (!manufacturer.Split(' ',StringSplitOptions.RemoveEmptyEntries).Contains("Valve", StringComparer.OrdinalIgnoreCase))
            return DeckModel.Unknown;
        string[] names = [product.Trim(), board.Trim()];
        if (names.Contains("Galileo", StringComparer.OrdinalIgnoreCase)) return DeckModel.Oled;
        return names.Contains("Jupiter", StringComparer.OrdinalIgnoreCase) ? DeckModel.Lcd : DeckModel.Unknown;
    }
}

public sealed record DriverPackage(string Id, string Name, string Symbol, string Version, string Archive, long Size, string Hash,
    string Entry, string Match, string DeviceClass)
{
    public const string BaseUrl = "https://steamdeck-packages.steamos.cloud/misc/windows/drivers/";
    public string FileName => Uri.UnescapeDataString(Archive);
    public Uri Source => new(BaseUrl + Archive);
    public bool IsInf => Entry.EndsWith(".inf", StringComparison.OrdinalIgnoreCase);

    public bool Matches(string id, string deviceClass) =>
        string.Equals(deviceClass, DeviceClass, StringComparison.OrdinalIgnoreCase) &&
        Match.Split('|').Any(term => id.StartsWith(term, StringComparison.OrdinalIgnoreCase));
}

public static class DriverCatalog
{
    public const string ValveInfo = "https://help.steampowered.com/en/faqs/view/6121-ECCD-D643-BAA8/";
    // Filenames, install paths and hashes checked against the original Valve archives.
    public static DriverPackage[] For(DeckModel model, bool windows11)
    {
        if (model is not (DeckModel.Lcd or DeckModel.Oled)) return [];
        bool oled = model == DeckModel.Oled;
        const string audio1 = "D3B9B0FDBF098A3F9A39FDE05CDA8A0CC6189C24FE1048FBFD12A2A54A4B9637";
        const string video = @"PCI\VEN_1002&DEV_1435|PCI\VEN_1002&DEV_163F";
        var packages = new List<DriverPackage>
        {
            oled ? new("apu-oled", "Graphics & APU", "chip", "32.0.11002.3007",
                "GFX_Driver_48.0.8.40630.zip", 661991386, "63E3D036F238AD818351744BA319917F8D8F395F94A5095BF62FCF000576AAEB",
                "GFX_DriverGFX Driver_48.0.8.40630/Setup.exe", video, "DISPLAY")
            : new("apu-lcd", "Graphics & APU", "chip", "31.0.21020.1014",
                "Aerith_Sephiroth_Windows_Driver_2309131113.zip", 713232954, "530F82DA29E7CF48437B993C0642A4EB66A5EAD47635D8226846D9935947EE81",
                "GFX Driver_48.0.8.30928_230906a1-394729E- 2309131113/Setup.exe", video, "DISPLAY"),
            oled ? new("wifi-oled", "Wi-Fi", "wifi", windows11 ? "2.0.123.1086" : "1.0.123.1610",
                "FC66E-WIN_WiFi_driver.zip", 8761006, "18A4E4216948AC1F7AA84DFBBBFB02A4723D76218F470FE0B990FC8B08031064",
                windows11 ? "FC66E-WIN_WiFi_driver/win11/Win11_2.0.123.1086_for_Quectel_206x/WLAN/x64/qcwlan64.inf"
                : "FC66E-WIN_WiFi_driver/win10/Win10_1.0.123.1610_for_Quectel_206x/drivers/x64/qcwlan64.inf",
                @"PCI\VEN_17CB", "NET")
            : new("wifi-lcd", "Wi-Fi", "wifi", "2024.0.10.137",
                "RTLWlanE_WindowsDriver_2024.0.10.137_Drv_3.00.0039_Win11.L.zip", 15842350, "CC4EC7534287A323529C3AC4F173A2B23F9F7FFD161774E2D7D36AB67FA76580",
                "RTLWlanE_WindowsDriver_2024.0.10.137_Drv_3.00.0039_Win11.L/RTWLANE_Driver/Win10X64/netrtwlane.inf",
                @"PCI\VEN_10EC&DEV_B8|PCI\VEN_10EC&DEV_C8", "NET"),
            oled ? new("bt-oled", "Bluetooth", "bluetooth", "1.0.0.14",
                "FC66E-B_WIN_Bluetooth_driver.zip", 284941, "F92591BAF9A3597EFDBDB12C95164442A5920CE813897E90B8167F5F485FC866",
                "FC66E-B_WIN_Bluetooth_driver/BT/x64/qcbtuart.inf", @"ACPI\QCOM2066|ACPI\QCOM6390|ACPI\DLA16390|ACPI\DLB16390", "SYSTEM")
            : new("bt-lcd", "Bluetooth", "bluetooth", "1.9.1041.3005",
                "RTBlueR_FilterDriver_1041.3005_1201.2021_new_L.zip", 953731, "8DD2B65D8BC9C34289FF3835486643A63207A38106FC1BB0A5FF008663AED7EF",
                "RTBlueR_FilterDriver_1041.3005_1201.2021_new_L/x64/Rtkfilter.inf", @"USB\VID_0BDA", "BLUETOOTH"),
            new("sd", "microSD reader", "driver", "2.1.101.10550",
                "BayHub_SD_STOR_installV3.4.01.89_W10W11_logoed_20220228.zip", 4779761, "142687B729F9A83D21A877C89E3F53A479015402401C03A713D4BE7FEC93EC2E",
                "BayHub_SD_STOR_ installV3.4.01.89_W10W11_logoed_20220228/setup.exe", @"PCI\VEN_1217", "SCSIADAPTER"),
            new("speaker", "Audio · Speakers", "volume", "1.2.1.0",
                (oled ? "Audio1_" : "") + "cs35l41-V1.2.1.0.zip", 71014, audio1,
                "cs35l41-V1.2.1.0/cs35l41.inf", @"ACPI\VLV1776", "MEDIA"),
            oled ? new("audio-oled", "Audio · Headset", "volume", "1.0.9.1",
                "Audio2_NAU88L21_x64_1.0.9.1_WHQL.zip", 50145, "F127CD263AEC0547C8FA6ADA15D7DF88A0906EBB15A45B0AC7C74D826E6DC528",
                "NAU88L21_x64_1.0.9.1_WHQL/NAU88L21.inf", @"ACPI\NVTN2020", "MEDIA")
            : new("audio-lcd", "Audio · Headset", "volume", "1.0.6.0",
                "NAU88L21_x64_1.0.6.0_WHQL%20-%20DUA_BIQ_WHQL.zip", 50742, "F042CB68FF58CFCBF5C303EDC418FE26ABA63C96961AB56372BB21DFC80F6109",
                "NAU88L21_x64_1.0.6.0_WHQL - DUA_BIQ_WHQL/NAU88L21.inf", @"ACPI\NVTN2020", "MEDIA")
        };
        if (oled)
            packages.Add(new("codec", "Audio · AMD codec", "volume", "1.0.0.4",
                "amdampdriver.zip", 37128, "7871519D75C9C9F240DD16312D79BA608DC364828B45DB8CEADD65317630BC99",
                "amdampdriver/amdi2scodec.inf", @"ACPI\ADS8388", "SYSTEM"));
        return packages.ToArray();
    }
}
