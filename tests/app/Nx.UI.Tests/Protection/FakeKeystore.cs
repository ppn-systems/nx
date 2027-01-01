// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using Nx.Shell.Platform.Protection;
using Nx.Shell.Platform.Protection.Abstractions.Abstractions;

namespace Nx.UI.Tests.Protection;

/// <summary>What <see cref="FakeKeystore"/> throws: a failure that already is its plain values.</summary>
internal sealed class FakeKeystoreException(KeystoreFault fault) : Exception("secret-inner-text")
{
    public KeystoreFault Fault { get; } = fault;
}

/// <summary>
/// One Keystore entry, which outlives the protectors made over it as the device's does outlive the app's processes. It answers
/// as AndroidKeyStore does: on a device before Android 12 a Keystore that does not answer looks like one without the key.
/// </summary>
internal sealed class FakeKeystore : IKeystoreAccess<byte[]>
{
    private const int IvLength = 12;
    private const int TagLength = 16;

    public int ApiLevel { get; set; } = 34;

    /// <summary>Gets or sets the key under the alias.</summary>
    public byte[]? Entry { get; set; }

    /// <summary>Gets or sets a value indicating whether something that is not a secret key is under the alias.</summary>
    public bool CertificateOnly { get; set; }

    /// <summary>Gets or sets a value indicating whether the key under the alias is not a secret key to the platform.</summary>
    public bool NotASecretKey { get; set; }

    /// <summary>Gets or sets what <see cref="GetKey"/> throws.</summary>
    public KeystoreFault? GetKeyFails { get; set; }

    /// <summary>Gets or sets what <see cref="Encrypt"/> throws.</summary>
    public KeystoreFault? EncryptFails { get; set; }

    /// <summary>Gets or sets what <see cref="Decrypt"/> throws.</summary>
    public KeystoreFault? DecryptFails { get; set; }

    /// <summary>Gets or sets a value indicating whether the service is unreachable for lookups.</summary>
    public bool Silent { get; set; }

    public int Generated { get; private set; }

    public int Deleted { get; private set; }

    public byte[]? GetKey()
    {
        if (this.NotASecretKey)
        {
            throw new InvalidCastException("secret-inner-text");
        }

        if (this.Silent)
        {
            // Android 7 to 11: getKey asks "is it there" first, and that answers no.
            return this.ApiLevel < 31 ? null : throw new FakeKeystoreException(new KeystoreFault(KeystoreError.UnrecoverableKey, HasCause: true, Code: 4));
        }

        return this.GetKeyFails is KeystoreFault fault ? throw new FakeKeystoreException(fault)
            : this.CertificateOnly ? null
            : this.Entry;
    }

    public bool ContainsAlias() => !this.Silent && (this.CertificateOnly || this.Entry is not null);

    public byte[] Generate()
    {
        this.Generated++;
        this.CertificateOnly = false;

        // A new key is a sound one: whatever was wrong was wrong with the entry it replaces.
        this.GetKeyFails = null;
        this.EncryptFails = null;
        this.DecryptFails = null;
        return this.Entry = RandomNumberGenerator.GetBytes(32);
    }

    public void Delete()
    {
        this.Deleted++;
        this.Entry = null;
        this.GetKeyFails = null;
    }

    public byte[] Encrypt(byte[] key, byte[] plain, byte[] associatedData)
    {
        if (this.EncryptFails is KeystoreFault fault)
        {
            throw new FakeKeystoreException(fault);
        }

        byte[] payload = new byte[IvLength + plain.Length + TagLength];
        RandomNumberGenerator.Fill(payload.AsSpan(0, IvLength));
        using AesGcm aes = new(key, TagLength);
        aes.Encrypt(payload.AsSpan(0, IvLength), plain, payload.AsSpan(IvLength, plain.Length), payload.AsSpan(IvLength + plain.Length), associatedData);
        return payload;
    }

    public byte[] Decrypt(byte[] key, byte[] payload, byte[] associatedData)
    {
        if (this.DecryptFails is KeystoreFault fault)
        {
            throw new FakeKeystoreException(fault);
        }

        byte[] plain = new byte[payload.Length - IvLength - TagLength];
        using AesGcm aes = new(key, TagLength);
        try
        {
            aes.Decrypt(payload.AsSpan(0, IvLength), payload.AsSpan(IvLength, plain.Length), payload.AsSpan(IvLength + plain.Length), plain, associatedData);
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new FakeKeystoreException(new KeystoreFault(KeystoreError.BadTag));
        }

        return plain;
    }

    public KeystoreFault? Read(Exception exception) => (exception as FakeKeystoreException)?.Fault;
}
