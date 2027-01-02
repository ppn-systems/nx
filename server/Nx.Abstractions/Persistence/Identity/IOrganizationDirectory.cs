// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// The list of organizations, for work that covers all of them: a worker reads it and then opens one tenant session per
/// organization.
/// </summary>
public interface IOrganizationDirectory
{
    /// <summary>Lists the id of every organization, in id order (global registry read).</summary>
    Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default);
}
