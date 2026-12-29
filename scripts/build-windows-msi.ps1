param(
    [Parameter(Mandatory = $false)]
    [string]$Brand = "nx",

    [Parameter(Mandatory = $true)]
    [string]$Version,

    # The published <Brand>-Install.exe, the one file the MSI places.
    [Parameter(Mandatory = $true)]
    [string]$InstallerExe,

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

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$normalizedBrand = if ([string]::IsNullOrWhiteSpace($Brand)) { "nx" } else { $Brand.Trim().ToLowerInvariant() }
if ($normalizedBrand -eq "sto-phuong-dong") { $normalizedBrand = "sto" }

$displayName = "Nx"
$manufacturer = "PPN Systems"
$storageCompany = "PPNSystems"
$storageProduct = "Nx"
$assemblyName = "Nx"
$iconPath = Join-Path $repoRoot "docs\assets\logo.ico"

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
}

if (-not (Test-Path $iconPath)) {
    throw "Brand icon not found at $iconPath"
}

$installerPath = (Resolve-Path $InstallerExe).Path
$installerName = "$assemblyName-Install.exe"

$cleanVersion = $Version.Trim().TrimStart('v', 'V')
$numericPart = ($cleanVersion -split '[-+]')[0]
$parts = $numericPart -split '\.'
while ($parts.Count -lt 3) { $parts += "0" }
$msiVersion = "$($parts[0]).$($parts[1]).$($parts[2])"
if ($parts.Count -ge 4 -and [int]$parts[3] -gt 0) {
    $msiVersion = "$msiVersion.$($parts[3])"
}

# Deterministic UpgradeCode GUID per brand so upgrades cleanly replace prior MSI installations.
$seedBytes = [System.Text.Encoding]::UTF8.GetBytes("ppn-systems.nx.msi.$normalizedBrand")
$hash = [System.Security.Cryptography.SHA256]::HashData($seedBytes)
$guidBytes = New-Object byte[] 16
[Array]::Copy($hash, 0, $guidBytes, 0, 16)
$guidBytes[6] = ($guidBytes[6] -band 0x0F) -bor 0x40
$guidBytes[8] = ($guidBytes[8] -band 0x3F) -bor 0x80
$upgradeCode = ([Guid]::new($guidBytes)).ToString("D").ToUpperInvariant()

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

$extList = wix extension list --global 2>$null
if (-not ($extList -match 'WixToolset\.UI\.wixext')) {
    wix extension add --global WixToolset.UI.wixext/5.0.2
}

$wxsPath = Join-Path $repoRoot "installer\msi\Package.wxs"
try {
    wix build $wxsPath -arch x64 `
        -ext WixToolset.UI.wixext `
        -d DisplayName="$displayName" `
        -d Manufacturer="$manufacturer" `
        -d MsiVersion="$msiVersion" `
        -d UpgradeCode="$upgradeCode" `
        -d BrandSlug="$normalizedBrand" `
        -d AssemblyName="$assemblyName" `
        -d InstallerName="$installerName" `
        -d IconPath="$iconPath" `
        -d InstallerPath="$installerPath" `
        -d LicenseRtfPath="$licenseRtfPath" `
        -o $OutputMsi
} finally {
    Remove-Item $licenseRtfPath -Force -ErrorAction SilentlyContinue
}

if (-not (Test-Path $OutputMsi) -or (Get-Item $OutputMsi).Length -le 0) {
    throw "WiX build did not produce a valid MSI at $OutputMsi"
}

Write-Host "Built MSI: $OutputMsi (UpgradeCode=$upgradeCode, Version=$msiVersion)"
