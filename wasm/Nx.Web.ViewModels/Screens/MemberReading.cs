// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// What one member list says about who is active. Both lists of the server are cut at a fixed size, so a member who is
/// missing from a cut list is unknown, never inactive.
/// </summary>
public sealed class MemberReading
{
    /// <summary>Most members <c>ListOrganizationMembers</c> returns (<c>MemberAccountService.ListOrganizationMembersAsync</c>).</summary>
    public const int BasicListLimit = 200;

    /// <summary>Most members <c>ListMembersForAdmin</c> returns (<c>MemberAdminService.MaxListedMembers</c>).</summary>
    public const int AdminListLimit = 5000;

    private readonly Dictionary<Guid, string> _names = [];
    private readonly HashSet<Guid> _inactive = [];
    private readonly bool _complete;

    private MemberReading(OpStatus status) => this.Status = status;

    private MemberReading(IReadOnlyList<OrganizationMemberSnapshot> basic)
    {
        this.Status = OpStatus.Ok;
        this.Active = basic;
        _complete = basic.Count < BasicListLimit;
        foreach (OrganizationMemberSnapshot member in basic)
        {
            _names[member.MemberId] = member.DisplayName;
        }
    }

    private MemberReading(IReadOnlyList<AdminMemberSnapshot> all)
    {
        this.Status = OpStatus.Ok;
        _complete = all.Count < AdminListLimit;
        foreach (AdminMemberSnapshot member in all)
        {
            _names[member.MemberId] = member.DisplayName;
            if (member.Status != MemberStatus.Active)
            {
                _ = _inactive.Add(member.MemberId);
            }
        }

        this.Active = [.. all
            .Where(static m => m.Status == MemberStatus.Active)
            .OrderBy(static m => VietnameseText.Fold(m.DisplayName), StringComparer.Ordinal)
            .Select(static m => new OrganizationMemberSnapshot(m.MemberId, m.DisplayName, m.Email))];
    }

    /// <summary>Gets the status of the request.</summary>
    public OpStatus Status { get; }

    /// <summary>Gets the active members the list holds.</summary>
    public IReadOnlyList<OrganizationMemberSnapshot> Active { get; } = [];

    /// <summary>Returns the name the list gives this member, or null.</summary>
    public string? NameOf(Guid memberId) => _names.GetValueOrDefault(memberId);

    /// <summary>Returns whether the list proves that this member cannot work now.</summary>
    public bool IsInactive(Guid memberId)
        => this.Status == OpStatus.Ok && (_inactive.Contains(memberId) || (_complete && !_names.ContainsKey(memberId)));

    /// <summary>
    /// Returns whether the member may read the administration list: the server wants an administration right on top of
    /// the directory right.
    /// </summary>
    public static bool CanReadAdminList(Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(can);
        return can(AdminPermissions.MemberRead) && (can(AdminPermissions.MemberUpdate) || can(AdminPermissions.MemberDisable));
    }

    /// <summary>
    /// Sends one request: the administration list, which carries the status, when the member may read it, otherwise the
    /// basic list of active members.
    /// </summary>
    public static async Task<MemberReading> ReadAsync(IMemberSocketClient client, Func<string, bool> can, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        if (CanReadAdminList(can))
        {
            (OpStatus status, IReadOnlyList<AdminMemberSnapshot> all) = await client.ListMembersForAdminAsync(ct).ConfigureAwait(false);
            if (status == OpStatus.Ok)
            {
                return new MemberReading(all);
            }

            if (status != OpStatus.Forbidden)
            {
                return new MemberReading(status);
            }
        }

        (OpStatus basicStatus, IReadOnlyList<OrganizationMemberSnapshot> basic) = await client.ListOrganizationMembersAsync(ct).ConfigureAwait(false);
        return basicStatus == OpStatus.Ok ? new MemberReading(basic) : new MemberReading(basicStatus);
    }
}
