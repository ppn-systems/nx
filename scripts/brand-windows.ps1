# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# Stamps a client brand onto a pre-built Windows desktop shell executable (Nx.exe -> <Brand>.exe):
#   - RT_RCDATA "NXBRAND"     UTF-8 JSON read by ClientBrand at runtime
#   - RT_RCDATA "NXLOGO_ICO"  raw .ico bytes read by BrandLogoAssets for window/tray icons
#   - RT_RCDATA "NXLOGO_PNG"  raw .png bytes read by BrandLogoAssets for onboarding/start screens
#   - RT_ICON / RT_GROUP_ICON replaces the executable icon shown by Explorer, Taskbar and shortcuts
#   - RT_VERSION              replaces Win32 VersionInfo (ProductName, FileDescription, CompanyName, OriginalFilename)
#
# Run BEFORE Authenticode signing so the signature covers the binary, icon, VersionInfo and embedded brand metadata.
# Do NOT run on a CoreCLR single-file executable (PublishSingleFile=true): updating PE resources shifts the bundle.

param(
    [Parameter(Mandatory = $true)][string]$ExePath,
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Brand = 'nx',
    [string]$OutputExePath = ''
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$slug = if ([string]::IsNullOrWhiteSpace($Brand)) { 'nx' } else { $Brand.Trim().ToLowerInvariant() }
if ($slug -eq 'sto-phuong-dong') { $slug = 'sto' }

function Read-BrandProperties {
    param([string]$Path)
    $map = @{}
    [xml]$xml = Get-Content -Path $Path -Encoding UTF8
    foreach ($pg in $xml.Project.PropertyGroup) {
        foreach ($node in $pg.ChildNodes) {
            if ($node.NodeType -eq [System.Xml.XmlNodeType]::Element -and $node.Name.StartsWith('Brand', [System.StringComparison]::Ordinal)) {
                $map[$node.Name] = $node.InnerText
            }
        }
    }
    return $map
}

$props = Read-BrandProperties (Join-Path $repoRoot 'brands\Brand.props')
if ($slug -ne 'nx') {
    $brandPropsPath = Join-Path $repoRoot "brands\$slug\brand.props"
    if (-not (Test-Path $brandPropsPath)) {
        throw "Unknown brand '$Brand' (missing $brandPropsPath)"
    }
    $overrides = Read-BrandProperties $brandPropsPath
    foreach ($key in $overrides.Keys) {
        $props[$key] = $overrides[$key]
    }
}

function Get-Prop {
    param([string]$Name, [string]$Fallback = '')
    if ($props.ContainsKey($Name) -and -not [string]::IsNullOrEmpty($props[$Name])) {
        return $props[$Name]
    }
    return $Fallback
}

$cleanVersion = $Version.Trim().TrimStart('v', 'V')
$displayName = Get-Prop 'BrandDisplayName' 'Nx'
$workspaceTitle = Get-Prop 'BrandWorkspaceTitle' $displayName
$assemblyName = Get-Prop 'BrandAssemblyName' 'Nx'
$executableFileName = "$assemblyName.exe"
$installerExecutableFileName = "$assemblyName-Install.exe"
$applicationId = Get-Prop 'BrandApplicationId' 'com.ppnsys.nx'
$storageCompany = Get-Prop 'BrandStorageCompany' 'PPNSystems'
$storageProduct = Get-Prop 'BrandStorageProduct' 'Nx'
$companyName = if ($storageCompany -eq 'PPNSystems') { 'PPN Systems' } else { $storageCompany }
$startupWindowsFile = Get-Prop 'BrandStartupWindowsFile' "$storageCompany.$assemblyName.cmd"
$startupMacLabel = Get-Prop 'BrandStartupMacLabel' $applicationId
$startupLinuxFile = Get-Prop 'BrandStartupLinuxFile' "$applicationId.desktop"
$themeColorHex = Get-Prop 'BrandThemeColor' '#0068FF'
$tileColorHex = Get-Prop 'BrandTileColor' '#000000'
$defaultServerHost = if ($props.ContainsKey('BrandDefaultServerHost')) { $props['BrandDefaultServerHost'] } else { '' }
$defaultOrganizationSlug = if ($props.ContainsKey('BrandDefaultOrganizationSlug')) { $props['BrandDefaultOrganizationSlug'] } else { '' }
$releaseBaseUrl = Get-Prop 'BrandReleaseBaseUrl' 'https://github.com/ppn-systems/nx/releases/latest/download'
$releasePublicKey = if ($props.ContainsKey('BrandReleasePublicKeySpkiBase64')) { $props['BrandReleasePublicKeySpkiBase64'] } else { '' }

$icoPath = if ($slug -eq 'nx') { Join-Path $repoRoot 'docs\assets\logo.ico' } else { Join-Path $repoRoot "brands\$slug\desktop\logo.ico" }
$pngPath = if ($slug -eq 'nx') { Join-Path $repoRoot 'docs\assets\logo.png' } else { Join-Path $repoRoot "brands\$slug\desktop\logo.png" }
if (-not (Test-Path $icoPath)) { throw "Brand ICO not found at $icoPath" }
if (-not (Test-Path $pngPath)) { throw "Brand PNG not found at $pngPath" }

$resolvedSource = (Resolve-Path $ExePath).Path
$targetPath = if ([string]::IsNullOrWhiteSpace($OutputExePath)) { $resolvedSource } else { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputExePath) }
if (-not [string]::Equals($resolvedSource, $targetPath, [System.StringComparison]::OrdinalIgnoreCase)) {
    $targetDir = Split-Path -Parent $targetPath
    if (-not [string]::IsNullOrWhiteSpace($targetDir)) {
        $null = New-Item -ItemType Directory -Path $targetDir -Force
    }
    Copy-Item -Path $resolvedSource -Destination $targetPath -Force
}

