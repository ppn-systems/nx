// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Codec.Options;
using Nalix.Codec.Security.Hashing;
using Nalix.Environment.Configuration;
using Nx.Abstractions.Security;

namespace Nx.Infrastructure.Security;

/// <summary>
/// Nalix PBKDF2-HMAC-Keccak256 password hasher (<see cref="Pbkdf2.Encoded"/>) with zero BCL crypto dependency.
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    /// <summary>Default PBKDF2 iteration count tuned for responsive server authentication.</summary>
    public const int DefaultIterations = 100_000;

    private readonly int _iterations;

    /// <summary>Initializes a new <see cref="Pbkdf2PasswordHasher"/>.</summary>
    public Pbkdf2PasswordHasher(int iterations = DefaultIterations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1_000);
        _iterations = iterations;
        SecurityOptions security = ConfigurationManager.Instance.Get<SecurityOptions>();
        security.Pbkdf2Iterations = _iterations;
        ConfigurationManager.Instance.MarkManuallyConfigured<SecurityOptions>();
    }

    /// <inheritdoc />
    public string HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        SecurityOptions security = ConfigurationManager.Instance.Get<SecurityOptions>();
        security.Pbkdf2Iterations = _iterations;
        return Pbkdf2.Encoded.Hash(password);
    }

    /// <inheritdoc />
    public bool VerifyPassword(string password, string encodedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(encodedHash))
        {
            return false;
        }

        return Pbkdf2.Encoded.Verify(password, encodedHash);
    }
}
