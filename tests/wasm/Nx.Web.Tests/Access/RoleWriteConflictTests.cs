// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Web.Tests.People;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Xunit;

namespace Nx.Web.Tests.Access;

/// <summary>What the members page does when somebody else changed a member's roles in the meantime.</summary>
public sealed class RoleWriteConflictTests
{
    private const long End = 4_102_444_800_000;

    private static readonly (string, long)[] s_held = [("member", 0L), ("teacher", End)];

    [Fact]
    public async Task AddingARole_KeepsTheEndDateOfTheTimeLimitedOne_AndSendsWhatItWasBasedOn()
    {
        FakeMembers fake = new();
        Guid lan = fake.Add("Lan", "lan@acme.vn", roles: ["member"]);
        fake.Limit(lan, "teacher", End);
        List<((string, long)[] Grants, (string, long)[] BasedOn)> sent = Record(fake, static _ => OpStatus.Ok);
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.RoleAssignment.Open(FakeMembers.Row(screen, "Lan"));
        Assert.Equal(End, screen.RoleAssignment.ExpiresAtUnixMs("teacher"));

        _ = screen.RoleAssignment.Selected.Add("admin");
        Assert.True(await screen.RoleAssignment.SubmitAsync().ConfigureAwait(true));

        ((string, long)[] grants, (string, long)[] basedOn) = Assert.Single(sent);
        Assert.Equal([("admin", 0L), ("member", 0L), ("teacher", End)], grants.Order());
        Assert.Equal(s_held, basedOn.Order());
    }

    [Theory]
    [InlineData(OpStatus.Stale, "MemberRoles_Error_Changed", true)]
    [InlineData(OpStatus.Conflict, "MemberRoles_Error_LastOwner", false)]
    public async Task RefusedSave_SaysWhy_AndKeepsWhatWasTicked(OpStatus answer, string errorKey, bool offersLoad)
    {
        FakeMembers fake = new();
        _ = fake.Add("Lan", "lan@acme.vn");
        _ = Record(fake, _ => answer);
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.RoleAssignment.Open(FakeMembers.Row(screen, "Lan"));
        _ = screen.RoleAssignment.Selected.Add("teacher");

        Assert.False(await screen.RoleAssignment.SubmitAsync().ConfigureAwait(true));

        Assert.True(screen.RoleAssignment.IsOpen);
        Assert.Equal(errorKey, screen.RoleAssignment.ErrorKey);
        Assert.Equal(offersLoad, screen.RoleAssignment.IsStale);
        Assert.Equal(["member", "teacher"], screen.RoleAssignment.Selected.Order());
    }

    [Fact]
    public async Task LoadPresent_AfterARefusal_TicksTheStoredRoles_AndSendsNothing()
    {
        FakeMembers fake = new();
        Guid lan = fake.Add("Lan", "lan@acme.vn");
        List<((string, long)[] Grants, (string, long)[] BasedOn)> sent = Record(fake, static _ => OpStatus.Stale);
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.RoleAssignment.Open(FakeMembers.Row(screen, "Lan"));
        Assert.False(await screen.RoleAssignment.SubmitAsync().ConfigureAwait(true));
        fake.Change(lan, roles: ["auditor"]);

        await screen.RoleAssignment.LoadPresentAsync().ConfigureAwait(true);

        Assert.Equal(["auditor"], screen.RoleAssignment.Selected);
        Assert.False(screen.RoleAssignment.IsStale);
        Assert.Null(screen.RoleAssignment.ErrorKey);
        _ = Assert.Single(sent);
    }

    [Fact]
    public async Task SavedRoles_AreWhatTheNextDialogShows_AndIsBasedOn()
    {
        FakeMembers fake = new();
        _ = fake.Add("Lan", "lan@acme.vn");
        List<(string, long)[]> basedOn = [];
        _ = fake.Client.Roles.SetMemberRolesAsync(Arg.Any<Guid>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                basedOn.Add([.. call.ArgAt<RoleGrantWire[]>(2).Select(static g => (g.Slug, g.ExpiresAtUnixMs))]);
                fake.Change(call.ArgAt<Guid>(0), roles: [.. call.ArgAt<RoleGrantWire[]>(1).Select(static g => g.Slug)]);
                return Task.FromResult(OpStatus.Ok);
            });
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.RoleAssignment.Open(FakeMembers.Row(screen, "Lan"));
        _ = screen.RoleAssignment.Selected.Add("teacher");
        Assert.True(await screen.RoleAssignment.SubmitAsync().ConfigureAwait(true));

        screen.RoleAssignment.Open(FakeMembers.Row(screen, "Lan"));
        Assert.Equal(["member", "teacher"], screen.RoleAssignment.Selected.Order());
        Assert.True(await screen.RoleAssignment.SubmitAsync().ConfigureAwait(true));

