// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using Nx.Contracts.Common;
using NSubstitute;
using Xunit;

namespace Nx.Web.Tests.People;

public sealed class MembersScreenTests
{
    [Fact]
    public async Task Filter_UnaccentedQuery_MatchesAccentedName()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<OrganizationMemberSnapshot> members =
        [
            new(Guid.CreateVersion7(), "Nguyễn Đức Thắng", "thang@acme.vn"),
            new(Guid.CreateVersion7(), "Trần Văn An", "an@acme.vn"),
        ];
        FakeMemberDirectory.Serve(client.Members, members);
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static node => node != AdminPermissions.MemberRead);
        await screen.LoadAsync();

        screen.Query = "nguyen duc";
        await screen.Search.Settled.ConfigureAwait(true);
        _ = Assert.Single(screen.Visible);
        Assert.Equal("Nguyễn Đức Thắng", screen.Visible[0].DisplayName);

        screen.Query = "AN@ACME";
        await screen.Search.Settled.ConfigureAwait(true);
        _ = Assert.Single(screen.Visible);
        Assert.Equal("Trần Văn An", screen.Visible[0].DisplayName);

        screen.Query = string.Empty;
        await screen.Search.Settled.ConfigureAwait(true);
        Assert.Equal(2, screen.Visible.Count);
    }

    [Fact]
    public async Task Provision_TickedRoles_SendsPermanentGrants()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        RoleGrantWire[]? sent = null;
        _ = client.Members.ProvisionMemberAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Do<RoleGrantWire[]>(g => sent = g), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, Guid.Empty, 0)));
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true);
        screen.Provision.Open();
        screen.Provision.Draft.Email = "new@acme.vn";
        screen.Provision.Draft.DisplayName = "New";
        screen.Provision.Draft.InitialPassword = "Temp-Pass-1";
        screen.Provision.Draft.RoleSlugs.Clear();
        _ = screen.Provision.Draft.RoleSlugs.Add("member");
        _ = screen.Provision.Draft.RoleSlugs.Add("auditor");

        _ = await screen.Provision.SubmitAsync();

        Assert.NotNull(sent);
        Assert.Equal(["auditor", "member"], sent.Select(static g => g.Slug).Order(StringComparer.Ordinal));
        Assert.All(sent, static g => Assert.Equal(0L, g.ExpiresAtUnixMs));
    }

    [Fact]
    public async Task Provision_Forbidden_ShowsErrorAndKeepsDialogOpen()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.Members.ProvisionMemberAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, Guid.Empty, 0)));
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true);
        screen.Provision.Open();
        screen.Provision.Draft.Email = "new@acme.vn";
        screen.Provision.Draft.DisplayName = "New";
        screen.Provision.Draft.InitialPassword = "Temp-Pass-1";

        bool ok = await screen.Provision.SubmitAsync();

        Assert.False(ok);
        Assert.True(screen.Provision.IsOpen);
        Assert.Equal("Error_Forbidden", screen.Provision.ErrorKey);
        Assert.Equal(string.Empty, screen.Provision.Draft.InitialPassword);
        Assert.True(screen.Provision.Draft.MustChangePassword);
    }

    [Fact]
    public async Task LoadAsync_AdminListRefused_FallsBackToDirectory()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<OrganizationMemberSnapshot> members = [new(Guid.CreateVersion7(), "Trần Văn An", "an@acme.vn")];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, (IReadOnlyList<AdminMemberSnapshot>)[])));
        FakeMemberDirectory.Serve(client.Members, members);
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true);

        await screen.LoadAsync();

        Assert.False(screen.IsAdminList);
        _ = Assert.Single(screen.Visible);
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task Load_OlderResponseArrivingLast_DoesNotOverwriteNewer()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        TaskCompletionSource<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            Interlocked.Increment(ref calls) == 1 ? gate.Task : Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)[Admin("New")])));
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true);

        Task older = screen.LoadAsync();
        await screen.LoadAsync();
        gate.SetResult((OpStatus.Ok, [Admin("Old")]));
        await older.ConfigureAwait(true);

        Assert.Equal(["New"], screen.Visible.Select(static m => m.DisplayName));
        Assert.False(screen.IsLoading);
    }

    private static AdminMemberSnapshot Admin(string name)
        => new(Guid.CreateVersion7(), name, name + "@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 0, 0, 0);
}
