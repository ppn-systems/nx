// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Contacts.Abstractions;

/// <summary>The colleagues of the organization, found and named.</summary>
public interface IMemberDirectoryWorkspaceSession
{
    /// <summary>
    /// Returns one page of active colleagues whose name or email matches <paramref name="query"/>, ignoring case and
    /// accents; an empty query matches everyone, and no cursor asks for the first page.
    /// </summary>
    Task<MemberSearchPage> SearchOrganizationMembersAsync(
        string query,
        MemberSearchCursor? after = null,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the names of <paramref name="memberIds"/>, asking the server for the ones not known yet. A member that
    /// could not be named is absent from the result.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> ResolveMemberNamesAsync(
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default);
}
