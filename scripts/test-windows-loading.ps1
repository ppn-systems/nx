# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# What the published installers load, which is what an installer started from a folder anyone can write to, and
# approved at the administrator prompt, would run. After publish-windows.ps1 for both architectures, nx brand, from an
# elevated prompt. Needs the C++ tools of Visual Studio, as Native AOT does.
#
#   - The x86 installer, with libraries of its own names beside it, loads none of them but kernel32.dll, which .NET
#     loads before any code of the installer (issue #948). That is why the x86 installer is never released by itself.
#   - With the environment variables by which the .NET runtime loads a library before the program starts, it is
#     recorded whether each installer loads it. The x64 one must not.

param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [Parameter(Mandatory = $true)][string]$WorkDir
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')

$null = New-Item -ItemType Directory -Path $WorkDir -Force
$work = (Resolve-Path $WorkDir).Path
$installers = @{}
foreach ($arch in 'x64', 'x86') { $installers[$arch] = (Resolve-Path (Join-Path $OutDir "$arch\setup\Nx-Install.exe")).Path }

# ---- Libraries named in the environment -------------------------------------------------------------------------------

# A library that only writes down that it was loaded.
$source = Join-Path $work 'standin.c'
@'
#include <windows.h>

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID reserved)
{
    wchar_t path[MAX_PATH];
    DWORD written;
    if (reason == DLL_PROCESS_ATTACH && GetEnvironmentVariableW(L"NX_STANDIN_MARK", path, MAX_PATH) > 0)
    {
        HANDLE file = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ, NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
        if (file != INVALID_HANDLE_VALUE)
        {
            WriteFile(file, "loaded", 6, &written, NULL);
            CloseHandle(file);
        }
    }
    return TRUE;
}
'@ | Set-Content -Path $source -Encoding ascii

$visualStudio = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -property installationPath
$libraries = @{}
foreach ($arch in 'x64', 'x86') {
    $folder = Join-Path $work "standin-$arch"
    $null = New-Item -ItemType Directory -Path $folder -Force
    $libraries[$arch] = Join-Path $folder 'standin.dll'
    cmd /c "`"$visualStudio\VC\Auxiliary\Build\vcvarsall.bat`" $arch >nul && cd /d `"$folder`" && cl /nologo /LD /GS- `"$source`" /Fe:standin.dll /link /NODEFAULTLIB /ENTRY:DllMain kernel32.lib"
    # Without its library a case would read "not loaded" for nothing.
    Assert-That (Test-Path $libraries[$arch]) "the $arch stand-in library is built"
    Assert-That ((Get-Machine $libraries[$arch]) -eq $(if ($arch -eq 'x64') { 0x8664 } else { 0x14c })) "it is an $arch library"
}

$mark = Join-Path $work 'loaded.txt'
$env:NX_STANDIN_MARK = $mark
try {
    # The control: the mark is written when the library is loaded.
    $handle = [System.Runtime.InteropServices.NativeLibrary]::Load($libraries.x64)
    [System.Runtime.InteropServices.NativeLibrary]::Free($handle)
    Assert-That (Test-Path $mark) 'the stand-in library marks that it was loaded'

    foreach ($arch in 'x64', 'x86') {
        $cases = [ordered]@{
            'CORECLR_PROFILER_PATH' = @{
                CORECLR_ENABLE_PROFILING = '1'
                CORECLR_PROFILER         = '{7F1A1B5E-3C43-4D0B-9C39-6C2E3D4A5B6C}'
                CORECLR_PROFILER_PATH    = $libraries[$arch]
            }
            'DOTNET_GCPath'         = @{ DOTNET_GCPath = $libraries[$arch] }
        }
        foreach ($case in $cases.GetEnumerator()) {
            Remove-Item $mark -ErrorAction SilentlyContinue
            foreach ($variable in $case.Value.GetEnumerator()) { Set-Item "env:$($variable.Key)" $variable.Value }
            try {
                # A version that is not published: the run ends without installing anything.
                $run = Start-Process $installers[$arch] -ArgumentList '--install', '--silent', '--version', '0.0.0' -PassThru
                if (-not $run.WaitForExit(120000)) { $run.Kill(); $run.WaitForExit() }
            } finally {
                foreach ($variable in $case.Value.Keys) { Remove-Item "env:$variable" }
            }
            $found = Test-Path $mark
            Write-Host "LOADING: $arch installer, $($case.Key): $(if ($found) { 'the library IS loaded' } else { 'the library is not loaded' }), exit code $($run.ExitCode)"
            if ($arch -eq 'x64') { Assert-That (-not $found) "the x64 installer does not load a library named by $($case.Key)" }
        }
    }
} finally {
    Remove-Item env:NX_STANDIN_MARK
}
Assert-That (-not (Test-Path (Join-Path $env:ProgramFiles 'Nx')) -and -not (Test-Path (Join-Path ${env:ProgramFiles(x86)} 'Nx'))) `
    'nothing was installed'

# ---- Libraries beside the x86 installer -------------------------------------------------------------------------------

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

# The system's own libraries under the installer's folder: a program that looks beside itself first finds these.
$beside = Join-Path $work 'beside'
$null = New-Item -ItemType Directory -Path $beside -Force
Copy-Item $installers.x86 $beside -Force
# Every library the .NET assemblies of the installer call into (SystemLibraries), and version.dll.
$standIns = 'advapi32.dll', 'bcrypt.dll', 'crypt32.dll', 'iphlpapi.dll', 'kernel32.dll', 'ncrypt.dll', 'ntdll.dll', 'ole32.dll',
    'oleaut32.dll', 'shell32.dll', 'sspicli.dll', 'ucrtbase.dll', 'version.dll', 'winhttp.dll', 'ws2_32.dll'
foreach ($library in $standIns) { Copy-Item (Join-Path $env:SystemRoot "SysWOW64\$library") $beside -Force }

$run = Start-Process (Join-Path $beside 'Nx-Install.exe') -PassThru
try {
    if ($run.WaitForExit(20000)) { throw "FAILED: the installer beside the stand-ins ended with $($run.ExitCode)" }
    $loaded = @(Get-Modules $run)
    Write-Host "modules of the x86 installer:`n  $($loaded -join "`n  ")"
    Assert-That (@($loaded | Where-Object { (Split-Path $_ -Leaf) -eq 'kernel32.dll' }).Count -gt 0) 'the list holds the system libraries'
    $own = @($loaded | Where-Object { (Split-Path $_) -eq $beside -and (Split-Path $_ -Leaf) -ne 'Nx-Install.exe' })
    # The one exception, issue #948. It is required to be there, so that it is removed when .NET no longer does this.
    $kernel = Join-Path $beside 'kernel32.dll'
    $others = @($own | Where-Object { $_ -ne $kernel })
    Assert-That ($others.Count -eq 0) "the x86 installer loads no other module from its own folder: $others"
    Assert-That (@($own | Where-Object { $_ -eq $kernel }).Count -eq 1) 'kernel32.dll is still loaded from its own folder; if not, remove the exception of issue #948'
    # Libraries .NET calls only once the window looks for the release: the run went that far.
    foreach ($late in 'bcrypt.dll', 'winhttp.dll', 'ncrypt.dll') {
        Assert-That (@($loaded | Where-Object { (Split-Path $_ -Leaf) -eq $late }).Count -gt 0) "$late is loaded"
    }
} finally {
    if (-not $run.HasExited) {
        $run.Kill()
        $run.WaitForExit()
    }
}
