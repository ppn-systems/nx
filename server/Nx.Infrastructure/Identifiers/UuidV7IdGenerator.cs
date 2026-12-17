// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Abstractions.Identifiers;

namespace Nx.Infrastructure.Identifiers;

/// <summary>
/// Production <see cref="IIdGenerator"/> producing RFC 9562 UUIDv7 identifiers.
/// </summary>
public sealed class UuidV7IdGenerator : IIdGenerator
{
    /// <inheritdoc />
    public Guid NewId() => Guid.CreateVersion7();
}
