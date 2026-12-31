// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Application.Identity.Organizations;

/// <summary>Result of <see cref="ServerBootstrapService.AddOwnerAsync"/>.</summary>
public enum AddOwnerOutcome
{
    /// <summary>The owner account was created.</summary>
    Added = 0,

    /// <summary>No organization has the slug; nothing was written.</summary>
    UnknownOrganization = 1,

    /// <summary>A member of the organization already has the email; nothing was written.</summary>
    EmailTaken = 2,
}
