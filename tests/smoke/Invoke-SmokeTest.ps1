# Smoke test: launch LanCamDesk in a disconnected state, verify PTZ buttons are
# disabled, trigger the Phase-2 Downloads placeholder, open & cancel the modal
# Camera Setup & Settings window, close the app, and confirm zero leaked processes.
param([string]$Exe = "$PSScriptRoot\..\..\src\LanCamDesk.Desktop\bin\Debug\net10.0-windows\LanCamDesk.exe")

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class SmokeWin32 {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);

    public static IntPtr FindVisibleWindow(int pid, string expectedTitle) {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) => {
            uint procId;
            GetWindowThreadProcessId(h, out procId);
            if (procId == pid && IsWindowVisible(h)) {
                var sb = new StringBuilder(256);
                GetWindowText(h, sb, 256);
                if (sb.ToString() == expectedTitle) {
                    found = h;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
'@

$ErrorActionPreference = 'Stop'
$A = [System.Windows.Automation.AutomationElement]
$T = [System.Windows.Automation.TreeScope]

function Find-Element($root, $name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)
    for ($i = 0; $i -lt 40; $i++) {
        $el = $root.FindFirst($T::Descendants, $cond)
        if ($el) { return $el }
        Start-Sleep -Milliseconds 200
    }
    throw "UI element '$name' not found"
}

function Invoke-Button($el) {
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

$pythonBefore = @(Get-Process python* -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
$proc = Start-Process -FilePath (Resolve-Path $Exe) -PassThru

try {
    for ($i = 0; $i -lt 60 -and $proc.MainWindowHandle -eq 0; $i++) {
        Start-Sleep -Milliseconds 250
        $proc.Refresh()
    }
    if ($proc.HasExited) { throw "App exited early with code $($proc.ExitCode)" }
    if ($proc.MainWindowHandle -eq 0) { throw "Main window did not appear" }

    "Main window: '$($proc.MainWindowTitle)'"
    $main = $A::FromHandle($proc.MainWindowHandle)
    "Disconnected status visible: " + [bool](Find-Element $main 'Disconnected')

    foreach ($ptzName in 'Tilt up', 'Tilt down', 'Pan left', 'Pan right') {
        $btn = Find-Element $main $ptzName
        if ($btn.Current.IsEnabled) { throw "PTZ button '$ptzName' should be disabled while disconnected" }
    }
    "All 4 PTZ buttons disabled while disconnected: True"

    Invoke-Button (Find-Element $main 'Downloads')
    $downloadsMsg = "Video downloads $([char]0x2014) coming in Phase 2"
    "Downloads placeholder toast visible: " + [bool](Find-Element $main $downloadsMsg)

    Invoke-Button (Find-Element $main 'Settings')
    $dlgHwnd = [IntPtr]::Zero
    for ($i = 0; $i -lt 40 -and $dlgHwnd -eq [IntPtr]::Zero; $i++) {
        Start-Sleep -Milliseconds 200
        $dlgHwnd = [SmokeWin32]::FindVisibleWindow($proc.Id, 'Camera Setup & Settings')
    }
    if ($dlgHwnd -eq [IntPtr]::Zero) { throw "Settings window did not open" }
    $dlg = $A::FromHandle($dlgHwnd)
    "Settings window opened: '$($dlg.Current.Name)'"

    $null = Find-Element $dlg 'Test Connection'
    $null = Find-Element $dlg 'Save & Connect'
    $disconnectBtn = Find-Element $dlg 'Disconnect'
    if ($disconnectBtn.Current.IsEnabled) { throw "Disconnect button should be disabled when inactive" }
    foreach ($removedLabel in 'Invert horizontal (X) axis', 'Invert vertical (Y) axis') {
        $cond = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $removedLabel)
        if ($dlg.FindFirst($T::Descendants, $cond)) { throw "Checkbox '$removedLabel' should have been removed" }
    }
    "Settings controls verified (invert checkboxes removed): True"

    Invoke-Button (Find-Element $dlg 'Cancel')
    for ($i = 0; $i -lt 30 -and [SmokeWin32]::FindVisibleWindow($proc.Id, 'Camera Setup & Settings') -ne [IntPtr]::Zero; $i++) {
        Start-Sleep -Milliseconds 150
    }
    if ([SmokeWin32]::FindVisibleWindow($proc.Id, 'Camera Setup & Settings') -ne [IntPtr]::Zero) {
        throw "Settings window did not close after Cancel"
    }
    "Settings window closed cleanly: True"

    $proc.CloseMainWindow() | Out-Null
    if (-not $proc.WaitForExit(15000)) { throw "App did not exit within 15 seconds" }
    if ($proc.ExitCode -ne 0) { throw "App exited with non-zero code $($proc.ExitCode)" }
    "App exited cleanly with code $($proc.ExitCode)"
} finally {
    if (-not $proc.HasExited) {
        $proc.Kill()
        "KILLED app after failure"
    }
}

Start-Sleep -Milliseconds 500
$leakedPython = @(Get-Process python* -ErrorAction SilentlyContinue | Where-Object { $pythonBefore -notcontains $_.Id })
$remainingApps = @(Get-Process LanCamDesk -ErrorAction SilentlyContinue)
"Leaked python processes: $($leakedPython.Count); remaining LanCamDesk processes: $($remainingApps.Count)"
if ($leakedPython.Count -gt 0 -or $remainingApps.Count -gt 0) {
    throw "Process leak detected!"
}
