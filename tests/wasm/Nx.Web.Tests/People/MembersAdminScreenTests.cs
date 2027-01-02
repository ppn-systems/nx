// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using NSubstitute;
using Xunit;
using static Nx.Web.Tests.People.MembersTestSupport;

namespace Nx.Web.Tests.People;

public sealed class MembersAdminScreenTests
{

    [Fact]
    public async Task OwnRow_HasNoLockEditOrResetActions()
    {
        MembersScreen screen = await LoadedAsync(OwnerAndAn());
        MemberRow own = Assert.Single(screen.Visible, r => r.MemberId == Self);
        MemberRow other = Assert.Single(screen.Visible, r => r.MemberId == Other);

        Assert.False(screen.CanLock(own));
        Assert.False(screen.CanEdit(own));
        Assert.True(screen.CanLock(other));
        Assert.True(screen.CanEdit(other));
    }

    [Fact]
    public async Task Lock_Ok_UpdatesRowStatus()
    {
        ISocketSession client = OwnerAndAn();
        _ = client.Members.SetMemberDisabledAsync(Other, true, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MembersScreen screen = await LoadedAsync(client);
        screen.Lock.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));

        bool ok = await screen.Lock.ConfirmAsync();

        Assert.True(ok);
        Assert.Null(screen.Lock.Target);
        Assert.Equal(MemberStatus.Disabled, Assert.Single(screen.Visible, r => r.MemberId == Other).Status);
        Assert.Equal("Members_Status_Disabled", Assert.Single(screen.Visible, r => r.MemberId == Other).StatusKey);
    }

    [Fact]
    public async Task Lock_Conflict_ShowsLastOwnerMessage()
    {
        ISocketSession client = OwnerAndAn();
        _ = client.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Conflict));
        MembersScreen screen = await LoadedAsync(client);
        screen.Lock.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));

        bool ok = await screen.Lock.ConfirmAsync();

        Assert.False(ok);
        Assert.NotNull(screen.Lock.Target);
        Assert.Equal("MemberAdmin_Error_LastOwner", screen.Lock.ErrorKey);
        Assert.Equal(MemberStatus.Active, Assert.Single(screen.Visible, r => r.MemberId == Other).Status);
    }

    [Fact]
    public async Task Edit_Conflict_ShowsEmailInUse()
    {
        ISocketSession client = OwnerAndAn();
        _ = client.Members.UpdateMemberByAdminAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Conflict));
        MembersScreen screen = await LoadedAsync(client);
        screen.Edit.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
        screen.Edit.Draft.Email = "owner@acme.vn";

        bool ok = await screen.Edit.SubmitAsync();

        Assert.False(ok);
        Assert.NotNull(screen.Edit.Target);
        Assert.Equal("MemberAdmin_Error_EmailInUse", screen.Edit.ErrorKey);
        _ = await client.Members.Received(1).UpdateMemberByAdminAsync(Other, string.Empty, "owner@acme.vn", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("  Ann ", "an@acme.vn", "Ann", "")]
    [InlineData("An", "ann@acme.vn", "", "ann@acme.vn")]
    public async Task Edit_SendsOnlyTheFieldThatWasChanged(string typedName, string typedEmail, string sentName, string sentEmail)
    {
        ArgumentNullException.ThrowIfNull(typedName);
        ISocketSession client = OwnerAndAn();
        _ = client.Members.UpdateMemberByAdminAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MembersScreen screen = await LoadedAsync(client);
        screen.Edit.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
        screen.Edit.Draft.DisplayName = typedName;
        screen.Edit.Draft.Email = typedEmail;

        Assert.True(await screen.Edit.SubmitAsync());

        _ = await client.Members.Received(1).UpdateMemberByAdminAsync(Other, sentName, sentEmail, Arg.Any<CancellationToken>());
        MemberRow row = Assert.Single(screen.Visible, r => r.MemberId == Other);
        Assert.Equal((typedName.Trim(), typedEmail), (row.DisplayName, row.Email));
    }

    [Fact]
    public async Task Edit_WithNothingChanged_SendsNothing_AndCloses()
    {
        ISocketSession client = OwnerAndAn();
        MembersScreen screen = await LoadedAsync(client);
        screen.Edit.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));

        Assert.True(await screen.Edit.SubmitAsync());

        Assert.Null(screen.Edit.Target);
        _ = await client.Members.DidNotReceive().UpdateMemberByAdminAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("", "ann@acme.vn")]
    [InlineData("Ann", " ")]
    public async Task Edit_AClearedField_IsRefused_NotSentAsUnchanged(string typedName, string typedEmail)
    {
        ISocketSession client = OwnerAndAn();
        MembersScreen screen = await LoadedAsync(client);
        screen.Edit.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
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
        ISocketSession client = OwnerAndAn();
        MembersScreen screen = await LoadedAsync(client);
        screen.Reset.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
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
        ISocketSession client = OwnerAndAn();
        _ = client.Members.ResetMemberPasswordAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new PasswordWriteSnapshot(OpStatus.Forbidden)));
        MembersScreen screen = await LoadedAsync(client);
        screen.Reset.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
        screen.Reset.Password = "New-Pass-123";
        screen.Reset.PasswordRepeat = "New-Pass-123";

        bool ok = await screen.Reset.SubmitAsync();

        Assert.False(ok);
        Assert.Equal(string.Empty, screen.Reset.Password);
        Assert.Equal(string.Empty, screen.Reset.PasswordRepeat);
        Assert.Equal("Error_Forbidden", screen.Reset.ErrorKey);
        _ = await client.Members.Received(1).ResetMemberPasswordAsync(Other, "New-Pass-123", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResetPassword_TooShortForTheOrganization_NamesTheNeededLength()
    {
        ISocketSession client = OwnerAndAn();
        _ = client.Members.ResetMemberPasswordAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new PasswordWriteSnapshot(OpStatus.Invalid, 16)));
        MembersScreen screen = await LoadedAsync(client);
        screen.Reset.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));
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
        IReadOnlyList<OrganizationMemberSnapshot> basic = [new(Other, "An", "an@acme.vn")];
        FakeMemberDirectory.Serve(client.Members, basic);
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static node => node != AdminPermissions.MemberRead, static () => Self);

        await screen.LoadAsync();

        Assert.False(screen.IsAdminList);
        MemberRow row = Assert.Single(screen.Visible);
        Assert.Null(row.Status);
        Assert.False(screen.CanLock(row));
        Assert.False(screen.CanEdit(row));
        _ = await client.Members.DidNotReceive().ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AnAccountGoneAtAReload_IsNoLongerAmongTheRows()
    {
        FakeMembers fake = new();
        Guid an = fake.Add("An", "an@acme.vn");
        MembersScreen screen = await fake.ScreenAsync();

        fake.Remove(an);
        await screen.LoadAsync();

        Assert.Null(screen.Find(an));
        Assert.NotNull(screen.Find(FakeMembers.Self));
    }

    [Fact]
    public async Task ACountOfOwnersAfterALock_StopsOfferingToEraseTheLastOne()
    {
        FakeMembers fake = new();
        Guid first = fake.Add("Chu", "chu@acme.vn", roles: ["owner"]);
        Guid second = fake.Add("Pho", "pho@acme.vn", roles: ["owner"]);
        MembersScreen screen = await fake.ScreenAsync();
        Assert.True(screen.CanErase(screen.Find(first)!));

        fake.Change(second, MemberStatus.Disabled, ["owner"]);
        await screen.CountOwnersAsync();

        Assert.False(screen.CanErase(screen.Find(first)!));
    }
}
