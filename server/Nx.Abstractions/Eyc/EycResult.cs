// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Discriminated outcome for <see cref="IEycRegistry"/> calls without throwing on expected failures.
/// </summary>
/// <typeparam name="T">Success payload type.</typeparam>
public sealed record EycResult<T>
{
    /// <summary>Initializes a new <see cref="EycResult{T}"/> instance.</summary>
    public EycResult(T? value, EycError? error)
    {
        this.Value = value;
        this.Error = error;
    }

    /// <summary>Gets the value when <see cref="IsSuccess"/> is <see langword="true"/>.</summary>
    public T? Value { get; }

    /// <summary>Gets the error when <see cref="IsSuccess"/> is <see langword="false"/>.</summary>
    public EycError? Error { get; }

    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsSuccess => this.Error is null && this.Value is not null;
}
