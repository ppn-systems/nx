// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Identifiers;

/// <summary>
/// Generates globally unique, time-ordered identifiers for Nx entities and correlation IDs.
/// </summary>
public interface IIdGenerator
{
    /// <summary>Generates a new identifier.</summary>
    Guid NewId();
}
