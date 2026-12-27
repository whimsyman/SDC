# SDC and Deck Manager for Windows

**[Download the Windows installer](https://github.com/whimsyman/SDC/releases/download/v1.3.6/SDC-Setup-x64.exe)** · [Portable ZIP](https://github.com/whimsyman/SDC/releases/download/v1.3.6/SDC-Portable-x64.zip) · [Release notes, source and checksums](https://github.com/whimsyman/SDC/releases/tag/v1.3.6)

**One installer sets up both apps** for Steam Deck LCD and OLED running Windows x64. Each app can start in the tray at sign-in. Both startup options are checked by default. Choose the device drivers separately in Deck Manager.

| App | What it does |
| --- | --- |
| **SDC** | Remap the Deck or a compatible wired controller. Choose Xbox 360, Xbox One, PS2, PS3, PS4, PS5, desktop controls or Steam Input. SDC adapts the choice to each game. Build and link your own game presets. |
| **Deck Manager** | Install Valve drivers, adjust volume, brightness and power, and open quick settings with **•••** or **Ctrl + Alt + D**. Custom cooling uses an optional provider. |

**Upgrading from v1.0.0?** Exit both tray apps and run the new installer once. Starting with v1.1.0, both apps share [automatic release downloads](#app-updates). Your existing profiles stay in place.

**New in 1.3.6** · Both apps have a flatter, quieter look with fewer boxes and icons. Controls, profiles and settings work as before. 1.3.5 made Xbox One show up in Windows and in games, stopped the ••• menu from minimizing most fullscreen games, and kept controls responding when a game uses the whole processor. 1.3.4 added [one controller choice for every game](#one-controller-choice-for-every-game) and optional [error reports](#reports-and-privacy). Use **Settings → App updates → Check now** with prereleases enabled.

This independent, unsigned preview was tested on a Windows PC with simulated Deck input and live virtual Windows XInput, HID and DirectInput devices. [Physical Deck and game checks](#physical-deck-acceptance-checks) are still required.

![SDC overview with Xbox and PS2 through PS5 output modes](docs/screens/sdc.png)

<details>
<summary>Preview Deck Manager and quick settings with sample readings</summary>

![Deck Manager showing CPU, memory, battery, device controls and driver setup](docs/screens/deck-manager.png)

<img src="docs/screens/quick-settings.png" width="372" alt="Quick settings panel with volume, brightness, power, cooling and SDC profile controls">

</details>

## Get started

1. On the Deck, run **SDC-Setup-x64.exe** once. It installs SDC and Deck Manager for your Windows account. Use the included checksums to check for file changes. Keep Windows security enabled.
2. Open **Deck Manager → Deck drivers**. Review the detected hardware. Select **Install** for missing or older packages. Save work, connect AC power, approve each Windows or vendor prompt, and restart after setup. Use **Refresh** to check versions. Windows may keep an existing driver.
3. Open **SDC → Settings → Driver setup → Install USB/IP** if the driver is missing. The verified installer is included for offline use. Review the Windows prompts, keep the default folder and restart if prompted. One driver handles every output. No separate controller mapper is required. Desktop, PC keys and Steam Input work without this driver.
4. Open **SDC → Overview**. Select **Standard** and **Xbox** for the first test. Check the physical controls in **Input tester**. Then open **Game Controllers** and select a device's properties to test the virtual output while that window has focus.
5. Choose an output and give Windows a few seconds to detect it before starting a game. Reopen the game if it only discovers controllers at launch. In Steam, check **Settings → Controller**. If a Steam game shows no controller or uses different binds, see [Steam and the Deck](#steam-and-the-deck).

The portable ZIP contains both apps and their runtimes. Extract the whole folder before starting either app. Keep SDC.exe, DeckManager.exe, libVIIPER.dll and Drivers together. Turn on both sign-in switches in Deck Manager settings for the portable version. Disable them before deleting or moving the portable folder.

## One controller choice for every game

Pick a controller once on **Overview**. SDC then checks what each game supports and picks one that works. Your profile stays selected, and per-game profiles are optional.

| Game | With PS5 selected, SDC uses |
| --- | --- |
| Lists PS5 controller support | PS5 |
| Lists PS4 support only | PS4 |
| Lists only Xbox or general controller support | Xbox 360 |
| Lists no controller support, such as Unturned or Counter-Strike 2 | Keyboard and mouse. Unturned gets its own layout |

SDC reads this from the store details that Steam keeps on the PC. It sends nothing and changes nothing. Outside Steam it uses PlayStation only when the game ships PlayStation controller files, and Xbox otherwise. The controller is picked when Steam starts the game. Reopen a game that was already running.

- If you changed the **WASD & mouse** profile, SDC uses your version for games without controller support, except Unturned.
- Turn off **Fit every game automatically** under **Overview → Options** to always use your exact choice.
- **Xbox One** connects through the XInput driver built into Windows and appears as an Xbox One Controller. Games receive the same input from Xbox 360 and Xbox One, so use Xbox 360 unless a program asks for the newer model. If Windows doesn't show the Xbox One controller to games, SDC uses Xbox 360. The extra vibration motors in the triggers aren't available.
- **Steam Input** hands the Deck to Steam, so SDC adds no controller to the Windows **Game Controllers** list. Steam adds its own while a game runs.

## Game presets and double input

Choose **Profiles → New preset**. Name it, choose a starting layout and play style, or copy the current preset. Choose **Create & link** and select one or more game executables. You can also pick an open app or type its executable name. **Manage links** lets you move or remove links later. Profiles switch when the foreground game changes.

![Creating a game preset in SDC](docs/screens/new-preset.png)

### Steam and the Deck

Steam and SDC can both read the Deck's built-in controls. If both respond, presses double. If neither does, the game reports no controller. **Settings → Steam and the Deck → Use SDC everywhere** gives SDC sole use of them.

- SDC closes Steam, adds the Deck (28de/1205) to Steam's own list of hidden controllers, keeps a backup of the file and opens Steam again. Close your game first. Steam then ignores the built-in controls and sees SDC's virtual controller in its menus and games. Choose **Let Steam use the Deck** to undo it. This is the only Steam setting SDC changes, and only after you confirm.
- Under **Steam → Settings → Controller**, leave Steam Input for Xbox controllers off. Leave PlayStation on **Enabled in Games w/o Support**. Steam then helps with a PS4 or PS5 controller only in games that can't read one.
- Without this setup, **Input health → Automatic** leaves Steam's menus and Steam games to Steam. SDC keeps the controls in linked games and in games where Steam Input is turned off. It looks for games under Steam's common library folder and the Black Ops II executables while Steam is running.
- Games without controller support get [keyboard and mouse controls](#one-controller-choice-for-every-game) automatically.
- **For SDC Xbox in one game** link an Xbox preset, then select **Properties → Controller → Disable Steam Input** for the game in Steam. Restart the game.
- **For native Steam controls** enable Steam Input and link the Steam Input preset. [Steam can emulate an Xbox controller](https://partner.steamgames.com/doc/features/steam_controller/steam_input_gamepad_emulation_bestpractices?language=english), so a second mapper can produce duplicate actions.
- **For Black Ops II** open **Profiles → Game guides → Black Ops II → Choose route**. Use **Use Xbox** or **Use Steam** to link campaign, multiplayer and Zombies together. Check Steam's setting for each mode.

Use **Input health → Reset counts**, press a button once in the game, then return to SDC. Compare physical and virtual face-button and D-pad totals. These counters can show what SDC sent. They cannot see a second mapper's output inside a game. **Tune buttons** adjusts short release gaps, direction changes and four-way movement. The first press registers immediately.

![Input health on a handheld display](docs/screens/input-health.png)

### Optional public reports

Sharing starts off. **Input health → Preview report** lets you copy a summary or open a GitHub issue draft. Opening the draft sends the summary to GitHub in a browser URL. Posting it makes the details and your account name public.

For automatic reports, use **Input health → Automatic GitHub reports → Set up**. This optional feature requires a signed-in GitHub CLI account and explicit confirmation. Repeated input or connection problems can trigger a public issue on [whimsyman/SDC](https://github.com/whimsyman/SDC/issues) at most once per 24 hours. Reports contain the app version, Windows build, operating mode and counters. They omit game names, log files, paths, device IDs and raw inputs. Turning sharing off leaves existing public issues in place.

## Mouse and haptics

**Original Deck mouse** lets the Deck or Steam handle the pointer outside games while a gamepad profile is selected. To use SDC's motion filtering everywhere, select the Desktop profile. R2 or a right pad click left-clicks. L2 or a left pad click right-clicks.

In **SDC → Mouse & haptics → Pointer**, start with **Balanced**. Choose **Steady** for small Windows targets or **Fast** for quick swipes. The chart replays a sample through the same filter as the controller. Enable **Use separate pointer settings** to save a different speed, acceleration and gestures for one preset. Your game stick curves and deadzones stay separate.

![Pointer presets and jitter filter preview](docs/screens/pointer.png)

- **Measure jitter** samples the built-in right pad and centered stick. Rest a thumb lightly on the pad without pressing. Review the recommended values and select **Apply settings**. Use **Input tester → Calibrate** to correct a drifting stick center or gyro first.
- **Noise rejection** filters movement around a resting finger. **Slow movement smoothing** softens small corrections. Click guard reduces pressure shifts while preserving drags. Trackpad priority pauses mouse-stick motion during a swipe.
- **Touch for precision** slows the pointer while you touch the left stick on Desktop or the Steam mouse layer. Map **Hold for precision** to a grip for a custom mouse profile. **Tap to click** is optional on Desktop. Tap the right pad to left-click or the left pad to right-click. Press to drag.
- If the pointer moves twice, test with Steam and other desktop mappers closed. Give one app control of the cursor. The **Steam Input** profile leaves mapping and vibration to Steam.

### Test vibration

Under **Feedback presets**, choose **Deck touch** for texture and scroll ticks, **Balanced** for extra local taps, or **Game only** for the game's own vibration. Changing presets preserves master strength and left/right balance.

Open **Mouse & haptics → Haptics**. Choose your profile and check the master and side levels. Use **Test left**, **Test right**, then **Test both**. The meters show the commands SDC requests. They cannot measure the physical actuators.

![Left and right output tests with strength and local feedback settings](docs/screens/haptics.png)

| What you see | What to try |
| --- | --- |
| The tests work but a game is silent | Enable vibration in the game. Select Xbox before launch for XInput games. Check the last game signal after returning to SDC. |
| The meters respond but the Deck is quiet | Choose **Use pulses for vibration** under Trackpad feel and try again. If clicks are faint, try **Use motor taps**. |
| No game vibration received | Auto button taps, trigger clicks and scroll ticks can provide local feedback. These respond to your actions and cannot reproduce missing game events. |
| Another app owns the controller | Resume SDC, select an SDC profile and check the Steam handoff option in Settings. |

**Game vibration** scales feedback from [XInput](https://learn.microsoft.com/en-us/windows/win32/api/xinput/nf-xinput-xinputsetstate), PS4 and PS5 motor reports, and PS2/PS3 [DirectInput force effects](https://www.usb.org/sites/default/files/documents/pid1_01.pdf). SDC converts the two DualSense voice-coil channels into separate vibration levels. The Deck cannot reproduce adaptive trigger resistance or the original DualSense waveform. Local feedback includes optional trackpad texture, and game vibration takes priority. Master at zero silences both. Pausing or handing off releases SDC feedback.

Use **••• → Haptics** to adjust the active profile in 5% steps with left and right. Press **A** to open the full controls.

## Vice City

In **SDC → Profiles → Game guides → Vice City**, choose a preset **before launching the game**. This selects the profile now and links the game's executable. If a link is already in use, SDC asks before moving it. Use **Profiles → Edit** for a renamed executable. Reopen games that only check for controllers at launch.

| Edition and preset | Game settings and controls |
| --- | --- |
| Original PC · PS2 | Choose Joypad under Controller Setup. SDC exposes two sticks, a POV hat, 13 buttons and digital L2/R2. |
| Original PC · PS3 | Choose Joypad. Adds separate analog L2/R2 axes alongside the digital buttons. Check the right stick in Redefine Controls. |
| Original PC · PC keys | Choose Standard controls and the default keyboard and mouse bindings. Use this option if the game misses the pad or a second controller causes duplicate input. |
| Definitive Edition | Uses Xbox 360 output for XInput. Choose the classic layout in the game if offered. |

![SDC game presets for Vice City](docs/screens/vice-city.png)

PS2 and PS3 are **SDC DirectInput gamepads** with classic PlayStation layouts. Windows or Steam may show a generic gamepad name. Constant, ramp and periodic force effects are translated to vibration where the game sends them. Games requiring a Sony USB identity, console protocols, pressure-sensitive face buttons or Sixaxis motion need other hardware. The classic profiles link [gta-vc.exe](https://steamdb.info/app/12110/config/). The Definitive profile links both [PlayGTAViceCity.exe](https://steamdb.info/app/1546990/config/) and [ViceCity.exe](https://steamdb.info/depot/1546991/).

For the original Joypad layout, the first six buttons are Circle, Cross, Square, Triangle, L2 and R2. Use **Redefine Controls** if your game uses a different order. In the two Joypad presets, L4 sends Escape, R4 sends Enter and the right pad controls the pointer.

The **PC keys** preset adapts the [PS2 controls](https://media.rockstargames.com/rockstargames-newsite/img/manuals/en_us/GTATrilogy_GTAVC_PS2_Manual_M01.pdf) to the [original PC defaults](https://epix.xbox.com/shaXam/0201/59/e3/59e3ea49-2fa0-4db0-9189-5852d34fc22e.PDF?v=1). Edit each layout in **Button mapping → On foot / Driving**.

| Deck / PlayStation | On foot | Driving |
| --- | --- | --- |
| A / Cross | Sprint | Accelerate |
| B / Circle | Fire | Drive-by |
| X / Square | Jump | Brake or reverse |
| Y / Triangle | Enter vehicle | Exit vehicle |
| L2 / R2 | Cycle weapons | Look left / right |
| L1 / R1 | Action / aim | Radio / handbrake |
| L3 / R3 | Crouch / look behind | Horn / sub-mission |
| View / Menu | Camera / pause | Camera / pause |

Y switches the layout locally. SDC does not read game memory. Press **R5** to correct the mode after a failed entry, cutscene or forced exit. The left stick moves or steers, the right stick and right pad control the camera, and the D-pad sends arrow keys on foot or vehicle keypad controls while driving.

### Physical PS2 and PS3 controllers

Use **Overview → Input → Scan USB pads** and select one compatible HID device. A wired PS2 controller needs a USB adapter in analog mode. Match the first four buttons in Windows Game Controllers to the Triangle-first, Square-first or Circle-first layout. Swap right stick axes if necessary. For a wired DualShock 3 that exposes native reports, try **DualShock 3 · USB**. For a driver exposing the 17-button layout, choose **PS3 · Windows HID**. Check the result in **Input tester**. Hold Select and press Circle to leave the tester.

Select + Start opens quick settings. Select + L3 corrects driving mode. SDC remembers a local identifier for the selected USB device and keeps its stick calibration separate. Scan again after changing ports. Return to **Input → Use Deck** to restore built-in input.

**Allow vibration** is off by default for external pads. Enable it in **Mouse & haptics → Haptics** for a compatible wired Sony DualShock 3 or a gamepad adapter with Windows DirectInput force feedback. SDC uses the selected device and requests exclusive access for DirectInput effects. Many PS2 adapters only carry input. Bluetooth pairing and adapter drivers are separate. Physical adapters and DualShock 3 hardware still need hands-on testing. Input references include [SDL's PS3 implementation](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/SDL_hidapi_ps3.c) and the [SDL controller database](https://github.com/mdqinc/SDL_GameControllerDB).

## App updates

**Settings → App updates** is shared by both apps. Checks start about 15 seconds after launch and repeat every 30 minutes while either app runs. **Check now** checks immediately, even when automatic downloads are off. Prereleases are included by default. Turn off **Include prereleases** to follow stable releases only.

The apps use the [public GitHub releases API](https://docs.github.com/en/rest/releases/releases#list-releases) for [whimsyman/SDC](https://github.com/whimsyman/SDC/releases). Only a newer, published version with the matching Windows asset is eligible. SDC verifies the size and [GitHub SHA-256 digest](https://docs.github.com/en/rest/releases/assets) and shares the download in %LOCALAPPDATA%\Deckshift\Updates. These checks detect file changes. The publisher is still responsible for the release contents.

- **Installed copies** download SDC-Setup-x64.exe. Save your game, choose **Install update**, and confirm. SDC verifies the installer again, closes both apps and opens setup. Finish driver installations before updating.
- **Portable copies** download SDC-Portable-x64.zip. Select **Show ZIP**, exit both apps and extract the entire ZIP into a new folder. Keep Portable.txt with the applications. Re-enable startup from the new folder if you move the apps.
- The app never runs downloaded updates or driver installers without a user action. If GitHub is unavailable or an asset is incomplete, the current version keeps running.

### Publishing the next update

1. Increase the three-part Version in **Directory.Build.props** (for example, 1.1.1). Build and test using the commands below. This value controls both app versions and the installer.
2. Create a GitHub release on **whimsyman/SDC** using the matching higher tag, such as **v1.1.1**. Attach the four files from dist with their exact names. They are **SDC-Setup-x64.exe**, **SDC-Portable-x64.zip**, **SDC-Source.zip** and **SHA256SUMS.txt**.
3. Publish the release. A commit, bare tag or draft won’t trigger downloads. Use **Settings → Check now** in an older updater-enabled build to test. A prerelease promoted to stable at the same version does not reinstall.

## No Wi-Fi on the Deck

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

Automatic desktop controls are on for the Windows desktop, Start, Settings, Steam, browsers, launchers and other windowed apps. Fullscreen apps and linked games use your gamepad profile. Known games in a window and fullscreen browsers keep the gamepad and add a mouse on the right trackpad. If a game in a window gets mouse controls, link it to a profile. Windows blocks simulated input in programs running as administrator and in permission prompts, so the Deck's own mouse takes over there. Select **Desktop** for mouse and keyboard use everywhere. Under **Mouse & haptics**, choose **SDC mouse** to keep the same speed, acceleration and haptics whether SDC is open, minimized or closed, or **Deck’s own mouse** for the mode built into the Deck. The two settings windows switch to navigation controls automatically when SDC owns the controller. The tester keeps the virtual pad neutral while focused. To use its buttons, hold Steam while moving the right pad and clicking R2. Touchscreen and external mouse input remain available.

On the Desktop profile, held arrows, Page Up, Page Down, Home, End, Backspace, Delete and volume keys repeat at the delay and rate set in Windows keyboard settings. Game profiles hold keys without repeating.

The **Steam Input** profile hands control back to Steam. **Prefer Steam** releases SDC output while Steam is running. Both need Steam to be able to use the Deck. Pause releases the physical controller and stops SDC's handling of •••. The keyboard shortcut works independently in Deck Manager. Another controller mapper or Steam can still receive physical input. Avoid simultaneous mappings.

### Profiles and game support

- Press a control in the drawing or use **Button mapping** to remap buttons, rear grips, pad clicks, capacitive touches and shortcuts. Use **Rear view** for shoulders, triggers and grip buttons.
- **Sticks & triggers** configures response curves, inner and outer limits, anti-deadzone, sensitivity, axis inversion and hair triggers. Calibrate on a steady surface in **Input tester**.
- **Trackpads & gyro** configures touch, scroll, mouse, sticks, directional pad and motion aiming. PS4 and PS5 layouts split a single virtual touch surface across both pads. Set one pad to Off for full-width touch on the other. Native motion and remapped aiming can both affect games that support gyro.
- **Profiles → Link game** links layouts to foreground executable names. A manual profile change temporarily overrides the current game link. Profile import creates a new copy and clears game links. Review keyboard bindings before using shared profiles.
- **Xbox 360** and **Xbox One** provide XInput. **PS4** and **PS5** use compatible USB identities and reports for supporting games. Games may only accept Xbox input or show different button prompts. Game anti-cheat or Windows privilege boundaries can restrict virtual devices and [keyboard or pointer events](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput).
- If a PS device changes the default audio endpoint, select the Deck speakers in Windows Sound settings. **Settings → Reconnect** in SDC releases output, rescans drivers and tries again.

## Overlay and cooling

Press **•••** when SDC controls the Deck, or **Ctrl + Alt + D**. The menu has four tabs. **Quick** has volume, brightness, vibration and power. **Controls** switches the controller, profile and mouse. **System** has cooling and stats, and **Tools** has the keyboard, screenshots and problem reports. Change tabs with L1 and R1, move with the D-pad or left stick, adjust with left and right, select with A and close with B. The stats overlay is a separate click-through strip. Windows must expose the selected display, sound endpoint and power controls.

The menu opens over windowed, borderless and [exclusive fullscreen](https://devblogs.microsoft.com/directx/demystifying-full-screen-optimizations/) games and keeps the same share of the screen at any resolution. Windows shows no other window over a game in exclusive fullscreen, so the first time you open the menu there, Deck Manager presses **Alt + Enter** for you and stretches the game over the screen as a borderless window. The game stays in front and keeps running. The picture may flicker once. A game that ignores Alt + Enter steps aside while the menu is open and comes back when you close it. Set such a game to borderless in its own options. **Deck Manager → Overlay** can open Microsoft's **Xbox Game Bar** instead. Neither app installs an overlay driver or injects code into games, since anti-cheat can block both.

Keep firmware fan control for normal use. Valve's Windows packages do not contain a dedicated manual fan-control utility. For optional custom modes, **Cooling → Get Fan Control** offers the [Steam Deck Tools 0.7.4 suite](https://github.com/ayufan/steam-deck-tools/releases/tag/0.7.4). This is a separate installer with its own dependencies. Leave its suite-wide startup disabled to avoid a second controller mapper. Run only Fan Control and set its own tray startup preference if desired. Deck Manager sends a request to that provider and waits for the mode to be reported back. It does not write embedded-controller registers. If the provider, driver, hardware or permissions are unavailable, keep firmware mode. Read the [fan warnings](https://github.com/ayufan/steam-deck-tools/blob/main/docs/fan-control.md) before changing modes. Custom cooling is experimental and may conflict with anti-cheat. Return to firmware mode and exit third-party hardware tools before protected games. Do not disable security features to make a provider run.

The separate Fan Control app targets the older .NET 6 Desktop Runtime. Microsoft lists .NET 6 as [out of support](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core). Firmware control avoids this dependency. Neither SDC nor Deck Manager needs a separate .NET installation.

Temperature and fan RPM appear only when the matching WMI sensors are available through an existing Libre Hardware Monitor provider. Unavailable readings remain blank. No sensor driver is silently installed.

## Reports and privacy

SDC asks once whether it may send reports. Nothing is sent before you answer, and **No thanks** keeps it off. Change your mind at any time under **Settings → Error reports** in either app.

| Sent if you turn it on | Never sent |
| --- | --- |
| Errors and crashes, with user, PC, device and account names removed | What you type or the order of your presses |
| How often and how long each Deck control is pressed, and where the sticks rest | Names of other apps, files or windows |
| Games played with SDC, the controller used and your control settings | Your name, accounts or files |
| SDC and Windows version, and Deck model | |

Settings can show the exact report before it is sent. Each PC uses a random number. The collector does not store IP addresses. **Delete my reports** removes everything stored under it, and the collector deletes the rest after 180 days. **Report a problem** sends one report even when automatic reports are off. Both apps read the collector's address from [sdc.justloofy.dev](https://sdc.justloofy.dev). While the site lists no address, reports stay on the PC.

The source of the website is in site, and the collector is in reports. It is a small Cloudflare Worker with a database. reports/setup.ps1 sets it up on a free Cloudflare account, connects the site to it and creates the key for the private page. Test it with node reports/test.mjs.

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

The native test creates the Xbox, PS4 and PS5 devices with OS attachment turned off. Integration tests send PS2, PS3 and Xbox One reports through a local [USB/IP](https://docs.kernel.org/usb/usbip_protocol.html) test connection. Windows events go to a recording sink. Screens are rendered offscreen. The optional --drivers switch takes a folder of original Valve ZIPs, checks the catalog and extracts every installer into an isolated temporary directory without running it. Both app executables also accept --self-test for hidden startup and resource checks.

Close games and disconnect physical gamepads before the opt-in device tests. **--legacy-devices** temporarily attaches PS2 and PS3 gamepads with the installed USB/IP client, checks HID input and verifies DirectInput effects, motor state and stops. **--xbox-one-device** attaches an Xbox One controller, reads it back through XInput and checks vibration. **--fullscreen** opens the menu over real fullscreen test windows that minimize when they lose focus, like most games. **--busy** fills one processor core and checks that input still arrives on time. **--feedback-devices** attaches Xbox 360, PS4 and PS5 devices in turn and tests motor commands through Windows. The native loopback test also checks speaker isolation and the DualSense haptics callback. **--update-audit** downloads and verifies both public packages as an older client in a temporary directory without executing them.

On a separate development PC without a Deck connected, tests/Check-Tray.ps1 starts both apps in the tray, checks single-instance behavior and profile publication, then requests clean shutdown. The optional --download smoke test downloads and verifies Valve's AMD codec package without installing it.

### Physical Deck acceptance checks

- Verify LCD or OLED detection, matching driver versions, Wi-Fi, Bluetooth, speakers, headphones, graphics, microSD and power after a restart.
- Check both tray icons at sign-in. Test left and right click, scrolling, dragging, touch, keyboard and mouse release on focus loss.
- Measure jitter with a resting thumb, then check slow motion, quick swipes, precision, tap-to-click, drags and a clean stop when lifting off.
- Check left, right and both haptic tests. Verify the last game reading, pause, mute, overlay adjustment and both output methods. Check that vibration stops on game exit.
- Use the tester to press X and R3 separately and together. Check every grip, pad, trigger and stick. Calibrate, test rumble, sleep, wake and reconnect.
- Choose **Use SDC everywhere** and check that Steam restarts, ignores the built-in controls and still sees the virtual controller in its menus and games. Undo it and check that Steam reads the Deck again.
- Check the pointer in a browser, Steam, a launcher, Task Manager and a Windows permission prompt. Alt-tab out of a game and back while holding a button.
- Verify each virtual mode in Game Controllers and Steam. Test one Steam game with native handoff and one non-Steam game with XInput. Check for duplicate input.
- Try Vice City’s Joypad and PC keys presets on foot and in a vehicle. Verify R5 correction, camera, pause and game switching. Check a physical PS2 adapter and wired PS3 pad separately if available.
- With PS5 selected, start a PS5 game, an Xbox-only game and Unturned without changing a setting. Check that each responds.
- Test ••• and keyboard toggling over borderless and exclusive fullscreen games at several resolutions. Confirm that closing the overlay releases its navigation keys. Check optional sensors and fan acknowledgement only on supported hardware.
