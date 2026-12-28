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

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$normalizedBrand = if ([string]::IsNullOrWhiteSpace($Brand)) { "nx" } else { $Brand.Trim().ToLowerInvariant() }
if ($normalizedBrand -eq "sto-phuong-dong") { $normalizedBrand = "sto" }

$displayName = "Nx"
$manufacturer = "PPN Systems"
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
    $manufacturer = $pg.BrandStorageCompany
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

$wxsPath = Join-Path $repoRoot "installer\msi\Package.wxs"
wix build $wxsPath -arch x64 `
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
    -o $OutputMsi

if (-not (Test-Path $OutputMsi) -or (Get-Item $OutputMsi).Length -le 0) {
    throw "WiX build did not produce a valid MSI at $OutputMsi"
}

Write-Host "Built MSI: $OutputMsi (UpgradeCode=$upgradeCode, Version=$msiVersion)"
