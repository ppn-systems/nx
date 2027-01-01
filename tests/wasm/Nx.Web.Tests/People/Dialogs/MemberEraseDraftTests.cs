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
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.People.Dialogs;
using Nx.Web.ViewModels.Session;
using Xunit;
using static Nx.Web.Tests.People.MembersTestSupport;

namespace Nx.Web.Tests.People.Dialogs;

public sealed class MemberEraseDraftTests
{
    private static readonly Guid s_owner2 = Guid.CreateVersion7();
    private static readonly Guid s_erased = Guid.CreateVersion7();

    private static ISocketSession ErasableClient()
        => NewClient(
            Owner,
            new(Other, "An", "An@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("support")], 2000, 2, 3),
            new(s_erased, string.Empty, string.Empty, MemberStatus.Disabled, false, [], 0, 0, 0));

    [Theory]
    [InlineData("an@acme.vn", true)]
    [InlineData("  AN@ACME.VN  ", true)]
    [InlineData("an@acme", false)]
    [InlineData("", false)]
    public void Confirm_RequiresExactEmail_CaseInsensitive(string typed, bool expected)
    {
        MemberEraseDraft draft = new("An@acme.vn") { Confirmation = typed };

        Assert.Equal(expected, draft.IsConfirmed);
    }

    [Fact]
    public void Confirm_NeverTrue_WhenNothingExpected()
        => Assert.False(new MemberEraseDraft(string.Empty) { Confirmation = string.Empty }.IsConfirmed);

    [Fact]
    public async Task Confirm_Cleared_AfterSubmit()
    {
        ISocketSession client = ErasableClient();
        _ = client.Compliance.CreateDataSubjectRequestAsync(DataSubjectRequestKind.MemberErasure, Other, Guid.Empty, "An@acme.vn", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, Guid.CreateVersion7())));
        MembersScreen screen = await LoadedAsync(client);
        screen.Erase.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
        MemberEraseDraft draft = screen.Erase.Draft;
        draft.Confirmation = "an@acme.vn";

        Assert.True(await screen.Erase.ConfirmAsync());

        Assert.Equal(string.Empty, draft.Confirmation);
        Assert.Null(screen.Erase.Target);
    }

    [Fact]
    public async Task Confirm_Cleared_EvenWhenServerRefuses()
    {
        ISocketSession client = ErasableClient();
        _ = client.Compliance.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Conflict, Guid.Empty)));
        MembersScreen screen = await LoadedAsync(client);
        screen.Erase.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
        MemberEraseDraft draft = screen.Erase.Draft;
        draft.Confirmation = "an@acme.vn";

        Assert.False(await screen.Erase.ConfirmAsync());

        Assert.Equal(string.Empty, draft.Confirmation);
        Assert.Equal("Dsr_Erase_Blocked_LegalHold", screen.Erase.ErrorKey);
    }

    [Fact]
    public async Task Submit_WithoutExactEmail_SendsNothing()
    {
        ISocketSession client = ErasableClient();
        MembersScreen screen = await LoadedAsync(client);
        screen.Erase.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
        screen.Erase.Draft.Confirmation = "wrong";

        Assert.False(await screen.Erase.ConfirmAsync());

        _ = await client.Compliance.DidNotReceiveWithAnyArgs().CreateDataSubjectRequestAsync(default, default, default, string.Empty, default);
    }

    [Fact]
    public async Task Erase_NotOfferedForSelfOrLastOwnerOrAlreadyErased()
    {
        MembersScreen screen = await LoadedAsync(ErasableClient());

        Assert.False(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == Self)));
        Assert.False(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == s_erased)));
        Assert.False(screen.CanExport(Assert.Single(screen.Visible, r => r.MemberId == s_erased)));
        Assert.True(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == Other)));
        Assert.True(screen.CanExport(Assert.Single(screen.Visible, r => r.MemberId == Other)));
    }

    [Fact]
    public async Task Erase_NotOfferedForLastOwner_OfferedWhenAnotherOwnerExists()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<AdminMemberSnapshot> one =
        [
            new(Self, "Me", "me@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("administrator")], 1, 1, 1),
            new(Other, "Only", "only@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 1, 1, 1),
        ];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, one)));
        MembersScreen screen = await LoadedAsync(client);
        Assert.False(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == Other)));

        IReadOnlyList<AdminMemberSnapshot> two =
        [
            .. one,
            new(s_owner2, "Second", "second@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 1, 1, 1),
        ];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, two)));
        await screen.LoadAsync();
        Assert.True(screen.CanErase(Assert.Single(screen.Visible, r => r.MemberId == Other)));
    }

    [Fact]
    public async Task Actions_HiddenWithoutPermissions()
    {
        MembersScreen screen = await LoadedAsync(ErasableClient(), static node => node != AdminPermissions.EraseMember && node != AdminPermissions.ExportMember);
        MemberRow other = Assert.Single(screen.Visible, r => r.MemberId == Other);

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
