# Napkin

For back-of-the-napkin notes. A tiny always-on-top, semi-transparent notepad for Windows that lives in the tray.

| Key | Action |
| --- | --- |
| `Ctrl+Shift+Space` | Show / hide (global hotkey, configurable) |
| `Esc` | Hide |
| `Ctrl+Q` | Quit |
| `Ctrl+Backspace` | Delete previous word |
| `Ctrl+,` or click the folded corner | Flip to settings (Esc flips back) |
| Alt+drag, middle-drag, or drag the margin | Move |
| Drag edges/corners | Resize |

Settings live on the back of the napkin: hotkey, opacity, font, notes file, start with Windows. Changes apply immediately.

Tray icon: left-click toggles the pad. Right-click for Settings, Open notes folder, Start with Windows, and Quit.

## Install

```powershell
.\install.ps1             # build, install per-user, enable autostart, launch
.\install.ps1 -Uninstall  # remove exe, Start menu entry and autostart (keeps notes)
```

No admin rights or SDK needed. `build.ps1` compiles `src\*.cs` with the .NET Framework 4.x `csc.exe` that ships with Windows, so only C# 5 syntax works.

| What | Where |
| --- | --- |
| Program | `%LOCALAPPDATA%\Programs\Napkin\Napkin.exe` |
| Notes | `%APPDATA%\Napkin\notes.txt` (UTF-8, atomic saves) |
| Settings | `%APPDATA%\Napkin\settings.json` |
| Log | `%LOCALAPPDATA%\Napkin\napkin.log` |
| Autostart | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Napkin` |

Launching the exe while it's already running shows the existing pad. `Napkin.exe --settings` opens it flipped to the settings side; `Napkin.exe --quit` asks the running copy to save and exit.
