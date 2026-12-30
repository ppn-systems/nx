// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>
/// Loads from System32, before anything else can, every library the .NET assemblies of the x86 installer call into.
/// <para>
/// In a program published as one file, the runtime counts the folder of the program as the folder of each assembly in
/// it, and .NET's own assemblies are built to search it before System32 (System.Private.CoreLib says nothing and so
/// does the same). A file named like a Windows library, left in Downloads, would then run inside the installer.
/// </para>
/// <para>
/// The runtime keeps one handle for each library name, as written, and takes it before it searches anywhere. The
/// first to ask is this assembly, whose libraries come from System32 only. check-windows-imports.cs fails the publish
/// when a bundled assembly names a library that is not declared here. Native AOT, the x64 installer, has no such
/// search.
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class SystemLibraries
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicMethods, typeof(SystemLibraries))]
    public static void LoadFirst()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return;
        }

        foreach (MethodInfo method in typeof(SystemLibraries).GetMethods(BindingFlags.NonPublic | BindingFlags.Static))
        {
            // Binds the import, which loads its library. Nothing is called.
            Marshal.Prelink(method);
        }
    }

    // One export of each library. The names are spelled as .NET's assemblies spell them: the runtime compares exactly.
    [LibraryImport("advapi32.dll")]
    private static partial void RegCloseKey();

    [LibraryImport("BCrypt.dll")]
    private static partial void BCryptGenRandom();

    [LibraryImport("crypt32.dll")]
    private static partial void CertCloseStore();

    [LibraryImport("iphlpapi.dll")]
    private static partial void GetAdaptersAddresses();

    [LibraryImport("kernel32.dll")]
    private static partial void GetCurrentProcessId();

    [LibraryImport("ncrypt.dll")]
    private static partial void NCryptFreeObject();

    [LibraryImport("ntdll.dll")]
    private static partial void RtlGetVersion();

    [LibraryImport("ole32.dll")]
    private static partial void CoTaskMemFree();

    [LibraryImport("oleaut32.dll")]
    private static partial void SysFreeString();

    [LibraryImport("shell32.dll")]
    private static partial void CommandLineToArgvW();

    [LibraryImport("sspicli.dll")]
    private static partial void FreeContextBuffer();

    [LibraryImport("ucrtbase.dll")]
    private static partial void malloc();

    [LibraryImport("winhttp.dll")]
    private static partial void WinHttpCloseHandle();

    [LibraryImport("ws2_32.dll")]
    private static partial void WSAGetLastError();
}