$payload = [ordered]@{
    slug                        = $slug
    displayName                 = $displayName
    workspaceTitle              = $workspaceTitle
    assemblyName                = $assemblyName
    executableFileName          = $executableFileName
    installerExecutableFileName = $installerExecutableFileName
    applicationId               = $applicationId
    storageCompany              = $storageCompany
    storageProduct              = $storageProduct
    startupWindowsFile          = $startupWindowsFile
    startupMacLabel             = $startupMacLabel
    startupLinuxFile            = $startupLinuxFile
    themeColorHex               = $themeColorHex
    tileColorHex                = $tileColorHex
    defaultServerHost           = $defaultServerHost
    defaultOrganizationSlug     = $defaultOrganizationSlug
    releaseBaseUrl              = $releaseBaseUrl
    releasePublicKeySpkiBase64  = $releasePublicKey
    buildVersion                = $cleanVersion
}
$brandJsonBytes = [System.Text.Encoding]::UTF8.GetBytes(($payload | ConvertTo-Json -Compress))
$icoBytes = [System.IO.File]::ReadAllBytes($icoPath)
$pngBytes = [System.IO.File]::ReadAllBytes($pngPath)

if (-not ('Nx.Branding.WindowsResourceStamper' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Nx.Branding
{
    public static class WindowsResourceStamper
    {
        private const uint LOAD_LIBRARY_AS_DATAFILE = 0x00000002;
        private const uint LOAD_LIBRARY_AS_IMAGE_RESOURCE = 0x00000020;
        private static readonly IntPtr RT_ICON = new IntPtr(3);
        private static readonly IntPtr RT_RCDATA = new IntPtr(10);
        private static readonly IntPtr RT_GROUP_ICON = new IntPtr(14);
        private static readonly IntPtr RT_VERSION = new IntPtr(16);
        private const ushort GroupIconId = 32512; // IDI_APPLICATION

        private delegate bool EnumResNameProc(IntPtr hModule, IntPtr lpszType, IntPtr lpszName, IntPtr lParam);
        private delegate bool EnumResLangProc(IntPtr hModule, IntPtr lpszType, IntPtr lpszName, ushort wIDLanguage, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string lpFileName, IntPtr hFile, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool EnumResourceNamesW(IntPtr hModule, IntPtr lpszType, EnumResNameProc lpEnumFunc, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool EnumResourceLanguagesW(IntPtr hModule, IntPtr lpszType, IntPtr lpszName, EnumResLangProc lpEnumFunc, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr BeginUpdateResourceW(string pFileName, [MarshalAs(UnmanagedType.Bool)] bool bDeleteExistingResources);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UpdateResourceW(IntPtr hUpdate, IntPtr lpType, IntPtr lpName, ushort wLanguage, byte[] lpData, uint cbData);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UpdateResourceW(IntPtr hUpdate, IntPtr lpType, string lpName, ushort wLanguage, byte[] lpData, uint cbData);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool EndUpdateResourceW(IntPtr hUpdate, [MarshalAs(UnmanagedType.Bool)] bool fDiscard);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindResourceW(IntPtr hModule, string lpName, IntPtr lpType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LoadResource(IntPtr hModule, IntPtr hResInfo);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LockResource(IntPtr hResData);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint SizeofResource(IntPtr hModule, IntPtr hResInfo);

        private sealed class ExistingResource
        {
            public IntPtr Type;
            public string StringName;
            public ushort IntName;
            public bool IsIntName;
            public ushort Language;
        }

        private static bool IsIntResource(IntPtr value) => ((ulong)value.ToInt64() >> 16) == 0;

        private static List<ExistingResource> EnumerateExisting(string exePath, IntPtr[] types)
        {
            var found = new List<ExistingResource>();
            IntPtr hModule = LoadLibraryExW(exePath, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE);
            if (hModule == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "LoadLibraryExW failed for " + exePath);
            }

            try
            {
                foreach (IntPtr type in types)
                {
                    EnumResourceNamesW(hModule, type, (mod, t, name, _) =>
                    {
                        bool isInt = IsIntResource(name);
                        string strName = isInt ? null : Marshal.PtrToStringUni(name);
                        ushort intName = isInt ? (ushort)(name.ToInt64() & 0xFFFF) : (ushort)0;
                        EnumResourceLanguagesW(mod, t, name, (m2, t2, n2, lang, __) =>
                        {
                            found.Add(new ExistingResource
                            {
                                Type = t,
                                StringName = strName,
                                IntName = intName,
                                IsIntName = isInt,
                                Language = lang,
                            });
                            return true;
                        }, IntPtr.Zero);
                        return true;
                    }, IntPtr.Zero);
                }
            }
            finally
            {
                FreeLibrary(hModule);
            }

            return found;
        }

        public static void Stamp(
            string exePath,
            byte[] brandJsonUtf8,
            byte[] icoBytes,
            byte[] pngBytes,
            string versionString,
            string displayName,
            string companyName,
            string executableFileName)
        {
            List<ExistingResource> existing = EnumerateExisting(exePath, new[] { RT_GROUP_ICON, RT_ICON, RT_VERSION });

            IntPtr hUpdate = BeginUpdateResourceW(exePath, false);
            if (hUpdate == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "BeginUpdateResourceW failed for " + exePath);
            }

            bool committed = false;
            try
            {
                foreach (ExistingResource res in existing)
                {
                    bool removed = res.IsIntName
                        ? UpdateResourceW(hUpdate, res.Type, new IntPtr(res.IntName), res.Language, null, 0)
                        : UpdateResourceW(hUpdate, res.Type, res.StringName, res.Language, null, 0);
                    if (!removed)
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to remove prior Win32 resource");
                    }
                }

                WriteRcData(hUpdate, "NXBRAND", brandJsonUtf8);
                WriteRcData(hUpdate, "NXLOGO_ICO", icoBytes);
                WriteRcData(hUpdate, "NXLOGO_PNG", pngBytes);

                WriteIcons(hUpdate, icoBytes);

                byte[] versionInfo = BuildVersionInfo(versionString, displayName, companyName, executableFileName);
                if (!UpdateResourceW(hUpdate, RT_VERSION, new IntPtr(1), 0, versionInfo, (uint)versionInfo.Length))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to write RT_VERSION");
                }

                if (!EndUpdateResourceW(hUpdate, false))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "EndUpdateResourceW failed for " + exePath);
                }
                committed = true;
            }
            finally
            {
                if (!committed)
                {
                    EndUpdateResourceW(hUpdate, true);
                }
            }
        }

        public static byte[] ReadRcData(string exePath, string name)
        {
            IntPtr hModule = LoadLibraryExW(exePath, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE);
            if (hModule == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "LoadLibraryExW failed for " + exePath);
            }

            try
            {
                IntPtr hRes = FindResourceW(hModule, name, RT_RCDATA);
                if (hRes == IntPtr.Zero)
                {
                    return null;
                }
                uint size = SizeofResource(hModule, hRes);
                IntPtr hData = LoadResource(hModule, hRes);
                IntPtr ptr = LockResource(hData);
                byte[] buffer = new byte[size];
                Marshal.Copy(ptr, buffer, 0, (int)size);
                return buffer;
            }
            finally
            {
                FreeLibrary(hModule);
            }
        }

        private static void WriteRcData(IntPtr hUpdate, string name, byte[] bytes)
        {
            if (!UpdateResourceW(hUpdate, RT_RCDATA, name, 0, bytes, (uint)bytes.Length))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to write RT_RCDATA " + name);
            }
        }

        private static void WriteIcons(IntPtr hUpdate, byte[] ico)
        {
            if (ico.Length < 6 || BitConverter.ToUInt16(ico, 0) != 0 || BitConverter.ToUInt16(ico, 2) != 1)
            {
                throw new InvalidDataException("Invalid ICO header.");
            }

            ushort count = BitConverter.ToUInt16(ico, 4);
            if (count == 0 || ico.Length < 6 + count * 16)
            {
                throw new InvalidDataException("Invalid ICO directory.");
            }

            using var grp = new MemoryStream(6 + count * 14);
            using var bw = new BinaryWriter(grp);
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write(count);

            for (ushort i = 0; i < count; i++)
            {
                int entryOffset = 6 + i * 16;
                uint bytesInRes = BitConverter.ToUInt32(ico, entryOffset + 8);
                uint imageOffset = BitConverter.ToUInt32(ico, entryOffset + 12);
                if (imageOffset + bytesInRes > (uint)ico.Length)
                {
                    throw new InvalidDataException("ICO entry out of bounds.");
                }

                ushort iconId = (ushort)(i + 1);
                byte[] frame = new byte[bytesInRes];
                Buffer.BlockCopy(ico, (int)imageOffset, frame, 0, (int)bytesInRes);
                if (!UpdateResourceW(hUpdate, RT_ICON, new IntPtr(iconId), 0, frame, bytesInRes))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to write RT_ICON " + iconId);
                }

                // GRPICONDIRENTRY: first 12 bytes of ICONDIRENTRY + 2-byte resource ID
                bw.Write(ico, entryOffset, 12);
                bw.Write(iconId);
            }

            bw.Flush();
            byte[] groupBytes = grp.ToArray();
            if (!UpdateResourceW(hUpdate, RT_GROUP_ICON, new IntPtr(GroupIconId), 0, groupBytes, (uint)groupBytes.Length))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to write RT_GROUP_ICON");
            }
        }

        private static byte[] BuildVersionInfo(string versionString, string displayName, string companyName, string executableFileName)
        {
            string numeric = versionString.Split(new[] { '-', '+' })[0];
            string[] parts = numeric.Split('.');
            ushort major = parts.Length > 0 && ushort.TryParse(parts[0], out ushort v0) ? v0 : (ushort)0;
            ushort minor = parts.Length > 1 && ushort.TryParse(parts[1], out ushort v1) ? v1 : (ushort)0;
            ushort patch = parts.Length > 2 && ushort.TryParse(parts[2], out ushort v2) ? v2 : (ushort)0;
            ushort rev = parts.Length > 3 && ushort.TryParse(parts[3], out ushort v3) ? v3 : (ushort)0;
            string fourPart = string.Format("{0}.{1}.{2}.{3}", major, minor, patch, rev);

            byte[] fixedInfo = new byte[52];
            using (var ms = new MemoryStream(fixedInfo))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(0xFEEF04BDu); // dwSignature
                bw.Write(0x00010000u); // dwStrucVersion
                bw.Write(((uint)major << 16) | minor);
                bw.Write(((uint)patch << 16) | rev);
                bw.Write(((uint)major << 16) | minor);
                bw.Write(((uint)patch << 16) | rev);
                bw.Write(0x0000003Fu); // dwFileFlagsMask
                bw.Write(0x00000000u); // dwFileFlags
                bw.Write(0x00040004u); // VOS_NT_WINDOWS32
                bw.Write(0x00000001u); // VFT_APP
                bw.Write(0x00000000u); // dwFileSubtype
                bw.Write(0x00000000u); // dwFileDateMS
                bw.Write(0x00000000u); // dwFileDateLS
            }

            var stringEntries = new List<byte[]>
            {
                BuildStringEntry("CompanyName", companyName),
                BuildStringEntry("FileDescription", displayName),
                BuildStringEntry("FileVersion", fourPart),
                BuildStringEntry("InternalName", executableFileName),
                BuildStringEntry("LegalCopyright", "Copyright (c) 2026 PPN Systems. All rights reserved."),
                BuildStringEntry("OriginalFilename", executableFileName),
                BuildStringEntry("ProductName", displayName),
                BuildStringEntry("ProductVersion", versionString),
            };
            byte[] stringTable = BuildNode("000004b0", 1, null, 0, stringEntries);
            byte[] stringFileInfo = BuildNode("StringFileInfo", 1, null, 0, new List<byte[]> { stringTable });

            byte[] translationValue = new byte[] { 0x00, 0x00, 0xB0, 0x04 }; // Neutral (0x0000) + Unicode (0x04B0)
            byte[] varEntry = BuildNode("Translation", 0, translationValue, (ushort)translationValue.Length, null);
            byte[] varFileInfo = BuildNode("VarFileInfo", 1, null, 0, new List<byte[]> { varEntry });

            return BuildNode("VS_VERSION_INFO", 0, fixedInfo, (ushort)fixedInfo.Length, new List<byte[]> { stringFileInfo, varFileInfo });
        }

        private static byte[] BuildStringEntry(string key, string value)
        {
            byte[] valueBytes = Encoding.Unicode.GetBytes(value + "\0");
            return BuildNode(key, 1, valueBytes, (ushort)(value.Length + 1), null);
        }

        private static byte[] BuildNode(string key, ushort type, byte[] value, ushort valueLength, List<byte[]> children)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write((ushort)0); // placeholder for wLength
            bw.Write(valueLength);
            bw.Write(type);
            bw.Write(Encoding.Unicode.GetBytes(key + "\0"));
            Align4(ms);

            if (value != null && value.Length > 0)
            {
                bw.Write(value);
            }

            if (children != null && children.Count > 0)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    Align4(ms);
                    bw.Write(children[i]);
                }
            }

            bw.Flush();
            byte[] result = ms.ToArray();
            ushort totalLen = checked((ushort)result.Length);
            result[0] = (byte)(totalLen & 0xFF);
            result[1] = (byte)((totalLen >> 8) & 0xFF);
            return result;
        }

        private static void Align4(MemoryStream ms)
        {
            while ((ms.Position & 3) != 0)
            {
                ms.WriteByte(0);
            }
        }
    }
}
'@
}

