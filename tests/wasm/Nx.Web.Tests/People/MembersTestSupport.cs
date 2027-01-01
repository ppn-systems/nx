// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.People;

namespace Nx.Web.Tests.People;

/// <summary>The signed-in owner, one other member and a loaded <see cref="MembersScreen"/>.</summary>
internal static class MembersTestSupport
{
    public static Guid Self { get; } = Guid.CreateVersion7();

    public static Guid Other { get; } = Guid.CreateVersion7();

    public static AdminMemberSnapshot Owner { get; } =
        new(Self, "Owner", "owner@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 1000, 1, 1);

    public static ISocketSession NewClient(params AdminMemberSnapshot[] rows)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<AdminMemberSnapshot> list = rows;
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, list)));
        return client;
    }

    public static ISocketSession OwnerAndAn()
        => NewClient(Owner, new(Other, "An", "an@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("support")], 2000, 2, 3));

    public static async Task<MembersScreen> LoadedAsync(ISocketSession client, Func<string, bool>? can = null)
    {
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, can ?? (static _ => true), static () => Self);
        await screen.LoadAsync().ConfigureAwait(true);
        return screen;
    }
}
