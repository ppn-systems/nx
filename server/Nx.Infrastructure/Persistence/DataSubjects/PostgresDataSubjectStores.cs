// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Npgsql;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>Composition holder for the segregated data-subject stores, all built from one <see cref="NpgsqlDataSource"/>.</summary>
public sealed class PostgresDataSubjectStores
{
    /// <summary>Initializes the stores over <paramref name="dataSource"/>.</summary>
    public PostgresDataSubjectStores(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        this.Requests = new PostgresDataSubjectRequestStore(dataSource);
        this.State = new PostgresDataSubjectStateReader(dataSource);
        this.Exports = new PostgresDataSubjectExportReader(dataSource);
        this.Erasure = new PostgresDataSubjectErasureStore(dataSource);
    }

    /// <summary>Gets the request queue store.</summary>
    public PostgresDataSubjectRequestStore Requests { get; }

    /// <summary>Gets the subject state reader.</summary>
    public PostgresDataSubjectStateReader State { get; }

    /// <summary>Gets the export reader.</summary>
    public PostgresDataSubjectExportReader Exports { get; }

    /// <summary>Gets the erasure store.</summary>
    public PostgresDataSubjectErasureStore Erasure { get; }
}
