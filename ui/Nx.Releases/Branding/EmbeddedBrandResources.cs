// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;

namespace Nx.Releases.Branding;

/// <summary>
/// Reads optional brand metadata and logo assets from Win32 <c>RT_RCDATA</c> resources embedded in the running Windows
/// executable. On non-Windows platforms or unbranded builds, returns <see langword="null"/> so compile-time defaults stand.
/// </summary>
internal static partial class EmbeddedBrandResources
{
    internal const string BrandJsonResourceName = "NXBRAND";
    internal const string LogoIcoResourceName = "NXLOGO_ICO";
    internal const string LogoPngResourceName = "NXLOGO_PNG";

    private const nint RtRcData = 10;
    private const uint MaxResourceBytes = 16 * 1024 * 1024;

    internal static EmbeddedBrandPayload? LoadPayload()
    {
        byte[]? bytes = ReadResource(BrandJsonResourceName);
        return bytes is null ? null : ParsePayload(bytes);
    }

    internal static EmbeddedBrandPayload? ParsePayload(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.IsEmpty)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(utf8Json, EmbeddedBrandJsonContext.Default.EmbeddedBrandPayload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static byte[]? ReadResource(string resourceName)
        => OperatingSystem.IsWindows() ? ReadWindowsResource(resourceName) : null;

    [SupportedOSPlatform("windows")]
    private static byte[]? ReadWindowsResource(string resourceName)
    {
        nint hRes = FindResourceW(0, resourceName, RtRcData);
        if (hRes == 0)
        {
            return null;
        }

        uint size = SizeofResource(0, hRes);
        if (size == 0 || size > MaxResourceBytes)
        {
            return null;
        }

        nint hData = LoadResource(0, hRes);
        if (hData == 0)
        {
            return null;
        }

        nint ptr = LockResource(hData);
        if (ptr == 0)
        {
            return null;
        }

        byte[] buffer = new byte[size];
        Marshal.Copy(ptr, buffer, 0, (int)size);
        return buffer;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint FindResourceW(nint hModule, string lpName, nint lpType);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint LoadResource(nint hModule, nint hResInfo);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint LockResource(nint hResData);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint SizeofResource(nint hModule, nint hResInfo);
}
