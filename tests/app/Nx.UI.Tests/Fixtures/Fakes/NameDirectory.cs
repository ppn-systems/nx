// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>
/// The one request the name directory lists the organization with: a search for everybody in one page of the largest
/// size. A picker's search has a smaller page, so stubs and counts made here do not see it.
/// </summary>
internal static class NameDirectory
{
    public static Task<MemberSearchSnapshot> DirectoryPageAsync(this IMemberSocketClient members)
        => members.SearchOrganizationMembersAsync(
            Arg.Is(string.Empty),
            Arg.Is(MemberSearchSnapshot.MaxPageSize),
            Arg.Any<string>(),
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());

    public static MemberSearchSnapshot Page(OpStatus status, IReadOnlyList<OrganizationMemberSnapshot> members)
        => new(status, members, false, string.Empty, Guid.Empty);

    public static MemberSearchSnapshot Page((OpStatus Status, IReadOnlyList<OrganizationMemberSnapshot> Members) reply)
        => Page(reply.Status, reply.Members);
}
