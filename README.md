# SDC and Deck Manager for Windows

**[Download the Windows installer](https://github.com/whimsyman/SDC/releases/download/v1.0.0/SDC-Setup-x64.exe)** · [Portable ZIP](https://github.com/whimsyman/SDC/releases/download/v1.0.0/SDC-Portable-x64.zip) · [Release notes, source and checksums](https://github.com/whimsyman/SDC/releases/tag/v1.0.0)

**One installer sets up both apps** for Steam Deck LCD and OLED running Windows x64. Each app can start in the tray at sign-in. Both startup options are checked by default. Choose the device drivers separately in Deck Manager.

| App | What it does |
| --- | --- |
| **SDC** | Remap the built-in controls, assign profiles to games and switch between Xbox 360, PS4, PS5, desktop controls and Steam Input. |
| **Deck Manager** | Install Valve drivers, adjust volume, brightness and power, and open quick settings with **•••** or **Ctrl + Alt + D**. Custom cooling uses an optional provider. |

This independent, unsigned test build was tested on a Windows PC with simulated Deck input. [Physical Deck and game checks](#physical-deck-acceptance-checks) are still required.

![SDC controller overview with the Xbox, PS4 and PS5 output switch](docs/screens/sdc.png)

<details>
<summary>Preview Deck Manager and quick settings with sample readings</summary>

![Deck Manager showing CPU, memory, battery, device controls and driver setup](docs/screens/deck-manager.png)

<img src="docs/screens/quick-settings.png" width="372" alt="Quick settings panel with volume, brightness, power, cooling and SDC profile controls">

</details>

## Get started

1. On the Deck, run **SDC-Setup-x64.exe** once. It installs SDC and Deck Manager for your Windows account. Use the included checksums to check for file changes. Keep Windows security enabled.
2. Open **Deck Manager → Deck drivers**. Review the detected hardware. Select **Install** for missing or older packages. Save work, connect AC power, approve each Windows or vendor prompt, and restart after setup. Use **Refresh** to check versions. Windows may keep an existing driver.
3. Open **Deck Manager → Gamepad drivers**. For Xbox 360, PS4 and PS5 modes, select **Set up** for USB/IP. Review the signed third-party installer before continuing. Restart if prompted. The **Desktop** and **Steam Input** profiles work without this driver.
4. Open **SDC → Overview**. Select **Standard** and **Xbox 360** for the first test. Check the physical controls in **Input tester**. Then open **Game Controllers** and select a device's properties to test the virtual output while that window has focus.
5. Choose an output before starting a game. Reopen the game if it only discovers controllers at launch. In Steam, check **Settings → Controller**. If a game sees the Deck twice, choose the Steam Input profile for Steam's mapping or try disabling Steam Input for that game when using SDC.

The portable ZIP contains both apps and their runtimes. Extract the whole folder before starting either app. Keep SDC.exe, DeckManager.exe, libVIIPER.dll and Drivers together. Turn on both sign-in switches in Deck Manager settings for the portable version. Disable them before deleting or moving the portable folder.

### No Wi-Fi on the Deck

On another Windows PC open Deck Manager, choose **Deck drivers**, select LCD or OLED, then use **Download all** and select a USB folder. Copy the app installer there as well. On the Deck choose **Use folder**, select the folder containing the ZIPs, then review the install list. The manager checks each archive's size and SHA-256 before extraction. Verified existing files are reused. Files that are missing are downloaded from Valve. Remove or move a corrupted ZIP before retrying.

The catalog covers Valve's APU / graphics, Wi-Fi, Bluetooth, microSD and two LCD or three OLED audio packages. Hardware detection uses the firmware's Valve identity and Jupiter or Galileo model. Version comparisons use Windows' active signed-driver records and can miss devices, especially before a reboot. Individual setup remains available on a matching Deck. Setup handles AMD and BayHub installers and uses Windows PnPUtil on the known INF files. Finish the current vendor setup or cancel it in its own window. Cancel in Deck Manager stops subsequent steps.

[Valve's Windows guide](https://help.steampowered.com/en/faqs/view/6121-ECCD-D643-BAA8/) lists the hardware packages, installation order and requirements. Update the OLED BIOS through SteamOS 3.6.9 or later **before** installing Windows for Bluetooth support. Valve describes Bluetooth audio as output only on OLED. Deck Manager does not flash firmware, repartition the disk, force driver downgrades or reboot Windows itself. Windows Update may supply additional device updates.

## Controls

| Control | Desktop and app navigation |
| --- | --- |
| Right stick or right trackpad | Move the pointer |
| R2 or right trackpad click | Left-click, hold to drag |
| L2 or left trackpad click | Right-click |
| Left pad swipe | Vertical scroll |
| Right stick click | Middle click |
| D-pad or left stick | Navigate and adjust sliders |
| A, B, Y, X | Select, back, Tab, on-screen keyboard |
| L1 and R1 | Page up and page down |
| Steam + right pad or right stick | Temporary pointer on a game profile |
| Steam + R2 or L2 | Left or right click |
| Steam + X or R1 | Keyboard or Windows screenshot |
| Steam + D-pad left, right or down | Escape, Enter or Tab |
| ••• or Ctrl + Alt + D | Deck Manager quick settings |

Automatic desktop controls are on for the Windows shell, File Explorer, Start and Windows Settings. Select **Desktop** for continuous mouse and keyboard use in browsers and other apps. The two settings windows switch to navigation controls automatically when SDC owns the controller. The tester keeps the virtual pad neutral while focused. To use its buttons, hold Steam while moving the right pad and clicking R2. Touchscreen and external mouse input remain available.

The **Steam Input** profile hands control back to Steam. The optional automatic handoff releases SDC output while Steam is running. Pause releases the physical controller and stops SDC's handling of •••. The keyboard shortcut works independently in Deck Manager. Another controller mapper or Steam can still receive physical input. Avoid simultaneous mappings.

### Profiles and game support

- Press a control in the drawing or use **Button mapping** to remap buttons, rear grips, pad clicks, capacitive touches and shortcuts. Use **Rear view** for shoulders, triggers and grip buttons.
- **Sticks & triggers** configures response curves, inner and outer limits, anti-deadzone, sensitivity, axis inversion and hair triggers. Calibrate on a steady surface in **Input tester**.
- **Trackpads & gyro** configures touch, scroll, mouse, sticks, directional pad and motion aiming. PS layouts split a single virtual touch surface across both pads. Set one pad to Off for full-width touch on the other. Native motion and remapped aiming can both affect games that support gyro.
- **Profiles → Edit** links layouts to foreground executable names. A manual profile change temporarily overrides the current game link. Profile import creates a new copy and clears game links. Review keyboard bindings before using shared profiles.
- **Xbox 360** provides XInput. **PS4** and **PS5** use compatible USB identities and reports for supporting games. Games may only accept Xbox input or show different button prompts. DualSense adaptive trigger resistance and audio-based haptics are unavailable on Deck hardware. Rumble depends on game feedback. Game anti-cheat or Windows privilege boundaries can restrict virtual devices and [keyboard or pointer events](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput).
- If a PS device changes the default audio endpoint, select the Deck speakers in Windows Sound settings. **Settings → Reconnect** in SDC releases output, rescans drivers and tries again.

## Overlay and cooling

Use the D-pad or left stick to move up and down in quick settings. Left and right adjust a value, A activates a row, B closes. Tap the bars to set volume or brightness. The stats overlay is a separate click-through strip. Windows must expose the selected display, sound endpoint and power controls. Use **borderless fullscreen** or windowed mode. [Exclusive fullscreen](https://devblogs.microsoft.com/directx/demystifying-full-screen-optimizations/) can obscure desktop overlays. The apps do not hook or patch games.

Keep firmware fan control for normal use. Valve's Windows packages do not contain a dedicated manual fan-control utility. For optional custom modes, **Cooling → Get Fan Control** offers the [Steam Deck Tools 0.7.4 suite](https://github.com/ayufan/steam-deck-tools/releases/tag/0.7.4). This is a separate installer with its own dependencies. Leave its suite-wide startup disabled to avoid a second controller mapper. Run only Fan Control and set its own tray startup preference if desired. Deck Manager sends a request to that provider and waits for the mode to be reported back. It does not write embedded-controller registers. If the provider, driver, hardware or permissions are unavailable, keep firmware mode. Read the [fan warnings](https://github.com/ayufan/steam-deck-tools/blob/main/docs/fan-control.md) before changing modes. Custom cooling is experimental and may conflict with anti-cheat. Return to firmware mode and exit third-party hardware tools before protected games. Do not disable security features to make a provider run.

The separate Fan Control app targets the older .NET 6 Desktop Runtime. Microsoft lists .NET 6 as [out of support](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core). Firmware control avoids this dependency. Neither SDC nor Deck Manager needs a separate .NET installation.

Temperature and fan RPM appear only when the matching WMI sensors are available through an existing Libre Hardware Monitor provider. Unavailable readings remain blank. No sensor driver is silently installed.

## Background behavior and removal

Both programs use the Windows tray and a single instance per user. Right-click a tray icon to quit its app. Startup switches manage the current user's Run values with the --tray option. The installer checks both by default. Windows Startup Apps must also allow the entries. Close both tray apps before an update or uninstall.

When using a shortcut or launcher, SDC.exe --NextProfile cycles layouts, DeckManager.exe --TogglePanel opens or closes quick settings and --quit exits the applicable tray app. An active driver setup must finish or be canceled before Deck Manager will exit.

Preferences, log files and cached archives are stored in %LOCALAPPDATA%\Deckshift. Use **Open folder** in Settings. Invalid profile files are retained with an .invalid suffix when possible. Uninstall from Windows Installed apps. The uninstaller removes its own startup values and keeps settings, downloaded packages and separately installed drivers. Remove any optional provider or driver separately in Windows if no other app needs it.

## Components

SDC reads the built-in Valve 28DE:1205 HID interface and checks the complete input report before writing temporary controller settings. The firmware watchdog remains enabled. Controller references include [SDL's Deck driver](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/SDL_hidapi_steamdeck.c) and the [Linux Steam HID driver](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-steam.c).

The release includes [libVIIPER v1.0.1](https://github.com/DualSenseClient/VIIPER/releases/tag/v1.0.1) and the unmodified [USB/IP 0.9.8.1 x64 installer](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1). SDC uses a local loopback USB bus. Follow the [VIIPER installation notes](https://dualsenseclient.github.io/VIIPER/getting-started/installation/) including the certificate warning. Stop if prompted to enable test signing, install a test root or weaken Windows security. [ViGEmBus 1.22.0](https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0) is an optional retired alternative for Xbox and PS4. SDC reuses that driver for those formats if detected. Only one bus is required. The Windows runtime and both app binaries are bundled. No Valve driver archive or Steam Deck Tools binary is redistributed here.

Notices are in the Notices folder, or packaging/Notices in the source. VIIPER is GPL-3.0-or-later. Keep the matching source archive with the binaries and review the included terms before redistribution. SDC-Source.zip includes the app sources, version locks, packaging scripts and the upstream VIIPER, USB/IP and ViGEmBus source archives. Other dependencies include HIDSharp, ViGEm.NET, NAudio, .NET and Inno Setup. SDC and Deck Manager are independent projects, unaffiliated with Valve, Sony and Microsoft.

## Build and verify

Use Windows x64, a .NET SDK capable of targeting .NET 10, and PowerShell 7.2 or later. The build downloads pinned dependencies and verifies both driver installers. Run the following in the project root.

~~~powershell
./packaging/Build.ps1 -AuditPayload
~~~

The output goes in dist. The installer audit compiles a separate extraction-only variant with no shortcuts, startup values, application launches or uninstall registration. To run the checks separately use the following commands.

~~~powershell
./packaging/Fetch.ps1
dotnet restore Deckshift.sln --locked-mode
dotnet test Deckshift.sln -c Release
dotnet run --project tests/Deckshift.Smoke -c Release -- --native --integration --screens
~~~

The native test creates each virtual device with OS attachment turned off. Windows events go to a recording sink. Screens are rendered offscreen. The optional --drivers switch takes a folder of original Valve ZIPs, checks the catalog and extracts every installer into an isolated temporary directory without running it. Both app executables also accept --self-test for hidden startup and resource checks.

On a separate development PC without a Deck connected, tests/Check-Tray.ps1 starts both apps in the tray, checks single-instance behavior and profile publication, then requests clean shutdown. The optional --download smoke test downloads and verifies Valve's AMD codec package without installing it.

### Physical Deck acceptance checks

- Verify LCD or OLED detection, matching driver versions, Wi-Fi, Bluetooth, speakers, headphones, graphics, microSD and power after a restart.
- Check both tray icons at sign-in. Test left and right click, scrolling, dragging, touch, keyboard and mouse release on focus loss.
- Use the tester to press X and R3 separately and together. Check every grip, pad, trigger and stick. Calibrate, test rumble, sleep, wake and reconnect.
- Verify each virtual mode in Game Controllers and Steam. Test one Steam game with native handoff and one non-Steam game with XInput. Check for duplicate input.
- Test ••• and keyboard toggling in borderless fullscreen. Confirm that closing the overlay releases its navigation keys. Check optional sensors and fan acknowledgement only on supported hardware.
