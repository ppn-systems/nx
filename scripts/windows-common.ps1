# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# What the Windows scripts share: publish-windows.ps1, pack-windows.ps1 and the checks CI runs. Dot-source it.

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

function Assert-That {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw "FAILED: $Message" }
    Write-Host "ok: $Message"
}

# The name of a brand's program: <name>.exe and <name>-Install.exe.
function Get-BrandName {
    param([string]$Brand)
    if ([string]::IsNullOrWhiteSpace($Brand) -or $Brand -eq 'nx') { return 'Nx' }
    $props = Join-Path $repoRoot "brands\$Brand\brand.props"
    if (-not (Test-Path $props)) { throw "Unknown brand '$Brand' (missing $props)" }
    [xml]$xml = Get-Content $props
    return $xml.Project.PropertyGroup.BrandAssemblyName
}

# The processor a program is built for: 0x14c is x86, 0x8664 is x64.
function Get-Machine {
    param([string]$Path)
    $reader = [System.IO.BinaryReader]::new([System.IO.File]::OpenRead($Path))
    try {
        $reader.BaseStream.Position = 0x3C
        $reader.BaseStream.Position = $reader.ReadInt32() + 4
        return [int]$reader.ReadUInt16()
    } finally {
        $reader.Dispose()
    }
}

Add-Type -AssemblyName System.Drawing
Add-Type -Namespace Nx -Name Win -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
[StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
[DllImport("kernel32.dll", SetLastError = true)] public static extern bool IsWow64Process(IntPtr process, out bool wow64);
[DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr window, out RECT rect);
[DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr window, ref POINT point);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
delegate bool Each(IntPtr window, IntPtr data);
[DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr data);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr window, System.Text.StringBuilder text, int size);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

// The visible windows of the screen that have a title, each with its process.
public static string[] Titles()
{
    var found = new System.Collections.Generic.List<string>();
    EnumWindows((window, data) =>
    {
        var text = new System.Text.StringBuilder(512);
        if (IsWindowVisible(window) && GetWindowTextW(window, text, text.Capacity) > 0)
        {
            uint process;
            GetWindowThreadProcessId(window, out process);
            found.Add("\"" + text + "\" of process " + process);
        }
        return true;
    }, IntPtr.Zero);
    return found.ToArray();
}
'@
$null = [Nx.Win]::SetProcessDPIAware()

# Whether a process is a 32-bit one on this 64-bit Windows.
function Test-Wow64 {
    param([System.Diagnostics.Process]$Process)
    $wow64 = $false
    Assert-That ([Nx.Win]::IsWow64Process($Process.Handle, [ref]$wow64)) "IsWow64Process answers for process $($Process.Id)"
    return $wow64
}

# Saves the inside of a window as it is on the screen, and returns how many colours it has and the share of the most
# common one, both over every third pixel.
function Save-ClientPicture {
    param([IntPtr]$Window, [string]$Path)
    $null = [Nx.Win]::SetForegroundWindow($Window)
    Start-Sleep -Seconds 1
    $rect = New-Object Nx.Win+RECT
    $origin = New-Object Nx.Win+POINT
    $null = [Nx.Win]::GetClientRect($Window, [ref]$rect)
    $null = [Nx.Win]::ClientToScreen($Window, [ref]$origin)
    Assert-That ($rect.Right -gt 100 -and $rect.Bottom -gt 100) "the window has an inside of $($rect.Right) by $($rect.Bottom)"
    $bitmap = [System.Drawing.Bitmap]::new($rect.Right, $rect.Bottom)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($origin.X, $origin.Y, 0, 0, $bitmap.Size)
    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $counts = @{}
    $total = 0
    for ($y = 0; $y -lt $bitmap.Height; $y += 3) {
        for ($x = 0; $x -lt $bitmap.Width; $x += 3) {
            $counts[$bitmap.GetPixel($x, $y).ToArgb()]++
            $total++
        }
    }
    $graphics.Dispose()
    $bitmap.Dispose()
    return @{ Colours = $counts.Count; Common = ($counts.Values | Measure-Object -Maximum).Maximum / $total }
}

