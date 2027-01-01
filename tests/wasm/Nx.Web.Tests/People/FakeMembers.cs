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
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.People;

namespace Nx.Web.Tests.People;

/// <summary>A members page over substitutes: an administrator (priority 200) and whoever a test adds.</summary>
internal sealed class FakeMembers
{
    public static readonly Guid Self = Guid.CreateVersion7();

    private readonly List<AdminMemberSnapshot> _members = [];

    public FakeMembers()
    {
        _ = this.Add("Admin", "admin@acme.vn", id: Self, roles: ["admin"]);
        _ = this.Client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult((this.ListStatus, (IReadOnlyList<AdminMemberSnapshot>)[.. _members])));
        _ = this.Client.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, new[]
        {
            Role("owner", "Owner", 255, "*"),
            Role("admin", "Administrator", 200, "organization.*"),
            Role("auditor", "Compliance Auditor", 155, "compliance.oversee.read"),
            Role("member", "Member", 100, "chat.message.post"),
            Role("teacher", "Giáo viên", 90, "chat.message.post"),
        })));
    }

    public ISocketSession Client { get; } = Substitute.For<ISocketSession>();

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
            this.Time);
        await screen.LoadAsync().ConfigureAwait(false);
        return screen;
    }

    public static MemberRow Row(MembersScreen screen, string name) => screen.Visible.Single(m => m.DisplayName == name);

    private static OrganizationRoleDefinitionWire Role(string slug, string name, short priority, string permission)
        => new() { Slug = slug, DisplayName = name, Priority = priority, Permissions = [permission], Inherits = [] };
}
