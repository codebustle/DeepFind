function Wait-For([string]$Description, [scriptblock]$Condition, [int]$Seconds=45) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $value = & $Condition
        if ($value) { return $value }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    throw "Timed out: $Description"
}
function By-Id($Root, [string]$Id) {
    if (-not $Root) { return }
    try { $Root.FindFirst($scope, ([System.Windows.Automation.PropertyCondition]::new($ae::AutomationIdProperty, $Id))) }
    catch [System.Windows.Automation.ElementNotAvailableException] { }
}
function By-Name($Root, [string]$Name) {
    if (-not $Root) { return }
    try { $Root.FindFirst($scope, ([System.Windows.Automation.PropertyCondition]::new($ae::NameProperty, $Name))) }
    catch [System.Windows.Automation.ElementNotAvailableException] { }
}
function Require-Pattern($Element, $Pattern) {
    if (-not $Element) { throw "Missing control for pattern $($Pattern.ProgrammaticName)." }
    $value = $null
    if ($Element.TryGetCurrentPattern($Pattern, [ref]$value)) { return $value }
    $actual = ($Element.GetSupportedPatterns() | ForEach-Object ProgrammaticName) -join ', '
    throw "Control '$($Element.Current.Name)' ($($Element.Current.ControlType.ProgrammaticName), id=$($Element.Current.AutomationId)) does not expose $($Pattern.ProgrammaticName). Actual: $actual."
}
function Invoke-Control($Element) {
    (Require-Pattern $Element ([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
}
function Set-Text($Element, [string]$Value) {
    (Require-Pattern $Element ([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($Value)
}
function Select-Tab($Element) {
    (Require-Pattern $Element ([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
}
function Assert-Page([string]$Expected) {
    $label = By-Id $script:main PageLabel
    $label -and $label.Current.Name -eq $Expected
}
function Find-AppControl([string]$Name, $ControlType) {
    $root = $ae::RootElement
    $conditions = @(
        ([System.Windows.Automation.PropertyCondition]::new($ae::NameProperty, $Name)),
        ([System.Windows.Automation.PropertyCondition]::new($ae::ProcessIdProperty, $script:process.Id)),
        ([System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty, $ControlType))
    )
    $root.FindFirst($scope, ([System.Windows.Automation.AndCondition]::new([System.Windows.Automation.Condition[]]$conditions)))
}
function Find-AppElement([string]$Name) {
    Find-AppControl $Name ([System.Windows.Automation.ControlType]::Window)
}
# UIA bounds alone do not prove that a point is unobstructed. In particular,
# a first-run OS dialog can cover the app. Never click another process.
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DeepFindPointerGuard {
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X,Y; public POINT(int x,int y) { X=x; Y=y; } }
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    public static uint ProcessAt(int x,int y) {
        IntPtr hwnd=WindowFromPoint(new POINT(x,y));
        uint pid=0;
        if(hwnd!=IntPtr.Zero) GetWindowThreadProcessId(hwnd,out pid);
        return pid;
    }
}
'@
function Assert-TestPointerTarget([int]$X,[int]$Y) {
    $hitProcess=0
    $deadline=(Get-Date).AddSeconds(3)
    do {
        $hitProcess=[DeepFindPointerGuard]::ProcessAt($X,$Y)
        if ($hitProcess -eq $script:process.Id) { return }
        Start-Sleep -Milliseconds 100
    } while ((Get-Date) -lt $deadline)
    throw "Actual UI click target is covered or outside DeepFind (expected PID $($script:process.Id), hit PID $hitProcess); refusing input."
}
function Click-TestControl($Element) {
    if ($Element.Current.ProcessId -ne $script:process.Id -or $Element.Current.IsOffscreen) {
        throw 'Refusing to click outside the visible disposable DeepFind window.'
    }
    $rect = $Element.Current.BoundingRectangle
    if ($rect.Width -le 0 -or $rect.Height -le 0) { throw 'Control has empty click bounds.' }
    $x = [int]($rect.X + $rect.Width / 2); $y = [int]($rect.Y + $rect.Height / 2)
    Assert-TestPointerTarget $x $y
    if (-not [DeepFindTestPointer]::SetCursorPos($x, $y)) { throw 'Could not move test pointer.' }
    # Allow the UI to receive pointer movement and settle hover/popup placement.
    Start-Sleep -Milliseconds 120
    Assert-TestPointerTarget $x $y
    try {
        $hit = $ae::FromPoint([System.Windows.Point]::new($x,$y))
        if ($hit) { Write-Host "Pointer '$($Element.Current.Name)' at ($x,$y); hit '$($hit.Current.Name)' [$($hit.Current.ControlType.ProgrammaticName)]." }
    } catch [System.Windows.Automation.ElementNotAvailableException] { }
    [DeepFindTestPointer]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [DeepFindTestPointer]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
}
function Select-Combo($Root, [string]$Id, [string]$Label, [int]$KeyboardIndex=-1) {
    $combo = Wait-For "visible enabled combo $Id" {
        try {
            $item = By-Id $Root $Id
            if ($item -and -not $item.Current.IsOffscreen -and $item.Current.IsEnabled) { $item }
        } catch [System.Windows.Automation.ElementNotAvailableException] { }
    }
    Write-Host "Selecting $Id option '$Label'."
    $expand = Require-Pattern $combo ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    Click-TestControl $combo
    $null = Wait-For "combo $Id opens from a real mouse click" {
        $expand.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded
    }
    if ($KeyboardIndex -lt 0) { Capture-Window $Root ("dropdown-" + $Id) }
    if ($KeyboardIndex -ge 0) {
        Add-Type -AssemblyName System.Windows.Forms
        $keys = '{HOME}' + ('{DOWN}' * $KeyboardIndex) + '{ENTER}'
        [System.Windows.Forms.SendKeys]::SendWait($keys)
        $null = Wait-For "combo $Id closed after keyboard selection" {
            $expand.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed
        }
        return
    }
    $item = Wait-For "combo option $Label has an actual hit-tested point" {
        # The Fluent popup has its own HWND. A UIA peer may be exposed before
        # popup placement settles or represent an off-popup text node. Confirm
        # that the item's physical center resolves to the intended label.
        $root = $ae::RootElement
        $conditions = @(
            [System.Windows.Automation.PropertyCondition]::new($ae::NameProperty,$Label),
            [System.Windows.Automation.PropertyCondition]::new($ae::ProcessIdProperty,$script:process.Id))
        $candidates=$root.FindAll($scope,[System.Windows.Automation.AndCondition]::new([System.Windows.Automation.Condition[]]$conditions))
        foreach ($candidate in $candidates) { try {
            if ($candidate.Current.IsOffscreen -or $candidate.Current.ControlType -notin @([System.Windows.Automation.ControlType]::ListItem,[System.Windows.Automation.ControlType]::Text)) { continue }
            $r=$candidate.Current.BoundingRectangle
            if ($r.Width -le 0 -or $r.Height -le 0) { continue }
            $point=[System.Windows.Point]::new([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))
            $hit=$ae::FromPoint($point)
            for ($level=0; $level -lt 4 -and $hit; $level++) {
                if ($hit.Current.ProcessId -ne $script:process.Id) { break }
                if ($hit.Current.Name -eq $Label) { return $candidate }
                $hit=[System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($hit)
            }
        } catch [System.Windows.Automation.ElementNotAvailableException] { } }
    }
    Click-TestControl $item
    $null = Wait-For "combo $Id closed after selection" {
        $expand.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed
    }
}
function Read-Settings {
    # Allow the app's atomic replace while the test reads persisted settings.
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    $stream = [IO.File]::Open($settingsPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
    $reader = [IO.StreamReader]::new($stream)
    try { $reader.ReadToEnd() | ConvertFrom-Json }
    finally { $reader.Dispose(); $stream.Dispose() }
}
function Capture-Window($Element, [string]$Name) {
    Add-Type -AssemblyName System.Drawing
    # DWM may briefly retain a fading dialog after its UIA peer disappears.
    # Capture the settled presentation rather than the animation frame.
    Start-Sleep -Milliseconds 350
    $rect = $Element.Current.BoundingRectangle
    $width = [int]$rect.Width; $height = [int]$rect.Height
    if ($width -lt 100 -or $height -lt 100) { throw "Invalid screenshot bounds: $width x $height" }
    $bmp = [System.Drawing.Bitmap]::new($width, $height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.CopyFromScreen([int]$rect.X, [int]$rect.Y, 0, 0, $bmp.Size)
        $bmp.Save((Join-Path $env:RUNNER_TEMP "deepfind-ui-$Name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $g.Dispose(); $bmp.Dispose() }
}
function Toggle-ResultOption([string]$Name) {
    $item = Wait-For "view menu $Name" { Find-AppControl $Name ([System.Windows.Automation.ControlType]::MenuItem) }
    $pattern = $null
    if ($item.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
        $pattern.Toggle()
    } else {
        $invoke = $null
        if ($item.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$invoke)) { $invoke.Invoke() }
        else { Click-TestControl $item }
    }
}
