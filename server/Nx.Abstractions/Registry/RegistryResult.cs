// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Registry;

/// <summary>
/// Discriminated outcome for <see cref="ITenantRegistry"/> calls without throwing on expected failures.
/// </summary>
/// <typeparam name="T">Success payload type.</typeparam>
public sealed record RegistryResult<T>
{
    /// <summary>Initializes a new <see cref="RegistryResult{T}"/> instance.</summary>
    public RegistryResult(T? value, RegistryError? error)
    {
        this.Value = value;
        this.Error = error;
    }

    /// <summary>Gets the value when <see cref="IsSuccess"/> is <see langword="true"/>.</summary>
    public T? Value { get; }

    /// <summary>Gets the error when <see cref="IsSuccess"/> is <see langword="false"/>.</summary>
    public RegistryError? Error { get; }

    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsSuccess => this.Error is null && this.Value is not null;
}
