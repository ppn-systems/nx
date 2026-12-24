// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using NSubstitute;
using Xunit;

namespace Nx.Web.Tests;

public sealed class MembersAdminScreenTests
{
    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_other = Guid.CreateVersion7();

    private static ISocketSession NewClient()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<AdminMemberSnapshot> members =
        [
            new(s_self, "Owner", "owner@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 1000, 1, 1),
            new(s_other, "An", "an@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("support")], 2000, 2, 3),
        ];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        return client;
    }

    private static async Task<MembersScreen> LoadedAsync(ISocketSession client)
    {
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true, static () => s_self);
        await screen.LoadAsync().ConfigureAwait(false);
        return screen;
    }

    [Fact]
    public async Task OwnRow_HasNoLockEditOrResetActions()
    {
        MembersScreen screen = await LoadedAsync(NewClient());
        MemberRow own = Assert.Single(screen.Visible, r => r.MemberId == s_self);
        MemberRow other = Assert.Single(screen.Visible, r => r.MemberId == s_other);

        Assert.False(screen.CanLock(own));
        Assert.False(screen.CanEdit(own));
        Assert.True(screen.CanLock(other));
        Assert.True(screen.CanEdit(other));
    }

    [Fact]
    public async Task Lock_Ok_UpdatesRowStatus()
    {
        ISocketSession client = NewClient();
        _ = client.Members.SetMemberDisabledAsync(s_other, true, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MembersScreen screen = await LoadedAsync(client);
        screen.Lock.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));

        bool ok = await screen.Lock.ConfirmAsync();

