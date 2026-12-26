# One Pixel — legacy Jpixel

**Independent Windows desktop companion · Jpixel 1.0.0 · Completed legacy implementation**

One Pixel began as Jpixel, a lightweight desktop island built in C# and Windows Forms. This repository publishes the earlier independent Windows implementation, not the later OpenPixel-based fork or the Android edition.

## What it does

| Area | Capabilities |
| --- | --- |
| Desktop island | Collapsible panel, themes, shortcut controls and reduced motion |
| Media | Windows media sessions, playback, volume, microphone and per-app mixer |
| File shelf | Drag and drop, Windows Share integration for sending to a phone |
| Productivity | Clipboard history, focus timer, reminders, widgets and settings shortcuts |
| Integrations | RSS/Atom news, local Codex thread links and WebView2 chat drawer |
| Gaming | Optional borderless gaming HUD with CPU, audio and frame-timing indicators |
| Taskbar | Optional taskbar replacement with restore and exit controls |

## Architecture

- `src/Jpixel.csproj`: .NET 10 Windows Forms project and package references.
- `src/Island*.cs`: island interface, appearance, integrations, news, sharing, tools, web and widgets.
- `src/Gaming.cs`: gaming HUD and process-related controls.
- `src/TaskbarDock.cs`: optional taskbar functionality.
- `Build.ps1` and `Jpixel.iss`: Windows x64 portable and Inno Setup packaging.
- `JPIXEL-PLAN.md` and `JPIXEL-DESIGN-IMPLEMENTATION.md`: historical design documentation.

## Build from source

Requirements: 64-bit Windows 10 version 2004 or Windows 11, .NET 10 SDK, WebView2 Runtime, and the Intel PresentMon executable described in [vendor setup](src/vendor/README.md). Inno Setup 6 is needed for installer packaging.

```powershell
dotnet restore src/Jpixel.csproj
dotnet build src/Jpixel.csproj -c Release
```

For the portable package and installer, run `./Build.ps1` (adjust the Inno compiler path if needed). The legacy packages are unsigned. No fresh build or compatibility test was performed for this public source snapshot.

## Usage and limitations

Run **dist/Jpixel.exe** directly, or use **dist/Jpixel-Setup.exe** to install Jpixel for your Windows user and add a Start menu entry. Both require 64-bit Windows 10 version 2004 or Windows 11. The packages are unsigned.

- **Ctrl+Alt+F9** opens the island. **Ctrl+Alt+F10** toggles the Windows communications microphone. Change the keys or microphone in Settings.
- Hover to reveal playback controls. Click the island or use the shortcut to open the full panel. Escape collapses it. Settings has a reduce-motion option.
- **Now** shows the active media session, system volume, microphone and the per-app mixer. **Files** is the drag-and-drop shelf. Select a file and choose **Send to phone**, then select Phone Link from Windows Share if it is available.
- **Tools** has clipboard history, a focus timer, reminders, desktop widgets, Windows settings shortcuts, RSS/Atom news, recent local Codex threads, and a WebView2 drawer that accepts YouTube and Kick pop-out chats.
- **Settings** offers three themes and three gaming HUD positions. The optional primary-monitor taskbar includes Start, an open-window picker, pinned apps and a clock. Use **Restore** in the taskbar or exit Jpixel to return to the Windows taskbar.
- Jpixel alerts are visible under **Tools → Notifications**. Reading other apps’ Windows notifications requires a package identity with the Windows notification-listener capability and user consent. The portable and Inno Setup releases are unpackaged.
- The VALORANT profile defaults to **Hide**. The optional HUD is intended for borderless fullscreen. A standard Windows account without permission for real-time ETW will see FPS unavailable. CPU and microphone status remain available. GPU, RAM and average frame time are available under HUD extras. VALORANT and Vanguard compatibility have yet to be verified.
- Right-click the tray icon for Settings or Exit. Jpixel stores settings, shelf references and pinned paths under %LOCALAPPDATA%\Jpixel.

Jpixel uses C#/.NET 10, Windows Forms and Windows APIs, with NAudio WASAPI for audio controls and Intel PresentMon for frame timing. The portable package includes the Windows desktop runtime and starts PresentMon only while the HUD is displayed. Third-party license texts are in src/vendor and embedded in the executable.


## Privacy and security

Personal settings and shelf references remain local. Do not commit credentials, private feed URLs, personal paths or application logs. External services and WebView2 content are subject to their own policies. The gaming HUD is optional; no claim of anti-cheat compatibility is made.

## Roadmap and contributions

This is a completed legacy implementation preserved independently of newer editions. Welcome: reproducible build improvements, accessibility fixes, compatibility investigations, bug reports and documentation. See [CONTRIBUTING.md](CONTRIBUTING.md). The newer fork and Android edition are not included.

## License

MIT for the original Jpixel source. Third-party terms and notices are retained under `src/vendor/`; external components retain their respective licenses.
