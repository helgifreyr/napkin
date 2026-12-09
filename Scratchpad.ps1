#Requires -Version 5.1
# Floating, always-on-top, semi-transparent scratchpad.
#   Ctrl+Shift+Space  toggle (global)
#   Esc               hide
#   Ctrl+Q            quit
#   Alt+drag / middle-drag to move, drag edges to resize
param(
    # Where notes are stored. Kept outside the repo on purpose.
    [string]$SavePath = (Join-Path ([Environment]::GetFolderPath('Desktop')) 'scratchpad.txt')
)

Add-Type -AssemblyName System.Windows.Forms, System.Drawing

# --- Logging -----------------------------------------------------------------
$logDir  = Join-Path $env:LOCALAPPDATA 'Scratchpad'
$logPath = Join-Path $logDir 'scratchpad.log'
function Write-Log([string]$msg) {
    try {
        if (-not (Test-Path $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }
        Add-Content -Path $logPath -Value ("{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $msg) -Encoding UTF8
    } catch { }
}

# --- Single instance -----------------------------------------------------------
$createdNew = $false
$script:mutex = New-Object Threading.Mutex($true, 'Local\FloatingScratchpad', [ref]$createdNew)
if (-not $createdNew) { exit 0 }

[Windows.Forms.Application]::SetUnhandledExceptionMode('CatchException')
[Windows.Forms.Application]::add_ThreadException({ Write-Log "Unhandled UI exception: $($_.Exception)" })

# --- Win32 interop -----------------------------------------------------------
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class Win32 {
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
"@

Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Windows.Forms;

public class FloatingPad : Form {
    public Action OnHotkey;
    public FloatingPad() {
        this.FormBorderStyle = FormBorderStyle.None;
        this.TopMost = true;
        this.ShowInTaskbar = false;
        this.Opacity = 0.90;
        this.Size = new Size(450, 320);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.BackColor = ColorTranslator.FromHtml("#181818");
        this.Padding = new Padding(12); // margin + resize border
    }
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x0312 && OnHotkey != null) { OnHotkey(); return; }   // WM_HOTKEY
        if (m.Msg == 0x0084) {                                              // WM_NCHITTEST: edge resize
            base.WndProc(ref m);
            Point pos = this.PointToClient(new Point(m.LParam.ToInt32()));
            int b = 8;
            if (pos.X <= b && pos.Y <= b) m.Result = (IntPtr)13;
            else if (pos.X >= ClientSize.Width - b && pos.Y <= b) m.Result = (IntPtr)14;
            else if (pos.X <= b && pos.Y >= ClientSize.Height - b) m.Result = (IntPtr)16;
            else if (pos.X >= ClientSize.Width - b && pos.Y >= ClientSize.Height - b) m.Result = (IntPtr)17;
            else if (pos.X <= b) m.Result = (IntPtr)10;
            else if (pos.X >= ClientSize.Width - b) m.Result = (IntPtr)11;
            else if (pos.Y <= b) m.Result = (IntPtr)12;
            else if (pos.Y >= ClientSize.Height - b) m.Result = (IntPtr)15;
            return;
        }
        base.WndProc(ref m);
    }
}
"@

# --- Persistence ---------------------------------------------------------------
$utf8 = New-Object Text.UTF8Encoding($false)

function Read-Notes {
    if (-not (Test-Path -LiteralPath $SavePath)) { return '' }
    $bytes = [IO.File]::ReadAllBytes($SavePath)
    $start = 0
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { $start = 3 }
    try {
        # Strict UTF-8; older versions of this script saved in the ANSI code page.
        return (New-Object Text.UTF8Encoding($false, $true)).GetString($bytes, $start, $bytes.Length - $start)
    } catch {
        return [Text.Encoding]::Default.GetString($bytes)
    }
}

$script:dirty = $false
function Save-Notes {
    if (-not $script:dirty) { return }
    try {
        # Write to a temp file then swap it in, so a crash never leaves a half-written file.
        $tmp = "$SavePath.tmp"
        [IO.File]::WriteAllText($tmp, $box.Text, $utf8)
        if (Test-Path -LiteralPath $SavePath) {
            [IO.File]::Replace($tmp, $SavePath, [NullString]::Value)
        } else {
            [IO.File]::Move($tmp, $SavePath)
        }
        $script:dirty = $false
    } catch {
        Write-Log "Save failed: $($_.Exception.Message)"
    }
}

# --- UI ------------------------------------------------------------------------
$form = New-Object FloatingPad
$box = New-Object Windows.Forms.TextBox -Property @{
    Multiline = $true; Dock = 'Fill'; BorderStyle = 'None'
    BackColor = [Drawing.ColorTranslator]::FromHtml('#181818')
    ForeColor = [Drawing.ColorTranslator]::FromHtml('#E8E8E8')
    Font = New-Object Drawing.Font('Consolas', 12)
    AcceptsTab = $true
    ScrollBars = 'Vertical'
}

try { $box.Text = Read-Notes } catch { Write-Log "Load failed: $($_.Exception.Message)" }

# Debounced auto-save: write 500 ms after typing stops, plus on hide/quit/logoff.
$saveTimer = New-Object Windows.Forms.Timer -Property @{ Interval = 500 }
$saveTimer.Add_Tick({ $saveTimer.Stop(); Save-Notes })
$box.Add_TextChanged({ $script:dirty = $true; $saveTimer.Stop(); $saveTimer.Start() })

function Hide-Pad { Save-Notes; $form.Hide() }

# Drag with Alt+Left-click, middle-click, or by the padding border
$script:dragStart = $null
$onDown = {
    $altHeld = ([Windows.Forms.Control]::ModifierKeys -band [Windows.Forms.Keys]::Alt) -eq [Windows.Forms.Keys]::Alt
    if ($_.Button -eq 'Middle' -or ($_.Button -eq 'Left' -and ($altHeld -or $this -eq $form))) {
        $script:dragStart = [Windows.Forms.Cursor]::Position
        $script:formStart = $form.Location
    }
}
$onMove = {
    if ($null -ne $script:dragStart) {
        $cur = [Windows.Forms.Cursor]::Position
        $form.Location = New-Object Drawing.Point(
            ($script:formStart.X + ($cur.X - $script:dragStart.X)),
            ($script:formStart.Y + ($cur.Y - $script:dragStart.Y))
        )
    }
}
$onUp = { $script:dragStart = $null }
$box.Add_MouseDown($onDown);  $box.Add_MouseMove($onMove);  $box.Add_MouseUp($onUp)
$form.Add_MouseDown($onDown); $form.Add_MouseMove($onMove); $form.Add_MouseUp($onUp)

$box.Add_KeyDown({
    if ($_.KeyCode -eq 'Escape') { Hide-Pad; $_.SuppressKeyPress = $true }
    elseif ($_.Control -and $_.KeyCode -eq 'Q') { $form.Close() }
    elseif ($_.Control -and $_.KeyCode -eq 'A') { $box.SelectAll(); $_.SuppressKeyPress = $true }
})

# MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_SPACE
$form.Add_Load({
    if (-not [Win32]::RegisterHotKey($form.Handle, 1, 0x4006, 0x20)) {
        $err = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        Write-Log "RegisterHotKey failed (Win32 error $err) - Ctrl+Shift+Space is probably taken by another app."
        [Windows.Forms.MessageBox]::Show(
            "Scratchpad couldn't register Ctrl+Shift+Space.`nAnother app is probably using it.",
            'Scratchpad', 'OK', 'Warning') | Out-Null
    }
})
$form.Add_FormClosing({
    $saveTimer.Stop()
    Save-Notes
    [Win32]::UnregisterHotKey($form.Handle, 1) | Out-Null
})

$form.OnHotkey = {
    if ($form.Visible) { Hide-Pad }
    else { $form.Show(); $form.Activate(); $box.Focus() }
}

$form.Controls.Add($box)
$form.Add_Shown({ $form.Hide() })

Write-Log "Started (pid $PID, notes: $SavePath)"
try {
    [Windows.Forms.Application]::Run($form)
} catch {
    Write-Log "Fatal: $($_.Exception)"
} finally {
    $script:mutex.ReleaseMutex()
    Write-Log "Exited"
}
