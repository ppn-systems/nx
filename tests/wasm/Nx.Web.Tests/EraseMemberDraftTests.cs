// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class EraseMemberDraftTests
{
    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_owner2 = Guid.CreateVersion7();
    private static readonly Guid s_other = Guid.CreateVersion7();
    private static readonly Guid s_erased = Guid.CreateVersion7();

    private static ISocketSession NewClient()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<AdminMemberSnapshot> members =
        [
            new(s_self, "Owner", "owner@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 1000, 1, 1),
            new(s_other, "An", "An@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("support")], 2000, 2, 3),
            new(s_erased, string.Empty, string.Empty, MemberStatus.Disabled, false, [], 0, 0, 0),
        ];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        return client;
    }

    private static async Task<MembersScreen> LoadedAsync(ISocketSession client, Func<string, bool>? can = null)
    {
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, can ?? (static _ => true), static () => s_self);
        await screen.LoadAsync().ConfigureAwait(false);
        return screen;
    }

    [Theory]
    [InlineData("an@acme.vn", true)]
    [InlineData("  AN@ACME.VN  ", true)]
    [InlineData("an@acme", false)]
    [InlineData("", false)]
    public void Confirm_RequiresExactEmail_CaseInsensitive(string typed, bool expected)
    {
        EraseMemberDraft draft = new("An@acme.vn") { Confirmation = typed };

        Assert.Equal(expected, draft.IsConfirmed);
    }

    [Fact]
    public void Confirm_NeverTrue_WhenNothingExpected()
        => Assert.False(new EraseMemberDraft(string.Empty) { Confirmation = string.Empty }.IsConfirmed);

    [Fact]
    public async Task Confirm_Cleared_AfterSubmit()
    {
        ISocketSession client = NewClient();
        _ = client.Compliance.CreateDataSubjectRequestAsync(DataSubjectRequestKind.MemberErasure, s_other, Guid.Empty, "An@acme.vn", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, Guid.CreateVersion7())));
        MembersScreen screen = await LoadedAsync(client);
        screen.Erase.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        EraseMemberDraft draft = screen.Erase.Draft;
        draft.Confirmation = "an@acme.vn";

        Assert.True(await screen.Erase.ConfirmAsync());

        Assert.Equal(string.Empty, draft.Confirmation);
        Assert.Null(screen.Erase.Target);
    }

    [Fact]
    public async Task Confirm_Cleared_EvenWhenServerRefuses()
    {
        ISocketSession client = NewClient();
        _ = client.Compliance.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Conflict, Guid.Empty)));
        MembersScreen screen = await LoadedAsync(client);
        screen.Erase.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        EraseMemberDraft draft = screen.Erase.Draft;
        draft.Confirmation = "an@acme.vn";

        Assert.False(await screen.Erase.ConfirmAsync());

        Assert.Equal(string.Empty, draft.Confirmation);
        Assert.Equal("Dsr_Erase_Blocked_LegalHold", screen.Erase.ErrorKey);
    }

    [Fact]
    public async Task Submit_WithoutExactEmail_SendsNothing()
    {
        ISocketSession client = NewClient();
        MembersScreen screen = await LoadedAsync(client);
        screen.Erase.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.Erase.Draft.Confirmation = "wrong";

        Assert.False(await screen.Erase.ConfirmAsync());

        _ = await client.Compliance.DidNotReceiveWithAnyArgs().CreateDataSubjectRequestAsync(default, default, default, string.Empty, default);
    }

    [Fact]
    public async Task Erase_NotOfferedForSelfOrLastOwnerOrAlreadyErased()
    {
        MembersScreen screen = await LoadedAsync(NewClient());

        Assert.False(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == s_self)));
        Assert.False(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == s_erased)));
        Assert.False(screen.CanExport(Assert.Single(screen.Visible, r => r.MemberId == s_erased)));
        Assert.True(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == s_other)));
        Assert.True(screen.CanExport(Assert.Single(screen.Visible, r => r.MemberId == s_other)));
    }

    [Fact]
    public async Task Erase_NotOfferedForLastOwner_OfferedWhenAnotherOwnerExists()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<AdminMemberSnapshot> one =
        [
            new(s_self, "Me", "me@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("administrator")], 1, 1, 1),
            new(s_other, "Only", "only@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 1, 1, 1),
        ];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, one)));
        MembersScreen screen = await LoadedAsync(client);
        Assert.False(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == s_other)));

        IReadOnlyList<AdminMemberSnapshot> two =
        [
            .. one,
            new(s_owner2, "Second", "second@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 1, 1, 1),
        ];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, two)));
        await screen.LoadAsync();
        Assert.True(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == s_other)));
    }

    [Fact]
    public async Task Actions_HiddenWithoutPermissions()
    {
        MembersScreen screen = await LoadedAsync(NewClient(), static node => node != AdminPermissions.EraseMember && node != AdminPermissions.ExportMember);
        MemberRow other = Assert.Single(screen.Visible, r => r.MemberId == s_other);

        Assert.False(screen.CanErase(other));
        Assert.False(screen.CanExport(other));
    }

    [Fact]
    public void NavItem_HiddenWithoutPermissions()
    {
        Assert.DoesNotContain(NavItem.For(static node => node == AdminPermissions.MemberRead), i => i.Href == "data-requests");
        Assert.Contains(NavItem.For(static node => node == AdminPermissions.ExportMember), i => i.Href == "data-requests");
        Assert.Contains(NavItem.For(static node => node == AdminPermissions.EraseMember), i => i.Href == "data-requests");
    }
}
