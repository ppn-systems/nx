// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

#pragma warning disable IDE0130 // Client interfaces must live in an *.Abstractions namespace (architecture rule); the file stays beside its implementations.
namespace Nx.Shell.Platform.Protection.Abstractions.Abstractions;
#pragma warning restore IDE0130

/// <summary>The calls on the one Keystore entry that holds the wrap key. Every member may throw what the platform throws.</summary>
/// <typeparam name="TKey">The platform's key.</typeparam>
public interface IKeystoreAccess<TKey>
    where TKey : class
{
    /// <summary>Gets the API level of the device.</summary>
    int ApiLevel { get; }

    /// <summary>Asks for the key.</summary>
    /// <returns>The key, or <see langword="null"/> when the platform gives none.</returns>
    /// <exception cref="InvalidCastException">Something that is not a secret key is under the alias.</exception>
    TKey? GetKey();

    /// <summary>Whether something is under the alias. <see langword="false"/> can also mean that the Keystore did not answer.</summary>
    /// <returns>Whether an entry was seen.</returns>
    bool ContainsAlias();

    /// <summary>Makes the key, over whatever is under the alias.</summary>
    /// <returns>The new key.</returns>
    TKey Generate();

    /// <summary>Removes the entry.</summary>
    void Delete();

    /// <summary>Encrypts with the key.</summary>
    /// <param name="key">The key.</param>
    /// <param name="plain">The bytes.</param>
    /// <param name="associatedData">What is authenticated with them.</param>
    /// <returns>The payload: IV, then ciphertext and tag.</returns>
    byte[] Encrypt(TKey key, byte[] plain, byte[] associatedData);

    /// <summary>Decrypts a payload that <see cref="Encrypt"/> made.</summary>
    /// <param name="key">The key.</param>
    /// <param name="payload">IV, then ciphertext and tag.</param>
    /// <param name="associatedData">What was authenticated with them.</param>
    /// <returns>The bytes.</returns>
    byte[] Decrypt(TKey key, byte[] payload, byte[] associatedData);

    /// <summary>Turns a platform exception into plain values.</summary>
    /// <param name="exception">What was thrown.</param>
    /// <returns>The values, or <see langword="null"/> when it is not a Keystore failure.</returns>
    KeystoreFault? Read(Exception exception);
}
