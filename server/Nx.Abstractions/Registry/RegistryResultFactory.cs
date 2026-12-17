// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Registry;

/// <summary>
/// Factory helpers for creating <see cref="RegistryResult{T}"/> outcomes.
/// </summary>
public static class RegistryResult
{
    /// <summary>Creates a successful <see cref="RegistryResult{T}"/>.</summary>
    public static RegistryResult<T> Success<T>(T value) => new(value, null);

    /// <summary>Creates a failed <see cref="RegistryResult{T}"/>.</summary>
    public static RegistryResult<T> Failure<T>(RegistryError error) => new(default, error);
}
