# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# The Windows installer on a real Windows, for the nx brand. It builds the installer with a release address on this
# computer, serves a stand-in release there, and installs, updates and uninstalls: the MSI, silent runs, and the window
# walked by keyboard, with a picture of every step in light and dark. Then the x86 edition beside it: silently installed,
# updated and removed, never both at once, its window once; and the installer released with v0.1.1 against a channel
# that offers both.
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
$setupDir = Join-Path $env:ProgramFiles 'Nx Setup'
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

function Invoke-Msi {
    param([string]$Action, [string]$Target, [string]$Name)
    $arguments = @($Action, "`"$Target`"", '/qn', '/norestart', '/l*v', "`"$logs\msi-$Name.log`"")
    $process = Start-Process msiexec.exe -ArgumentList $arguments -Wait -PassThru
    Assert-That ($process.ExitCode -eq 0) "msiexec $Name ended with 0, not $($process.ExitCode)"
}

Add-Type -Namespace Setup -Name Msi -MemberDefinition @'
[DllImport("msi.dll", CharSet = CharSet.Unicode)]
public static extern uint MsiEnumRelatedProductsW(string upgradeCode, uint reserved, uint index, System.Text.StringBuilder product);
'@

# The installed products of the brand. Callers wrap it in @(), so that none and one stay a list.
function Get-MsiProducts {
    $product = [System.Text.StringBuilder]::new(39)
    for ($index = 0; [Setup.Msi]::MsiEnumRelatedProductsW($upgradeCode, 0, $index, $product) -eq 0; $index++) {
        $product.ToString()
    }
}

# ---- Build ------------------------------------------------------------------------------------------------------------

$publish = Join-Path $work 'installer'
dotnet publish (Join-Path $repoRoot 'installer\Nx.Install\Nx.Install.csproj') -c Release -r win-x64 -o $publish `
    -p:Version=1.0.0 -p:BrandReleaseBaseUrl=https://localhost:8443/channel
Assert-That ($LASTEXITCODE -eq 0) 'the installer publishes with Native AOT'
$built = Join-Path $publish 'Nx-Install.exe'

$msi = @{}
foreach ($build in @(@('first', '1.0.0'), @('again', '1.0.0'), @('higher', '1.0.1'))) {
    $msi[$build[0]] = Join-Path $work "Nx-$($build[0]).msi"
    pwsh (Join-Path $repoRoot 'scripts\build-windows-msi.ps1') -Version $build[1] -InstallerExe $built -OutputMsi $msi[$build[0]]
    Assert-That ($LASTEXITCODE -eq 0) "the $($build[0]) MSI builds"
}

# The x86 edition: one file too, on CoreCLR.
function Publish-X86 {
    param([string]$Folder, [string]$BaseUrl)
    dotnet publish (Join-Path $repoRoot 'installer\Nx.Install\Nx.Install.csproj') -c Release -r win-x86 -o (Join-Path $work $Folder) `
        -p:Version=1.0.0 -p:BrandReleaseBaseUrl=$BaseUrl
    Assert-That ($LASTEXITCODE -eq 0) "the x86 installer publishes to $Folder"
    return Join-Path $work "$Folder\Nx-Install.exe"
}

$built86 = @(Publish-X86 'installer-x86' 'https://localhost:8443/channel')[-1]
Assert-That ((Get-Machine $built86) -eq 0x14c) 'the x86 installer is a 32-bit program'
Assert-That (@(Get-ChildItem (Split-Path $built86) -Filter *.dll).Count -eq 0) 'the x86 installer is one file'

