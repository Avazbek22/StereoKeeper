<p align="center">
  <img src="StereoKeeper/Assets/AppIcon.png" width="168" alt="StereoKeeper Windows Bluetooth audio fix logo">
</p>

<h1 align="center">StereoKeeper</h1>

<p align="center"><sub>Formerly BluetoothHandsFreeToggle</sub></p>

<p align="center">
  <strong>Fix low-quality Bluetooth headset audio and stuck Hands-Free mode on Windows 10 and Windows 11.</strong>
</p>

<p align="center">
  Built for Call of Duty and Warzone players, gamers, streamers, developers, and anyone whose headphones suddenly sound like a phone call.
</p>

<p align="center">
  <a href="https://github.com/Avazbek22/StereoKeeper/releases/latest">
    <img src="https://img.shields.io/github/v/release/Avazbek22/StereoKeeper?style=flat-square&color=2ea043&label=release" alt="Latest release">
  </a>
  <a href="https://github.com/Avazbek22/StereoKeeper/releases">
    <img src="https://img.shields.io/github/downloads/Avazbek22/StereoKeeper/total?style=flat-square&color=0078d4" alt="Total downloads">
  </a>
  <a href="https://apps.microsoft.com/detail/9N3QLB1RBBBC">
    <img src="https://img.shields.io/badge/Microsoft%20Store-available-0078D4?style=flat-square&logo=microsoftstore&logoColor=white" alt="Available in the Microsoft Store">
  </a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows11&logoColor=white" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/languages-30-EF2D5E?style=flat-square" alt="30 interface languages">
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/license-MIT-blue?style=flat-square" alt="MIT license">
  </a>
</p>

<p align="center">
  <a href="#app-demo">Demo</a> •
  <a href="#download">Download</a> •
  <a href="#typical-use-cases">Use cases</a> •
  <a href="#what-the-buttons-do">Buttons</a> •
  <a href="#quick-start">Quick start</a> •
  <a href="#languages">Languages</a> •
  <a href="#troubleshooting-playbook">Troubleshooting</a> •
  <a href="#frequently-asked-questions">FAQ</a> •
  <a href="#build-from-source">Build</a>
</p>

---

> **Call of Duty, Warzone, Discord, or another game opened your Bluetooth microphone—and now the whole game sounds bad, compressed, or mono?**

StereoKeeper (formerly BluetoothHandsFreeToggle) is a free, open-source Windows tray app that fixes Bluetooth headphones stuck in mono, low-quality "phone call" sound on Windows 10 and Windows 11. Windows switches headphones from high-quality A2DP stereo to the Hands-Free Profile (HFP) as soon as Call of Duty voice chat, Discord, a browser, or recording software opens the headset microphone—and often fails to switch back. The app shows when your headphones drop into call mode, names the app that took the microphone, and brings stereo back **by itself** a few seconds after that app is done with the mic: no button, no admin rights, and the headset microphone keeps working. **Restore stereo** does the same with one click, and **Always stereo** blocks call mode for good if you use another microphone; turning it off puts Windows back exactly as it was.

---

<a id="app-demo"></a>
## App demo 🎬

<p align="center">
  <img src=".github/assets/app-panel.png" width="900" alt="StereoKeeper tray panel on Windows 11: Bluetooth headphones in call mode because Discord uses the microphone, stereo restored with one click, Always stereo turned on">
</p>

Click the tray icon: the panel shows whether your headphones play in stereo or are stuck in call mode, which apps hold the headset microphone, and what automatic restore is waiting for. Stereo comes back by itself once the microphone is free, or right away with one button.

<p align="center">
  <img src=".github/assets/app-screens.png" width="900" alt="StereoKeeper bringing stereo back with live steps, settings with start with Windows, notifications and copy info for the developer, and the built-in help">
</p>

Every action shows what Windows is doing right now, settings are one click away, and the built-in help explains in plain words what each button changes and how to undo it.

---

