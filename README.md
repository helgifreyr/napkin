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

Settings live on the back of the napkin: hotkey, opacity, font, notes file, vim mode, start with Windows. Changes apply immediately. The napkin remembers its size and position (saved as soon as you move or resize it).

`Ctrl+Z` / `Ctrl+Y` undo and redo many steps, not just one.

## Vim mode

Off by default; turn it on with "[ ] vim mode" on the back of the napkin. The napkin opens in normal mode and shows the mode along the bottom.

| | |
| --- | --- |
| Modes | `i a I A o O`, `v V`, `Esc` / `Ctrl+[` back to normal. `Esc` in normal mode hides the napkin |
| Motions | `h j k l w W b B e E 0 ^ $ gg G f F t T ; , { } + -`, `gj gk` (screen lines), counts (`3w`, `d2w`) |
| Operators | `d c y` with any motion or text object, `dd cc yy`, `x X s S D C Y p P r J ~` |
| Text objects | `iw aw iW aW i" a" i' a' i( a( ib i{ a{ iB i[ a[ i< a< ip ap` |
| Search | `/` `?` then `Enter`, `n N`, `* #` (plain text, smartcase, wraps) |
| Other | `u` / `Ctrl+R` undo and redo, `.` repeats the last change |

Yank and delete go to the Windows clipboard, and `p` pastes whatever is on it, so copying between Napkin and other apps just works. Not supported: macros, marks, named registers, `:` commands.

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
