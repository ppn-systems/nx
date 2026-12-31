// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>The form of one section of a record, in memory only.</summary>
/// <typeparam name="T">The section as the server reads and writes it.</typeparam>
public sealed class StaffSectionForm<T>
    where T : class
{
    internal StaffSectionForm(T stored, long version)
    {
        this.Opened = stored;
        this.Draft = stored;
        this.Version = version;
    }

    /// <summary>Gets or sets what is typed.</summary>
    public T Draft { get; set; }

    /// <summary>Gets the stored values the form stands on.</summary>
    public T Opened { get; internal set; }

    /// <summary>Gets the stored values after somebody else changed this section, or null.</summary>
    public T? Present { get; internal set; }

    /// <summary>Gets the version the next save names.</summary>
    public long Version { get; internal set; }
}