        Assert.Equal([("member", 0L), ("teacher", 0L)], basedOn[1].Order());
    }

    [Theory]
    [InlineData(BulkAction.AddRole)]
    [InlineData(BulkAction.RemoveRole)]
    public async Task Bulk_KeepsTheEndDateOfATimeLimitedRole(BulkAction action)
    {
        FakeMembers fake = new();
        Guid lan = fake.Add("Lan", "lan@acme.vn");
        fake.Limit(lan, "support", End);
        if (action == BulkAction.RemoveRole)
        {
            fake.Limit(lan, "teacher", End);
        }

        List<((string, long)[] Grants, (string, long)[] BasedOn)> sent = Record(fake, static _ => OpStatus.Ok);
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);
        screen.Bulk.Open(action);
        screen.Bulk.RoleSlug = "teacher";

        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        ((string, long)[] grants, (string, long)[] basedOn) = Assert.Single(sent);
        bool adds = action == BulkAction.AddRole;
        Assert.Equal(adds ? [("member", 0L), ("support", End), ("teacher", 0L)] : [("member", 0L), ("support", End)], grants.Order());
        Assert.Equal(adds ? [("member", 0L), ("support", End)] : [("member", 0L), ("support", End), ("teacher", End)], basedOn.Order());
    }

    [Fact]
    public async Task Bulk_AMemberChangedMeanwhile_IsReported_AndTheRestGoOn()
    {
        FakeMembers fake = new();
        Guid lan = fake.Add("Lan", "lan@acme.vn");
        _ = fake.Add("Minh", "minh@acme.vn");
        _ = Record(fake, id => id == lan ? OpStatus.Stale : OpStatus.Ok);
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);
        screen.Bulk.Open(BulkAction.AddRole);
        screen.Bulk.RoleSlug = "teacher";

        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        BulkItem refused = screen.Bulk.Items.Single(i => i.MemberId == lan);
        Assert.Equal((BulkState.Refused, "Bulk_Reason_Changed"), (refused.State, refused.ReasonKey));
        Assert.Equal(BulkState.Done, screen.Bulk.Items.Single(i => i.MemberId != lan).State);
    }

    [Fact]
    public async Task Bulk_RetryAfterALostReply_ReadsThePresentRolesFirst()
    {
        FakeMembers fake = new();
        Guid lan = fake.Add("Lan", "lan@acme.vn");
        List<(string, long)[]> basedOn = [];
        _ = fake.Client.Roles.SetMemberRolesAsync(Arg.Any<Guid>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                basedOn.Add([.. call.ArgAt<RoleGrantWire[]>(2).Select(static g => (g.Slug, g.ExpiresAtUnixMs))]);
                if (basedOn.Count > 1)
                {
                    return Task.FromResult(OpStatus.Ok);
                }

                fake.Change(lan, roles: ["support"]);
                return Task.FromException<OpStatus>(new IOException("lost"));
            });
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Bulk.SetAllVisible(true);
        screen.Bulk.Open(BulkAction.AddRole);
        screen.Bulk.RoleSlug = "teacher";

        await screen.Bulk.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal(2, basedOn.Count);
        Assert.Equal([("support", 0L)], basedOn[1]);
    }

    [Fact]
    public async Task MoreHeldRolesThanTheWireAllows_AreNeverSent()
    {
        FakeMembers fake = new();
        _ = fake.Add("Lan", "lan@acme.vn", roles: [.. Enumerable.Range(0, SetMemberRoles.MaxBaseGrants + 1).Select(static i => $"r{i:00}")]);
        List<((string, long)[] Grants, (string, long)[] BasedOn)> sent = Record(fake, static _ => OpStatus.Ok);
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.RoleAssignment.Open(FakeMembers.Row(screen, "Lan"));
        screen.RoleAssignment.Selected.Clear();
        _ = screen.RoleAssignment.Selected.Add("member");

        Assert.False(await screen.RoleAssignment.SubmitAsync().ConfigureAwait(true));

        Assert.Equal("Error_Invalid", screen.RoleAssignment.ErrorKey);
        Assert.Empty(sent);
    }

    [Fact]
    public void StaleElsewhere_HasItsOwnText()
        => Assert.Equal("Error_Stale", ScreenErrors.ForStatus(OpStatus.Stale));

    private static List<((string, long)[] Grants, (string, long)[] BasedOn)> Record(FakeMembers fake, Func<Guid, OpStatus> answer)
    {
        List<((string, long)[] Grants, (string, long)[] BasedOn)> sent = [];
        _ = fake.Client.Roles.SetMemberRolesAsync(Arg.Any<Guid>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                sent.Add((
                    [.. call.ArgAt<RoleGrantWire[]>(1).Select(static g => (g.Slug, g.ExpiresAtUnixMs))],
                    [.. call.ArgAt<RoleGrantWire[]>(2).Select(static g => (g.Slug, g.ExpiresAtUnixMs))]));
                return Task.FromResult(answer(call.ArgAt<Guid>(0)));
            });
        return sent;
    }
}
