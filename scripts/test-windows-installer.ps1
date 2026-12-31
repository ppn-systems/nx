# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# The Windows installer on a real Windows, for the nx brand. It builds the installer with a release address on this
# computer, serves a stand-in release there, and installs, updates and uninstalls: the MSI, silent runs, and the window
# walked by keyboard, with a picture of every step in light and dark. Then the x86 edition beside it: silently installed,
# updated and removed, never both at once, its window once. The one MSI for both: its 32-bit side (shown by a copy whose
# conditions read a property nobody sets), changing editions, and its refusal of a Windows that is too old. Last, the
# installer and the MSI released with v0.1.1. A finished install or update leaves the app's folder as the only thing of
# the brand in Program Files: the MSI and its setup folder are gone, and a running installer is moved to Windows' Temp.
# That holds too when another installation keeps Windows Installer busy while the MSI is to be removed.
#
# It changes the machine it runs on: Program Files, the registry, the trusted root certificates. Run it on a throwaway
# computer only, such as a CI runner, from an elevated prompt. Such a runner has no administrator prompt, so the prompt
# itself is not covered.
#
# Needs: a 64-bit Windows, the .NET SDK, WiX 5 with WixToolset.UI.wixext, python and the openssl of Git for Windows.

param(
    [Parameter(Mandatory = $true)]
    [string]$WorkDir
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')
# Failures are told by the assertions, which also expect some programs to end with a code of their own.
$PSNativeCommandUseErrorActionPreference = $false

$null = New-Item -ItemType Directory -Path $WorkDir -Force
$work = (Resolve-Path $WorkDir).Path
$pictures = Join-Path $work 'pictures'
$logs = Join-Path $work 'logs'
$channel = Join-Path $work 'server\channel'
foreach ($folder in $pictures, $logs, $channel) { $null = New-Item -ItemType Directory -Path $folder -Force }

$installDir = Join-Path $env:ProgramFiles 'Nx'
$installDir86 = Join-Path ${env:ProgramFiles(x86)} 'Nx'
# The MSI is a 32-bit package: its folder is in Program Files (x86), for both installers it may place.
$setupDir = Join-Path ${env:ProgramFiles(x86)} 'Nx Setup'
$app = Join-Path $installDir 'Nx.exe'
$installer = Join-Path $installDir 'Nx-Install.exe'
$setupInstaller = Join-Path $setupDir 'Nx-Install.exe'
$earlierDir = Join-Path $env:LOCALAPPDATA 'Programs\Nx'
$dataDir = Join-Path $env:LOCALAPPDATA 'PPNSystems\Nx'
$entry = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\PPNSystems.nx'
$entry86 = 'Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\PPNSystems.nx'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$themeKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
# The UpgradeCode of nx. MsiIdentity in the installer and build-windows-msi.ps1 compute it; a unit test holds it too.
$upgradeCode = '{23254D87-B1E0-3C4F-8756-6541BD14978B}'

# A fresh account may not have these yet.
foreach ($registryKey in $runKey, $themeKey) {
    if (-not (Test-Path $registryKey)) { $null = New-Item -Path $registryKey -Force }
}

function Wait-Until {
    param([scriptblock]$Condition, [string]$What, [int]$Seconds = 90)
    $limit = (Get-Date).AddSeconds($Seconds)
    while (-not (& $Condition)) {
        if ((Get-Date) -gt $limit) { throw "FAILED: gave up waiting for $What" }
        Start-Sleep -Milliseconds 500
    }
}

function Invoke-Setup {
    param([string]$Exe, [string[]]$Arguments)
    $process = Start-Process -FilePath $Exe -ArgumentList $Arguments -PassThru
    if (-not $process.WaitForExit(180000)) { $process.Kill(); throw "FAILED: $Exe $Arguments did not end" }
    return $process.ExitCode
}

# The x86 installer would run a kernel32.dll laid beside it (issue #948), so it is only ever where administrators alone
# write: no folder from its own up to Program Files (x86) may let anyone else create or change a file.
function Test-AdministratorsOnly {
    param([string]$File)
    # Administrators, SYSTEM, TrustedInstaller; CREATOR OWNER is whoever could already create.
    $trusted = 'S-1-5-32-544', 'S-1-5-18', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464', 'S-1-3-0'
    # Write and append data, extended and plain attributes, delete, delete children, change rights, take ownership,
    # and the generic write and all.
    $change = 0x500D0156
    $paths = @($File)
    for ($folder = Split-Path $File; $folder -ne ${env:ProgramFiles(x86)}; $folder = Split-Path $folder) {
        Assert-That ($folder.StartsWith(${env:ProgramFiles(x86)})) "$folder is below Program Files (x86)"
        $paths += $folder
    }
    foreach ($path in $paths) {
        $acl = Get-Acl $path
        $owner = $acl.GetOwner([System.Security.Principal.SecurityIdentifier]).Value
        Assert-That ($trusted -contains $owner) "$path belongs to an administrator ($owner)"
        $open = @($acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]) | Where-Object {
                $_.AccessControlType -eq 'Allow' -and $trusted -notcontains $_.IdentityReference.Value -and
                (([int]$_.FileSystemRights) -band $change) -ne 0
            })
        Assert-That ($open.Count -eq 0) "nobody but administrators may change $path$(($open | ForEach-Object { " [$($_.IdentityReference) $($_.FileSystemRights)]" }) -join '')"
    }
}

# Runs the update window of the x86 installer from a folder it was unzipped to, as the app does when it runs from
# there, and returns the paths of every installer process seen, one for each process.
function Invoke-UnzippedUpdate {
    param([string]$Version, [string]$Picture, [int]$Seconds)
    $folder = Join-Path $work "unzipped-$Version-$Picture"
    Expand-Archive (Join-Path $channel "Nx-$Version-x86.zip") $folder -Force
    $zip = Join-Path $work "staged-$Picture.zip"
    Copy-Item (Join-Path $channel "Nx-$Version-x86.zip") $zip -Force
    $window = Start-Process (Join-Path $folder 'Nx-Install.exe') -PassThru `
        -ArgumentList '--apply-staged', '--staged-zip', "`"$zip`"", '--version', $Version
    $seen = @{}
    $limit = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $limit -and -not $window.HasExited) {
        foreach ($process in @(Get-Process Nx-Install -ErrorAction SilentlyContinue)) {
            # A process that has just ended has no path any more.
            if ($process.Path) { $seen[$process.Id] = $process.Path }
        }
        Start-Sleep -Milliseconds 20
    }
    if (-not $window.HasExited) {
        Save-Picture (Find-SetupWindow) $Picture
        Stop-Process -Id $window.Id -Force
    }
    Wait-SetupClosed
    Write-Host "installer processes of the $Picture run:`n  $($seen.Values -join "`n  ")"
    Assert-That (@($seen.Values | Where-Object { $_.StartsWith($folder) }).Count -eq 1) `
        'only the window itself ran from the unzipped folder: it elevated no file of it'
    return @($seen.Values)
}

# The installer of the other edition installs nothing beside the installed one, and says what to do.
function Test-Refused {
    param([string]$Exe, [string]$Edition, [string]$Folder)
    $errors = Join-Path $logs "refused-$Edition.txt"
    $process = Start-Process -FilePath $Exe -ArgumentList '--install', '--silent' -PassThru -RedirectStandardError $errors
    Assert-That ($process.WaitForExit(180000)) "the refused $Edition run ends"
    Assert-That ($process.ExitCode -ne 0) "the $Edition installer refuses beside the other edition"
    Assert-That ((Get-Content $errors -Raw) -match 'Another edition of Nx is installed') "the $Edition installer says why"
    Assert-That (-not (Test-Path $Folder)) "the refused $Edition installer placed nothing"
}

function Build-Msi {
    param([string]$Version, [string]$X64, [string]$X86, [string]$Output, [string]$Brand = 'nx')
    pwsh (Join-Path $repoRoot 'scripts\build-windows-msi.ps1') -Brand $Brand -Version $Version -InstallerX64 $X64 -InstallerX86 $X86 -OutputMsi $Output
    Assert-That ($LASTEXITCODE -eq 0) "$(Split-Path $Output -Leaf) builds"
}

