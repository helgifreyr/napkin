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
powershell -ExecutionPolicy Bypass -File .\install.ps1             # build, install per-user, launch
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall  # remove exe, Start menu entry, autostart and log (keeps notes)
```

Windows blocks unsigned scripts by default, hence `-ExecutionPolicy Bypass` (it applies to that one run only). If you downloaded the repo as a zip, you may also need `Get-ChildItem -Recurse | Unblock-File` first.

A fresh install turns on "Start with Windows"; reinstalling keeps whatever you had. Toggle it from the tray menu or the back of the napkin.

No admin rights or SDK needed. `build.ps1` compiles `src\*.cs` with the .NET Framework 4.x `csc.exe` that ships with Windows, so only C# 5 syntax works.

| What | Where |
| --- | --- |
| Program | `%LOCALAPPDATA%\Programs\Napkin\Napkin.exe` |
| Notes | `%APPDATA%\Napkin\notes.txt` (UTF-8, saved half a second after you stop typing) |
| Settings | `%APPDATA%\Napkin\settings.json` |
| Log | `%LOCALAPPDATA%\Napkin\napkin.log` |
| Autostart | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Napkin` |

## Keeping notes safe

- Saves are atomic and flushed to disk, so a crash or power cut leaves the old file or the new one, never half of each.
- If the notes file is changed by something else (another editor, a sync client, a drive that came online late), Napkin doesn't overwrite it. It reloads the file and puts what you'd typed in a `napkin-unsaved-<time>.txt` next to it.
- If a save fails, the folded corner turns red, a tray notification says why, and Napkin keeps retrying. If you quit before it works, your text goes to a `napkin-unsaved-<time>.txt` file.
- A notes file that can't be read, or isn't plain text, opens read-only so it can't be overwritten.
- If `settings.json` is broken (for example a hand-edited path with single backslashes), Napkin starts with defaults, tells you, and keeps the broken file as `settings.json.bad-<time>`. Relative notes paths are relative to `%APPDATA%\Napkin`.

Launching the exe while it's already running shows the existing pad. `Napkin.exe --settings` opens it flipped to the settings side; `Napkin.exe --quit` asks the running copy to save and exit.
