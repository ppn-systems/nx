param(
    [Parameter(Mandatory = $false)]
    [string]$Brand = "nx",

    [Parameter(Mandatory = $true)]
    [string]$Version,

    # The published <Brand>-Install.exe of each architecture. The MSI holds both and places the one Windows can run.
    [Parameter(Mandatory = $true)]
    [string]$InstallerX64,

    [Parameter(Mandatory = $true)]
    [string]$InstallerX86,

    [Parameter(Mandatory = $true)]
    [string]$OutputMsi
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# The terms are written as headings (#, ##, ###), list items (- ) and one paragraph a line.
function ConvertTo-RtfText {
    param([string]$Markup)

    function Get-Escaped {
        param([string]$Text)

        $escaped = [System.Text.StringBuilder]::new()
        foreach ($ch in $Text.ToCharArray()) {
            $code = [int][char]$ch
            if ($ch -eq '\' -or $ch -eq '{' -or $ch -eq '}') {
                $null = $escaped.Append('\').Append($ch)
            } elseif ($code -gt 127) {
                if ($code -gt 32767) { $code -= 65536 }
                $null = $escaped.Append("\u$($code)?")
            } else {
                $null = $escaped.Append($ch)
            }
        }
        return $escaped.ToString()
    }

    $rtf = [System.Text.StringBuilder]::new()
    $null = $rtf.AppendLine('{\rtf1\ansi\ansicpg1252\uc1\deff0{\fonttbl{\f0\fnil\fcharset0 Segoe UI;}}\viewkind4\f0\fs18')
    foreach ($line in ($Markup -split "`r?`n")) {
        $paragraph = switch -Regex ($line) {
            '^\s*$' { $null; break }
            '^# (.*)' { '\pard\sa160\b\fs26 ' + (Get-Escaped $Matches[1]) + '\b0\fs18\par'; break }
            '^## (.*)' { '\pard\sb120\sa120\b\fs21 ' + (Get-Escaped $Matches[1]) + '\b0\fs18\par'; break }
            '^### (.*)' { '\pard\sa80\b ' + (Get-Escaped $Matches[1]) + '\b0\par'; break }
            '^- (.*)' { '\pard\fi-180\li360\sa60 \bullet\tab ' + (Get-Escaped $Matches[1]) + '\par'; break }
            default { '\pard\sa120 ' + (Get-Escaped $line) + '\par' }
        }
        if ($paragraph) { $null = $rtf.AppendLine($paragraph) }
    }
    $null = $rtf.Append('}')
    return $rtf.ToString()
}

# The two pictures of the MSI's pages, drawn here from the brand's colour and icon: the side panel of the first and
# last page, and the strip above the others. The dialog writes its black text on the white part.
function Write-MsiBitmap {
    param([string]$Path, [int]$Width, [int]$Height, [string]$Color, [int]$PanelWidth, [string]$IconPath, [int]$IconSize, [int]$IconX, [int]$IconY)

    $bitmap = [System.Drawing.Bitmap]::new($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.Clear([System.Drawing.Color]::White)
    if ($PanelWidth -gt 0) {
        $brush = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml($Color))
        $graphics.FillRectangle($brush, 0, 0, $PanelWidth, $Height)
        $brush.Dispose()
    }
    $icon = [System.Drawing.Icon]::new($IconPath, $IconSize, $IconSize)
    $picture = $icon.ToBitmap()
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.DrawImage($picture, $IconX, $IconY, $IconSize, $IconSize)
    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Bmp)
    $picture.Dispose()
    $icon.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$normalizedBrand = if ([string]::IsNullOrWhiteSpace($Brand)) { "nx" } else { $Brand.Trim().ToLowerInvariant() }
if ($normalizedBrand -eq "sto-phuong-dong") { $normalizedBrand = "sto" }

$displayName = "Nx"
$manufacturer = "PPN Systems"
$storageCompany = "PPNSystems"
$storageProduct = "Nx"
$assemblyName = "Nx"
$iconPath = Join-Path $repoRoot "docs\assets\logo.ico"
[xml]$sharedXml = Get-Content (Join-Path $repoRoot "brands\Brand.props")
$themeColor = ($sharedXml.SelectNodes('//BrandThemeColor') | Select-Object -First 1).InnerText

if ($normalizedBrand -ne "nx") {
    $propsPath = Join-Path $repoRoot "brands\$normalizedBrand\brand.props"
    if (-not (Test-Path $propsPath)) {
        throw "Unknown brand '$Brand' (missing $propsPath)"
    }

    [xml]$propsXml = Get-Content $propsPath
    $pg = $propsXml.Project.PropertyGroup
    $displayName = $pg.BrandDisplayName
    $storageCompany = $pg.BrandStorageCompany
    $storageProduct = $pg.BrandStorageProduct
    $manufacturer = if ($storageCompany -eq "PPNSystems") { "PPN Systems" } else { $storageCompany }
    $assemblyName = $pg.BrandAssemblyName
    $iconPath = Join-Path $repoRoot "brands\$normalizedBrand\desktop\logo.ico"
    $themeColor = $pg.BrandThemeColor
}

if (-not (Test-Path $iconPath)) {
    throw "Brand icon not found at $iconPath"
}

$installerX64Path = (Resolve-Path $InstallerX64).Path
$installerX86Path = (Resolve-Path $InstallerX86).Path
$installerName = "$assemblyName-Install.exe"

$cleanVersion = $Version.Trim().TrimStart('v', 'V')
$numericPart = ($cleanVersion -split '[-+]')[0]
$parts = $numericPart -split '\.'
while ($parts.Count -lt 3) { $parts += "0" }
$msiVersion = "$($parts[0]).$($parts[1]).$($parts[2])"
if ($parts.Count -ge 4 -and [int]$parts[3] -gt 0) {
    $msiVersion = "$msiVersion.$($parts[3])"
}

# A GUID that is the same on every build.
function Get-SeededGuid {
    param([string]$Seed)
    $hash = [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes($Seed))
    $guidBytes = New-Object byte[] 16
    [Array]::Copy($hash, 0, $guidBytes, 0, 16)
    $guidBytes[6] = ($guidBytes[6] -band 0x0F) -bor 0x40
    $guidBytes[8] = ($guidBytes[8] -band 0x3F) -bor 0x80
    return ([Guid]::new($guidBytes)).ToString("D").ToUpperInvariant()
}

# Per brand: the UpgradeCode, so that upgrades cleanly replace prior MSI installations, and the two components.
$upgradeCode = Get-SeededGuid "ppn-systems.nx.msi.$normalizedBrand"
$installerX64Guid = Get-SeededGuid "ppn-systems.nx.msi.$normalizedBrand.setup-x64"
$installerX86Guid = Get-SeededGuid "ppn-systems.nx.msi.$normalizedBrand.setup-x86"

$outputParent = Split-Path -Parent $OutputMsi
if (-not [string]::IsNullOrWhiteSpace($outputParent)) {
    $null = New-Item -ItemType Directory -Path $outputParent -Force
}

$termsPath = Join-Path $repoRoot "installer\legal\terms-and-privacy.en.txt"
$terms = (Get-Content $termsPath -Raw -Encoding UTF8).
    Replace("{{PRODUCT_NAME}}", $displayName).
    Replace("{{PUBLISHER_NAME}}", $manufacturer).
    Replace("{{INSTALL_BIN_PATH}}", "%ProgramFiles%\$assemblyName").
    Replace("{{LOCAL_DATA_PATH}}", "%LocalAppData%\$storageCompany\$storageProduct").
    Replace("{{LICENSE_CONTACT_EMAIL}}", "ppn.system@gmail.com")

$licenseRtfPath = Join-Path ([System.IO.Path]::GetTempPath()) ("nx-license-" + [Guid]::NewGuid().ToString("N") + ".rtf")
[System.IO.File]::WriteAllText($licenseRtfPath, (ConvertTo-RtfText -Markup $terms), [System.Text.Encoding]::ASCII)

Add-Type -AssemblyName System.Drawing
$bitmapStem = Join-Path ([System.IO.Path]::GetTempPath()) ("nx-msi-" + [Guid]::NewGuid().ToString("N"))
$dialogBitmapPath = "$bitmapStem-dialog.bmp"
$bannerBitmapPath = "$bitmapStem-banner.bmp"
Write-MsiBitmap -Path $dialogBitmapPath -Width 493 -Height 312 -Color $themeColor -PanelWidth 164 -IconPath $iconPath -IconSize 96 -IconX 34 -IconY 40
Write-MsiBitmap -Path $bannerBitmapPath -Width 493 -Height 58 -Color $themeColor -PanelWidth 0 -IconPath $iconPath -IconSize 48 -IconX 436 -IconY 5

$extList = wix extension list --global 2>$null
if (-not ($extList -match 'WixToolset\.UI\.wixext')) {
    wix extension add --global WixToolset.UI.wixext/5.0.2
}

$wxsPath = Join-Path $repoRoot "installer\msi\Package.wxs"
# An MSI of an earlier run at this path must not stand in for this one.
if (Test-Path $OutputMsi) { Remove-Item $OutputMsi -Force }

try {
    wix build $wxsPath -arch x86 `
        -ext WixToolset.UI.wixext `
        -d DisplayName="$displayName" `
        -d Manufacturer="$manufacturer" `
        -d MsiVersion="$msiVersion" `
        -d UpgradeCode="$upgradeCode" `
        -d BrandSlug="$normalizedBrand" `
        -d AssemblyName="$assemblyName" `
        -d InstallerName="$installerName" `
        -d IconPath="$iconPath" `
        -d InstallerX64Path="$installerX64Path" `
        -d InstallerX86Path="$installerX86Path" `
        -d InstallerX64Guid="$installerX64Guid" `
        -d InstallerX86Guid="$installerX86Guid" `
        -d LicenseRtfPath="$licenseRtfPath" `
        -d DialogBitmapPath="$dialogBitmapPath" `
        -d BannerBitmapPath="$bannerBitmapPath" `
        -o $OutputMsi
    if ($LASTEXITCODE -ne 0) { throw "wix build ended with $LASTEXITCODE" }
} finally {
    Remove-Item $licenseRtfPath, $dialogBitmapPath, $bannerBitmapPath -Force -ErrorAction SilentlyContinue
}

if (-not (Test-Path $OutputMsi) -or (Get-Item $OutputMsi).Length -le 0) {
    throw "WiX build did not produce a valid MSI at $OutputMsi"
}

Write-Host "Built MSI: $OutputMsi (UpgradeCode=$upgradeCode, Version=$msiVersion)"