function Invoke-Msi {
    param([string]$Action, [string]$Target, [string]$Name)
    $arguments = @($Action, "`"$Target`"", '/qn', '/norestart', '/l*v', "`"$logs\msi-$Name.log`"")
    $process = Start-Process msiexec.exe -ArgumentList $arguments -Wait -PassThru
    Assert-That ($process.ExitCode -eq 0) "msiexec $Name ended with 0, not $($process.ExitCode)"
}

Add-Type -Namespace Setup -Name Msi -MemberDefinition @'
[DllImport("msi.dll", CharSet = CharSet.Unicode)]
public static extern uint MsiEnumRelatedProductsW(string upgradeCode, uint reserved, uint index, System.Text.StringBuilder product);
[DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiOpenDatabaseW(string path, IntPtr persist, out IntPtr database);
[DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiDatabaseOpenViewW(IntPtr database, string query, out IntPtr view);
[DllImport("msi.dll")] static extern uint MsiViewExecute(IntPtr view, IntPtr record);
[DllImport("msi.dll")] static extern uint MsiViewFetch(IntPtr view, out IntPtr record);
[DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiRecordGetStringW(IntPtr record, uint field, System.Text.StringBuilder value, ref uint length);
[DllImport("msi.dll")] static extern uint MsiDatabaseCommit(IntPtr database);
[DllImport("msi.dll")] static extern uint MsiCloseHandle(IntPtr handle);
[DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiBeginTransactionW(string name, uint attributes, out uint transaction, out IntPtr ownerChanged);
[DllImport("msi.dll")] static extern uint MsiEndTransaction(uint state);
[DllImport("msi.dll", EntryPoint = "MsiCloseHandle")] static extern uint MsiCloseTransaction(uint transaction);

static void Check(uint result, string what) { if (result != 0) throw new System.InvalidOperationException(what + " failed with " + result); }

// Holds Windows Installer as an installation of another program does: until End, it answers 1618 to everyone else.
public static uint Begin()
{
    uint transaction;
    IntPtr ownerChanged;
    Check(MsiBeginTransactionW("another program's installation", 0, out transaction, out ownerChanged), "MsiBeginTransaction");
    return transaction;
}

public static void End(uint transaction)
{
    // 1 commits; nothing was done in it.
    Check(MsiEndTransaction(1), "MsiEndTransaction");
    MsiCloseTransaction(transaction);
}

// Runs one statement on the package and returns the first column of its rows.
public static string[] Query(string path, string sql, bool write)
{
    IntPtr database, view, record;
    Check(MsiOpenDatabaseW(path, (IntPtr)(write ? 1 : 0), out database), "open " + path);
    try
    {
        Check(MsiDatabaseOpenViewW(database, sql, out view), sql);
        Check(MsiViewExecute(view, IntPtr.Zero), sql);
        var rows = new System.Collections.Generic.List<string>();
        while (!write && MsiViewFetch(view, out record) == 0)
        {
            var value = new System.Text.StringBuilder(512);
            uint length = 512;
            Check(MsiRecordGetStringW(record, 1, value, ref length), sql);
            rows.Add(value.ToString());
            MsiCloseHandle(record);
        }
        MsiCloseHandle(view);
        if (write) Check(MsiDatabaseCommit(database), "commit " + path);
        return rows.ToArray();
    }
    finally { MsiCloseHandle(database); }
}
'@

# The visible windows of the machine with a control that holds a text: what a person would read there.
Add-Type -Namespace Setup -Name Screen -MemberDefinition @'
delegate bool Each(IntPtr window, IntPtr data);
[DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr data);
[DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Each each, IntPtr data);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr wParam, System.Text.StringBuilder lParam, uint flags, uint timeout, out IntPtr result);

public static IntPtr Window;
public static string Text;

public static bool Find(string part)
{
    Window = IntPtr.Zero;
    Text = null;
    EnumWindows((window, data) =>
    {
        if (!IsWindowVisible(window)) return true;
        EnumChildWindows(window, (child, more) =>
        {
            var text = new System.Text.StringBuilder(2048);
            IntPtr result;
            // WM_GETTEXT, and give up on a window that does not answer.
            SendMessageTimeoutW(child, 0x000D, (IntPtr)text.Capacity, text, 2, 2000, out result);
            if (!text.ToString().Contains(part)) return true;
            Window = window;
            Text = text.ToString();
            return false;
        }, IntPtr.Zero);
        return Window == IntPtr.Zero;
    }, IntPtr.Zero);
    return Window != IntPtr.Zero;
}
'@

# A copy of a package that takes the side of a 32-bit Windows: its conditions read a property nobody sets instead of
# VersionNT64.
function Copy-As32BitSide {
    param([string]$Source, [string]$Target)
    Copy-Item $Source $Target -Force
    $conditions = @([Setup.Msi]::Query($Target, 'SELECT `Condition` FROM `Component`', $false) | Sort-Object)
    Assert-That (($conditions -join ',') -eq 'NOT VersionNT64,VersionNT64') "the package chooses by VersionNT64 ($conditions)"
    foreach ($side in @(@('InstallerX64', 'NOBODYSETSTHIS'), @('InstallerX86', 'NOT NOBODYSETSTHIS'))) {
        $null = [Setup.Msi]::Query($Target, "UPDATE ``Component`` SET ``Condition``='$($side[1])' WHERE ``Component``='$($side[0])'", $true)
    }
}

# The installed products of the brand. Callers wrap it in @(), so that none and one stay a list.
function Get-MsiProducts {
    param([string]$Code = $upgradeCode)
    $product = [System.Text.StringBuilder]::new(39)
    for ($index = 0; [Setup.Msi]::MsiEnumRelatedProductsW($Code, 0, $index, $product) -eq 0; $index++) {
        $product.ToString()
    }
}

# ---- Build ------------------------------------------------------------------------------------------------------------

$publish = Join-Path $work 'installer'
dotnet publish (Join-Path $repoRoot 'installer\Nx.Install\Nx.Install.csproj') -c Release -r win-x64 -o $publish `
    -p:Version=1.0.0 -p:BrandReleaseBaseUrl=https://localhost:8443/channel
Assert-That ($LASTEXITCODE -eq 0) 'the installer publishes with Native AOT'
$built = Join-Path $publish 'Nx-Install.exe'

# The x86 edition: one file too, on CoreCLR.
function Publish-Installer {
    param([string]$Folder, [string]$Runtime, [string]$BaseUrl, [string[]]$More = @(), [string]$Name = 'Nx')
    dotnet publish (Join-Path $repoRoot 'installer\Nx.Install\Nx.Install.csproj') -c Release -r $Runtime -o (Join-Path $work $Folder) `
        -p:Version=1.0.0 -p:BrandReleaseBaseUrl=$BaseUrl @More
    Assert-That ($LASTEXITCODE -eq 0) "the $Runtime installer publishes to $Folder"
    return Join-Path $work "$Folder\$Name-Install.exe"
}

$built86 = @(Publish-Installer 'installer-x86' 'win-x86' 'https://localhost:8443/channel')[-1]
Assert-That ((Get-Machine $built86) -eq 0x14c) 'the x86 installer is a 32-bit program'
Assert-That (@(Get-ChildItem (Split-Path $built86) -Filter *.dll).Count -eq 0) 'the x86 installer is one file'

$msi = @{}
foreach ($build in @(@('first', '1.0.0'), @('again', '1.0.0'), @('higher', '1.0.1'), @('later', '1.0.2'), @('latest', '1.0.3'), @('after', '1.0.4'))) {
    $msi[$build[0]] = Join-Path $work "Nx-$($build[0]).msi"
    Build-Msi $build[1] $built $built86 $msi[$build[0]]
}
$msi32 = Join-Path $work 'Nx-first-as-32-bit.msi'
Copy-As32BitSide $msi.first $msi32
$msi32Later = Join-Path $work 'Nx-later-as-32-bit.msi'
Copy-As32BitSide $msi.later $msi32Later

# The installers of the sto brand, as released, and its new package.
$stoBuilt = @(Publish-Installer 'installer-sto' 'win-x64' 'https://github.com/ppn-systems/nx/releases/latest/download' @('-p:Brand=sto') 'STO')[-1]
$stoBuilt86 = @(Publish-Installer 'installer-sto-x86' 'win-x86' 'https://github.com/ppn-systems/nx/releases/latest/download' @('-p:Brand=sto') 'STO')[-1]
$stoMsi = Join-Path $work 'STO-9.0.0-windows.msi'
Build-Msi '9.0.0' $stoBuilt $stoBuilt86 $stoMsi 'sto'

# The released installer, fetched before github.com points here.
$released = Join-Path $work 'STO-0.1.1-Install.exe'
Invoke-WebRequest https://github.com/ppn-systems/nx/releases/download/v0.1.1/STO-0.1.1-Install.exe -OutFile $released
Assert-That ((Get-FileHash $released -Algorithm SHA256).Hash -eq '7c46e3c30de876d947682d1087f36471b0f8b8e0266c6e5109d9aa7997e5d20e') `
    'the installer of v0.1.1 is the released file'
$releasedMsi = Join-Path $work 'STO-0.1.1-windows-x64.msi'
Invoke-WebRequest https://github.com/ppn-systems/nx/releases/download/v0.1.1/STO-0.1.1-windows-x64.msi -OutFile $releasedMsi
Assert-That ((Get-FileHash $releasedMsi -Algorithm SHA256).Hash -eq '49e90c84bb655f48d3f7b8f2e4ca7a03d2776d00a942f5d30a64ebf27bdc519d') `
    'the MSI of v0.1.1 is the released file'

# ---- A release channel on this computer -------------------------------------------------------------------------------

$openssl = Join-Path $env:ProgramFiles 'Git\usr\bin\openssl.exe'
$certificate = Join-Path $work 'localhost.crt'
$key = Join-Path $work 'localhost.key'
& $openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj '/CN=localhost' -addext 'subjectAltName=DNS:localhost,DNS:github.com,DNS:api.github.com' -keyout $key -out $certificate 2>$null
Assert-That ($LASTEXITCODE -eq 0) 'a certificate for localhost is made'
$trusted = Import-Certificate -FilePath $certificate -CertStoreLocation Cert:\LocalMachine\Root

$slow = Join-Path $work 'slow'
$serverScript = Join-Path $work 'serve.py'
@'
import http.server, os, ssl, sys, time

root, certificate, key, slow, port = sys.argv[1:6]

class Handler(http.server.SimpleHTTPRequestHandler):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=root, **kwargs)

    def copyfile(self, source, outputfile):
        while chunk := source.read(32768):
            outputfile.write(chunk)
            if os.path.exists(slow):
                time.sleep(0.2)

server = http.server.ThreadingHTTPServer(("localhost", int(port)), Handler)
context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
context.load_cert_chain(certificate, key)
server.socket = context.wrap_socket(server.socket, server_side=True)
server.serve_forever()
'@ | Set-Content -Path $serverScript -Encoding utf8

function Start-Server {
    param([string]$Root, [int]$Port, [string]$Log)
    $arguments = '-I', "`"$serverScript`"", "`"$Root`"", "`"$certificate`"", "`"$key`"", "`"$slow`"", $Port
    return Start-Process python -ArgumentList $arguments -PassThru -WindowStyle Hidden -RedirectStandardError "$logs\$Log"
}

$server = Start-Server (Join-Path $work 'server') 8443 'server.log'
$github = $null
$hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
$hostsBefore = $null

# The stand-in app: a small program that ends at once, a file that says its version, and the installer. The channel
# offers it for both editions, each built for its processor; returns the x64 archive.
function Publish-Release {
    param([string]$Version, [switch]$X64Only, [string]$App = 'hostname.exe')
    $editions = @(@{ Key = 'win-x64'; Name = "Nx-$Version.zip"; System = 'System32'; Installer = $built })
    if (-not $X64Only) { $editions += @{ Key = 'win-x86'; Name = "Nx-$Version-x86.zip"; System = 'SysWOW64'; Installer = $built86 } }
    $artifacts = @{}
    foreach ($edition in $editions) {
        $content = Join-Path $work "release-$($edition.Key)-$Version"
        $null = New-Item -ItemType Directory -Path $content -Force
        Copy-Item (Join-Path $env:SystemRoot "$($edition.System)\$App") (Join-Path $content 'Nx.exe') -Force
        Copy-Item $edition.Installer (Join-Path $content 'Nx-Install.exe') -Force
        Set-Content -Path (Join-Path $content 'version.txt') -Value $Version
        $padding = [byte[]]::new(3MB)
        [System.Random]::new(1).NextBytes($padding)
        [System.IO.File]::WriteAllBytes((Join-Path $content 'padding.bin'), $padding)
        $zip = Join-Path $channel $edition.Name
        Compress-Archive -Path "$content\*" -DestinationPath $zip -Force
        $artifacts[$edition.Key] = @{
            url       = "https://localhost:8443/channel/$($edition.Name)"
            sha256    = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
            sizeBytes = (Get-Item $zip).Length
        }
    }
    @{
        schemaVersion = 1
        brand         = 'nx'
        version       = $Version
        artifacts     = $artifacts
    } | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $channel 'nx-latest.json') -Encoding utf8
    return Join-Path $channel "Nx-$Version.zip"
}

function Get-InstalledVersion { return (Get-Content (Join-Path $installDir 'version.txt')) }

# Whatever a member sees of the brand in either Program Files.
function Get-BrandFolders {
    param([string]$Name = 'Nx')
    Get-ChildItem $env:ProgramFiles, ${env:ProgramFiles(x86)} -Force | Where-Object Name -like "$Name*" | ForEach-Object FullName
}

# As Assert-That, for a check that counts products or folders: a failure says what it found of the brand.
function Assert-Found {
    param([bool]$Condition, [string]$Message, [string]$Name = 'Nx', [string]$Code = $upgradeCode, $ExitCode = $null)
    if (-not $Condition) {
        if ($null -ne $ExitCode) { $Message += "`n  exit code: $ExitCode" }
        $Message += "`n  products of ${Code}: $(@(Get-MsiProducts $Code) -join ', ')"
        $folders = @(Get-BrandFolders $Name)
        if ($folders.Count -eq 0) { $Message += "`n  folders of ${Name} in Program Files: none" }
        foreach ($folder in $folders) {
            $files = @(Get-ChildItem -LiteralPath $folder -Recurse -Force -File -ErrorAction SilentlyContinue | ForEach-Object FullName)
            $Message += "`n  folder $folder, $($files.Count) files: $($files -join ', ')"
        }
    }
    Assert-That $Condition $Message
}

# After a finished install or update: the app's folder alone, no MSI, the app's own entry, and the app starts.
function Test-OneFolder {
    param([string]$Folder, [string]$EntryKey, [string]$When)
    $left = @(Get-BrandFolders)
    Assert-Found ($left.Count -eq 1 -and $left[0] -eq $Folder) "${When}: of the brand, Program Files holds $Folder alone ($($left -join ', '))"
    Assert-Found (@(Get-MsiProducts).Count -eq 0) "${When}: no product of the UpgradeCode is left"
    Assert-That (Test-Path "HKLM:\$EntryKey") "${When}: the app's entry is there"
    $run = Start-Process (Join-Path $Folder 'Nx.exe') -PassThru -Wait -WindowStyle Hidden
    Assert-That ($run.ExitCode -eq 0) "${When}: the app starts"
}

# What Windows is to move or delete at the next restart.
function Get-PendingRenames {
    (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager').PSObject.Properties |
        Where-Object Name -like 'PendingFileRenameOperations*' | ForEach-Object { $_.Value }
}

Add-Type -Namespace Setup -Name Holders -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct UNIQUE { public int Id; public System.Runtime.InteropServices.ComTypes.FILETIME Started; }
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct INFO
{
    public UNIQUE Process;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service;
    public int Type;
    public uint Status;
    public uint Session;
    [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
}
[DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint session, int flags, System.Text.StringBuilder key);
[DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint session, uint files, string[] names, uint processes, IntPtr process, uint services, string[] service);
[DllImport("rstrtmgr.dll")] static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] INFO[] info, ref uint reasons);
[DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint session);

// The processes that hold one of the files open, as the Restart Manager of Windows tells them.
public static string[] Of(string[] files)
{
    uint session;
    int result = RmStartSession(out session, 0, new System.Text.StringBuilder(64));
    if (result != 0) throw new System.InvalidOperationException("RmStartSession failed with " + result);
    try
    {
        result = RmRegisterResources(session, (uint)files.Length, files, 0, IntPtr.Zero, 0, null);
        if (result != 0) throw new System.InvalidOperationException("RmRegisterResources failed with " + result);
        uint needed, count = 64, reasons = 0;
        var info = new INFO[64];
        result = RmGetList(session, out needed, ref count, info, ref reasons);
        if (result != 0) throw new System.InvalidOperationException("RmGetList failed with " + result);
        var holders = new string[count];
        for (int i = 0; i < count; i++) holders[i] = "process " + info[i].Process.Id + " (" + info[i].Name + ")";
        return holders;
    }
    finally { RmEndSession(session); }
}

[DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int what, IntPtr[] information, int size, out int needed);
[DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr read);

static byte[] Read(IntPtr process, long address, int size)
{
    var buffer = new byte[size];
    System.IntPtr read;
    if (!ReadProcessMemory(process, (IntPtr)address, buffer, size, out read)) throw new System.InvalidOperationException("ReadProcessMemory failed");
    return buffer;
}

// The current directory of a process, which keeps a folder from being removed and which the Restart Manager does not
// tell: read from the process's own memory, of a 32-bit process from its 32-bit side.
public static string CurrentDirectory(IntPtr process)
{
    var information = new IntPtr[6];
    int needed;
    bool wow64 = NtQueryInformationProcess(process, 26, information, IntPtr.Size, out needed) == 0 && information[0] != IntPtr.Zero;
    long parameters;
    if (wow64)
    {
        parameters = System.BitConverter.ToUInt32(Read(process, information[0].ToInt64() + 0x10, 4), 0);
    }
    else
    {
        if (NtQueryInformationProcess(process, 0, information, 6 * IntPtr.Size, out needed) != 0) throw new System.InvalidOperationException("NtQueryInformationProcess failed");
        parameters = System.BitConverter.ToInt64(Read(process, information[1].ToInt64() + 0x20, 8), 0);
    }

    var name = Read(process, parameters + (wow64 ? 0x24 : 0x38), wow64 ? 8 : 16);
    long text = wow64 ? System.BitConverter.ToUInt32(name, 4) : System.BitConverter.ToInt64(name, 8);
    return System.Text.Encoding.Unicode.GetString(Read(process, text, System.BitConverter.ToUInt16(name, 0)));
}
'@

# The processes whose current directory is the folder or one below it.
function Get-ProcessesIn {
    param([string]$Folder)
    $unread = @()
    foreach ($process in Get-Process) {
        # Some processes of Windows may not be looked into; they are counted, so that naming nobody says how far it saw.
        try { $current = [Setup.Holders]::CurrentDirectory($process.Handle).TrimEnd('\') } catch {
            $unread += $process.ProcessName
            continue
        }
        if ($current -eq $Folder -or $current.StartsWith("$Folder\", [System.StringComparison]::OrdinalIgnoreCase)) {
            $command = (Get-CimInstance Win32_Process -Filter "ProcessId = $($process.Id)" -ErrorAction SilentlyContinue).CommandLine
            "process $($process.Id) ($($process.ProcessName)) has $current as its current directory: $command"
        }
    }
    if ($unread.Count -gt 0) {
        Write-Host "  current directory not read of $($unread.Count): $(($unread | Sort-Object -Unique) -join ', ')"
    }
}

# The paths Windows is to delete at the next restart: in its list, those with no new name.
function Get-PendingDeletions {
    $all = @(Get-PendingRenames)
    $paths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    for ($i = 0; $i -lt $all.Count; $i++) {
        if ($all[$i] -match '\\\?\?\\(.+)$') {
            $path = $Matches[1].TrimEnd('\')
            if ($i + 1 -ge $all.Count -or $all[$i + 1] -eq '') { $null = $paths.Add($path) }
        }
    }
    return , $paths
}

# What the restart would do to these paths, so that the checks that follow see what a restarted computer would. Their
# entries leave the list too: a later leftover of the same name must be listed by its own uninstall.
function Complete-Restart {
    param([string[]]$Paths)
    foreach ($path in $Paths) {
        for ($try = 0; (Test-Path -LiteralPath $path) -and $try -lt 5; $try++) {
            Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue
            if (Test-Path -LiteralPath $path) { Start-Sleep -Seconds 1 }
        }
        if (Test-Path -LiteralPath $path) {
            Write-Host "::warning::$path could not be removed as the restart would; it stays listed, and later steps run beside it"
        }
    }
    $Paths = @($Paths | Where-Object { -not (Test-Path -LiteralPath $_) })
    $sessions = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager'
    foreach ($name in 'PendingFileRenameOperations', 'PendingFileRenameOperations2') {
        $value = (Get-Item $sessions).GetValue($name)
        if ($null -eq $value) { continue }
        $kept = [System.Collections.Generic.List[string]]::new()
        for ($i = 0; $i -lt $value.Count; $i += 2) {
            $to = if ($i + 1 -lt $value.Count) { $value[$i + 1] } else { '' }
            $done = $to -eq '' -and @($Paths | Where-Object {
                    $value[$i] -like "*\??\$([WildcardPattern]::Escape($_))" -or $value[$i] -like "*\??\$([WildcardPattern]::Escape($_))\*"
                }).Count -gt 0
            if (-not $done) {
                $kept.Add($value[$i])
                $kept.Add($to)
            }
        }
        Set-ItemProperty -Path $sessions -Name $name -Value $kept.ToArray() -Type MultiString
    }
}

# What an uninstall must have removed. A registry entry must be gone in any case. A file or folder may be left only when
# all that is left of it is listed for deletion at the next restart, which is what the installer does with what is in use:
# that is a warning. -Restart runs before the restart is carried out, to let go of what a proof holds.
function Assert-Gone {
    param([string]$What, [AllowEmptyCollection()][string[]]$Paths = @(), [string[]]$Keys = @(), [scriptblock]$Restart = $null)
    $faults = @()
    $waiting = @()
    foreach ($key in $Keys) {
        if (Test-Path $key) { $faults += "the registry entry $key is still there" }
    }
    foreach ($path in $Paths) {
        if (-not (Test-Path -LiteralPath $path)) { continue }
        $left = @(Get-Item -LiteralPath $path -Force)
        if ($left[0].PSIsContainer) { $left += @(Get-ChildItem -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue) }
        $pending = Get-PendingDeletions
        $unlisted = @($left | Where-Object { -not $pending.Contains($_.FullName) })
        Write-Host "left of ${path}:"
        foreach ($item in $left) {
            Write-Host "  $($item.FullName): $(if ($pending.Contains($item.FullName)) { 'listed' } else { 'NOT listed' }) for deletion at the restart"
        }
        try {
            $files = @($left | Where-Object { -not $_.PSIsContainer } | ForEach-Object FullName)
            $holders = @()
            if ($files.Count -gt 0) { $holders += @([Setup.Holders]::Of([string[]]$files)) }
            $holders += @(Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith("$path\", [System.StringComparison]::OrdinalIgnoreCase) } |
                    ForEach-Object { "process $($_.Id) runs $($_.Path)" })
            $holders += @(Get-ProcessesIn $path)
            Write-Host "  held by: $(if ($holders.Count -gt 0) { $holders -join ', ' } else { 'no process that Windows names' })"
        } catch {
            Write-Host "  who holds it is not known: $_"
        }
        if ($unlisted.Count -gt 0) {
            $faults += "$path is still there, and not listed for deletion at the restart: $(($unlisted | ForEach-Object FullName) -join ', ')"
        } else {
            Write-Host "::warning::${What}: $path is still there, all of it listed for deletion at the restart"
            $waiting += $path
        }
    }
    if ($faults.Count -gt 0) { throw "FAILED: ${What}: $($faults -join '; ')" }
    if ($Restart) { & $Restart }
    if ($waiting.Count -gt 0) { Complete-Restart $waiting }
    Write-Host "ok: $What"
}

# The installer images moved to Windows' Temp until the restart.
function Get-Parked { Get-PendingRenames | Where-Object { $_ -like "*$env:SystemRoot\Temp\*\Nx-Install.exe" } }

# The update as the app starts it: the installer beside the app, with its window, after the app has ended.
function Invoke-AppUpdate {
    param([string]$Folder, [string]$Package, [string]$Version)
    $staged = Join-Path $work "app-staged-$Version.zip"
    Copy-Item $Package $staged -Force
    $running = Start-Process ping.exe -ArgumentList '-n', '3', '127.0.0.1' -PassThru -WindowStyle Hidden
    $parked = @(Get-Parked).Count
    $update = Start-Process (Join-Path $Folder 'Nx-Install.exe') -PassThru -WorkingDirectory "$env:SystemRoot\System32" `
        -ArgumentList '--apply-staged', '--staged-zip', "`"$staged`"", '--wait-pid', $running.Id, '--version', $Version
    Assert-That ($update.WaitForExit(180000)) "the update to $Version that the app starts ends"
    Assert-That ($update.ExitCode -eq 0 -and (Get-Content (Join-Path $Folder 'version.txt')) -eq $Version) "and applies $Version"
    Assert-That (@(Get-Parked).Count -gt $parked) 'the running installer was moved to the Temp folder of Windows'
    Assert-That (@(Get-PendingRenames | Where-Object { $_ -like '*Nx.work*' }).Count -eq 0) 'no work folder waits for a restart'
}

# The work folder an earlier update left until a restart that has not come.
function Add-LeftoverWork {
    param([string]$ProgramFiles)
    $leftover = Join-Path $ProgramFiles 'Nx.work\0123456789abcdef\old'
    $null = New-Item -ItemType Directory -Path $leftover -Force
    Set-Content -Path (Join-Path $leftover 'Nx-Install.exe') -Value 'left over'
}

# ---- Pictures and keys ------------------------------------------------------------------------------------------------

Add-Type -AssemblyName System.Drawing
Add-Type -Namespace Setup -Name Native -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string className, string title);
[DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
[DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out RECT rect);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr deviceContext, uint flags);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
'@
$null = [Setup.Native]::SetProcessDPIAware()

function Save-Picture {
    param([IntPtr]$Window, [string]$Name)
    $rect = New-Object Setup.Native+RECT
    $null = [Setup.Native]::GetWindowRect($Window, [ref]$rect)
    $bitmap = [System.Drawing.Bitmap]::new($rect.Right - $rect.Left, $rect.Bottom - $rect.Top)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $deviceContext = $graphics.GetHdc()
    $printed = [Setup.Native]::PrintWindow($Window, $deviceContext, 2)
    $graphics.ReleaseHdc($deviceContext)
    $bitmap.Save((Join-Path $pictures "$Name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    $bitmap.Dispose()
    Assert-That $printed "picture $Name"
}

# The open list is a window of its own, which PrintWindow of the setup window does not show: taken from the screen.
function Save-ScreenPicture {
    param([IntPtr]$Window, [string]$Name)
    $rect = New-Object Setup.Native+RECT
    $null = [Setup.Native]::GetWindowRect($Window, [ref]$rect)
    # The rectangle includes an unseen resize border at the sides and below, which would show what is behind.
    $bitmap = [System.Drawing.Bitmap]::new($rect.Right - $rect.Left - 16, $rect.Bottom - $rect.Top - 8)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($rect.Left + 8, $rect.Top, 0, 0, $bitmap.Size)
    $bitmap.Save((Join-Path $pictures "$Name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    $bitmap.Dispose()
}

# Both of Windows' modes; the window follows the setting while it is open.
function Save-Step {
    param([IntPtr]$Window, [string]$Name)
    foreach ($mode in @(@('light', 1), @('dark', 0))) {
        Set-ItemProperty -Path $themeKey -Name AppsUseLightTheme -Value $mode[1] -Type DWord
        # WM_SETTINGCHANGE can only be sent: Windows refuses to post it.
        $null = [Setup.Native]::SendMessageW($Window, 0x001A, 0, 0)
        Start-Sleep -Milliseconds 700
        Save-Picture $Window "$Name-$($mode[0])"
    }
    $light = (Get-FileHash (Join-Path $pictures "$Name-light.png")).Hash
    Assert-That ($light -ne (Get-FileHash (Join-Path $pictures "$Name-dark.png")).Hash) "$Name looks different in light and dark"
}

function Send-Key {
    param([IntPtr]$Window, [ValidateSet('Tab', 'Enter', 'Escape', 'Space', 'Down')][string]$Key, [int]$Times = 1)
    $code = @{ Tab = 0x09; Enter = 0x0D; Escape = 0x1B; Space = 0x20; Down = 0x28 }[$Key]
    foreach ($i in 1..$Times) {
        $null = [Setup.Native]::PostMessageW($Window, 0x0100, $code, 0)
        Start-Sleep -Milliseconds 500
    }
}

# [NullString]: PowerShell would pass $null as an empty title, which no window of the installer has.
function Find-SetupWindow { return [Setup.Native]::FindWindowW('PPNSystems.Install.nx', [NullString]::Value) }

function Wait-SetupWindow {
    Wait-Until { (Find-SetupWindow) -ne [IntPtr]::Zero } 'the setup window'
    Start-Sleep -Seconds 3
    return Find-SetupWindow
}

function Wait-SetupClosed {
    Wait-Until { (Find-SetupWindow) -eq [IntPtr]::Zero } 'the setup window to close'
}

try {
    # The uninstall check's proof of itself: what stays without being listed fails, and so does an entry that stays.
    $stays = Join-Path $work 'stays'
    $null = New-Item -ItemType Directory -Path $stays -Force
    Set-Content -Path (Join-Path $stays 'file.txt') -Value 'stays'
    # A process of either bitness that only has its current directory there is named too.
    $inside = @(foreach ($system in 'System32', 'SysWOW64') {
            Start-Process (Join-Path $env:SystemRoot "$system\ping.exe") -ArgumentList '-n', '60', '127.0.0.1' `
                -WorkingDirectory $stays -WindowStyle Hidden -PassThru
        })
    Start-Sleep -Seconds 1
    $named = @(Get-ProcessesIn $stays) -join "`n"
    $inside | Stop-Process -Force
    $inside | Wait-Process
    foreach ($process in $inside) {
        Assert-That ($named -match "process $($process.Id) \(PING\) has ") "a process whose current directory is the folder is named: $named"
    }
    Assert-Fails { Assert-Gone 'a folder nobody listed' -Paths $stays } 'stays is still there, and not listed for deletion' 'a folder left without being listed'
    $null = New-Item -Path 'HKCU:\Software\PPNSystems\gone-proof' -Force
    Assert-Fails { Assert-Gone 'an entry' -Keys 'HKCU:\Software\PPNSystems\gone-proof' } 'the registry entry .*gone-proof is still there' 'a registry entry that stays'
    Remove-Item 'HKCU:\Software\PPNSystems\gone-proof'

    $null = Publish-Release '1.0.0'
    Wait-Until { (Test-NetConnection localhost -Port 8443 -InformationLevel Quiet -WarningAction SilentlyContinue) } 'the release channel' 30
    Assert-Found (@(Get-MsiProducts).Count -eq 0) 'no MSI of the brand is installed to begin with'
    Assert-Found (@(Get-BrandFolders).Count -eq 0) 'nothing of the brand is in Program Files to begin with'

    # ---- The MSI places the installer and keeps it through every upgrade ------------------------------------------------

    $licence = Start-Process msiexec.exe -ArgumentList '/i', "`"$($msi.first)`"" -PassThru
    Wait-Until { [Setup.Native]::FindWindowW('MsiDialogCloseClass', 'Nx Setup') -ne [IntPtr]::Zero } 'the licence page'
    Start-Sleep -Seconds 3
    Save-Picture ([Setup.Native]::FindWindowW('MsiDialogCloseClass', 'Nx Setup')) '00-msi-licence'
    Stop-Process -Id $licence.Id -Force
    Start-Sleep -Seconds 5

    Invoke-Msi '/i' $msi.first 'first'
    Assert-That (Test-Path $setupInstaller) 'the MSI places the installer'
    Assert-That ((Get-FileHash $setupInstaller).Hash -eq (Get-FileHash $built).Hash) 'on 64-bit Windows it is the x64 installer'
    Assert-That (-not (Test-Path (Join-Path $env:ProgramFiles 'Nx Setup'))) 'nothing of the MSI is in Program Files'
    Test-AdministratorsOnly $setupInstaller
    Assert-That (-not (Test-Path $app)) 'a quiet MSI does not install the app'
    $product = @(Get-MsiProducts)
    Assert-Found ($product.Count -eq 1) 'one product of the UpgradeCode'
    # The package is 32-bit, so Windows keeps its own entry in the 32-bit view.
    $arp = Get-ItemProperty "HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\$($product[0])"
    Assert-That ($arp.SystemComponent -eq 1) 'the MSI has no entry in Installed apps'

    foreach ($upgrade in 'first', 'again', 'higher') {
        $before = @(Get-MsiProducts)[0]
        Invoke-Msi '/i' $msi[$upgrade] "$upgrade-over"
        Assert-That (Test-Path $setupInstaller) "the installer is there after installing the $upgrade MSI"
        Assert-Found (@(Get-MsiProducts).Count -eq 1) "one product after installing the $upgrade MSI"
        $after = @(Get-MsiProducts)[0]
        # The same package again repairs; another build takes the earlier product's place.
        Assert-That (($after -eq $before) -eq ($upgrade -eq 'first')) "the product code after the $upgrade MSI"
    }

    # A computer that changes sides, as Windows on ARM upgraded to one that runs x64: the file is there after each.
    foreach ($side in @(@($msi32Later, 0x14c, '32-bit'), @($msi.latest, 0x8664, '64-bit'))) {
        Invoke-Msi '/i' $side[0] "side-$($side[2])"
        Assert-That ((Test-Path $setupInstaller) -and (Get-Machine $setupInstaller) -eq $side[1]) "the $($side[2]) installer took the place of the other"
        Assert-Found (@(Get-MsiProducts).Count -eq 1) "one product on the $($side[2]) side"
    }

    # ---- A silent install over an earlier per-user installation --------------------------------------------------------

    $null = New-Item -ItemType Directory -Path $earlierDir, $dataDir -Force
    Copy-Item "$env:SystemRoot\System32\hostname.exe" (Join-Path $earlierDir 'Nx.exe') -Force
    $null = New-Item -Path "HKCU:\$entry" -Force
    Set-ItemProperty -Path "HKCU:\$entry" -Name DisplayName -Value 'Nx'
    $userLink = Join-Path ([Environment]::GetFolderPath('Programs')) 'Nx\Nx.lnk'
    $null = New-Item -ItemType Directory -Path (Split-Path $userLink) -Force
    Set-Content -Path $userLink -Value 'earlier'
    Set-ItemProperty -Path $runKey -Name 'PPNSystems.Nx' -Value "`"$earlierDir\Nx.exe`" --tray"
    Set-Content -Path (Join-Path $dataDir 'keep.txt') -Value 'data of the member'

    $placedBy = @(Get-MsiProducts)[0]
    $code = Invoke-Setup $setupInstaller '--install', '--silent', '--version', '9.9.9'
    Assert-That ($code -ne 0 -and -not (Test-Path $app)) 'an install of a version that is not offered fails'
    Assert-Found ((Test-Path $setupInstaller) -and (@(Get-MsiProducts) -join ',') -eq $placedBy) 'and keeps the setup folder and the MSI, to try again' -ExitCode $code

    $code = Invoke-Setup $setupInstaller '--install', '--silent'
    Assert-That ($code -eq 0) "the silent install ends with 0, not $code"
    Test-OneFolder $installDir $entry 'the MSI, then its installer'
    Assert-That ((Test-Path $app) -and (Test-Path $installer)) 'the app and its installer are in Program Files'
    Assert-That ((Get-InstalledVersion) -eq '1.0.0') 'the release of the channel is installed'
    $registered = Get-ItemProperty "HKLM:\$entry"
    Assert-That ($registered.DisplayVersion -eq '1.0.0') 'the entry of Installed apps names the version'
    Assert-That ($registered.UninstallString -eq "`"$installer`" --uninstall") 'the entry uninstalls with the installed installer'
    $startMenuLink = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Nx\Nx.lnk'
    $desktopLink = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'Nx.lnk'
    Assert-That ((Test-Path $startMenuLink) -and (Test-Path $desktopLink)) 'the shortcuts are there for everyone'
    Assert-That (-not (Test-Path $earlierDir)) 'the per-user folder is gone'
    Assert-That (-not (Test-Path "HKCU:\$entry")) 'the per-user entry is gone'
    Assert-That (-not (Test-Path $userLink)) 'the per-user shortcut is gone'
    Assert-That ((Get-ItemPropertyValue $runKey 'PPNSystems.Nx') -eq "`"$app`" --tray") 'start with Windows points to the new place'
    # The MSI opened again on a computer with the app: it places the installer, which opens on the installed app.
    Invoke-Msi '/i' $msi.after 'over-the-app'
    Assert-Found (@(Get-MsiProducts).Count -eq 1 -and @(Get-MsiProducts)[0] -ne $placedBy) 'the MSI again places its product'
    Assert-That ((Test-Path $app) -and (Test-Path $setupInstaller)) 'and the installer beside the app that stays'
    $again = Start-Process $setupInstaller -PassThru -WorkingDirectory $setupDir
    $window = Wait-SetupWindow
    Save-Picture $window '14-the-msi-again'
    Stop-Process -Id $again.Id -Force
    Wait-SetupClosed

    # ---- The other edition refuses --------------------------------------------------------------------------------------

    Test-Refused $built86 'x86' $installDir86

    # ---- The update the app downloaded ----------------------------------------------------------------------------------

    $published = Publish-Release '1.0.1'
    # A sound archive that is not the published one, so that only the check against the catalogue can refuse it.
    $changed = Join-Path $work 'changed.zip'
    $content = Join-Path $work 'changed-content'
    Copy-Item (Join-Path $work 'release-win-x64-1.0.1') $content -Recurse -Force
    Set-Content -Path (Join-Path $content 'version.txt') -Value '6.6.6'
    Compress-Archive -Path "$content\*" -DestinationPath $changed -Force
    $code = Invoke-Setup $installer '--apply-staged', '--silent', '--staged-zip', "`"$changed`"", '--version', '1.0.1'
    Assert-That ($code -ne 0) 'a changed staged archive is refused'
    Assert-That ((Get-InstalledVersion) -eq '1.0.0') 'the refused archive changed nothing'
    Assert-Found ((Test-Path $setupInstaller) -and @(Get-MsiProducts).Count -eq 1) 'and the failed run kept the setup folder and the MSI' -ExitCode $code

    $staged = Join-Path $work 'staged.zip'
    Copy-Item $published $staged -Force
    $code = Invoke-Setup $installer '--apply-staged', '--silent', '--staged-zip', "`"$staged`"", '--version', '1.0.1'
    Assert-That ($code -eq 0) "the staged update ends with 0, not $code"
    Assert-That ((Get-InstalledVersion) -eq '1.0.1') 'the staged update is applied'
    Test-OneFolder $installDir $entry 'the next successful run'

    $null = Publish-Release '1.0.2'
    Invoke-AppUpdate $installDir (Join-Path $channel 'Nx-1.0.2.zip') '1.0.2'
    Test-OneFolder $installDir $entry 'an update from the installed copy'

    # A computer as earlier installers left it: the setup folder with its MSI, and a work folder.
    Invoke-Msi '/i' $msi.after 'as-left-earlier'
    Add-LeftoverWork $env:ProgramFiles
    Assert-Found (@(Get-BrandFolders).Count -eq 3) 'the app, the setup folder and a work folder'
    $null = Publish-Release '1.0.3'
    Invoke-AppUpdate $installDir (Join-Path $channel 'Nx-1.0.3.zip') '1.0.3'
    Test-OneFolder $installDir $entry 'the next update of such a computer'

    # The installer opens the app through the shell, from a launcher that stands in the Windows directory; before, it
    # stood in the app's folder. First what each of the two gives the program it opens, here cmd.exe, which stays.
    function Get-CurrentDirectoryOf {
        param([string]$Name, [string]$Path)
        Wait-Until { @(Get-Process $Name -ErrorAction SilentlyContinue | Where-Object Path -EQ $Path).Count -gt 0 } "$Path to run" 30
        $opened = @(Get-Process $Name | Where-Object Path -EQ $Path)
        $current = @($opened | ForEach-Object { [Setup.Holders]::CurrentDirectory($_.Handle).TrimEnd('\') })
        $opened | Stop-Process -Force
        $opened | Wait-Process
        return ($current | Sort-Object -Unique) -join ', '
    }
    $probe = Join-Path $work 'probe'
    $null = New-Item -ItemType Directory -Path $probe -Force
    $probeApp = Join-Path $probe 'probe-app.exe'
    Copy-Item "$env:SystemRoot\System32\cmd.exe" $probeApp -Force
    $given = foreach ($from in $probe, $env:SystemRoot) {
        Start-Process explorer.exe -ArgumentList "`"$probeApp`"" -WorkingDirectory $from
        $current = Get-CurrentDirectoryOf 'probe-app' $probeApp
        Write-Host "opened by a launcher in ${from}, a program has $current as its current directory"
        $current
    }
    Assert-That ($given[0] -eq $given[1]) "where the launcher stands does not change what the program gets ($($given -join ' and '))"

    # Then the installed app, opened by the installer after an update.
    $null = Publish-Release '1.0.4' -App 'cmd.exe'
    Invoke-AppUpdate $installDir (Join-Path $channel 'Nx-1.0.4.zip') '1.0.4'
    $current = Get-CurrentDirectoryOf 'Nx' $app
    Assert-That ($current -eq $given[0]) "the app the update opens has the same current directory as before: $current"

    # ---- Windows Installer busy with another program --------------------------------------------------------------------

    # The update comes to the removal of the MSI while another installation holds Windows Installer for some seconds.
    Invoke-Msi '/i' $msi.after 'before-a-busy-installer'
    $published = Publish-Release '1.0.5'
    $staged = Join-Path $work 'staged-busy.zip'
    Copy-Item $published $staged -Force
    $placedBy = @(Get-MsiProducts)[0]
    $transaction = [Setup.Msi]::Begin()
    try {
        $refused = Start-Process msiexec.exe -ArgumentList '/x', $placedBy, '/qn', '/norestart' -Wait -PassThru
        Assert-Found ($refused.ExitCode -eq 1618) 'Windows Installer is busy and answers 1618' -ExitCode $refused.ExitCode
        $update = Start-Process $installer -PassThru `
            -ArgumentList '--apply-staged', '--silent', '--staged-zip', "`"$staged`"", '--version', '1.0.5'
        # The entry names the new version just before the MSI is removed.
        Wait-Until { $update.HasExited -or (Get-ItemPropertyValue "HKLM:\$entry" DisplayVersion) -eq '1.0.5' } 'the update to reach the MSI' 180
        Start-Sleep -Seconds 10
        $waited = -not $update.HasExited
    } finally {
        [Setup.Msi]::End($transaction)
    }
    Assert-That ($update.WaitForExit(180000)) 'the update beside a busy Windows Installer ends'
    Assert-Found ($update.ExitCode -eq 0 -and (Get-InstalledVersion) -eq '1.0.5') 'and applies 1.0.5' -ExitCode $update.ExitCode
    Test-OneFolder $installDir $entry 'an update while Windows Installer was busy'
    Assert-That $waited 'the installer waited for Windows Installer'

    # ---- Silent uninstall -----------------------------------------------------------------------------------------------

    $code = Invoke-Setup $installer '--uninstall', '--silent'
    Assert-That ($code -eq 0) "the silent uninstall ends with 0, not $code"
    Assert-Gone 'the install folder is gone' -Paths $installDir
    Assert-Gone 'the folder of the MSI installer is gone' -Paths $setupDir
    Assert-Gone 'the entry of Installed apps is gone' -Keys "HKLM:\$entry"
    Assert-Gone 'the shortcuts are gone' -Paths $startMenuLink, $desktopLink
    Assert-Found (@(Get-MsiProducts).Count -eq 0) 'the MSI product is gone' -ExitCode $code
    Assert-Gone 'nothing of the brand is left in Program Files' -Paths @(Get-BrandFolders)
    Assert-That (Test-Path (Join-Path $dataDir 'keep.txt')) 'the data stays'
    Assert-That ($null -eq (Get-Item $runKey).GetValue('PPNSystems.Nx')) 'start with Windows is removed'

    # ---- The x86 edition ------------------------------------------------------------------------------------------------

    $null = Publish-Release '1.0.0'
    $download86 = Join-Path $work 'download-x86'
    $null = New-Item -ItemType Directory -Path $download86 -Force
    Copy-Item $built86 $download86 -Force
    $code = Invoke-Setup (Join-Path $download86 'Nx-Install.exe') '--install', '--silent'
    Assert-That ($code -eq 0) "the x86 silent install ends with 0, not $code"
    $app86 = Join-Path $installDir86 'Nx.exe'
    $installer86 = Join-Path $installDir86 'Nx-Install.exe'
    Assert-That ((Test-Path $app86) -and (Test-Path $installer86)) 'the x86 app and its installer are in Program Files (x86)'
    Assert-That ((Get-Machine $app86) -eq 0x14c -and (Get-Machine $installer86) -eq 0x14c) 'they are 32-bit files'
    Assert-That (-not (Test-Path $installDir)) 'nothing of it is in Program Files'
    Assert-That ((Test-Path "HKLM:\$entry86") -and -not (Test-Path "HKLM:\$entry")) 'its entry is in the 32-bit registry view alone'
    Test-AdministratorsOnly $installer86

    Test-Refused $built 'x64' $installDir

    $null = Publish-Release '1.0.1'
    $staged86 = Join-Path $work 'staged-x86.zip'
    Copy-Item (Join-Path $channel 'Nx-1.0.1-x86.zip') $staged86 -Force
    $code = Invoke-Setup $installer86 '--apply-staged', '--silent', '--staged-zip', "`"$staged86`"", '--version', '1.0.1'
    Assert-That ($code -eq 0) "the x86 staged update ends with 0, not $code"
    Assert-That ((Get-Content (Join-Path $installDir86 'version.txt')) -eq '1.0.1') 'the x86 staged update is applied'
    Assert-That ((Get-Machine $app86) -eq 0x14c) 'the updated app is still a 32-bit file'
    Test-AdministratorsOnly $installer86

    # An update started by an app that runs from the unzipped zip elevates the installed installer.
    $null = Publish-Release '1.0.2'
    $paths = Invoke-UnzippedUpdate '1.0.2' '10-x86-unzipped-update' 60
    Assert-That (@($paths | Where-Object { $_ -eq $installer86 }).Count -eq 1) 'the installed installer is the one elevated'
    Assert-That ((Get-Content (Join-Path $installDir86 'version.txt')) -eq '1.0.2') 'and the update is applied'

    $code = Invoke-Setup $installer86 '--uninstall', '--silent'
    Assert-That ($code -eq 0) "the x86 silent uninstall ends with 0, not $code"
    Assert-Gone 'the x86 edition is gone' -Paths $installDir86 -Keys "HKLM:\$entry86"

    # The same check's proof with the installer itself: a file of the app held open through an uninstall is listed for
    # the restart, so it passes, with a warning that names who holds it.
    $code = Invoke-Setup (Join-Path $download86 'Nx-Install.exe') '--install', '--silent'
    Assert-That ($code -eq 0) "the x86 edition is installed again, ended with $code"
    $held = [System.IO.File]::Open((Join-Path $installDir86 'padding.bin'), 'Open', 'Read', 'Read')
    try {
        $code = Invoke-Setup $installer86 '--uninstall', '--silent'
        Assert-That ($code -eq 0) "the uninstall with a file held open ends with 0, not $code"
        $said = Assert-Gone 'the x86 edition with a file held open' -Paths $installDir86 -Keys "HKLM:\$entry86" `
            -Restart { $held.Close() } 6>&1 | Out-String
    } finally {
        $held.Close()
    }
    Write-Host ($said -replace '(?m)^', '  proof: ')
    Assert-That ($said -match '::warning::.*all of it listed for deletion at the restart') 'a held file is listed for the restart and passes with a warning'
    Assert-That ($said -match "process $PID ") 'and the check names the process that holds it'

    # With nothing installed it elevates nothing and says why (the picture).
    $null = Invoke-UnzippedUpdate '1.0.2' '11-x86-unzipped-nothing-installed' 15
    Assert-Gone 'and nothing is installed' -Paths $installDir86 -Keys "HKLM:\$entry86"

    # ---- The x86 window, once -------------------------------------------------------------------------------------------

    $setup86 = Start-Process (Join-Path $download86 'Nx-Install.exe') -PassThru
    $window = Wait-SetupWindow
    Assert-That (Test-Wow64 $setup86) 'the x86 setup window is a 32-bit process'
    Set-ItemProperty -Path $themeKey -Name AppsUseLightTheme -Value 1 -Type DWord
    Save-Picture $window '09-x86-window'
    Stop-Process -Id $setup86.Id -Force
    Wait-SetupClosed
    Remove-ItemProperty -Path 'HKCU:\Software\PPNSystems\nx\Setup' -Name Language -ErrorAction SilentlyContinue

    # ---- A channel without the x86 edition ------------------------------------------------------------------------------

    $null = Publish-Release '1.0.0' -X64Only
    $errors = Join-Path $logs 'x86-without-package.txt'
    $process = Start-Process (Join-Path $download86 'Nx-Install.exe') -ArgumentList '--install', '--silent' -PassThru -RedirectStandardError $errors
    Assert-That ($process.WaitForExit(180000)) 'the run without an x86 package ends'
    Assert-That ($process.ExitCode -ne 0) 'without win-x86 in the channel the x86 installer fails'
    Assert-That ((Get-Content $errors -Raw) -match 'No release for Windows') 'and says that there is no package'
    Assert-Gone 'and installs nothing' -Paths $installDir86, $installDir -Keys "HKLM:\$entry86"

    # ---- The 32-bit side of the MSI -------------------------------------------------------------------------------------

    $null = Publish-Release '1.0.0'
    Assert-Found (@(Get-MsiProducts).Count -eq 0) 'no MSI is left'
    Assert-Gone 'no setup folder is left' -Paths $setupDir
    Invoke-Msi '/i' $msi32 'as-32-bit'
    Assert-That ((Get-FileHash $setupInstaller).Hash -eq (Get-FileHash $built86).Hash) 'without VersionNT64 the MSI places the x86 installer'
    Test-AdministratorsOnly $setupInstaller
    $code = Invoke-Setup $setupInstaller '--install', '--silent', '--version', '9.9.9'
    Assert-Found ($code -ne 0 -and (Test-Path $setupInstaller) -and @(Get-MsiProducts).Count -eq 1) 'a failed x86 install keeps the setup folder and the MSI' -ExitCode $code
    # The window goes on after its file has left the setup folder: it shows the finish step and closes.
    $setup86 = Start-Process $setupInstaller -PassThru -WorkingDirectory $setupDir
    $window = Wait-SetupWindow
    Assert-That (Test-Wow64 $setup86) 'it starts, a 32-bit process'
    Save-Picture $window '12-x86-window-from-the-msi'
    Send-Key $window Enter
    Send-Key $window Enter
    Wait-Until { Test-Path "HKLM:\$entry86" } 'the x86 installation through the window' 180
    Wait-Until { -not (Test-Path $setupDir) } 'the setup folder to go'
    Start-Sleep -Seconds 3
    Save-Picture $window '15-x86-finished-from-the-msi'
    Send-Key $window Enter
    Wait-SetupClosed
    Assert-That ($setup86.WaitForExit(30000) -and $setup86.ExitCode -eq 0) 'the x86 window ends with 0'
    Remove-ItemProperty -Path 'HKCU:\Software\PPNSystems\nx\Setup' -Name Language -ErrorAction SilentlyContinue
    Assert-That ((Get-Machine $app86) -eq 0x14c) 'and installed the 32-bit edition'
    Test-OneFolder $installDir86 $entry86 'the MSI, then its x86 installer'

    Invoke-Msi '/i' $msi32 'as-32-bit-again'
    Add-LeftoverWork ${env:ProgramFiles(x86)}
    $null = Publish-Release '1.0.1'
    Invoke-AppUpdate $installDir86 (Join-Path $channel 'Nx-1.0.1-x86.zip') '1.0.1'
    Test-OneFolder $installDir86 $entry86 'an x86 update from the installed copy, over an earlier setup and work folder'
    $null = Publish-Release '1.0.0'

    # ---- Changing editions ------------------------------------------------------------------------------------------------

    $code = Invoke-Setup $installer86 '--uninstall', '--silent'
    Assert-Found ($code -eq 0 -and @(Get-MsiProducts).Count -eq 0) 'uninstalling the edition ends with 0 and leaves no MSI' -ExitCode $code
    Assert-Gone 'uninstalling the edition leaves nothing of the brand in Program Files' -Paths @(Get-BrandFolders)
    $code = Invoke-Setup (Join-Path $download86 'Nx-Install.exe') '--install', '--silent'
    Assert-That ($code -eq 0) "the 32-bit edition is installed, ended with $code"
    Invoke-Msi '/i' $msi.first 'beside-32-bit'
    Assert-That ((Get-Machine $setupInstaller) -eq 0x8664) 'the MSI places the x64 installer'
    Test-Refused $setupInstaller 'x64-from-the-msi' $installDir
    Assert-That (@(Get-Process Nx-Install -ErrorAction SilentlyContinue).Count -eq 0) 'the refusing installer has ended'
    $code = Invoke-Setup $installer86 '--uninstall', '--silent'
    Assert-That ($code -eq 0) "the uninstall of the 32-bit edition ends with 0, not $code"
    Assert-Gone 'the 32-bit edition is uninstalled' -Paths $installDir86, $setupDir -Keys "HKLM:\$entry86"
    Invoke-Msi '/i' $msi.first 'after-32-bit'
    $code = Invoke-Setup $setupInstaller '--install', '--silent'
    Assert-That ($code -eq 0 -and (Get-Machine $app) -eq 0x8664) 'the same MSI again, and its installer gives the x64 edition'
    Test-OneFolder $installDir $entry 'the x64 edition'
    Assert-That (-not (Test-Path "HKLM:\$entry86")) 'one entry'
    Assert-That (@(Get-PendingRenames | Where-Object { $_ -like '*Nx Setup*' }).Count -eq 0) 'nothing of the setup folder is to be deleted at the next restart'
    $code = Invoke-Setup $installer '--uninstall', '--silent'
    Assert-Found ($code -eq 0 -and @(Get-MsiProducts).Count -eq 0) 'and is uninstalled' -ExitCode $code

    # ---- A Windows that is too old --------------------------------------------------------------------------------------

    # The MSI is a 32-bit package, so this view is the one it reads.
    $versionKey = 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion'
    $realBuild = Get-ItemPropertyValue $versionKey 'CurrentBuildNumber'
    $tooOld = "Máy này dùng Windows quá cũ nên không cài được Nx. Cần Windows 10 phiên bản 1607 trở lên. Hãy cập nhật Windows hoặc dùng máy khác.`n" +
        "This computer's Windows is too old for Nx. Windows 10 version 1607 or later is needed. Update Windows or use another computer."
    try {
        foreach ($build in '9600', '10586') {
            Set-ItemProperty -Path $versionKey -Name CurrentBuildNumber -Value $build
            $log = Join-Path $logs "msi-build-$build.log"
            $process = Start-Process msiexec.exe -ArgumentList '/i', "`"$($msi.first)`"", '/qn', '/norestart', '/l*v', "`"$log`"" -Wait -PassThru
            Get-Content $log | Select-String 'CURRENTBUILDNUMBER =|VersionNT =|VersionNT64 =|WindowsBuild =' | ForEach-Object { Write-Host "  $($_.Line.Trim())" }
            Assert-That ($process.ExitCode -ne 0) "build ${build}: the quiet install fails with $($process.ExitCode)"
            Assert-Found (-not (Test-Path $setupDir) -and @(Get-MsiProducts).Count -eq 0) "build ${build}: no file and no product appears" -ExitCode $process.ExitCode

            $full = Start-Process msiexec.exe -ArgumentList '/i', "`"$($msi.first)`"" -PassThru
            Wait-Until { [Setup.Screen]::Find('1607') } "the message of build $build"
            Start-Sleep -Seconds 1
            $said = [Setup.Screen]::Text.Replace("`r", '')
            Save-Picture ([Setup.Screen]::Window) "13-msi-too-old-$build"
            Stop-Process -Id $full.Id -Force
            Wait-Until { -not [Setup.Screen]::Find('1607') } 'the message to close'
            Assert-That ($said -ceq $tooOld) "build ${build}: the window holds exactly the decided text, both languages: $said"
        }

        Set-ItemProperty -Path $versionKey -Name CurrentBuildNumber -Value '14393'
        Invoke-Msi '/i' $msi.first 'build-14393'
        Assert-Found ((Test-Path $setupInstaller) -and @(Get-MsiProducts).Count -eq 1) 'build 14393: the install succeeds'

        Set-ItemProperty -Path $versionKey -Name CurrentBuildNumber -Value '9600'
        Invoke-Msi '/fa' $msi.first 'repair-9600'
        Invoke-Msi '/x' @(Get-MsiProducts)[0] 'uninstall-9600'
        Assert-Found (@(Get-MsiProducts).Count -eq 0) 'what is installed is repaired and removed on such a Windows'
        Assert-Gone 'and its setup folder is gone' -Paths $setupDir
    } finally {
        Set-ItemProperty -Path $versionKey -Name CurrentBuildNumber -Value $realBuild
    }

    # ---- The window, by keyboard ----------------------------------------------------------------------------------------

    # Only the GitHub releases list names more than one version, so this part runs the installer as it is released, with
    # github.com and api.github.com of this computer pointing to a server here until the script ends.
    $built = @(Publish-Installer 'installer-public' 'win-x64' 'https://github.com/ppn-systems/nx/releases/latest/download')[-1]

    $githubRoot = Join-Path $work 'github'
    $downloads = Join-Path $githubRoot 'ppn-systems\nx\releases\latest\download'
    $api = Join-Path $githubRoot 'repos\ppn-systems\nx'
    $null = New-Item -ItemType Directory -Path $downloads, $api -Force
    $releases = foreach ($version in '1.0.0', '1.1.0') {
        $zip = Publish-Release $version
        $name = "Nx-$version-windows-x64.zip"
        Copy-Item $zip (Join-Path $downloads $name) -Force
        @{
            tag_name   = "v$version"
            draft      = $false
            prerelease = $false
            html_url   = "https://github.com/ppn-systems/nx/releases/tag/v$version"
            assets     = @(@{
                    name                 = $name
                    browser_download_url = "https://github.com/ppn-systems/nx/releases/latest/download/$name"
                    size                 = (Get-Item $zip).Length
                    digest               = 'sha256:' + (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
                })
        }
    }
    ConvertTo-Json -InputObject @($releases) -Depth 5 | Set-Content -Path (Join-Path $api 'releases') -Encoding utf8
    # The manifest names the newest, as the last release published.
    (Get-Content (Join-Path $channel 'nx-latest.json') -Raw).Replace(
        'https://localhost:8443/channel/Nx-1.1.0.zip',
        'https://github.com/ppn-systems/nx/releases/latest/download/Nx-1.1.0-windows-x64.zip') |
        Set-Content -Path (Join-Path $downloads 'nx-latest.json') -Encoding utf8

    $github = Start-Server $githubRoot 443 'github.log'
    $hostsBefore = Get-Content $hosts -Raw
    Add-Content -Path $hosts -Value "`r`n127.0.0.1 github.com`r`n127.0.0.1 api.github.com"
    ipconfig /flushdns | Out-Null
    Wait-Until { (Test-NetConnection github.com -Port 443 -InformationLevel Quiet -WarningAction SilentlyContinue) } 'the releases of this computer' 30
    Assert-That (-not $github.HasExited) 'port 443 is this server'

    $download = Join-Path $work 'download'
    $null = New-Item -ItemType Directory -Path $download -Force
    Copy-Item $built $download -Force
    $setup = Start-Process (Join-Path $download 'Nx-Install.exe') -PassThru
    $window = Wait-SetupWindow

    # Vietnamese is chosen first, whatever the language of this Windows, so that every run takes the same pictures.
    Send-Key $window Tab
    Send-Key $window Space
    Save-Step $window '01-language'
    Send-Key $window Enter
    Save-Step $window '02-options'

    # Back is seventh from Install; then English.
    Send-Key $window Tab 7
    Send-Key $window Enter
    Send-Key $window Tab 2
    Send-Key $window Space
    Send-Key $window Enter
    Save-Step $window '03-options-english'
    Send-Key $window Tab 7
    Send-Key $window Enter
    Send-Key $window Tab
    Send-Key $window Space
    Send-Key $window Enter

    # From Install: Cancel, then the version list. The older of the two versions is chosen.
    Set-ItemProperty -Path $themeKey -Name AppsUseLightTheme -Value 1 -Type DWord
    $null = [Setup.Native]::SendMessageW($window, 0x001A, 0, 0)
    Send-Key $window Tab 2
    Send-Key $window Space
    Start-Sleep -Seconds 1
    Assert-That ([Setup.Native]::FindWindowW('#32768', [NullString]::Value) -ne [IntPtr]::Zero) 'the version list opens'
    Save-ScreenPicture $window '02b-version-list'
    Send-Key $window Down 2
    Send-Key $window Enter
    Save-Step $window '02c-older-version'
    Send-Key $window Tab 6

    Set-Content -Path $slow -Value ''
    Send-Key $window Enter
    Start-Sleep -Seconds 2
    Save-Step $window '04-installing'
    Send-Key $window Escape
    Save-Step $window '05-cancel-question'
    Send-Key $window Escape
    Remove-Item $slow -Force
    Wait-Until { Test-Path "HKLM:\$entry" } 'the installation through the window' 180
    Start-Sleep -Seconds 3
    Save-Step $window '06-finish'
    Send-Key $window Enter
    Wait-SetupClosed
    Assert-That ((Get-InstalledVersion) -eq '1.0.0') 'the window installed the older version that was chosen'
    Assert-That ((Get-ItemProperty "HKLM:\$entry").DisplayVersion -eq '1.0.0') 'Installed apps names the chosen version'
    Assert-That ((Get-ItemPropertyValue 'HKCU:\Software\PPNSystems\nx\Setup' 'Language') -eq 'vi') 'the language of the setup is kept'

    $uninstall = Start-Process $installer -ArgumentList '--uninstall' -PassThru
    $window = Wait-SetupWindow
    Save-Step $window '07-uninstall'
    # Cancel has the focus; the next one uninstalls.
    Send-Key $window Tab
    Send-Key $window Enter
    # The entry goes last, after the folders.
    Wait-Until { -not (Test-Path "HKLM:\$entry") } 'the uninstallation through the window' 180
    Start-Sleep -Seconds 3
    Save-Step $window '08-removed'
    Send-Key $window Enter
    Wait-SetupClosed
    Assert-Gone 'the window removed the app and its entry' -Paths $installDir -Keys "HKLM:\$entry"
    Assert-That (Test-Path (Join-Path $dataDir 'keep.txt')) 'the window kept the data'

    # ---- The released installer of v0.1.1 keeps updating ----------------------------------------------------------------

    $assets = @{}
    foreach ($asset in @(
            @('win-x64', 'STO-9.0.0-windows-x64.zip'),
            @('win-x86', 'STO-9.0.0-windows-x86.zip'),
            @('android-apk', 'STO-9.0.0-android.apk'))) {
        $path = Join-Path $downloads $asset[1]
        if ($asset[1].EndsWith('.zip')) {
            $content = Join-Path $work "sto-$($asset[0])"
            $null = New-Item -ItemType Directory -Path $content -Force
            Copy-Item "$env:SystemRoot\System32\hostname.exe" (Join-Path $content 'STO.exe') -Force
            Copy-Item $released (Join-Path $content 'STO-Install.exe') -Force
            Set-Content -Path (Join-Path $content 'version.txt') -Value $asset[0]
            Compress-Archive -Path "$content\*" -DestinationPath $path -Force
        } else {
            Set-Content -Path $path -Value $asset[0]
        }
        $assets[$asset[0]] = @{
            url       = "https://github.com/ppn-systems/nx/releases/latest/download/$($asset[1])"
            sha256    = (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant()
            sizeBytes = (Get-Item $path).Length
            fileName  = $asset[1]
        }
    }
    @{ schemaVersion = 1; brand = 'sto'; version = '9.0.0'; artifacts = $assets } |
        ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $downloads 'sto-latest.json') -Encoding utf8

    $stoDir = Join-Path $env:ProgramFiles 'STO'
    $code = Invoke-Setup $released '--install', '--silent'
    Assert-That ($code -eq 0) "the installer of v0.1.1 ends with 0, not $code"
    Assert-That ((Get-Content (Join-Path $stoDir 'version.txt')) -eq 'win-x64') 'it installs the x64 zip of the manifest with the new keys'
    $code = Invoke-Setup (Join-Path $stoDir 'STO-Install.exe') '--uninstall', '--silent'
    Assert-That ($code -eq 0) "and removes it again, ended with $code"
    Assert-Gone 'the app of v0.1.1 is gone' -Paths $stoDir

    # ---- From the released MSI of v0.1.1 --------------------------------------------------------------------------------

    $stoCode = '{F5F95A42-1A03-014D-B0A9-7EA47875D1A7}'
    $stoSetup64 = Join-Path $env:ProgramFiles 'STO Setup'
    $stoSetup = Join-Path ${env:ProgramFiles(x86)} 'STO Setup'
    $stoData = Join-Path $env:LOCALAPPDATA 'STO\Chat'
    Assert-Found (@(Get-MsiProducts $stoCode).Count -eq 0) 'no MSI of sto is installed to begin with' -Name 'STO' -Code $stoCode

    Invoke-Msi '/i' $releasedMsi 'released'
    $releasedProduct = @(Get-MsiProducts $stoCode)[0]
    Assert-That ((Get-ItemPropertyValue 'HKLM:\Software\PPNSystems\sto\Setup' 'ProductCode') -eq $releasedProduct) 'the released MSI writes its product code in the 64-bit view'
    $code = Invoke-Setup (Join-Path $stoSetup64 'STO-Install.exe') '--install', '--silent'
    Assert-That ($code -eq 0) "the released setup installs the app, ended with $code"
    $null = New-Item -ItemType Directory -Path $stoData -Force
    Set-Content -Path (Join-Path $stoData 'keep.txt') -Value 'data of the member'
    function Get-Tree { param([string]$Folder) (Get-ChildItem $Folder -Recurse -File | Sort-Object FullName | ForEach-Object { "$($_.FullName)=$((Get-FileHash $_.FullName).Hash)" }) -join ';' }
    $before = Get-Tree $stoDir

    Invoke-Msi '/i' $stoMsi 'sto-new'
    $products = @(Get-MsiProducts $stoCode)
    Assert-Found ($products.Count -eq 1 -and $products[0] -ne $releasedProduct) 'one product of sto, the new one' -Name 'STO' -Code $stoCode
    Assert-That (-not (Test-Path $stoSetup64)) 'the old setup folder is gone'
    Assert-That (Test-Path (Join-Path $stoSetup 'STO-Install.exe')) 'the new setup folder is there'
    Assert-That ($null -eq (Get-ItemProperty 'HKLM:\Software\PPNSystems\sto\Setup' -Name ProductCode -ErrorAction SilentlyContinue)) 'the old 64-bit registry value is gone'
    Assert-That ((Get-Tree $stoDir) -eq $before) 'the installed app is untouched'
    Assert-That ((Get-Content (Join-Path $stoData 'keep.txt')) -eq 'data of the member') 'the data of the member is untouched'

    # A newer release of sto, whose installer is the new one.
    function Publish-Sto {
        param([string]$Version, [string]$Installer = $stoBuilt)
        $content = Join-Path $work "sto-release-$Version"
        $null = New-Item -ItemType Directory -Path $content -Force
        Copy-Item "$env:SystemRoot\System32\hostname.exe" (Join-Path $content 'STO.exe') -Force
        Copy-Item $Installer (Join-Path $content 'STO-Install.exe') -Force
        Set-Content -Path (Join-Path $content 'version.txt') -Value $Version
        $zip = Join-Path $downloads "STO-$Version-windows-x64.zip"
        Compress-Archive -Path "$content\*" -DestinationPath $zip -Force
        @{ schemaVersion = 1; brand = 'sto'; version = $Version; artifacts = @{ 'win-x64' = @{
                    url       = "https://github.com/ppn-systems/nx/releases/latest/download/STO-$Version-windows-x64.zip"
                    sha256    = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
                    sizeBytes = (Get-Item $zip).Length
                } } } | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $downloads 'sto-latest.json') -Encoding utf8
        $staged = Join-Path $work "sto-staged-$Version.zip"
        Copy-Item $zip $staged -Force
        return $staged
    }

    # The new installer of the setup folder keeps the package that placed it: its code is in the 32-bit view alone.
    $staged = Publish-Sto '9.0.1'
    $code = Invoke-Setup (Join-Path $stoSetup 'STO-Install.exe') '--apply-staged', '--silent', '--staged-zip', "`"$staged`"", '--version', '9.0.1'
    Assert-That ($code -eq 0 -and (Get-Content (Join-Path $stoDir 'version.txt')) -eq '9.0.1') 'an update through the new setup folder works'
    Assert-Found (@(Get-MsiProducts $stoCode).Count -eq 0 -and @(Get-BrandFolders 'STO').Count -eq 1) 'and leaves the app alone in Program Files' -Name 'STO' -Code $stoCode -ExitCode $code

    # The app takes the installer beside it, here the new one the update brought.
    $staged = Publish-Sto '9.0.2'
    $code = Invoke-Setup (Join-Path $stoDir 'STO-Install.exe') '--apply-staged', '--silent', '--staged-zip', "`"$staged`"", '--version', '9.0.2'
    Assert-That ($code -eq 0 -and (Get-Content (Join-Path $stoDir 'version.txt')) -eq '9.0.2') 'an update through the installed installer works'
    Assert-Found (@(Get-MsiProducts $stoCode).Count -eq 0 -and @(Get-BrandFolders 'STO').Count -eq 1) 'and there is still only the app' -Name 'STO' -Code $stoCode -ExitCode $code

    $code = Invoke-Setup (Join-Path $stoDir 'STO-Install.exe') '--uninstall', '--silent'
    Assert-Found ($code -eq 0 -and @(Get-MsiProducts $stoCode).Count -eq 0) 'uninstall ends with 0 and removes the product' -Name 'STO' -Code $stoCode -ExitCode $code
    Assert-Gone 'uninstall removes app and folder' -Paths $stoDir, $stoSetup

    # An installer of v0.1.1 beside an app reads the 64-bit view only: it takes the new package for an earlier one and
    # removes it. Logged, not asserted as wanted: the released program cannot be changed, and app and update are whole.
    Invoke-Msi '/i' $releasedMsi 'released-again'
    $null = Publish-Sto '9.0.0' $released
    $code = Invoke-Setup (Join-Path $stoSetup64 'STO-Install.exe') '--install', '--silent'
    Assert-That ($code -eq 0) "the released setup installs the app again, ended with $code"
    Assert-That ((Get-FileHash (Join-Path $stoDir 'STO-Install.exe')).Hash -eq (Get-FileHash $released).Hash) 'the installer of v0.1.1 lies beside the app'
    Invoke-Msi '/i' $stoMsi 'sto-new-again'
    $staged = Publish-Sto '9.0.3'
    $code = Invoke-Setup (Join-Path $stoDir 'STO-Install.exe') '--apply-staged', '--silent', '--staged-zip', "`"$staged`"", '--version', '9.0.3'
    Assert-That ($code -eq 0 -and (Get-Content (Join-Path $stoDir 'version.txt')) -eq '9.0.3') 'an update through the installer of v0.1.1 works'
    Write-Host "NOTE: MSI products of sto after an update by the installer of v0.1.1: $(@(Get-MsiProducts $stoCode).Count)"
    $code = Invoke-Setup (Join-Path $stoDir 'STO-Install.exe') '--uninstall', '--silent'
    Assert-Found ($code -eq 0 -and @(Get-MsiProducts $stoCode).Count -eq 0) 'and uninstalls' -Name 'STO' -Code $stoCode -ExitCode $code
    Assert-Gone 'and its folder is gone' -Paths $stoDir

    Write-Host 'The Windows installer passed.'
} finally {
    Get-Process -Name 'Nx-Install' -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($work) } | Stop-Process -Force
    foreach ($process in $server, $github) {
        if ($process -and -not $process.HasExited) { Stop-Process -Id $process.Id -Force }
    }
    if ($null -ne $hostsBefore) {
        Set-Content -Path $hosts -Value $hostsBefore -NoNewline
        ipconfig /flushdns | Out-Null
    }
    Remove-Item "Cert:\LocalMachine\Root\$($trusted.Thumbprint)" -Force -ErrorAction SilentlyContinue
}
