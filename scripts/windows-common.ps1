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

# Starts the published app and requires, after 15 seconds, a window of a process of the given bitness. With -Picture
# the inside of the window must be a drawn interface, not one nearly one-coloured area. With -PictureOptional a picture
# that fails that, or cannot be taken, is reported as a warning instead.
function Test-AppStart {
    param([string]$Exe, [bool]$Wow64, [string[]]$Arguments = @(), [string]$Picture = '', [switch]$PictureOptional)
    $start = @{ FilePath = $Exe; PassThru = $true }
    if ($Arguments.Count -gt 0) { $start.ArgumentList = $Arguments }
    $run = Start-Process @start
    try {
        if ($run.WaitForExit(15000)) { throw "$Exe ended by itself with code $($run.ExitCode)" }
        $run.Refresh()
        Assert-That ($run.MainWindowHandle -ne 0) "$Exe $Arguments shows a window after 15 seconds"
        Assert-That ((Test-Wow64 $run) -eq $Wow64) "$Exe runs as a $(if ($Wow64) { '32' } else { '64' })-bit process"
        Write-Host ('private bytes of {0} {1}: {2:N0} MB' -f (Split-Path $Exe -Leaf), "$Arguments", ($run.PrivateMemorySize64 / 1MB))
        if ($Picture) {
            try {
                $drawn = Save-ClientPicture $run.MainWindowHandle $Picture
                Write-Host ('picture {0}: {1} colours, the most common on {2:P0}' -f (Split-Path $Picture -Leaf), $drawn.Colours, $drawn.Common)
                Assert-That ($drawn.Colours -ge 50 -and $drawn.Common -lt 0.98) 'the window shows a drawn interface'
            } catch {
                if (-not $PictureOptional) { throw }
                Write-Host "::warning::picture $(Split-Path $Picture -Leaf) is not required and failed: $_"
            }
        }
    } finally {
        if (-not $run.HasExited) {
            $run.Kill()
            $run.WaitForExit()
        }
    }
}
