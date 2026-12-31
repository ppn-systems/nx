// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens.People.Bulk;

/// <summary>How one line of a bulk run ended.</summary>
public enum BulkState
{
    /// <summary>Still waiting.</summary>
    Pending = 0,

    /// <summary>The server accepted it.</summary>
    Done = 1,

    /// <summary>The server refused it.</summary>
    Refused = 2,

    /// <summary>A request went out and no answer says what became of it.</summary>
    Unsure = 3,

    /// <summary>No request was sent.</summary>
    NotTried = 4,
}

/// <summary>One account of a bulk run.</summary>
public sealed class BulkItem
{
    /// <summary>Gets the member id, or empty for an account that does not exist yet.</summary>
    public Guid MemberId { get; init; }

    /// <summary>Gets the display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the e-mail.</summary>
    public string Email { get; init; } = string.Empty;

    /// <summary>Gets how the line ended.</summary>
    public BulkState State { get; internal set; }

    /// <summary>Gets the localization key of why it did not end as done, or null.</summary>
    public string? ReasonKey { get; internal set; }
}
