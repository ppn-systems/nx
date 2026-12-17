// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Factory helpers for creating <see cref="EycResult{T}"/> outcomes.
/// </summary>
public static class EycResult
{
    /// <summary>Creates a successful <see cref="EycResult{T}"/>.</summary>
    public static EycResult<T> Success<T>(T value) => new(value, null);

    /// <summary>Creates a failed <see cref="EycResult{T}"/>.</summary>
    public static EycResult<T> Failure<T>(EycError error) => new(default, error);
}