Add-Type -Namespace Nx -Name Modules -MemberDefinition @'
[DllImport("psapi.dll", SetLastError = true)]
public static extern bool EnumProcessModulesEx(IntPtr process, [Out] IntPtr[] modules, int size, out int needed, uint filter);
[DllImport("psapi.dll", CharSet = CharSet.Unicode)]
public static extern uint GetModuleFileNameExW(IntPtr process, IntPtr module, System.Text.StringBuilder name, uint size);
'@

# Every library of a process, the 32-bit ones of a 32-bit process too.
function Get-Modules {
    param([System.Diagnostics.Process]$Process)
    $modules = [IntPtr[]]::new(1024)
    $needed = 0
    Assert-That ([Nx.Modules]::EnumProcessModulesEx($Process.Handle, $modules, 1024 * [IntPtr]::Size, [ref]$needed, 3)) 'the modules are listed'
    foreach ($module in $modules[0..([int]($needed / [IntPtr]::Size) - 1)]) {
        $name = [System.Text.StringBuilder]::new(1024)
        $null = [Nx.Modules]::GetModuleFileNameExW($Process.Handle, $module, $name, 1024)
        $name.ToString()
    }
}

# Runs what must fail and requires that its message names the cause: how the checks prove themselves.
function Assert-Fails {
    param([scriptblock]$Run, [string]$Cause, [string]$What)
    $failure = $null
    try { & $Run } catch { $failure = "$_" }
    Assert-That ($null -ne $failure -and $failure -match $Cause) "$What fails and names the cause: $failure"
}

# What is known of an app whose start failed. A part that cannot be read says so and never hides the failure.
function Write-StartReport {
    param([System.Diagnostics.Process]$Run, [string]$Diagnostics)
    function Show {
        param([string]$What, [scriptblock]$Read)
        try { Write-Host "  ${What}: $(& $Read)" } catch { Write-Host "  ${What}: not known ($_)" }
    }
    Write-Host "What is known of process $($Run.Id):"
    $Run.Refresh()
    if ($Run.HasExited) {
        Show 'ended with code' { $Run.ExitCode }
        Show 'processor time' { $Run.TotalProcessorTime }
    } else {
        # Windows can only ask a process that has a window; without one .NET answers True.
        Show 'answers' { if ($Run.MainWindowHandle -eq 0) { 'cannot be asked, it has no window' } else { $Run.Responding } }
        Show 'processor time' { $Run.TotalProcessorTime }
        Show 'threads' { $Run.Threads.Count }
        Show 'modules' { @(Get-Modules $Run).Count }
    }
    Show 'windows on the screen' { "`n    " + ([Nx.Win]::Titles() -join "`n    ") }
    Show 'faults.log' {
        $files = @(Get-ChildItem (Join-Path $env:LOCALAPPDATA '*\*\faults.log') -ErrorAction SilentlyContinue)
        if ($files.Count -eq 0) { 'there is none' }
        foreach ($file in $files) { "`n  last lines of $($file.FullName):`n    " + (@(Get-Content $file -Tail 40) -join "`n    ") }
    }
    if ($Diagnostics) {
        Show 'picture of the screen' {
            $path = Join-Path $Diagnostics "failed-start-screen-$($Run.Id).png"
            $bitmap = [System.Drawing.Bitmap]::new([Nx.Win]::GetSystemMetrics(0), [Nx.Win]::GetSystemMetrics(1))
            $graphics = $null
            try {
                $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
                $graphics.CopyFromScreen(0, 0, 0, 0, $bitmap.Size)
                $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
            } finally {
                if ($graphics) { $graphics.Dispose() }
                $bitmap.Dispose()
            }
            $path
        }
    }
}

