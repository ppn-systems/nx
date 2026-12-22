// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// Source-generated P/Invoke surface for the Keychain (Security.framework) and the CoreFoundation helpers it needs.
/// The <c>kSec*</c>/<c>kCF*</c> constants are exported globals, read once with <see cref="NativeLibrary"/>; no reflection.
/// Only called behind an <c>OperatingSystem.IsMacOS()/IsIOS()</c> check. Nothing here is logged.
/// </summary>
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("ios")]
internal static unsafe partial class AppleSecurityNative
{
    /// <summary>The OS status for success.</summary>
    internal const int ErrSecSuccess = 0;

    /// <summary>The OS status for "no such item".</summary>
    internal const int ErrSecItemNotFound = -25300;

    /// <summary>The OS status for "an item with these attributes already exists".</summary>
    internal const int ErrSecDuplicateItem = -25299;

    /// <summary>kCFStringEncodingUTF8.</summary>
    internal const uint CFStringEncodingUtf8 = 0x08000100;

    private const string SecurityPath = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundationPath = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [LibraryImport(SecurityPath, EntryPoint = "SecItemAdd")]
    internal static partial int SecItemAdd(nint attributes, nint* result);

    [LibraryImport(SecurityPath, EntryPoint = "SecItemCopyMatching")]
    internal static partial int SecItemCopyMatching(nint query, nint* result);

    [LibraryImport(CoreFoundationPath, EntryPoint = "CFDictionaryCreate")]
    internal static partial nint CFDictionaryCreate(nint allocator, nint* keys, nint* values, nint count, nint keyCallbacks, nint valueCallbacks);

    [LibraryImport(CoreFoundationPath, EntryPoint = "CFDataCreate")]
    internal static partial nint CFDataCreate(nint allocator, byte* bytes, nint length);

    [LibraryImport(CoreFoundationPath, EntryPoint = "CFDataGetBytePtr")]
    internal static partial byte* CFDataGetBytePtr(nint data);

    [LibraryImport(CoreFoundationPath, EntryPoint = "CFDataGetLength")]
    internal static partial nint CFDataGetLength(nint data);

    [LibraryImport(CoreFoundationPath, EntryPoint = "CFRelease")]
    internal static partial void CFRelease(nint value);

    [LibraryImport(CoreFoundationPath, EntryPoint = "CFStringCreateWithCString")]
    internal static partial nint CFStringCreateWithCString(nint allocator, byte* cString, uint encoding);

    /// <summary>The Security/CoreFoundation global constants, resolved once.</summary>
    internal static class Constants
    {
        /// <summary>Gets kSecClass.</summary>
        internal static readonly nint SecClass;

        /// <summary>Gets kSecClassGenericPassword.</summary>
        internal static readonly nint SecClassGenericPassword;

        /// <summary>Gets kSecAttrService.</summary>
        internal static readonly nint SecAttrService;

        /// <summary>Gets kSecAttrAccount.</summary>
        internal static readonly nint SecAttrAccount;

        /// <summary>Gets kSecAttrAccessible.</summary>
        internal static readonly nint SecAttrAccessible;

        /// <summary>Gets kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly.</summary>
        internal static readonly nint SecAttrAccessibleAfterFirstUnlockThisDeviceOnly;

        /// <summary>Gets kSecValueData.</summary>
        internal static readonly nint SecValueData;

        /// <summary>Gets kSecReturnData.</summary>
        internal static readonly nint SecReturnData;

        /// <summary>Gets kSecMatchLimit.</summary>
        internal static readonly nint SecMatchLimit;

        /// <summary>Gets kSecMatchLimitOne.</summary>
        internal static readonly nint SecMatchLimitOne;

        /// <summary>Gets kCFBooleanTrue.</summary>
        internal static readonly nint BooleanTrue;

        /// <summary>Gets the address of kCFTypeDictionaryKeyCallBacks (a struct, passed by address).</summary>
        internal static readonly nint DictionaryKeyCallBacks;

        /// <summary>Gets the address of kCFTypeDictionaryValueCallBacks (a struct, passed by address).</summary>
        internal static readonly nint DictionaryValueCallBacks;

        static Constants()
        {
            nint security = NativeLibrary.Load(SecurityPath);
            nint coreFoundation = NativeLibrary.Load(CoreFoundationPath);
            SecClass = ReadGlobal(security, "kSecClass");
            SecClassGenericPassword = ReadGlobal(security, "kSecClassGenericPassword");
            SecAttrService = ReadGlobal(security, "kSecAttrService");
            SecAttrAccount = ReadGlobal(security, "kSecAttrAccount");
            SecAttrAccessible = ReadGlobal(security, "kSecAttrAccessible");
            SecAttrAccessibleAfterFirstUnlockThisDeviceOnly = ReadGlobal(security, "kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly");
            SecValueData = ReadGlobal(security, "kSecValueData");
            SecReturnData = ReadGlobal(security, "kSecReturnData");
            SecMatchLimit = ReadGlobal(security, "kSecMatchLimit");
            SecMatchLimitOne = ReadGlobal(security, "kSecMatchLimitOne");
            BooleanTrue = ReadGlobal(coreFoundation, "kCFBooleanTrue");
            DictionaryKeyCallBacks = NativeLibrary.GetExport(coreFoundation, "kCFTypeDictionaryKeyCallBacks");
            DictionaryValueCallBacks = NativeLibrary.GetExport(coreFoundation, "kCFTypeDictionaryValueCallBacks");
        }

        private static nint ReadGlobal(nint library, string name)
            => *(nint*)NativeLibrary.GetExport(library, name);
    }
}