        Assert.True(ok);
        Assert.Null(screen.Lock.Target);
        Assert.Equal(MemberStatus.Disabled, Assert.Single(screen.Visible, r => r.MemberId == s_other).Status);
        Assert.Equal("Members_Status_Disabled", Assert.Single(screen.Visible, r => r.MemberId == s_other).StatusKey);
    }

    [Fact]
    public async Task Lock_Conflict_ShowsLastOwnerMessage()
    {
        ISocketSession client = NewClient();
        _ = client.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Conflict));
        MembersScreen screen = await LoadedAsync(client);
        screen.Lock.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));

        bool ok = await screen.Lock.ConfirmAsync();

        Assert.False(ok);
        Assert.NotNull(screen.Lock.Target);
        Assert.Equal("MemberAdmin_Error_LastOwner", screen.Lock.ErrorKey);
        Assert.Equal(MemberStatus.Active, Assert.Single(screen.Visible, r => r.MemberId == s_other).Status);
    }

    [Fact]
    public async Task Edit_Conflict_ShowsEmailInUse()
    {
        ISocketSession client = NewClient();
        _ = client.Members.UpdateMemberByAdminAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Conflict));
        MembersScreen screen = await LoadedAsync(client);
        screen.Edit.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.Edit.Draft.Email = "owner@acme.vn";

        bool ok = await screen.Edit.SubmitAsync();

        Assert.False(ok);
        Assert.NotNull(screen.Edit.Target);
        Assert.Equal("MemberAdmin_Error_EmailInUse", screen.Edit.ErrorKey);
        _ = await client.Members.Received(1).UpdateMemberByAdminAsync(s_other, string.Empty, "owner@acme.vn", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("  Ann ", "an@acme.vn", "Ann", "")]
    [InlineData("An", "ann@acme.vn", "", "ann@acme.vn")]
    public async Task Edit_SendsOnlyTheFieldThatWasChanged(string typedName, string typedEmail, string sentName, string sentEmail)
    {
        ArgumentNullException.ThrowIfNull(typedName);
        ISocketSession client = NewClient();
        _ = client.Members.UpdateMemberByAdminAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MembersScreen screen = await LoadedAsync(client);
        screen.Edit.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.Edit.Draft.DisplayName = typedName;
        screen.Edit.Draft.Email = typedEmail;

        Assert.True(await screen.Edit.SubmitAsync());

        _ = await client.Members.Received(1).UpdateMemberByAdminAsync(s_other, sentName, sentEmail, Arg.Any<CancellationToken>());
        MemberRow row = Assert.Single(screen.Visible, r => r.MemberId == s_other);
        Assert.Equal((typedName.Trim(), typedEmail), (row.DisplayName, row.Email));
    }

    [Fact]
    public async Task Edit_WithNothingChanged_SendsNothing_AndCloses()
    {
        ISocketSession client = NewClient();
        MembersScreen screen = await LoadedAsync(client);
        screen.Edit.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));

        Assert.True(await screen.Edit.SubmitAsync());

        Assert.Null(screen.Edit.Target);
        _ = await client.Members.DidNotReceive().UpdateMemberByAdminAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("", "ann@acme.vn")]
    [InlineData("Ann", " ")]
    public async Task Edit_AClearedField_IsRefused_NotSentAsUnchanged(string typedName, string typedEmail)
    {
        ISocketSession client = NewClient();
        MembersScreen screen = await LoadedAsync(client);
        screen.Edit.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.Edit.Draft.DisplayName = typedName;
        screen.Edit.Draft.Email = typedEmail;

        Assert.False(await screen.Edit.SubmitAsync());

        Assert.NotNull(screen.Edit.Target);
        Assert.NotNull(screen.Edit.ErrorKey);
        _ = await client.Members.DidNotReceive().UpdateMemberByAdminAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResetPassword_Mismatch_DoesNotSend()
    {
        ISocketSession client = NewClient();
        MembersScreen screen = await LoadedAsync(client);
        screen.Reset.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.Reset.Password = "New-Pass-123";
        screen.Reset.PasswordRepeat = "New-Pass-124";

        bool ok = await screen.Reset.SubmitAsync();

        Assert.False(ok);
        Assert.Equal("MemberAdmin_Error_Mismatch", screen.Reset.ErrorKey);
        _ = await client.Members.DidNotReceive().ResetMemberPasswordAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResetPassword_AfterCall_ClearsFields()
    {
        ISocketSession client = NewClient();
        _ = client.Members.ResetMemberPasswordAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new PasswordWriteSnapshot(OpStatus.Forbidden)));
        MembersScreen screen = await LoadedAsync(client);
        screen.Reset.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.Reset.Password = "New-Pass-123";
        screen.Reset.PasswordRepeat = "New-Pass-123";

        bool ok = await screen.Reset.SubmitAsync();

        Assert.False(ok);
        Assert.Equal(string.Empty, screen.Reset.Password);
        Assert.Equal(string.Empty, screen.Reset.PasswordRepeat);
        Assert.Equal("Error_Forbidden", screen.Reset.ErrorKey);
        _ = await client.Members.Received(1).ResetMemberPasswordAsync(s_other, "New-Pass-123", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResetPassword_TooShortForTheOrganization_NamesTheNeededLength()
    {
        ISocketSession client = NewClient();
        _ = client.Members.ResetMemberPasswordAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new PasswordWriteSnapshot(OpStatus.Invalid, 16)));
        MembersScreen screen = await LoadedAsync(client);
        screen.Reset.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.Reset.Password = "New-Pass-123";
        screen.Reset.PasswordRepeat = "New-Pass-123";

        bool ok = await screen.Reset.SubmitAsync();

        Assert.False(ok);
        Assert.Equal(("Error_PasswordTooShort", 16), (screen.Reset.ErrorKey, screen.Reset.MinPasswordLength));
    }

    [Fact]
    public async Task WithoutMemberRead_UsesBasicList()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<OrganizationMemberSnapshot> basic = [new(s_other, "An", "an@acme.vn")];
        FakeDirectory.Serve(client.Members, basic);
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static node => node != AdminPermissions.MemberRead, static () => s_self);

        await screen.LoadAsync();

        Assert.False(screen.IsAdminList);
        MemberRow row = Assert.Single(screen.Visible);
        Assert.Null(row.Status);
        Assert.False(screen.CanLock(row));
        Assert.False(screen.CanEdit(row));
        _ = await client.Members.DidNotReceive().ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StatusFilter_ShowsOnlyThatStatus()
    {
        MembersScreen screen = await LoadedAsync(NewClient());

        screen.StatusFilter = MemberStatus.Disabled;
        Assert.Empty(screen.Visible);

        screen.StatusFilter = MemberStatus.Active;
        Assert.Equal(2, screen.Visible.Count);
    }
}