<a id="download"></a>
## Download 🚀

<p align="center">
  <a href="https://apps.microsoft.com/detail/9N3QLB1RBBBC?mode=direct">
    <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="220" alt="Get StereoKeeper from the Microsoft Store">
  </a>
</p>

**Microsoft Store:** one-click install with automatic updates, for x64 and Arm PCs.

**Latest GitHub release:**
👉 [https://github.com/Avazbek22/StereoKeeper/releases/latest](https://github.com/Avazbek22/StereoKeeper/releases/latest)

**Install via WinGet (Windows):** `winget install OlimoffDev.StereoKeeper`, then run `stereokeeper`.

---

<p align="center">
  <a href="https://boosty.to/avazbek22">
    <img src=".github/assets/boosty-support.svg" width="800" alt="Support StereoKeeper on Boosty">
  </a>
</p>

## Why use it?

| 🎮 Game-friendly | 🛡️ Recoverable | ⚡ Fast |
|:---|:---|:---|
| Stereo comes back by itself after games, voice chat, calls, or capture software. | Always stereo saves the original Windows service state before changing anything and puts it back exactly. | Download one self-contained `.exe` of about 21 MB; no installer, no background service, and no separate .NET runtime. |

Additional highlights:

- **Restore stereo automatically** brings stereo back a few seconds after an app stops using the headset microphone, with no admin rights and no Windows prompt. It pauses itself if an app keeps grabbing the microphone right after every restore.
- Lives in the tray: the dot on the icon shows stereo, call mode, or Always stereo at a glance.
- **Restore stereo** reconnects the headphones out of call mode in a second or two, without admin rights, and keeps the headset microphone working.
- The panel names the apps that keep the headset in call mode (for example, "Discord is using the headphone microphone") and warns when the headset is the default Windows microphone.
- Optional Windows notifications when an app turns the headset microphone on, and when stereo comes back.
- **Always stereo** blocks call mode for reliable high-quality playback.
- Turning Always stereo off returns the exact saved service startup and running state.
- Final state verification after every operation, with a report you can copy for the developer.
- **Copy diagnostic info** in Settings copies the app and Windows version, the headphone mode, and the error log for a bug report, with your user folder hidden.
- If the panel ever cannot start, Windows shows a message instead, and with Always stereo on it offers to put Windows back first.
- 30-language interface with smart Windows language detection and a saved manual choice.
- Built-in help and safe handling of partial failures.
- Light in the background: about 25 MB of memory, near-zero CPU, and no GPU use, so games keep the whole graphics card.

## Typical use cases

### Call of Duty or Warzone voice chat ruins Bluetooth audio

You launch Call of Duty, enter a Warzone match, or enable voice chat in a Black Ops multiplayer lobby. Windows activates the headset microphone, switches from A2DP stereo to HFP call mode, and gunfire, footsteps, music, and spatial audio suddenly sound thin and flat.

Leave the match or turn the in-game Bluetooth microphone off: with **Restore stereo automatically** on, stereo comes back by itself a few seconds later. Otherwise click **Restore stereo**. If you use a laptop, USB, or standalone microphone and only need the headset for playback, turn on **Always stereo** so Windows cannot select Bluetooth HFP again.

### The game closed, but the headset is still stuck in Hands-Free mode

Some games and communication apps release the microphone without Windows restoring the original stereo route. Automatic restore notices that the microphone is free and reconnects the headphones' hands-free link, which ends that stuck call session; **Restore stereo** does the same on demand.

### Discord and a game are fighting over the headset

Running Discord, Steam Chat, Xbox Game Bar, or in-game voice chat alongside a game can keep the Bluetooth microphone active. The panel shows which app it is. Select a laptop or USB microphone in that app: high-quality game audio comes back by itself, or right away with **Restore stereo**.

### Streaming or recording software triggered low-quality sound

OBS, NVIDIA ShadowPlay, browser recording tools, and other capture software may open the default headset microphone. After changing their input device or stopping capture, stereo comes back by itself, or click **Restore stereo**.

### You want maximum game audio quality and use a separate microphone

**Always stereo** is designed for this setup. It disables Bluetooth Classic HFP system-wide, forcing Windows to prioritize high-quality A2DP playback. Turn it off later to return the previous HFP configuration; if HFP was enabled before, the headset microphone becomes available again.

<a id="what-the-buttons-do"></a>
## What the buttons do

| Control | What it does | Headset microphone | Best used when |
|:---|:---|:---:|:---|
| **Tray icon and panel** | Reads the supported HFP services and shows which apps are using the headset microphone, without changing anything. | Available | You want to see the current state or find the app that switched the headset to call mode. |
| **Restore stereo automatically** | Waits until no app has used the headset microphone for 4 seconds, then reconnects the headphones' hands-free link so Windows returns to A2DP stereo. Pauses for 10 minutes if an app takes the microphone right after every restore or restoring fails three times in a row. On for new installs, off after an update until you turn it on. | Preserved | You use the headset microphone now and then and want stereo back after every call, recording, or match. |
| **Restore stereo** | Asks the headphone driver to disconnect and reconnect the hands-free (HFP) link with the standard Bluetooth audio requests, without admin rights. Headphones whose driver does not support this, and an HFP service stuck in the Stopping state, get the previous fix instead: a restart of the active HFP services, which Windows asks permission for. | Preserved | An app released the microphone, but Windows stayed in call mode. |
| **Always stereo: on** | Stops and disables Bluetooth Classic HFP system-wide after saving the original state. | Disabled | You need reliable stereo playback and can use another microphone—or no microphone. |
| **Always stereo: off** | Exactly restores the startup and Running/Stopped state saved when it was turned on. Without a saved state, it uses `Manual + Running` recovery defaults. | Previous state | You want the headset microphone back and Windows as it was before. |

The caption under the switch always says which case you are in: **Off** means Windows is set up exactly as it would be without StereoKeeper; **On** means the headset microphone is off until you turn the switch off.

> [!IMPORTANT]
> Bluetooth Classic cannot provide A2DP-quality stereo playback while the headset's HFP microphone is actively in use. Restore stereo and automatic restore clear a **stuck** HFP session, but they cannot bypass this Bluetooth limitation: while an app records from the headset microphone, the headphones stay in call mode. Always stereo solves the quality problem by disabling HFP, which also disables the Bluetooth headset microphone.

On Windows 11, A2DP and HFP are exposed through unified audio endpoints, and Windows automatically selects HFP when an application opens the headset microphone. For the platform details, see [Microsoft's Bluetooth Classic Audio documentation](https://learn.microsoft.com/windows-hardware/drivers/bluetooth/bluetooth-classic-audio).

## Quick start

1. Download `StereoKeeper-v<version>-win-x64.exe` (or `win-arm64` for ARM PCs) from the [latest release](https://github.com/Avazbek22/StereoKeeper/releases/latest), or install it from the [Microsoft Store](https://apps.microsoft.com/detail/9N3QLB1RBBBC) or with WinGet.
2. Run it. The icon appears in the Windows tray (check the hidden icons arrow and pin it to the taskbar if you like).
3. Click the icon. If the headphones are in call mode, the panel names the app that is using the headset microphone.
4. Keep **Restore stereo automatically** on: stereo comes back by itself a few seconds after that app is done with the microphone. It is on for new installs; after an update from an earlier version, turn it on in the panel.
5. Want stereo right now? Click **Restore stereo**. The sound cuts out for a second or two and comes back in stereo, with no Windows prompt.
6. If you do not need the headset microphone, turn on **Always stereo**. Windows asks for permission: click **Yes**.
7. Turn **Always stereo** off at any time to put everything back exactly as it was.

After an operation, reconnect the headset or restart audio playback if a game cached the previous Windows audio route.

Settings (the gear in the panel) let you start the app with Windows, turn notifications on or off (including one each time stereo comes back by itself), and pick a language. They are stored in:

```text
%AppData%\StereoKeeper\
```

## Languages

On the first run, StereoKeeper checks the ordered Windows UI language preferences and selects the first supported match. Regional fallbacks are handled deliberately: Traditional and Simplified Chinese stay separate, Spanish distinguishes Spain and Latin America, Portuguese distinguishes Brazil and Portugal, and Norwegian variants resolve to Bokmål. Pick another language in the panel's settings; the choice is remembered for future runs.

| | Supported interface languages |
|:--|:--|
| **Core** | English, Русский |
| **East Asia** | 简体中文, 繁體中文, 日本語, 한국어 |
| **Western Europe** | Deutsch, Français, Español (España), Español (Latinoamérica), Português (Brasil), Português (Portugal), Italiano, Nederlands |
| **Northern Europe** | Svenska, Dansk, Norsk bokmål, Suomi |
| **Central & Eastern Europe** | Polski, Українська, Čeština, Magyar, Română, Ελληνικά, Български |
| **Türkiye & Southeast Asia** | Türkçe, ไทย, Bahasa Indonesia, Bahasa Melayu, Tiếng Việt |

## Troubleshooting playbook

### Call of Duty or Warzone Bluetooth audio sounds bad

1. Disable in-game voice chat or select a laptop/USB microphone in the Call of Duty audio settings.
2. Close any lobby, overlay, or background voice application still using the Bluetooth microphone.
3. Wait a few seconds for automatic restore, or click **Restore stereo**.
4. Restart the game audio or reconnect the headset if the old route was cached.
5. If you do not need the headset microphone, turn on **Always stereo** for reliable A2DP playback.

### Audio became bad after voice chat

1. Exit every app that might be capturing the Bluetooth microphone.
2. Wait a few seconds for automatic restore, or click **Restore stereo**.
3. Restart playback or reconnect the headset if necessary.

### Audio becomes bad again immediately

An application is probably still opening the HFP microphone. The panel names every app that is recording from the headset microphone right now. Also check:

- In-game voice chat and microphone settings.
- Discord, Steam Chat, Teams, or another communication app.
- OBS, ShadowPlay, audio recorders, browser permissions, and background tabs.
- The selected input device in Windows and each running application.

Disable microphone access in that application, select a laptop/USB microphone, or turn on **Always stereo**.

### Automatic restore paused itself

StereoKeeper pauses automatic restore for 10 minutes in two cases: an app takes the headset microphone again right after every restore (usually a voice assistant or an app that listens all the time), or restoring failed three times in a row. Without the pause the headphones would reconnect over and over. The panel names the app or shows what went wrong, and **Restore stereo** still works during the pause. If restoring keeps failing, the panel offers **Restart headphone audio**, which restarts the HFP services with Windows' permission.

### The headset microphone did not come back

A few headphones do not bring the microphone back after the hands-free link is reconnected. StereoKeeper asks for it again three times over a few minutes. If that does not help, the panel offers **Open Bluetooth settings**: turn the headphones off and on, or click **Connect** there.

### I need the headset microphone again

Turn **Always stereo** off. It returns the service configuration saved when you turned it on. If no saved state exists, the app uses conservative recovery defaults: `Manual + Running`.

### Turning Always stereo off only completed partially

Turn it off again. The saved state is intentionally kept until every supported service has been successfully restored and verified.

### The panel does not open

Windows shows a message with the reason and the log location instead of the panel. If Always stereo is on at that moment, the same message offers to put Windows back as it was, so the headset microphone never stays switched off. Attach the log from `%LocalAppData%\StereoKeeper\logs\app.log` to your [issue report](https://github.com/Avazbek22/StereoKeeper/issues/new).

## Safety and recovery

Before Always stereo changes service configuration, the original state is stored in:

```text
%ProgramData%\BluetoothHandsFreeToggle\backup.json
```

The folder keeps the app's former name on purpose: a state saved by version 2.x is still found and restored.

Recovery behavior is intentionally conservative:

- If a backup cannot be created, Always stereo makes no service changes.
- Turning Always stereo on again preserves the first original-state backup.
- Backups are written atomically through a temporary file and stored with a protected Windows ACL.
- Partial restore attempts keep the backup for another retry.
- A fully successful and verified restore removes the backup.
- A system-wide named mutex prevents concurrent operations in different Windows sessions from racing over services or backup state.
- Every operation reads the final Windows service state and reports partial failures.
- Live progress is shown while services stop and start, so a slow operation never looks frozen.
- Restore stereo and automatic restore send only the headphone driver's standard disconnect and reconnect requests for the hands-free link; they change no service, setting, or file, and need no elevation.
- Service changes run in a separate elevated worker that reports back to the tray app over a named pipe only that worker can connect to.
- Always stereo disables HFP startup **before** stopping the service, so device triggers or SCM recovery actions cannot restart it midway.

### Hung service recovery

Windows sometimes leaves an HFP service hung in the *Stopping* state. The Service Control Manager then rejects every further start or stop request until the service's process exits, which normally means a reboot. StereoKeeper detects this case and resolves it safely:

- Transitions are tracked with the service's own checkpoint and wait hint, the way the SCM protocol intends. A slow service that keeps reporting progress is never treated as hung.
- A service is considered hung only after it stops reporting progress for its declared wait hint (clamped to 5–15 seconds).
- The host process is terminated only if **all** of these hold, re-verified while a handle to the process is held so its PID cannot be reused in between:
  - the service is still pending in exactly that process;
  - the process hosts nothing but `BTAGService` / `BthHFSrv`;
  - the process image is `%SystemRoot%\System32\svchost.exe`.
- A shared service host (common on PCs with less than 3.5 GB RAM), an unexpected host, or a failed termination is never forced. The app explains why and asks for a Windows restart instead. Always stereo's Disabled startup still takes effect after that restart.
- A service is force-recovered at most once per step. If it hangs again, the app stops and asks for a restart instead of looping.
- Restore keeps its backup until the restored state is fully verified, including after a required restart.

Apart from the standard Bluetooth audio requests that reconnect the headphones, the app works through the Windows Service Control Manager API. It does **not**:

- Uninstall or replace Bluetooth drivers.
- Remove Bluetooth pairings.
- Modify headset firmware.
- Directly edit service startup values in the registry.
- Disable core Bluetooth services such as `bthserv` or `BluetoothUserService`.
- Terminate any process other than an isolated `svchost.exe` that hosts only a hung HFP service.

## Supported Windows components

The target list is intentionally small:

| Service | Purpose |
|:---|:---|
| `BTAGService` | Bluetooth Audio Gateway used for HFP on many Windows 11 systems. |
| `BthHFSrv` | Bluetooth Hands-Free service present on some Windows 10 systems. |

Always stereo affects Bluetooth Classic HFP **system-wide**, not one selected headset. Bluetooth LE Audio and vendor-specific Bluetooth stacks may behave differently.

### Compatibility

- Windows 10 or Windows 11.
- Official release builds: self-contained single-file `win-x64` and `win-arm64`.
- Bluetooth Classic headsets using A2DP/HFP.
- Showing the status, Restore stereo, and automatic restore need no special rights. Windows asks for administrator permission (UAC) only when the app changes services: for Always stereo, and to restart headphone audio that is stuck or cannot be reconnected any other way.

## Frequently asked questions

### Why do my Bluetooth headphones sound bad in Call of Duty or Warzone?

Call of Duty voice chat can open the Bluetooth headset microphone. On Bluetooth Classic devices, Windows must then switch from high-quality A2DP stereo to the lower-bandwidth HFP call profile. The result can sound flat, compressed, mono, or similar to telephone audio.

### Why is my Bluetooth headset still in Hands-Free mode after closing the game?

The game, an overlay, Discord, or another background process may still hold the microphone open. Windows can also leave the HFP session stuck after the microphone is released. Close every microphone user: with automatic restore on, stereo comes back by itself a few seconds later; otherwise click Restore stereo.

### Will stereo come back by itself after a call or a game?

Yes, with **Restore stereo automatically** on. StereoKeeper watches which apps record from the headset microphone, the same information as the microphone icon in the taskbar. Once none has used it for 4 seconds, it reconnects the headphones' hands-free link, and Windows switches back to A2DP stereo. The sound cuts out for a second or two, Windows may briefly play through the laptop speakers, and the headset microphone keeps working for the next call. The 4 seconds keep push-to-talk and short pauses from interrupting your audio.

### Can I use the Bluetooth headset microphone and high-quality game audio simultaneously?

Not with the Bluetooth Classic A2DP/HFP combination. A2DP provides high-quality stereo output, while HFP provides two-way call audio with reduced playback quality. Use a laptop or USB microphone if you want clear game audio and voice chat at the same time.

### Does this fix Bluetooth audio in Discord, Steam, OBS, and browsers?

It can fix audio that remains stuck in HFP after those applications stop using the headset microphone. If an application is still actively recording from the Bluetooth microphone, Windows will continue to require HFP until you change or disable that input.

### Is Always stereo permanent?

No. Always stereo stores the original service configuration first. Turn the switch off to return the saved startup and running state.

### How do I put everything back as it was before the app?

Restore stereo and automatic restore change nothing in Windows. Always stereo is the only setting the app changes, so:

1. Turn **Always stereo** off if it is on.
2. In the panel's settings, turn off **Start with Windows**.
3. Quit the app and uninstall it (Settings → Apps, `winget uninstall`, or delete the file if you downloaded it yourself).

Do step 1 before uninstalling: once removed, the app can no longer restore the headset microphone. Only the app's settings in `%AppData%\StereoKeeper` and its log in `%LocalAppData%\StereoKeeper` remain (after an update from 2.x, also `%AppData%\BluetoothHandsFreeToggle`); you can delete those folders.

### Does it work with AirPods, Sony, Bose, JBL, or my gaming headset?

The app works at the Windows level, not with a particular model. Windows switches every Bluetooth Classic headset to HFP the same way, whether it is AirPods, Sony WH/WF, Bose, JBL, Jabra, or a Bluetooth gaming headset. Bluetooth LE Audio devices and headsets with their own USB dongle use a different audio path and may not need the app at all.

### How is this different from turning off "Hands-Free Telephony" in Devices and Printers?

That manual workaround switches HFP off for one paired device and has to be undone by hand. Restore stereo fixes a stuck call without changing anything, automatic restore does it for you after every call, and Always stereo blocks call mode for every headset with one switch, remembers the original Windows state, and puts it back exactly when you turn it off.

### Does it need administrator rights or run in the background?

Showing the status, Restore stereo, and automatic restore need no special rights. Windows asks for permission only when you flip Always stereo, or when headphone audio has to be restarted because it is stuck or the headphones cannot be reconnected any other way; that part runs in a separate short-lived process. The app installs no service or driver, and it starts with Windows only if you turn that on in Settings.

### Why is it called StereoKeeper now?

Up to version 2.2 the app was called BluetoothHandsFreeToggle. Version 3.0 renamed it to StereoKeeper: the name says what the app does, keeps your headphones in stereo, and leaves out the Bluetooth trademark. Old GitHub links redirect here, and the Windows state saved by Hard mode in 2.x is still restored when you turn Always stereo off. The WinGet package moved to `OlimoffDev.StereoKeeper`: if you installed 2.x with WinGet, run `winget uninstall OlimoffDev.BluetoothHandsFreeToggle` and then `winget install OlimoffDev.StereoKeeper`.

### Do I need to install .NET?

No. The official `win-x64` and `win-arm64` releases are self-contained single executables. The .NET 10 SDK is required only when building the project from source.

## For developers

The codebase keeps Windows-specific operations separate from recovery logic:

```text
StereoKeeper/
├── App/            Startup, single instance, elevated worker, and crash log
├── Core/           Automatic restore, stereo reconnect and restart, Always stereo, status, and backup logic
├── Gui/            Tray icon, panel, and notifications (Avalonia)
├── Localization/   30-language resources and smart culture matching
└── Windows/        Service Control Manager, Core Audio, and Bluetooth audio driver integration

StereoKeeper.Tests/
└── Unit and headless UI tests for state transitions, backups, failures, the panel, and localization
```

Quality safeguards include nullable reference types, recommended .NET analyzers, warnings treated as errors, final-state verification, and unit tests for recovery-critical paths.

## Build from source

Requirements:

- Windows 10 or Windows 11.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- Git.

```powershell
git clone https://github.com/Avazbek22/StereoKeeper.git
cd StereoKeeper

dotnet restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build --no-restore
```

Create verified release artifacts for `win-x64` and `win-arm64`:

```powershell
.\scripts\Publish-Release.ps1
```

The release script requires a clean `master` branch synchronized with `origin/master`,
runs all tests, publishes both architectures, and generates SHA-256 checksums. For a
local packaging test from another branch or a dirty working tree:

```powershell
.\scripts\Publish-Release.ps1 -SkipRepositoryChecks
```

Release files are placed under:

```text
artifacts/release/v<version>/
```

Prepare and validate the next WinGet update from those local release artifacts:

```powershell
.\scripts\Publish-WinGet.ps1 `
  -Mode Update `
  -LocalArtifactsDirectory .\artifacts\release\v<version> `
  -LocalOnly `
  -NonInteractive
```

This produces x64/Arm64 manifests plus localized metadata for all 30 interface languages without submitting a pull request. After the matching GitHub release is public, rerun without `-LocalArtifactsDirectory`; add `-InstallTest` for the public installer check and `-Submit` only when you intentionally want WingetCreate to open the PR.

Build the Microsoft Store submission (x64/Arm64 MSIX bundle and the Partner Center listing import folder):

```powershell
.\scripts\Publish-Store.ps1
```

The Store edition, local testing with a test certificate, and the Partner Center steps are described in [packaging/store/README.md](packaging/store/README.md).

## Support the project

StereoKeeper is free and open source. If it saved your game night, stream, meeting, or debugging session, consider supporting continued development and testing:

<p align="center">
  <a href="https://boosty.to/avazbek22">
    <img src=".github/assets/boosty-support.svg" width="800" alt="Support StereoKeeper on Boosty">
  </a>
</p>

## Contributing

Bug reports, reproducible Windows/Bluetooth edge cases, and focused pull requests are welcome. The quickest way to report a problem: open Settings, click **Copy diagnostic info**, and paste the result into a new issue together with your headset model and the app that triggered call mode.

- [Open an issue](https://github.com/Avazbek22/StereoKeeper/issues/new)
- [View the source](https://github.com/Avazbek22/StereoKeeper)

## Privacy

StereoKeeper collects no data and makes no network connections. See the [privacy policy](PRIVACY.md).

## Trademarks

The Bluetooth® word mark and logos are registered trademarks owned by Bluetooth SIG, Inc. StereoKeeper is an independent open-source project: it is not affiliated with, endorsed by, or sponsored by Bluetooth SIG, and it claims no rights to these trademarks. The Bluetooth logo in the app icon only shows that the app works with Bluetooth headphones.

Windows is a trademark of the Microsoft group of companies. Other product and company names mentioned here, such as Call of Duty, Warzone, Discord, Steam, OBS, and Microsoft Teams, belong to their respective owners and are used only to describe compatibility.

## License

Released under the [MIT License](LICENSE).

© 2026 Avazbek Olimov
