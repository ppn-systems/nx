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
using Xunit;
using static Nx.Web.Tests.People.MembersTestSupport;

namespace Nx.Web.Tests.People;

public sealed class MembersScreenCacheTests
{
    private static readonly Guid s_owner2 = Guid.CreateVersion7();
    private static readonly Guid s_owner3 = Guid.CreateVersion7();

    private static AdminMemberSnapshot Row(Guid id, string name, string email, MemberStatus status, string role)
        => new(id, name, email, status, false, [RoleGrantWire.Permanent(role)], 1, 1, 1);

    [Fact]
    public async Task Filter_StillMatchesAfterRowReplacedByLock()
    {
        ISocketSession client = NewClient(
            Row(Self, "Me", "me@acme.vn", MemberStatus.Active, "owner"),
            Row(Other, "Nguyễn Đức Thắng", "thang@acme.vn", MemberStatus.Active, "support"));
        _ = client.Members.SetMemberDisabledAsync(Other, true, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MembersScreen screen = await LoadedAsync(client);
        screen.Lock.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
        Assert.True(await screen.Lock.ConfirmAsync());

        screen.Query = "nguyen duc";

        MemberRow row = Assert.Single(screen.Visible);
        Assert.Equal(Other, row.MemberId);
        Assert.Equal(MemberStatus.Disabled, row.Status);
    }

    [Fact]
    public async Task CanErase_TracksActiveOwnerCountAcrossReloadAndLock()
    {
        ISocketSession client = NewClient(
            Row(Self, "Me", "me@acme.vn", MemberStatus.Active, "administrator"),
            Row(s_owner2, "Second", "second@acme.vn", MemberStatus.Active, "owner"));
        MembersScreen screen = await LoadedAsync(client);
        Assert.False(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == s_owner2)));

        IReadOnlyList<AdminMemberSnapshot> three =
        [
            Row(Self, "Me", "me@acme.vn", MemberStatus.Active, "administrator"),
            Row(s_owner2, "Second", "second@acme.vn", MemberStatus.Active, "owner"),
            Row(s_owner3, "Third", "third@acme.vn", MemberStatus.Active, "owner"),
        ];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, three)));
        await screen.LoadAsync();
        Assert.True(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == s_owner2)));

        _ = client.Members.SetMemberDisabledAsync(s_owner3, true, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        screen.Lock.Open(Assert.Single(screen.Visible, r => r.MemberId == s_owner3));
        Assert.True(await screen.Lock.ConfirmAsync());

        Assert.False(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == s_owner2)));
    }

    [Fact]
    public async Task StatusFilter_CombinedWithQuery_ReturnsIntersection()
    {
        MembersScreen screen = await LoadedAsync(NewClient(
            Row(Self, "An Active", "a1@acme.vn", MemberStatus.Active, "support"),
            Row(Other, "An Disabled", "a2@acme.vn", MemberStatus.Disabled, "support"),
            Row(s_owner2, "Binh Active", "b@acme.vn", MemberStatus.Active, "support")));

        screen.StatusFilter = MemberStatus.Active;
        screen.Query = "an";

        MemberRow row = Assert.Single(screen.Visible);
        Assert.Equal(Self, row.MemberId);
    }

    [Fact]
    public async Task WhitespaceQuery_ShowsEveryRow()
    {
        MembersScreen screen = await LoadedAsync(NewClient(
            Row(Self, "Me", "me@acme.vn", MemberStatus.Active, "owner"),
            Row(Other, "Other", "o@acme.vn", MemberStatus.Active, "support")));

        screen.Query = "   ";

        Assert.Equal(2, screen.Visible.Count);
    }
}
