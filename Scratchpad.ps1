Add-Type -AssemblyName System.Windows.Forms, System.Drawing

# Windows APIs for global hotkey, dragging, and hiding from Alt-Tab
$code = @"
using System;
using System.Runtime.InteropServices;
public class Win32 {
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);
}
"@
Add-Type -TypeDefinition $code

# Auto-save location (saves directly to your Desktop as scratchpad.txt)
$savePath = Join-Path ([Environment]::GetFolderPath('Desktop')) 'scratchpad.txt'

# Create a custom Form that listens for the global hotkey and allows edge-resizing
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
        this.Padding = new Padding(12); // Gives a clean margin & resize border
    }
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x0312 && OnHotkey != null) { OnHotkey(); return; }
        // Allow resizing by dragging any edge/corner (8px border)
        if (m.Msg == 0x0084) {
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

$form = New-Object FloatingPad
$box = New-Object Windows.Forms.TextBox -Property @{
    Multiline = $true; Dock = 'Fill'; BorderStyle = 'None'
    BackColor = [Drawing.ColorTranslator]::FromHtml('#181818')
    ForeColor = [Drawing.ColorTranslator]::FromHtml('#E8E8E8')
    Font = New-Object Drawing.Font('Consolas', 12)
    AcceptsTab = $true
}

# Load existing notes if the file exists
if (Test-Path $savePath) { $box.Text = Get-Content $savePath -Raw }

# Auto-save every time you type
$box.Add_TextChanged({ Set-Content -Path $savePath -Value $box.Text -NoNewline })

# Smooth drag anywhere using Alt + Left-Click (or Middle-Click)
$script:dragStart = $null
$onDown = {
    $altHeld = ([Windows.Forms.Control]::ModifierKeys -band [Windows.Forms.Keys]::Alt) -eq [Windows.Forms.Keys]::Alt
    if ($_.Button -eq 'Middle' -or ($_.Button -eq 'Left' -and ($altHeld -or $this -eq $form))) {
        $script:dragStart = [Windows.Forms.Cursor]::Position
        $script:formStart = $form.Location
    }
}
$onMove = {
    if ($script:dragStart -ne $null) {
        $cur = [Windows.Forms.Cursor]::Position
        $form.Location = New-Object Drawing.Point(
            ($script:formStart.X + ($cur.X - $script:dragStart.X)),
            ($script:formStart.Y + ($cur.Y - $script:dragStart.Y))
        )
    }
}
$onUp = { $script:dragStart = $null }

$box.Add_MouseDown($onDown); $box.Add_MouseMove($onMove); $box.Add_MouseUp($onUp)
$form.Add_MouseDown($onDown); $form.Add_MouseMove($onMove); $form.Add_MouseUp($onUp)


# Escape hides it to the background; Ctrl+Q quits completely
$box.Add_KeyDown({
    if ($_.KeyCode -eq 'Escape') { $form.Hide() }
    elseif ($_.Control -and $_.KeyCode -eq 'Q') { $form.Close() }
})

$form.Add_Load({ [Win32]::RegisterHotKey($form.Handle, 1, 0x0006, 0x20) | Out-Null })
$form.Add_FormClosing({ [Win32]::UnregisterHotKey($form.Handle, 1) | Out-Null })

$form.OnHotkey = {
    if ($form.Visible) { $form.Hide() }
    else { $form.Show(); $form.Activate(); $box.Focus() }
}

$form.Controls.Add($box)
$form.Add_Shown({ $form.Hide() })
[Windows.Forms.Application]::Run($form)
