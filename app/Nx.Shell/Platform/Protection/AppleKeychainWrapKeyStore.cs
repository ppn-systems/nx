// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Nx.Shell.Platform.Protection.Abstractions.Abstractions;
using Nx.Socket.Sessions.Protection;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// The wrap key as one generic-password Keychain item (service <c>com.ppnsystems.nx</c>, account <c>secret-wrap.v1</c>),
/// accessible after the first unlock of this device only. Only "item not found" means absent; every other status is transient.
/// Compiled on every OS; the native calls run only on macOS and iOS. The item is never deleted by this code.
/// </summary>
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("ios")]
internal sealed unsafe class AppleKeychainWrapKeyStore : IWrapKeyStore
{
    private const string Service = "com.ppnsystems.nx";
    private const string Account = "secret-wrap.v1";
    private const int KeyLength = 32;
    private static readonly Lock s_create = new();

    /// <inheritdoc />
    public bool TryGetKey(out byte[]? key)
    {
        key = null;
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            throw new PlatformNotSupportedException();
        }

        List<nint> owned = [];
        nint result = 0;
        try
        {
            nint query = BuildDictionary(
                owned,
                [
                    (AppleSecurityNative.Constants.SecClass, AppleSecurityNative.Constants.SecClassGenericPassword),
                    (AppleSecurityNative.Constants.SecAttrService, NewString(owned, Service)),
                    (AppleSecurityNative.Constants.SecAttrAccount, NewString(owned, Account)),
                    (AppleSecurityNative.Constants.SecReturnData, AppleSecurityNative.Constants.BooleanTrue),
                    (AppleSecurityNative.Constants.SecMatchLimit, AppleSecurityNative.Constants.SecMatchLimitOne),
                ]);
            int status = AppleSecurityNative.SecItemCopyMatching(query, &result);
            if (status == AppleSecurityNative.ErrSecItemNotFound)
            {
                return false;
            }

            if (status != AppleSecurityNative.ErrSecSuccess || result == 0)
            {
                throw new SecretStoreUnavailableException("SecItemCopyMatching failed (status " + status + ").");
            }

            if (AppleSecurityNative.CFDataGetLength(result) != KeyLength)
            {
                throw new CryptographicException("The Keychain wrap key has an unexpected length.");
            }

            byte[] copy = new byte[KeyLength];
            new ReadOnlySpan<byte>(AppleSecurityNative.CFDataGetBytePtr(result), KeyLength).CopyTo(copy);
            key = copy;
            return true;
        }
        finally
        {
            if (result != 0)
            {
                AppleSecurityNative.CFRelease(result);
            }

            Release(owned);
        }
    }

    /// <inheritdoc />
    public byte[] CreateKey()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            throw new PlatformNotSupportedException();
        }

        lock (s_create)
        {
            if (this.TryGetKey(out byte[]? existing) && existing is not null)
            {
                return existing;
            }

            byte[] fresh = RandomNumberGenerator.GetBytes(KeyLength);
            List<nint> owned = [];
            try
            {
                nint data;
                fixed (byte* p = fresh)
                {
                    data = AppleSecurityNative.CFDataCreate(0, p, KeyLength);
                }

                owned.Add(data);
                nint attributes = BuildDictionary(
                    owned,
                    [
                        (AppleSecurityNative.Constants.SecClass, AppleSecurityNative.Constants.SecClassGenericPassword),
                        (AppleSecurityNative.Constants.SecAttrService, NewString(owned, Service)),
                        (AppleSecurityNative.Constants.SecAttrAccount, NewString(owned, Account)),
                        (AppleSecurityNative.Constants.SecAttrAccessible, AppleSecurityNative.Constants.SecAttrAccessibleAfterFirstUnlockThisDeviceOnly),
                        (AppleSecurityNative.Constants.SecValueData, data),
                    ]);
                int status = AppleSecurityNative.SecItemAdd(attributes, null);
                if (status == AppleSecurityNative.ErrSecDuplicateItem && this.TryGetKey(out byte[]? winner) && winner is not null)
                {
                    CryptographicOperations.ZeroMemory(fresh);
                    return winner;
                }

                if (status != AppleSecurityNative.ErrSecSuccess)
                {
                    throw new SecretStoreUnavailableException("SecItemAdd failed (status " + status + ").");
                }

                return fresh;
            }
            catch
            {
                CryptographicOperations.ZeroMemory(fresh);
                throw;
            }
            finally
            {
                Release(owned);
            }
        }
    }

    private static nint NewString(List<nint> owned, string value)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(value + "\0");
        nint created;
        fixed (byte* p = utf8)
        {
            created = AppleSecurityNative.CFStringCreateWithCString(0, p, AppleSecurityNative.CFStringEncodingUtf8);
        }

        owned.Add(created);
        return created;
    }

    private static nint BuildDictionary(List<nint> owned, (nint Key, nint Value)[] pairs)
    {
        nint* keys = stackalloc nint[pairs.Length];
        nint* values = stackalloc nint[pairs.Length];
        for (int i = 0; i < pairs.Length; i++)
        {
            keys[i] = pairs[i].Key;
            values[i] = pairs[i].Value;
        }

        nint dictionary = AppleSecurityNative.CFDictionaryCreate(
            0,
            keys,
            values,
            pairs.Length,
            AppleSecurityNative.Constants.DictionaryKeyCallBacks,
            AppleSecurityNative.Constants.DictionaryValueCallBacks);
        owned.Add(dictionary);
        return dictionary;
    }

    private static void Release(List<nint> owned)
    {
        foreach (nint item in owned)
        {
            if (item != 0)
            {
                AppleSecurityNative.CFRelease(item);
            }
        }
    }
}
