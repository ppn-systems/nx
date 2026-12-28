param(
    [Parameter(Mandatory = $false)]
    [string]$Brand = "nx",

    [Parameter(Mandatory = $true)]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [string]$PayloadDir,

    [Parameter(Mandatory = $true)]
    [string]$OutputMsi
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

function ConvertTo-RtfText {
    param([string]$PlainText)

    $sb = [System.Text.StringBuilder]::new()
    $null = $sb.Append('{\rtf1\ansi\ansicpg1252\uc1\deff0{\fonttbl{\f0\fnil\fcharset0 Segoe UI;}}\viewkind4\pard\f0\fs19 ')

    $normalized = $PlainText.Replace("`r`n", "`n").Replace("`r", "`n")
    $lines = $normalized.Split("`n")
    foreach ($line in $lines) {
        $trimmed = $line.TrimStart()
        $isHeading = $trimmed.StartsWith('====') -or
                     $trimmed.StartsWith('----') -or
                     $trimmed.StartsWith('PHẦN ') -or
                     $trimmed.StartsWith('PART ') -or
                     $trimmed.StartsWith('ĐIỀU ') -or
                     $trimmed.StartsWith('ARTICLE ') -or
                     $trimmed.StartsWith('MỤC ') -or
                     $trimmed.StartsWith('CLAUSE ')

        if ($isHeading) {
            $null = $sb.Append('{\b ')
        }

        foreach ($ch in $line.ToCharArray()) {
            $code = [int][char]$ch
            if ($ch -eq '\') {
                $null = $sb.Append('\\')
            } elseif ($ch -eq '{') {
                $null = $sb.Append('\{')
            } elseif ($ch -eq '}') {
                $null = $sb.Append('\}')
            } elseif ($code -gt 127) {
                if ($code -gt 32767) {
                    $code -= 65536
                }
                $null = $sb.Append("\u$code?")
            } else {
                $null = $sb.Append($ch)
            }
        }

        if ($isHeading) {
            $null = $sb.Append('}')
        }

        $null = $sb.Append("\par`r`n")
    }

    $null = $sb.Append('}')
    return $sb.ToString()
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$normalizedBrand = if ([string]::IsNullOrWhiteSpace($Brand)) { "nx" } else { $Brand.Trim().ToLowerInvariant() }
if ($normalizedBrand -eq "sto-phuong-dong") { $normalizedBrand = "sto" }

$displayName = "Nx"
$manufacturer = "PPN Systems"
$storageCompany = "PPNSystems"
$storageProduct = "Nx"
$assemblyName = "Nx"
$applicationId = "com.ppnsys.nx"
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
    $applicationId = $pg.BrandApplicationId
    $iconPath = Join-Path $repoRoot "brands\$normalizedBrand\desktop\logo.ico"
}

if (-not (Test-Path $iconPath)) {
    throw "Brand icon not found at $iconPath"
}

$resolvedPayload = (Resolve-Path $PayloadDir).Path
$exeName = "$assemblyName.exe"
if (-not (Test-Path (Join-Path $resolvedPayload $exeName))) {
    throw "Expected application executable '$exeName' inside $resolvedPayload"
}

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

$viPath = Join-Path $repoRoot "installer\legal\terms-and-privacy.vi.txt"
$enPath = Join-Path $repoRoot "installer\legal\terms-and-privacy.en.txt"
if (-not (Test-Path $viPath) -or -not (Test-Path $enPath)) {
    throw "Missing canonical legal policy templates under installer\legal\."
}

$installBinPath = "%LocalAppData%\Programs\$displayName"
$machineInstallBinPath = "%ProgramFiles%\$displayName"
$localDataPath = "%LocalAppData%\$storageCompany\$storageProduct"
$licenseEmail = "ppn.system@gmail.com"

$combinedLegal = (Get-Content $viPath -Raw -Encoding UTF8) + "`r`n`r`n" + (Get-Content $enPath -Raw -Encoding UTF8)
$renderedLegal = $combinedLegal.
    Replace("{{PRODUCT_NAME}}", $displayName).
    Replace("{{PUBLISHER_NAME}}", $manufacturer).
    Replace("{{INSTALL_BIN_PATH}}", $installBinPath).
    Replace("{{MACHINE_INSTALL_BIN_PATH}}", $machineInstallBinPath).
    Replace("{{LOCAL_DATA_PATH}}", $localDataPath).
    Replace("{{LICENSE_CONTACT_EMAIL}}", $licenseEmail)

$licenseRtfPath = Join-Path ([System.IO.Path]::GetTempPath()) ("nx-license-" + [Guid]::NewGuid().ToString("N") + ".rtf")
[System.IO.File]::WriteAllText($licenseRtfPath, (ConvertTo-RtfText -PlainText $renderedLegal), [System.Text.Encoding]::ASCII)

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
        -d ExeName="$exeName" `
        -d ApplicationId="$applicationId" `
        -d IconPath="$iconPath" `
        -d PayloadDir="$resolvedPayload" `
        -d LicenseRtfPath="$licenseRtfPath" `
        -o $OutputMsi
} finally {
    Remove-Item $licenseRtfPath -Force -ErrorAction SilentlyContinue
}

if (-not (Test-Path $OutputMsi) -or (Get-Item $OutputMsi).Length -le 0) {
    throw "WiX build did not produce a valid MSI at $OutputMsi"
}

Write-Host "Built MSI: $OutputMsi (UpgradeCode=$upgradeCode, Version=$msiVersion)"
