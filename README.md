# Scratchpad

A tiny always-on-top, semi-transparent notepad for Windows, written in PowerShell + WinForms.

| Key | Action |
| --- | --- |
| `Ctrl+Shift+Space` | Show / hide (global hotkey) |
| `Esc` | Hide |
| `Ctrl+Q` | Quit |
| Alt+drag, middle-drag, or drag the border | Move |
| Drag edges/corners | Resize |

Notes auto-save (UTF-8) to `Desktop\scratchpad.txt`. Pass `-SavePath` to use another file.

## Install

```powershell
.\install.ps1            # adds a Startup shortcut, launches at logon
.\install.ps1 -Uninstall # removes it
```

The shortcut runs `conhost.exe --headless powershell.exe ... -File Scratchpad.ps1`, so no console window flashes.
Re-run `install.ps1` if you move the folder.

## Troubleshooting

Log: `%LOCALAPPDATA%\Scratchpad\scratchpad.log`. It records startup, save errors, and hotkey registration failures.
Only one instance runs at a time; extra launches exit immediately.
