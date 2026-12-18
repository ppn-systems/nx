// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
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

    private static IIdentitySocketClient NewClient()
    {
        IIdentitySocketClient client = Substitute.For<IIdentitySocketClient>();
        IReadOnlyList<AdminMemberSnapshot> members =
        [
            new(s_self, "Owner", "owner@acme.vn", MemberStatus.Active, false, ["owner"], 1000, 1, 1),
            new(s_other, "An", "an@acme.vn", MemberStatus.Active, false, ["support"], 2000, 2, 3),
        ];
        _ = client.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        return client;
    }

    private static async Task<MembersScreen> LoadedAsync(IIdentitySocketClient client)
    {
        MembersScreen screen = new(() => client, static _ => true, static () => s_self);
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
        IIdentitySocketClient client = NewClient();
        _ = client.SetMemberDisabledAsync(s_other, true, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MembersScreen screen = await LoadedAsync(client);
        screen.OpenLock(Assert.Single(screen.Visible, r => r.MemberId == s_other));

        bool ok = await screen.ConfirmLockAsync();

        Assert.True(ok);
        Assert.Null(screen.LockTarget);
        Assert.Equal(MemberStatus.Disabled, Assert.Single(screen.Visible, r => r.MemberId == s_other).Status);
        Assert.Equal("Members_Status_Disabled", Assert.Single(screen.Visible, r => r.MemberId == s_other).StatusKey);
    }

    [Fact]
    public async Task Lock_Conflict_ShowsLastOwnerMessage()
    {
        IIdentitySocketClient client = NewClient();
        _ = client.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Conflict));
        MembersScreen screen = await LoadedAsync(client);
        screen.OpenLock(Assert.Single(screen.Visible, r => r.MemberId == s_other));

        bool ok = await screen.ConfirmLockAsync();

        Assert.False(ok);
        Assert.NotNull(screen.LockTarget);
        Assert.Equal("MemberAdmin_Error_LastOwner", screen.LockErrorKey);
        Assert.Equal(MemberStatus.Active, Assert.Single(screen.Visible, r => r.MemberId == s_other).Status);
    }

    [Fact]
    public async Task Edit_Conflict_ShowsEmailInUse()
    {
        IIdentitySocketClient client = NewClient();
        _ = client.UpdateMemberByAdminAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Conflict));
        MembersScreen screen = await LoadedAsync(client);
        screen.OpenEdit(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.EditDraft.Email = "owner@acme.vn";

        bool ok = await screen.SubmitEditAsync();

        Assert.False(ok);
        Assert.NotNull(screen.EditTarget);
        Assert.Equal("MemberAdmin_Error_EmailInUse", screen.EditErrorKey);
        _ = await client.Received(1).UpdateMemberByAdminAsync(s_other, "An", "owner@acme.vn", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResetPassword_Mismatch_DoesNotSend()
    {
        IIdentitySocketClient client = NewClient();
        MembersScreen screen = await LoadedAsync(client);
        screen.OpenReset(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.ResetPassword = "New-Pass-123";
        screen.ResetPasswordRepeat = "New-Pass-124";

        bool ok = await screen.SubmitResetAsync();

        Assert.False(ok);
        Assert.Equal("MemberAdmin_Error_Mismatch", screen.ResetErrorKey);
        _ = await client.DidNotReceive().ResetMemberPasswordAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResetPassword_AfterCall_ClearsFields()
    {
        IIdentitySocketClient client = NewClient();
        _ = client.ResetMemberPasswordAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
        MembersScreen screen = await LoadedAsync(client);
        screen.OpenReset(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.ResetPassword = "New-Pass-123";
        screen.ResetPasswordRepeat = "New-Pass-123";

        bool ok = await screen.SubmitResetAsync();

        Assert.False(ok);
        Assert.Equal(string.Empty, screen.ResetPassword);
        Assert.Equal(string.Empty, screen.ResetPasswordRepeat);
        Assert.Equal("Error_Forbidden", screen.ResetErrorKey);
        _ = await client.Received(1).ResetMemberPasswordAsync(s_other, "New-Pass-123", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutMemberRead_UsesBasicList()
    {
        IIdentitySocketClient client = Substitute.For<IIdentitySocketClient>();
        IReadOnlyList<OrganizationMemberSnapshot> basic = [new(s_other, "An", "an@acme.vn")];
        _ = client.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, basic)));
        MembersScreen screen = new(() => client, static node => node != AdminPermissions.MemberRead, static () => s_self);

        await screen.LoadAsync();

        Assert.False(screen.IsAdminList);
        MemberRow row = Assert.Single(screen.Visible);
        Assert.Null(row.Status);
        Assert.False(screen.CanLock(row));
        Assert.False(screen.CanEdit(row));
        _ = await client.DidNotReceive().ListMembersForAdminAsync(Arg.Any<CancellationToken>());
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
