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
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.People;
using Nx.Contracts.Common;
using NSubstitute;
using Xunit;

namespace Nx.Web.Tests.People;

public sealed class MembersScreenTests
{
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
    public async Task Provision_TooShortForTheOrganization_StandsUnderThePassword()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.Members.ProvisionMemberAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Invalid, Guid.Empty, 16)));
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true);
        screen.Provision.Open();
        screen.Provision.Draft.Email = "new@acme.vn";
        screen.Provision.Draft.DisplayName = "New";
        screen.Provision.Draft.InitialPassword = "Temp-Pass-1";

        Assert.False(await screen.Provision.SubmitAsync());

        Assert.Equal(("Error_PasswordTooShort", FormField.Password), (screen.Provision.ErrorKey, screen.Provision.FieldInError));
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
    }

    [Fact]
    public async Task ThePageOfOnePerson_ReadsThatAccount_NotTheList()
    {
        FakeMembers fake = new();
        Guid lan = fake.Account("Lan");
        _ = fake.Account("Minh");
        MembersScreen screen = One(fake, lan);

        await screen.LoadAsync();

        Assert.Equal("Lan", screen.Find(lan)?.DisplayName);
        Assert.True(screen.IsAdminList);
        _ = await fake.Client.Members.DidNotReceive().ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Contains(lan, fake.Asked[0].AccountIds);
    }

    // The list of people leaves an erased account out; only the administrative list tells it from one that never was.
    [Fact]
    public async Task AnAccountTheListOfPeopleDoesNotHold_IsLookedForInTheAdministrativeList()
    {
        FakeMembers fake = new();
        MembersScreen screen = One(fake, Guid.CreateVersion7());

        await screen.LoadAsync();

        _ = await fake.Client.Members.Received(1).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    private static MembersScreen One(FakeMembers fake, Guid only)
        => new(() => fake.Client.Members, () => fake.Client.Roles, () => fake.Client.Compliance, node => !fake.Denied.Contains(node),
            static () => FakeMembers.Self, people: () => fake.People, only: only);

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
    }

    private static AdminMemberSnapshot Admin(string name)
        => new(Guid.CreateVersion7(), name, name + "@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 0, 0, 0);
}
