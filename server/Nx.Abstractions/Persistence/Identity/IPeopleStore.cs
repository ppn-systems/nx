// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>Reading of the list of people: its pages and its counts.</summary>
public interface IPeopleStore
{
    /// <summary>Lists one page of people, records and the accounts without one, by name.</summary>
    Task<PeoplePage> ListPeopleAsync(OrganizationId organizationId, PeopleFilter filter, CancellationToken ct = default);
}
