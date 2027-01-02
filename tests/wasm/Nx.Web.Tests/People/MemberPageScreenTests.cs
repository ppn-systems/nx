// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.People;

public sealed class MemberPageScreenTests
{
    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_other = Guid.CreateVersion7();
    private static readonly Guid s_erased = Guid.CreateVersion7();
    private static readonly DeviceSessionSnapshot s_phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
    private static readonly DeviceSessionSnapshot s_laptop = new(Guid.CreateVersion7(), "Laptop", 1, 2, false);
    private static readonly DeviceSessionSnapshot s_tablet = new(Guid.CreateVersion7(), "Tablet", 1, 2, false);

    private static ISocketSession NewClient(params DeviceSessionSnapshot[] devices)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<AdminMemberSnapshot> members =
        [
            new(s_self, "Owner", "owner@acme.test", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 1000, 1, 1),
            new(s_other, "An", "an@acme.test", MemberStatus.Invited, true, [RoleGrantWire.Permanent("support"), RoleGrantWire.Permanent("gone")], 2000, 5, 3),
            new(s_erased, string.Empty, string.Empty, MemberStatus.Disabled, false, [], 0, 1, 0),
        ];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        IReadOnlyList<OrganizationMemberSnapshot> basic = [new(s_other, "An", "an@acme.test")];
        FakeMemberDirectory.Serve(client.Members, basic);
        _ = client.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok,
            new[] { new OrganizationRoleDefinitionWire { Slug = "support", DisplayName = "Hỗ trợ" } })));
        IReadOnlyList<DeviceSessionSnapshot> sessions = devices;
        _ = client.DeviceSessions.ListMemberDeviceSessionsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, sessions)));
        _ = client.DeviceSessions.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        IReadOnlyList<AuditEntrySnapshot> none = [];
        _ = client.Compliance.ReadAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new AuditLogPage(OpStatus.Ok, none, false, default)));
        return client;
    }

    private static string[] Names(MemberPageScreen page)
        => [.. page.Member!.RoleSlugs.Select(slug => RoleNaming.Of(slug, page.Directory.Roles, static key => key))];

    private static MemberPageScreen Page(ISocketSession client, Guid memberId, Func<string, bool>? can = null, Func<Task<OpStatus>>? signOutEverywhere = null)
    {
        can ??= static _ => true;
        MembersScreen directory = new(() => client.Members, () => client.Roles, () => client.Compliance, can, static () => s_self);
        return new MemberPageScreen(directory, () => client.DeviceSessions, () => client.Compliance, can, memberId, static () => Task.CompletedTask,
            signOutEverywhere ?? (static () => Task.FromResult(OpStatus.Ok)));
    }

    private static AuditEntrySnapshot Entry(long at) => new(Guid.CreateVersion7(), at, AuditAction.MemberDisabled, s_self, "Owner", default, Guid.Empty, s_other, "An", string.Empty);

    private static Func<string, bool> Without(string node) => granted => granted != node;

    [Fact]
    public async Task Load_ShowsTheMemberWithRoleNamesAndParts()
    {
        MemberPageScreen page = Page(NewClient(s_phone), s_other);
        Assert.Equal(MemberPageState.Loading, page.State);

        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberPageState.Ready, page.State);
        Assert.Equal(5, page.Member!.CreatedAtUnixMs);
        Assert.True(page.Member.MustChangePassword);
        Assert.Equal(3, page.Member.ActiveSessionCount);
        Assert.Equal(["Hỗ trợ", "gone"], Names(page));
        Assert.Equal([s_phone], page.Devices.Rows);
        Assert.True(page.CanEndAll);
    }

    [Fact]
    public async Task Load_IdOfNobodyHere_IsNotFoundAndAsksNothingAboutIt()
    {
        ISocketSession client = NewClient(s_phone);
        MemberPageScreen page = Page(client, Guid.CreateVersion7());

        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberPageState.NotFound, page.State);
        Assert.False(page.ShowsDevices);
        _ = await client.DeviceSessions.DidNotReceive().ListMemberDeviceSessionsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await client.Compliance.DidNotReceive().ReadAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Load_ErasedMember_IsErasedAndAsksNothingAboutIt()
    {
        ISocketSession client = NewClient(s_phone);
        MemberPageScreen page = Page(client, s_erased);

        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberPageState.Erased, page.State);
        _ = await client.DeviceSessions.DidNotReceive().ListMemberDeviceSessionsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Load_ListRefused_IsFailedNotNotFound_AndRetryRecovers()
    {
        ISocketSession client = NewClient(s_phone);
        IReadOnlyList<AdminMemberSnapshot> none = [];
        (_, IReadOnlyList<AdminMemberSnapshot> members) = await client.Members.ListMembersForAdminAsync().ConfigureAwait(true);
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Unavailable, none)));
        MemberPageScreen page = Page(client, s_other);

        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberPageState.Failed, page.State);
        Assert.Equal("Error_Unavailable", page.Directory.ListErrorKey);

        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberPageState.Ready, page.State);
    }

    [Theory]
    [InlineData(AdminPermissions.MemberUpdate)]
    [InlineData(AdminPermissions.MemberDisable)]
    [InlineData(AdminPermissions.ExportMember)]
    [InlineData(AdminPermissions.EraseMember)]
    [InlineData(AdminPermissions.RoleAssign)]
    public async Task WithoutOneRight_OnlyItsActionsAreGone(string node)
    {
        MemberPageScreen page = Page(NewClient(), s_other, Without(node));
        await page.LoadAsync().ConfigureAwait(true);
        MembersScreen actions = page.Directory;
        MemberRow member = page.Member!;

        Assert.Equal(node != AdminPermissions.MemberUpdate, actions.CanEdit(member));
        Assert.Equal(node != AdminPermissions.MemberDisable, actions.CanLock(member));
        Assert.Equal(node != AdminPermissions.ExportMember, actions.CanExport(member));
        Assert.Equal(node != AdminPermissions.EraseMember, actions.CanErase(member));
        Assert.Equal(node != AdminPermissions.RoleAssign, actions.CanAssignRoles);
    }

    [Fact]
    public async Task WithoutRevokeAny_AnothersDevicesAreNotAskedFor_OwnStillAre()
    {
        ISocketSession client = NewClient(s_phone);
        MemberPageScreen other = Page(client, s_other, Without(AdminPermissions.SessionRevokeAny));
        MemberPageScreen own = Page(client, s_self, Without(AdminPermissions.SessionRevokeAny));

        await other.LoadAsync().ConfigureAwait(true);
        await own.LoadAsync().ConfigureAwait(true);

        Assert.False(other.ShowsDevices);
        Assert.False(other.CanEndAll);
        _ = await client.DeviceSessions.DidNotReceive().ListMemberDeviceSessionsAsync(s_other, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.True(own.CanEndAll);
    }

    [Fact]
    public async Task WithoutAuditRead_TheLogIsNotAskedFor()
    {
        ISocketSession client = NewClient();
        MemberPageScreen page = Page(client, s_other, Without(AdminPermissions.AuditRead));

        await page.LoadAsync().ConfigureAwait(true);

        Assert.False(page.Activity.CanView);
        _ = await client.Compliance.DidNotReceive().ReadAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task WithoutRoleRead_SlugsStandInForNames()
    {
        ISocketSession client = NewClient();
        MemberPageScreen page = Page(client, s_other, Without(AdminPermissions.RoleRead));

        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(["support", "gone"], Names(page));
        _ = await client.Roles.DidNotReceive().ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task WithoutAdminList_ShowsTheBasicMemberOnly()
    {
        ISocketSession client = NewClient();
        IReadOnlyList<AdminMemberSnapshot> none = [];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Forbidden, none)));
        MemberPageScreen page = Page(client, s_other, static node => node == AdminPermissions.MemberRead);

        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberPageState.Ready, page.State);
        Assert.False(page.Directory.IsAdminList);
        Assert.Null(page.Directory.ListErrorKey);
        Assert.False(page.Directory.CanEdit(page.Member!));
        Assert.False(page.ShowsDevices);
    }

    [Fact]
    public async Task Load_RefusedDevices_KeepsTheRestOfThePage()
    {
        ISocketSession client = NewClient();
        IReadOnlyList<DeviceSessionSnapshot> none = [];
        _ = client.DeviceSessions.ListMemberDeviceSessionsAsync(s_other, Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.RateLimited, none)));
        MemberPageScreen page = Page(client, s_other);

        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberPageState.Ready, page.State);
        Assert.Equal("Error_RateLimited", page.Devices.ErrorKey);
        Assert.Null(page.Activity.ErrorKey);
    }

    [Fact]
    public async Task Activity_MergesByAndAbout_NewestFirst_Capped_WithoutDuplicates()
    {
        ISocketSession client = NewClient();
        AuditEntrySnapshot shared = Entry(100);
        IReadOnlyList<AuditEntrySnapshot> byMember = [shared, .. Enumerable.Range(1, 9).Select(static i => Entry(i))];
        IReadOnlyList<AuditEntrySnapshot> aboutMember = [Entry(200), shared];
        _ = client.Compliance.ReadAuditLogAsync(Arg.Is<AuditLogFilter>(f => f.ActorMemberId == s_other && f.TargetMemberId == Guid.Empty), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AuditLogPage(OpStatus.Ok, byMember, true, default)));
        _ = client.Compliance.ReadAuditLogAsync(Arg.Is<AuditLogFilter>(f => f.TargetMemberId == s_other && f.ActorMemberId == Guid.Empty), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AuditLogPage(OpStatus.Ok, aboutMember, false, default)));
        MemberPageScreen page = Page(client, s_other);

        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal([200L, 100L, 9L, 8L, 7L, 6L, 5L, 4L, 3L, 2L], page.Activity.Rows.Select(static r => r.Entry.CreatedAtUnixMs));
    }

    [Fact]
    public async Task Activity_OneRequestDropped_ShowsTheOtherWithAnError()
    {
        ISocketSession client = NewClient();
        IReadOnlyList<AuditEntrySnapshot> aboutMember = [Entry(1)];
        _ = client.Compliance.ReadAuditLogAsync(Arg.Is<AuditLogFilter>(f => f.ActorMemberId == s_other), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AuditLogPage>(new OperationCanceledException()));
        _ = client.Compliance.ReadAuditLogAsync(Arg.Is<AuditLogFilter>(f => f.TargetMemberId == s_other), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AuditLogPage(OpStatus.Ok, aboutMember, false, default)));
        MemberPageScreen page = Page(client, s_other);

        await page.LoadAsync().ConfigureAwait(true);

        _ = Assert.Single(page.Activity.Rows);
        Assert.Equal(ScreenErrors.Network, page.Activity.ErrorKey);
        Assert.False(page.Activity.IsLoading);
    }

    [Fact]
    public async Task EndAll_SendsOneAfterAnother_Spaced_AndReportsWhichFailed()
    {
        ISocketSession client = NewClient(s_phone, s_laptop, s_tablet);
        _ = client.DeviceSessions.RevokeDeviceSessionAsync(s_other, s_laptop.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
        // A session that ended meanwhile is not a failure.
        _ = client.DeviceSessions.RevokeDeviceSessionAsync(s_other, s_tablet.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.NotFound));
        MemberPageScreen page = Page(client, s_other);
        await page.LoadAsync().ConfigureAwait(true);
        FakeTimeProvider time = new();
        List<int> progress = [];
        using SemaphoreSlim step = new(0);

        Task run = page.Devices.RevokeAllAsync(time, () =>
        {
            progress.Add(page.Devices.RevokeDone);
            _ = step.Release();
        });

        Assert.True(page.Devices.IsBusy);
        Assert.False(await page.Devices.RevokeAsync(s_tablet).ConfigureAwait(true));
        Assert.Equal([0, 1], progress);
        time.Advance(DeviceSessionsScreen.RevokeSpacing - TimeSpan.FromMilliseconds(1));
        Assert.Equal([0, 1], progress);
        time.Advance(TimeSpan.FromMilliseconds(1));
        for (int i = 0; i < 3; i++)
        {
            Assert.True(await step.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
        }

        time.Advance(DeviceSessionsScreen.RevokeSpacing);
        await run.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal([0, 1, 2, 3], progress);
        Assert.Equal(3, page.Devices.RevokeTotal);
        Assert.False(page.Devices.IsBusy);
        Assert.Equal([s_laptop], page.Devices.Rows);
        Assert.Equal([new DeviceSessionRevokeFailure("Laptop", "Error_Forbidden")], page.Devices.Failures);
    }

    [Fact]
    public async Task EndAll_ConnectionDroppedOrGone_ListsThoseAndStaysUsable()
    {
        ISocketSession client = NewClient(s_phone, s_laptop);
        _ = client.DeviceSessions.RevokeDeviceSessionAsync(s_other, s_phone.DeviceSessionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<OpStatus>(new OperationCanceledException()));
        IDeviceSessionSocketClient? live = client.DeviceSessions;
        DeviceSessionsScreen screen = new(() => live, s_other, static () => Task.CompletedTask);
        await screen.LoadAsync().ConfigureAwait(true);
        FakeTimeProvider time = new();

        // The connection is gone before the second request.
        Task run = screen.RevokeAllAsync(time, () =>
        {
            if (screen.RevokeDone == 1)
            {
                live = null;
            }
        });
        time.Advance(DeviceSessionsScreen.RevokeSpacing);
        await run.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.False(screen.IsBusy);
        Assert.Equal([s_phone, s_laptop], screen.Rows);
        Assert.Equal(
            [new DeviceSessionRevokeFailure("Phone", ScreenErrors.Network), new DeviceSessionRevokeFailure("Laptop", ScreenErrors.Network)],
            screen.Failures);
    }

    [Fact]
    public async Task EndAll_OfAnotherMember_NeedsTheConfirmation_ThenReloadsWhenEverySessionEnded()
    {
        ISocketSession client = NewClient(s_phone);
        MemberPageScreen page = Page(client, s_other);
        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(default, await page.EndAllAsync(new FakeTimeProvider(), static () => { }).ConfigureAwait(true));
        _ = await client.DeviceSessions.DidNotReceive().RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        page.OpenEndAll();
        Assert.True(page.IsConfirmingEndAll);
        Assert.True(page.IsBusy);
        Assert.Equal((true, true), await page.EndAllAsync(new FakeTimeProvider(), static () => { }).ConfigureAwait(true));
        Assert.False(page.IsConfirmingEndAll);
        Assert.False(page.IsBusy);
        Assert.Empty(page.Devices.Rows);
    }

    [Fact]
    public async Task EndAll_PartlyFailed_ReloadsButDoesNotClaimSuccess()
    {
        ISocketSession client = NewClient(s_phone);
        _ = client.DeviceSessions.RevokeDeviceSessionAsync(s_other, s_phone.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
        MemberPageScreen page = Page(client, s_other);
        await page.LoadAsync().ConfigureAwait(true);
        page.OpenEndAll();

        Assert.Equal((true, false), await page.EndAllAsync(new FakeTimeProvider(), static () => { }).ConfigureAwait(true));
        Assert.Equal([new DeviceSessionRevokeFailure("Phone", "Error_Forbidden")], page.Devices.Failures);
    }

    [Theory]
    [InlineData(OpStatus.Ok, null)]
    [InlineData(OpStatus.RateLimited, "Error_RateLimited")]
    public async Task EndAll_OfTheOwnAccount_IsOneRequest_AndAFailureStaysInTheQuestion(OpStatus answer, string? expected)
    {
        ISocketSession client = NewClient(s_phone);
        int asked = 0;
        TaskCompletionSource<OpStatus> request = new();
        MemberPageScreen page = Page(client, s_self, signOutEverywhere: () =>
        {
            asked++;
            return request.Task;
        });
        await page.LoadAsync().ConfigureAwait(true);
        page.OpenEndAll();

        Task<(bool Reload, bool Ended)> run = page.EndAllAsync(new FakeTimeProvider(), static () => { });
        Assert.True(page.IsEndingOwn);
        Assert.Equal(default, await page.EndAllAsync(new FakeTimeProvider(), static () => { }).ConfigureAwait(true));
        request.SetResult(answer);

        Assert.False((await run.ConfigureAwait(true)).Reload);
        Assert.Equal(1, asked);
        Assert.False(page.IsEndingOwn);
        Assert.Equal(expected, page.EndAllErrorKey);
        Assert.True(page.IsConfirmingEndAll);
        _ = await client.DeviceSessions.DidNotReceive().RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task EndAll_LeavingThePage_ClearsBusy_ReportsNothing_AndStillEndsEverySession()
    {
        ISocketSession client = NewClient(s_phone, s_laptop);
        MemberPageScreen page = Page(client, s_other);
        await page.LoadAsync().ConfigureAwait(true);
        page.OpenEndAll();
        FakeTimeProvider time = new();
        int reported = 0;

        Task<(bool Reload, bool Ended)> run = page.EndAllAsync(time, () => reported++);
        Assert.True(page.IsBusy);
        int before = reported;
        page.Leave();
        Assert.False(page.IsBusy);
        time.Advance(DeviceSessionsScreen.RevokeSpacing);

        Assert.Equal((false, false), await run.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
        Assert.Equal(before, reported);
        Assert.Empty(page.Devices.Rows);
    }

    [Fact]
    public async Task LockThenReload_ShowsTheNewState()
    {
        ISocketSession client = NewClient();
        _ = client.Members.SetMemberDisabledAsync(s_other, true, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        MemberPageScreen page = Page(client, s_other);
        await page.LoadAsync().ConfigureAwait(true);

        page.Directory.Lock.Open(page.Member!);
        Assert.True(await page.Directory.Lock.ConfirmAsync().ConfigureAwait(true));

        Assert.Equal(MemberStatus.Disabled, page.Member!.Status);
        Assert.Equal(0, page.Member.ActiveSessionCount);
    }
}
