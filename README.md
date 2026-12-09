# Scratchpad

A tiny always-on-top, semi-transparent notepad for Windows that lives in the tray.

| Key | Action |
| --- | --- |
| `Ctrl+Shift+Space` | Show / hide (global hotkey, configurable) |
| `Esc` | Hide |
| `Ctrl+Q` | Quit |
| `Ctrl+Backspace` | Delete previous word |
| Alt+drag, middle-drag, or drag the margin | Move |
| Drag edges/corners | Resize |

Tray icon: left-click toggles the pad. Right-click opens a menu with Settings (hotkey, opacity, font, notes file), Open notes folder, Start with Windows, and Quit.

## Install

```powershell
.\install.ps1             # build, install per-user, enable autostart, launch
.\install.ps1 -Uninstall  # remove exe, Start menu entry and autostart (keeps notes)
```

No admin rights or SDK needed. `build.ps1` compiles `src\*.cs` with the .NET Framework 4.x `csc.exe` that ships with Windows, so only C# 5 syntax works.

| What | Where |
| --- | --- |
| Program | `%LOCALAPPDATA%\Programs\Scratchpad\Scratchpad.exe` |
| Notes | `%APPDATA%\Scratchpad\notes.txt` (UTF-8, atomic saves) |
| Settings | `%APPDATA%\Scratchpad\settings.json` |
| Log | `%LOCALAPPDATA%\Scratchpad\scratchpad.log` |
| Autostart | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Scratchpad` |

Launching the exe while it's already running shows the existing pad. `Scratchpad.exe --quit` asks the running copy to save and exit.
