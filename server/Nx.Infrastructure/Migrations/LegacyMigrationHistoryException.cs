// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Infrastructure.Migrations;

/// <summary>
/// Thrown when <c>schema_migrations</c> records migrations but not the baseline script: the database was created by the
/// pre-baseline scripts and cannot be upgraded in place. Nothing in the database is modified.
/// </summary>
public sealed class LegacyMigrationHistoryException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="LegacyMigrationHistoryException"/> class.</summary>
    /// <param name="message">The error message.</param>
    public LegacyMigrationHistoryException(string message)
        : base(message)
    {
    }
}