[Nx.Branding.WindowsResourceStamper]::Stamp(
    $targetPath,
    $brandJsonBytes,
    $icoBytes,
    $pngBytes,
    $cleanVersion,
    $displayName,
    $companyName,
    $executableFileName
)

# Verify what was written using Windows' own PE resource & VersionInfo readers.
$readBackJson = [Nx.Branding.WindowsResourceStamper]::ReadRcData($targetPath, 'NXBRAND')
if ($null -eq $readBackJson) { throw "Verification failed: NXBRAND resource missing from $targetPath" }
$parsed = [System.Text.Encoding]::UTF8.GetString($readBackJson) | ConvertFrom-Json
if ($parsed.slug -ne $slug -or $parsed.buildVersion -ne $cleanVersion -or $parsed.executableFileName -ne $executableFileName) {
    throw "Verification failed: NXBRAND content mismatch in $targetPath"
}
$readBackIco = [Nx.Branding.WindowsResourceStamper]::ReadRcData($targetPath, 'NXLOGO_ICO')
$readBackPng = [Nx.Branding.WindowsResourceStamper]::ReadRcData($targetPath, 'NXLOGO_PNG')
if ($null -eq $readBackIco -or $readBackIco.Length -ne $icoBytes.Length) {
    throw "Verification failed: NXLOGO_ICO length mismatch in $targetPath"
}
if ($null -eq $readBackPng -or $readBackPng.Length -ne $pngBytes.Length) {
    throw "Verification failed: NXLOGO_PNG length mismatch in $targetPath"
}
$vi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($targetPath)
if ($vi.ProductName -ne $displayName -or $vi.OriginalFilename -ne $executableFileName) {
    throw "Verification failed: VersionInfo mismatch in $targetPath (ProductName='$($vi.ProductName)', OriginalFilename='$($vi.OriginalFilename)')"
}

Write-Host "Stamped brand '$slug' ($displayName $cleanVersion) onto $targetPath"