# Starts the published app and requires a window of a process of the given bitness within -WindowSeconds, and the app
# still running -ExpectedSeconds after its start. It prints when the window came; later than -ExpectedSeconds is a
# warning. With -Picture the inside of the window must be a drawn interface, not one nearly one-coloured area. With
# -PictureOptional a picture that fails that, or cannot be taken, is reported as a warning instead; an app that has ended
# always fails. A failure prints what is known, with a picture of the screen in -Diagnostics.
function Test-AppStart {
    param([string]$Exe, [bool]$Wow64, [string[]]$Arguments = @(), [string]$Picture = '', [switch]$PictureOptional,
        [string]$Diagnostics = '', [int]$ExpectedSeconds = 15, [int]$WindowSeconds = 60,
        # For the check's proof of itself: what happens to the app just before its picture.
        [scriptblock]$BeforePicture = $null)
    $start = @{ FilePath = $Exe; PassThru = $true }
    if ($Arguments.Count -gt 0) { $start.ArgumentList = $Arguments }
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $run = Start-Process @start

    function Stop-Check {
        param([string]$Why)
        Write-StartReport $run $Diagnostics
        throw "FAILED: $Exe $Arguments $Why"
    }
    function Assert-Running { if ($run.HasExited) { Stop-Check "ended by itself with code $($run.ExitCode)" } }

    try {
        # Kept, so that the exit code can be read later.
        $null = $run.Handle
        while ($true) {
            Assert-Running
            $run.Refresh()
            if ($run.MainWindowHandle -ne 0) { break }
            if ($clock.Elapsed.TotalSeconds -ge $WindowSeconds) { Stop-Check "shows no window after $WindowSeconds seconds" }
            Start-Sleep -Milliseconds 500
        }
        $shown = $clock.Elapsed.TotalSeconds
        $edition = if ($Wow64) { 'x86' } else { 'x64' }
        Write-Host ('window of {0} {1} ({2}) after {3:N1} seconds' -f (Split-Path $Exe -Leaf), "$Arguments", $edition, $shown)
        if ($shown -gt $ExpectedSeconds) {
            Write-Host ('::warning::{0} {1} showed its window after {2:N1} seconds, more than {3}' -f $Exe, "$Arguments", $shown, $ExpectedSeconds)
        }
        # The app has to stay, and a window that came late gets time to draw.
        $until = [Math]::Max($ExpectedSeconds, $shown + [Math]::Min(5, $ExpectedSeconds))
        $null = $run.WaitForExit([Math]::Max(0, [int](($until - $clock.Elapsed.TotalSeconds) * 1000)))
        Assert-Running
        $run.Refresh()
        if ($run.MainWindowHandle -eq 0) { Stop-Check 'no longer shows its window' }
        Assert-That ((Test-Wow64 $run) -eq $Wow64) "$Exe runs as a $(if ($Wow64) { '32' } else { '64' })-bit process"
        Write-Host ('private bytes of {0} {1}: {2:N0} MB' -f (Split-Path $Exe -Leaf), "$Arguments", ($run.PrivateMemorySize64 / 1MB))
        if ($Picture) {
            try {
                if ($BeforePicture) { & $BeforePicture $run }
                $drawn = Save-ClientPicture $run.MainWindowHandle $Picture
                Write-Host ('picture {0}: {1} colours, the most common on {2:P0}' -f (Split-Path $Picture -Leaf), $drawn.Colours, $drawn.Common)
                Assert-That ($drawn.Colours -ge 50 -and $drawn.Common -lt 0.98) 'the window shows a drawn interface'
            } catch {
                Assert-Running
                if (-not $PictureOptional) {
                    Write-StartReport $run $Diagnostics
                    throw
                }
                Write-Host "::warning::picture $(Split-Path $Picture -Leaf) is not required and failed: $_"
            }
            Assert-Running
        }
    } finally {
        if (-not $run.HasExited) {
            $run.Kill()
            $run.WaitForExit()
        }
    }
}
