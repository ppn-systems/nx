// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Security;

/// <summary>
/// Native AOT-safe password hashing and constant-time verification contract.
/// </summary>
public interface IPasswordHasher
{
    /// <summary>Hashes a plaintext password into a versioned encoded representation.</summary>
    string HashPassword(string password);

    /// <summary>Verifies <paramref name="password"/> against <paramref name="encodedHash"/> in constant time.</summary>
    bool VerifyPassword(string password, string encodedHash);
}