# The released installer, fetched before github.com points here.
$released = Join-Path $work 'STO-0.1.1-Install.exe'
Invoke-WebRequest https://github.com/ppn-systems/nx/releases/download/v0.1.1/STO-0.1.1-Install.exe -OutFile $released
Assert-That ((Get-FileHash $released -Algorithm SHA256).Hash -eq '7c46e3c30de876d947682d1087f36471b0f8b8e0266c6e5109d9aa7997e5d20e') `
    'the installer of v0.1.1 is the released file'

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
    param([string]$Version, [switch]$X64Only)
    $editions = @(@{ Key = 'win-x64'; Name = "Nx-$Version.zip"; System = 'System32'; Installer = $built })
    if (-not $X64Only) { $editions += @{ Key = 'win-x86'; Name = "Nx-$Version-x86.zip"; System = 'SysWOW64'; Installer = $built86 } }
    $artifacts = @{}
    foreach ($edition in $editions) {
        $content = Join-Path $work "release-$($edition.Key)-$Version"
        $null = New-Item -ItemType Directory -Path $content -Force
        Copy-Item (Join-Path $env:SystemRoot "$($edition.System)\hostname.exe") (Join-Path $content 'Nx.exe') -Force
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
    $null = Publish-Release '1.0.0'
    Wait-Until { (Test-NetConnection localhost -Port 8443 -InformationLevel Quiet -WarningAction SilentlyContinue) } 'the release channel' 30
    Assert-That (@(Get-MsiProducts).Count -eq 0) 'no MSI of the brand is installed to begin with'

    # ---- The MSI places the installer and keeps it through every upgrade ------------------------------------------------

    $licence = Start-Process msiexec.exe -ArgumentList '/i', "`"$($msi.first)`"" -PassThru
    Wait-Until { [Setup.Native]::FindWindowW('MsiDialogCloseClass', 'Nx Setup') -ne [IntPtr]::Zero } 'the licence page'
    Start-Sleep -Seconds 3
    Save-Picture ([Setup.Native]::FindWindowW('MsiDialogCloseClass', 'Nx Setup')) '00-msi-licence'
    Stop-Process -Id $licence.Id -Force
    Start-Sleep -Seconds 5

    Invoke-Msi '/i' $msi.first 'first'
    Assert-That (Test-Path $setupInstaller) 'the MSI places the installer'
    Assert-That (-not (Test-Path $app)) 'a quiet MSI does not install the app'
    $product = @(Get-MsiProducts)
    Assert-That ($product.Count -eq 1) 'one product of the UpgradeCode'
    $arp = Get-ItemProperty "HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$($product[0])"
    Assert-That ($arp.SystemComponent -eq 1) 'the MSI has no entry in Installed apps'

    foreach ($upgrade in 'first', 'again', 'higher') {
        $before = @(Get-MsiProducts)[0]
        Invoke-Msi '/i' $msi[$upgrade] "$upgrade-over"
        Assert-That (Test-Path $setupInstaller) "the installer is there after installing the $upgrade MSI"
        Assert-That (@(Get-MsiProducts).Count -eq 1) "one product after installing the $upgrade MSI"
        $after = @(Get-MsiProducts)[0]
        # The same package again repairs; another build takes the earlier product's place.
        Assert-That (($after -eq $before) -eq ($upgrade -eq 'first')) "the product code after the $upgrade MSI"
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

    $code = Invoke-Setup $setupInstaller '--install', '--silent'
    Assert-That ($code -eq 0) "the silent install ends with 0, not $code"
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
    Assert-That (@(Get-MsiProducts).Count -eq 1) 'the MSI that placed the installer stays'
    Assert-That (-not (Test-Path (Join-Path $env:ProgramFiles 'Nx.work'))) 'no work folder is left'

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

    $staged = Join-Path $work 'staged.zip'
    Copy-Item $published $staged -Force
    $code = Invoke-Setup $installer '--apply-staged', '--silent', '--staged-zip', "`"$staged`"", '--version', '1.0.1'
    Assert-That ($code -eq 0) "the staged update ends with 0, not $code"
    Assert-That ((Get-InstalledVersion) -eq '1.0.1') 'the staged update is applied'

    # ---- Silent uninstall -----------------------------------------------------------------------------------------------

    $code = Invoke-Setup $installer '--uninstall', '--silent'
    Assert-That ($code -eq 0) "the silent uninstall ends with 0, not $code"
    Assert-That (-not (Test-Path $installDir)) 'the install folder is gone'
    Assert-That (-not (Test-Path $setupDir)) 'the folder of the MSI installer is gone'
    Assert-That (-not (Test-Path "HKLM:\$entry")) 'the entry of Installed apps is gone'
    Assert-That (-not (Test-Path $startMenuLink) -and -not (Test-Path $desktopLink)) 'the shortcuts are gone'
    Assert-That (@(Get-MsiProducts).Count -eq 0) 'the MSI product is gone'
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
    Assert-That (-not (Test-Path $installDir86) -and -not (Test-Path "HKLM:\$entry86")) 'the x86 edition is gone'

    # With nothing installed it elevates nothing and says why (the picture).
    $null = Invoke-UnzippedUpdate '1.0.2' '11-x86-unzipped-nothing-installed' 15
    Assert-That (-not (Test-Path $installDir86) -and -not (Test-Path "HKLM:\$entry86")) 'and nothing is installed'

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
    Assert-That (-not (Test-Path $installDir86) -and -not (Test-Path "HKLM:\$entry86") -and -not (Test-Path $installDir)) 'and installs nothing'

    # ---- The window, by keyboard ----------------------------------------------------------------------------------------

    # Only the GitHub releases list names more than one version, so this part runs the installer as it is released, with
    # github.com and api.github.com of this computer pointing to a server here until the script ends.
    $publicPublish = Join-Path $work 'installer-public'
    dotnet publish (Join-Path $repoRoot 'installer\Nx.Install\Nx.Install.csproj') -c Release -r win-x64 -o $publicPublish `
        -p:Version=1.0.0 -p:BrandReleaseBaseUrl=https://github.com/ppn-systems/nx/releases/latest/download
    Assert-That ($LASTEXITCODE -eq 0) 'the installer publishes with the released address'
    $built = Join-Path $publicPublish 'Nx-Install.exe'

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
    Wait-Until { -not (Test-Path $installDir) } 'the uninstallation through the window' 180
    Start-Sleep -Seconds 3
    Save-Step $window '08-removed'
    Send-Key $window Enter
    Wait-SetupClosed
    Assert-That (-not (Test-Path "HKLM:\$entry")) 'the window removed the entry'
    Assert-That (Test-Path (Join-Path $dataDir 'keep.txt')) 'the window kept the data'

    # ---- The released installer of v0.1.1 keeps updating ----------------------------------------------------------------

    $assets = @{}
    foreach ($asset in @(
            @('win-x64', 'STO-9.0.0-windows-x64.zip'), @('win-x64-install', 'STO-9.0.0-Install.exe'),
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
    Assert-That ($code -eq 0 -and -not (Test-Path $stoDir)) 'and removes it again'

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
