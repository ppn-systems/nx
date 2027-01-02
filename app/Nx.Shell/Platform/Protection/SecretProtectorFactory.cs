// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nx.Shell.Platform.Protection.Abstractions;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;

namespace Nx.Shell.Platform.Protection;

/// <summary>The operating system family the factory selects a protector for.</summary>
internal enum SecretPlatform
{
    /// <summary>Anything without a dedicated secure store.</summary>
    Other = 0,

    /// <summary>Windows (DPAPI).</summary>
    Windows,

    /// <summary>macOS (Keychain).</summary>
    MacOS,

    /// <summary>iOS (Keychain).</summary>
    Ios,

    /// <summary>Desktop Linux (Secret Service, else an owner-only wrap-key file).</summary>
    Linux,

    /// <summary>Android (the head's Keystore protector, and nothing in its place).</summary>
    Android,
}

/// <summary>
/// Chooses the secret protector once per process start. A protector supplied by the platform head
/// (<see cref="SecretProtectorHost.Protector"/>) wins; otherwise Windows uses DPAPI, macOS and iOS the Keychain, and Linux the Secret Service
/// when it is reachable and the owner-only wrap-key file when it is not. Android has only the head's protector: without it the
/// choice fails, so that no key is ever kept in a file on a phone. The choice is data only: nothing here logs.
/// </summary>
internal static class SecretProtectorFactory
{
    /// <summary>The <see cref="SecretProtectorSelection.FallbackReason"/> used when Linux has no reachable Secret Service.</summary>
    internal const string LibsecretUnavailableReason = "libsecret-unavailable";

    /// <summary>The reason used on an operating system without any OS secure store support.</summary>
    internal const string NoOsStoreReason = "no-os-store";

    /// <summary>Selects the protector for the running process.</summary>
    /// <returns>The selection.</returns>
    /// <exception cref="InvalidOperationException">On Android, when the head set no protector.</exception>
    internal static SecretProtectorSelection Create()
        => Create(CurrentPlatform(), ProbeLibsecret, DefaultProtectedDataExists, SecretProtectorHost.Protector);

    private static bool ProbeLibsecret()
        => OperatingSystem.IsLinux() && LibsecretNative.IsAvailable();

    /// <summary>Selects a protector from injected inputs (tests force each branch).</summary>
    /// <param name="platform">The operating system family.</param>
    /// <param name="libsecretAvailable">Probe: is the Secret Service reachable now.</param>
    /// <param name="protectedDataExists">Returns <see langword="true"/> when data protected under a wrap key of the given key source already exists (forbids creating that key).</param>
    /// <param name="hostProtector">The protector supplied by the platform head, if any.</param>
    /// <returns>The selection.</returns>
    [SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "The platform is an injected value; the stores guard themselves with OperatingSystem checks before any native call.")]
    internal static SecretProtectorSelection Create(SecretPlatform platform, Func<bool> libsecretAvailable, Func<byte, bool> protectedDataExists, ISecretProtector? hostProtector)
    {
        ArgumentNullException.ThrowIfNull(libsecretAvailable);
        ArgumentNullException.ThrowIfNull(protectedDataExists);
        if (hostProtector is not null)
        {
            return new SecretProtectorSelection(hostProtector, hostProtector.Scheme, null) { StoreName = "host" };
        }

        switch (platform)
        {
            case SecretPlatform.Windows:
                WindowsDpapiSecretProtector dpapi = new();
                EnvelopeSecretProtector windows = new EnvelopeSecretProtector(dpapi, dpapi).WithReader(SecretScheme.WindowsDpapi, 0, dpapi);
                return new SecretProtectorSelection(windows, windows.Scheme, null) { StoreName = "dpapi" };

            case SecretPlatform.MacOS:
            case SecretPlatform.Ios:
                return WrapKey(new AppleKeychainWrapKeyStore(), WrapKeySecretProtector.OsStoreSource, protectedDataExists, "keychain", fallbackReason: null, fileReader: null);

            case SecretPlatform.Linux:
                if (libsecretAvailable())
                {
                    // A blob written by the file fallback earlier is still readable, and is rewritten under the OS key on the next write.
                    return WrapKey(new LibsecretWrapKeyStore(), WrapKeySecretProtector.OsStoreSource, protectedDataExists, "libsecret", fallbackReason: null, fileReader: new FileWrapKeyStore());
                }

                return FileFallback(protectedDataExists, LibsecretUnavailableReason);

            case SecretPlatform.Android:
                throw new InvalidOperationException("The Android head must set SecretProtectorHost.Protector before the shell starts.");

            case SecretPlatform.Other:
            default:
                return FileFallback(protectedDataExists, NoOsStoreReason);
        }
    }

    private static SecretProtectorSelection FileFallback(Func<byte, bool> protectedDataExists, string reason)
        => WrapKey(new FileWrapKeyStore(), WrapKeySecretProtector.FileSource, protectedDataExists, "file", reason, fileReader: null);

    private static SecretProtectorSelection WrapKey(IWrapKeyStore store, byte keySource, Func<byte, bool> protectedDataExists, string storeName, string? fallbackReason, IWrapKeyStore? fileReader)
    {
        WrapKeySecretProtector writer = new(store, keySource, () => protectedDataExists(keySource));
        EnvelopeSecretProtector envelope = new EnvelopeSecretProtector(writer, legacyDpapi: null).WithReader(SecretScheme.AesGcmWrapKey, keySource, writer);
        if (keySource == WrapKeySecretProtector.OsStoreSource && fileReader is not null)
        {
            _ = envelope.WithReader(SecretScheme.AesGcmWrapKey, WrapKeySecretProtector.FileSource, new WrapKeySecretProtector(fileReader, WrapKeySecretProtector.FileSource, static () => true));
        }
        else if (keySource == WrapKeySecretProtector.FileSource)
        {
            // Never decode an OS-held blob with the file key, and never create a second wrap key while the OS store is out of reach.
            _ = envelope.WithReader(SecretScheme.AesGcmWrapKey, WrapKeySecretProtector.OsStoreSource, new UnavailableOsStoreProtector());
        }

        return new SecretProtectorSelection(envelope, envelope.Scheme, fallbackReason) { StoreName = storeName };
    }

    private static SecretPlatform CurrentPlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            return SecretPlatform.Windows;
        }

        if (OperatingSystem.IsIOS())
        {
            return SecretPlatform.Ios;
        }

        if (OperatingSystem.IsMacOS())
        {
            return SecretPlatform.MacOS;
        }

        if (OperatingSystem.IsAndroid())
        {
            return SecretPlatform.Android;
        }

        return OperatingSystem.IsLinux() ? SecretPlatform.Linux : SecretPlatform.Other;
    }

    private static bool DefaultProtectedDataExists(byte keySource)
        => ProtectedDataProbe.Exists((header, firstPayloadByte) => header.Scheme == SecretScheme.AesGcmWrapKey && firstPayloadByte == keySource);

    /// <summary>Stands in for the OS store when it is out of reach: reading an OS-held blob is "retry later", never a fallback.</summary>
    private sealed class UnavailableOsStoreProtector : ISecretProtector
    {
        public SecretScheme Scheme => SecretScheme.AesGcmWrapKey;

        public byte[] Protect(byte[] plain, SecretPurpose purpose)
            => throw new SecretStoreUnavailableException("The OS secret store is not reachable.");

        public byte[] Unprotect(byte[] stored, SecretPurpose purpose, out bool needsUpgrade)
            => throw new SecretStoreUnavailableException("The OS secret store is not reachable.");
    }
}
