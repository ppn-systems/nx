// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.People;

namespace Nx.Web.Tests.People;

/// <summary>A members page over substitutes: an administrator (priority 200) and whoever a test adds.</summary>
internal sealed class FakeMembers
{
    public static readonly Guid Self = Guid.CreateVersion7();

    private readonly List<AdminMemberSnapshot> _members = [];

    private readonly OrganizationRoleDefinitionWire[] _roles =
    [
        Role("owner", "Owner", 255, "*"),
        Role("admin", "Administrator", 200, "organization.*"),
        Role("auditor", "Compliance Auditor", 155, "compliance.oversee.read"),
        Role("member", "Member", 100, "chat.message.post"),
        Role("teacher", "Giáo viên", 90, "chat.message.post"),
    ];

    public FakeMembers()
    {
        _ = this.Add("Admin", "admin@acme.vn", id: Self, roles: ["admin"]);
        _ = this.Client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult((this.ListStatus, (IReadOnlyList<AdminMemberSnapshot>)[.. _members])));
        _ = this.People.ListPeopleAsync(default!, default).ReturnsForAnyArgs(call => Task.FromResult(this.List(call.ArgAt<PeopleQuery>(0))));
        _ = this.Client.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, _roles)));
    }

    public ISocketSession Client { get; } = Substitute.For<ISocketSession>();

    /// <summary>The list of people, which answers with the same accounts.</summary>
    public IStaffRecordSocketClient People { get; } = Substitute.For<IStaffRecordSocketClient>();

    /// <summary>Every question asked of the list of people.</summary>
    public List<PeopleQuery> Asked { get; } = [];

    public OpStatus ListStatus { get; set; } = OpStatus.Ok;

    /// <summary>Nodes the caller lacks.</summary>
    public HashSet<string> Denied { get; } = ["compliance.oversee.read"];

    public Guid Add(string name, string email, MemberStatus status = MemberStatus.Active, string[]? roles = null, Guid? id = null)
    {
        Guid memberId = id ?? Guid.CreateVersion7();
        _members.Add(new AdminMemberSnapshot(memberId, name, email, status, false, Grants(roles), 0, 0, 0));
        return memberId;
    }

    /// <summary>Gives the time the screen reads ages with; the system clock when null.</summary>
    public TimeProvider? Time { get; set; }

    /// <summary>Adds an account with what the list says about its use; a role ends where its grant says.</summary>
    public Guid Account(
        string name,
        MemberStatus status = MemberStatus.Active,
        long lastSeen = 0,
        bool mustChange = false,
        int sessions = 0,
        params RoleGrantWire[] grants)
    {
        Guid memberId = Guid.CreateVersion7();
        bool erased = name.Length == 0;
        _members.Add(new AdminMemberSnapshot(
            memberId, name, erased ? string.Empty : name + "@acme.vn", status, mustChange, grants.Length == 0 ? Grants(null) : grants, lastSeen, 0, sessions));
        return memberId;
    }

    public void Remove(Guid memberId) => _ = _members.RemoveAll(m => m.MemberId == memberId);

    public void Change(Guid memberId, MemberStatus status = MemberStatus.Active, string[]? roles = null)
    {
        int index = _members.FindIndex(m => m.MemberId == memberId);
        AdminMemberSnapshot old = _members[index];
        _members[index] = new AdminMemberSnapshot(memberId, old.DisplayName, old.Email, status, false, Grants(roles), 0, 0, 0);
    }

    /// <summary>Gives the member a role that ends at <paramref name="endsAtUnixMs"/>.</summary>
    public void Limit(Guid memberId, string role, long endsAtUnixMs)
    {
        int index = _members.FindIndex(m => m.MemberId == memberId);
        AdminMemberSnapshot old = _members[index];
        _members[index] = new AdminMemberSnapshot(
            memberId, old.DisplayName, old.Email, old.Status, false, [.. old.RoleGrants, new RoleGrantWire { Slug = role, ExpiresAtUnixMs = endsAtUnixMs }], 0, 0, 0);
    }

    private static RoleGrantWire[] Grants(string[]? roles) => [.. (roles ?? ["member"]).Select(RoleGrantWire.Permanent)];

    /// <summary>The screen behind the numbered list, with every account on its page.</summary>
    public async Task<MembersScreen> ScreenAsync(Func<bool>? isOffline = null, Action<TimeSpan>? onDelay = null)
    {
        MembersScreen screen = new(
            () => this.Client.Members,
            () => this.Client.Roles,
            () => this.Client.Compliance,
            node => !this.Denied.Contains(node),
            static () => Self,
            isOffline,
            (time, _) =>
            {
                onDelay?.Invoke(time);
                return Task.CompletedTask;
            },
            this.Time,
            () => this.People);
        await screen.LoadAsync().ConfigureAwait(false);
        screen.Show(this.Rows());
        return screen;
    }

    /// <summary>The people as the list gives them: every account, each with what the administrative list says.</summary>
    public IReadOnlyList<PersonRow> Rows() => [.. _members.Select(Person)];

    private static PersonRow Person(AdminMemberSnapshot account)
        => new(
            Guid.Empty, account.MemberId, account.DisplayName, account.DisplayName, account.Email, string.Empty,
            string.Empty, string.Empty, string.Empty, 0, 0, default, account);

    private (OpStatus, PeoplePage?) List(PeopleQuery query)
    {
        this.Asked.Add(query);
        if (this.ListStatus != OpStatus.Ok)
        {
            return (this.ListStatus, null);
        }

        string slug = query.RoleId == Guid.Empty ? string.Empty : _roles.Single(r => r.RoleId == query.RoleId).Slug;
        PersonRow[] people =
        [
            .. _members
                .Where(m => query.AccountIds.Count == 0 || query.AccountIds.Contains(m.MemberId))
                .Where(m => slug.Length == 0 || m.RoleSlugs.Contains(slug))
                .Select(Person),
        ];
        return (OpStatus.Ok, new PeoplePage(StaffProtectionState.Unknown, people, null));
    }

    public static MemberRow Row(MembersScreen screen, string name) => screen.Visible.Single(m => m.DisplayName == name);

    private static OrganizationRoleDefinitionWire Role(string slug, string name, short priority, string permission)
        => new() { RoleId = Guid.CreateVersion7(), Slug = slug, DisplayName = name, Priority = priority, Permissions = [permission], Inherits = [] };
}
