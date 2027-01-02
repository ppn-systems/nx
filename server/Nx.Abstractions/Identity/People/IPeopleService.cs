// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;

namespace Nx.Abstractions.Identity.People;

/// <summary>The people of the caller's organization.</summary>
public interface IPeopleService
{
    /// <summary>Lists one page of people.</summary>
    Task<PeopleOutcome> ListPeopleAsync(RequestContext context, PeopleQuery query, CancellationToken ct = default);
}
