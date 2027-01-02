// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.People.Bulk;

public sealed class MemberBulkTests
{
    [Fact]
    public async Task Select_OwnErasedAndHigherAccounts_AreBlockedWithTheReason()
    {
        FakeMembers fake = new();
        _ = fake.Add("Owner", "owner@acme.vn", roles: ["owner"]);
        _ = fake.Add("Peer", "peer@acme.vn", roles: ["admin"]);
        _ = fake.Add("Auditor", "auditor@acme.vn", roles: ["auditor"]);
        _ = fake.Add(string.Empty, string.Empty, MemberStatus.Disabled);
        _ = fake.Add("Lan", "lan@acme.vn");
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);

        Assert.Equal("Bulk_Block_Self", screen.Bulk.BlockReason(FakeMembers.Row(screen, "Admin")));
        Assert.Equal("Bulk_Block_Authority", screen.Bulk.BlockReason(FakeMembers.Row(screen, "Owner")));
        Assert.Equal("Bulk_Block_Authority", screen.Bulk.BlockReason(FakeMembers.Row(screen, "Peer")));
        // Ranks lower, but holds a node the caller does not.
        Assert.Equal("Bulk_Block_Authority", screen.Bulk.BlockReason(FakeMembers.Row(screen, "Auditor")));
        Assert.Equal("Bulk_Block_Erased", screen.Bulk.BlockReason(FakeMembers.Row(screen, string.Empty)));

        screen.Bulk.SetAllVisible(true);

        Assert.Equal(["Lan"], screen.Bulk.Selected.Select(static m => m.DisplayName));
        Assert.True(screen.Bulk.AllVisibleSelected);
        Assert.Equal(["member", "teacher"], screen.Bulk.GivableRoles.Select(static r => r.Slug));
    }

    [Fact]
    public async Task SelectAll_TakesThePageOnly_AndKeepsWhatAnotherPageDoesNotHave()
    {
        FakeMembers fake = new();
        _ = fake.Add("Lan", "lan@acme.vn");
        _ = fake.Add("Minh", "minh@acme.vn");
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);

        screen.Show([.. fake.Rows().Where(static r => r.Name == "Lan")]);
        screen.Bulk.SetAllVisible(true);
        screen.Show([.. fake.Rows().Where(static r => r.Name == "Minh")]);

        Assert.Equal(["Lan"], screen.Bulk.Selected.Select(static m => m.DisplayName));
        Assert.Equal(1, screen.Bulk.HiddenCount);
        Assert.False(screen.Bulk.AllVisibleSelected);
    }

    [Theory]
    [InlineData(AdminPermissions.MemberDisable, false, true)]
    [InlineData(AdminPermissions.RoleAssign, true, false)]
    [InlineData(AdminPermissions.RoleRead, true, false)]
    public async Task Rights_MissingOne_HidesItsActionsOnly(string denied, bool canLock, bool canChangeRoles)
    {
        FakeMembers fake = new();
        _ = fake.Denied.Add(denied);

        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);

        Assert.Equal(canLock, screen.Bulk.CanLock);
        Assert.Equal(canChangeRoles, screen.Bulk.CanChangeRoles);
    }

    [Fact]
    public async Task Rights_NoAdminList_NothingIsSelectable()
    {
        FakeMembers fake = new();
        _ = fake.Denied.Add(AdminPermissions.MemberRead);
        FakeMemberDirectory.Serve(fake.Client.Members, []);

        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);

        Assert.False(screen.Bulk.CanSelect);
    }

    [Theory]
    [InlineData(BulkAction.Lock, true)]
    [InlineData(BulkAction.Unlock, false)]
    public async Task LockAndUnlock_SkipWhoIsAlreadyThere(BulkAction action, bool disable)
    {
        FakeMembers fake = new();
        Guid active = fake.Add("Lan", "lan@acme.vn");
        Guid locked = fake.Add("Minh", "minh@acme.vn", MemberStatus.Disabled);
        _ = fake.Client.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);

        screen.Bulk.Open(action);
        _ = Assert.Single(screen.Bulk.Targets);
        Assert.Equal(disable ? "Bulk_Skip_Locked" : "Bulk_Skip_NotLocked", Assert.Single(screen.Bulk.Skipped).ReasonKey);
        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        _ = await fake.Client.Members.Received(1).SetMemberDisabledAsync(disable ? active : locked, disable, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await fake.Client.Members.Received(1).SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.True(screen.Bulk.HasResult);
        Assert.Empty(screen.Bulk.Selected);
    }

    [Fact]
    public async Task AddRole_KeepsTheRolesOfTheReloadedList()
    {
        FakeMembers fake = new();
        Guid lan = fake.Add("Lan", "lan@acme.vn", roles: ["member"]);
        _ = fake.Add("Minh", "minh@acme.vn", roles: ["member", "teacher"]);
        RoleGrantWire[]? sent = null;
        _ = fake.Client.Roles.SetMemberRolesAsync(lan, Arg.Do<RoleGrantWire[]>(g => sent = g), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);

        screen.Bulk.Open(BulkAction.AddRole);
        screen.Bulk.RoleSlug = "teacher";
        Assert.Equal("Bulk_Skip_HasRole", Assert.Single(screen.Bulk.Skipped).ReasonKey);
        // Another administrator gives Lan one more role while the dialog is open.
        fake.Change(lan, roles: ["member", "auditor_reader"]);
        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        Assert.NotNull(sent);
        Assert.Equal(["member", "auditor_reader", "teacher"], sent.Select(static g => g.Slug));
        Assert.All(sent, static g => Assert.Equal(0L, g.ExpiresAtUnixMs));
    }

    [Fact]
    public async Task RemoveRole_NeverLeavesAnAccountWithoutOne()
    {
        FakeMembers fake = new();
        _ = fake.Add("Only", "only@acme.vn", roles: ["teacher"]);
        _ = fake.Add("None", "none@acme.vn", roles: ["member"]);
        Guid both = fake.Add("Both", "both@acme.vn", roles: ["member", "teacher"]);
        RoleGrantWire[]? sent = null;
        _ = fake.Client.Roles.SetMemberRolesAsync(both, Arg.Do<RoleGrantWire[]>(g => sent = g), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Conflict));
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);

        screen.Bulk.Open(BulkAction.RemoveRole);
        screen.Bulk.RoleSlug = "teacher";
        Assert.Equal(["Bulk_Skip_LacksRole", "Bulk_Skip_OnlyRole"], screen.Bulk.Skipped.Select(static s => s.ReasonKey).Order(StringComparer.Ordinal));
        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal(["member"], sent!.Select(static g => g.Slug));
        BulkItem item = Assert.Single(screen.Bulk.Items);
        Assert.Equal((BulkState.Refused, "Bulk_Reason_Conflict"), (item.State, item.ReasonKey));
    }

    [Theory]
    [InlineData(MemberStatus.Active, MemberStatus.Disabled, 1)] // one more to lock than was confirmed
    [InlineData(MemberStatus.Disabled, MemberStatus.Active, 1)] // one fewer
    public async Task Confirm_TargetsChangedSinceTheDialog_SendsNothingAndAsksAgain(MemberStatus after, MemberStatus before, int shown)
    {
        FakeMembers fake = new();
        _ = fake.Add("Lan", "lan@acme.vn");
        Guid minh = fake.Add("Minh", "minh@acme.vn", before);
        _ = fake.Client.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);
        screen.Bulk.Open(BulkAction.Lock);
        int confirmed = screen.Bulk.Targets.Count;
        Assert.Equal(before == MemberStatus.Disabled ? shown : shown + 1, confirmed);
        fake.Change(minh, after);

        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal("Bulk_Changed", screen.Bulk.ErrorKey);
        Assert.True(screen.Bulk.IsOpen);
        Assert.False(screen.Bulk.HasResult);
        Assert.NotEqual(confirmed, screen.Bulk.Targets.Count);
        _ = await fake.Client.Members.DidNotReceiveWithAnyArgs().SetMemberDisabledAsync(default, default, default).ConfigureAwait(true);

        int now = screen.Bulk.Targets.Count;
        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        _ = await fake.Client.Members.ReceivedWithAnyArgs(now).SetMemberDisabledAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Confirm_RoleNoLongerGivable_SendsNothing()
    {
        FakeMembers fake = new();
        _ = fake.Add("Lan", "lan@acme.vn");
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);
        screen.Bulk.Open(BulkAction.AddRole);
        screen.Bulk.RoleSlug = "deleted_meanwhile";

        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal("Bulk_Changed", screen.Bulk.ErrorKey);
        Assert.Equal(string.Empty, screen.Bulk.RoleSlug);
        Assert.True(screen.Bulk.NeedsRole);
        _ = await fake.Client.Roles.DidNotReceiveWithAnyArgs().SetMemberRolesAsync(default, default!, default!, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(BulkAction.AddRole)]
    [InlineData(BulkAction.RemoveRole)]
    public async Task RoleDialog_ChoosesNoRoleByItself_AndSendsNothingUntilOneIsChosen(BulkAction action)
    {
        FakeMembers fake = new();
        _ = fake.Add("Lan", "lan@acme.vn", roles: ["member", "teacher"]);
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);

        screen.Bulk.Open(action);

        Assert.Equal(string.Empty, screen.Bulk.RoleSlug);
        Assert.True(screen.Bulk.NeedsRole);
        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        Assert.True(screen.Bulk.IsOpen);
        Assert.False(screen.Bulk.HasResult);
        _ = await fake.Client.Roles.DidNotReceiveWithAnyArgs().SetMemberRolesAsync(default, default!, default!, default).ConfigureAwait(true);

        screen.Bulk.RoleSlug = "teacher";
        Assert.False(screen.Bulk.NeedsRole);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddRole_LongRunOrReconnect_BuildsTheRestFromAFreshList(bool reconnect)
    {
        FakeMembers fake = new();
        int count = reconnect ? 3 : BulkRunner.RefreshEvery + 2;
        System.Collections.Generic.List<Guid> ids = [.. Enumerable.Range(0, count).Select(i => fake.Add($"M{i:00}", $"m{i}@acme.vn"))];
        Guid changed = ids[^2];
        Guid already = ids[^1];
        System.Collections.Generic.Dictionary<Guid, string[]> sent = [];
        bool offline = false;
        _ = fake.Client.Roles.SetMemberRolesAsync(Arg.Any<Guid>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (sent.Count == 0)
                {
                    fake.Change(changed, roles: ["auditor_reader"]);
                    fake.Change(already, roles: ["member", "teacher"]);
                    _ = fake.Add("Newcomer", "new@acme.vn");
                    offline = reconnect;
                }

                sent[call.ArgAt<Guid>(0)] = [.. call.ArgAt<RoleGrantWire[]>(1).Select(static g => g.Slug)];
                return Task.FromResult(OpStatus.Ok);
            });
        MembersScreen screen = await fake.ScreenAsync(() => offline, time => offline &= time == BulkRunner.Interval).ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);
        screen.Bulk.Open(BulkAction.AddRole);
        screen.Bulk.RoleSlug = "teacher";

        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal(["auditor_reader", "teacher"], sent[changed]);
        Assert.DoesNotContain(already, sent.Keys);
        Assert.Equal(count - 1, sent.Count);
        BulkItem skipped = screen.Bulk.Items[^1];
        Assert.Equal((BulkState.NotTried, "Bulk_Skip_HasRole"), (skipped.State, skipped.ReasonKey));
    }

    [Fact]
    public async Task Confirm_ListCannotBeRead_SendsNothing()
    {
        FakeMembers fake = new();
        _ = fake.Add("Lan", "lan@acme.vn");
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);
        screen.Bulk.Open(BulkAction.Lock);
        fake.ListStatus = OpStatus.Unavailable;

        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal("Error_Unavailable", screen.Bulk.ErrorKey);
        Assert.False(screen.Bulk.HasResult);
        _ = await fake.Client.Members.DidNotReceiveWithAnyArgs().SetMemberDisabledAsync(default, default, default).ConfigureAwait(true);
    }
}
