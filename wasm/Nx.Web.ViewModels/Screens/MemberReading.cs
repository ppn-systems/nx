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
/// missing from a cut list is unknown, never inactive; <see cref="NameMissingAsync"/> asks for such a member alone.
/// </summary>
public sealed class MemberReading
{
    /// <summary>
    /// Most single members one reading asks for. The server allows 30 profiles per 10 seconds, and other places of the
    /// portal share that limit.
    /// </summary>
    public const int LookupBudget = 10;

    /// <summary>Most members <c>ListMembersForAdmin</c> returns (<c>MemberAdminService.MaxListedMembers</c>).</summary>
    public const int AdminListLimit = 5000;

    private readonly Dictionary<Guid, string> _names = [];
    private readonly HashSet<Guid> _inactive = [];
    private readonly bool _complete;
    private readonly bool _cut;

    private MemberReading(OpStatus status) => this.Status = status;

    private MemberReading(IReadOnlyList<OrganizationMemberSnapshot> basic, bool hasMore)
    {
        this.Status = OpStatus.Ok;
        this.Active = basic;
        _complete = !hasMore;
        _cut = hasMore;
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

    /// <summary>
    /// Names the ids the first page did not reach, one request each and at most <see cref="LookupBudget"/> of them.
    /// <paramref name="known"/> keeps the answers, so that a later reading does not ask again. A failure ends the
    /// round: the names stay missing and the screen says so.
    /// </summary>
    public async Task NameMissingAsync(
        IMemberSocketClient client,
        IEnumerable<Guid> memberIds,
        Dictionary<Guid, string> known,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(memberIds);
        ArgumentNullException.ThrowIfNull(known);
        if (!_cut)
        {
            return;
        }

        int left = LookupBudget;
        foreach (Guid id in memberIds.ToList())
        {
            if (id == Guid.Empty || _names.ContainsKey(id))
            {
                continue;
            }

            if (!known.TryGetValue(id, out string? name))
            {
                if (left == 0)
                {
                    continue;
                }

                left--;

                try
                {
                    (OpStatus status, MemberProfileSnapshot? profile) = await client.GetMemberProfileAsync(id, ct).ConfigureAwait(false);
                    if (status != OpStatus.Ok || profile is null || string.IsNullOrWhiteSpace(profile.DisplayName))
                    {
                        continue;
                    }

                    name = profile.DisplayName;
                    known[id] = name;
                }
                catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
                {
                    left = 0;
                    continue;
                }
            }

            _names[id] = name;
        }
    }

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
    /// first page of the active members.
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

        MemberSearchSnapshot page = await client
            .SearchOrganizationMembersAsync(string.Empty, MemberSearchSnapshot.MaxPageSize, string.Empty, Guid.Empty, ct)
            .ConfigureAwait(false);
        return page.Status == OpStatus.Ok ? new MemberReading(page.Members, page.HasMore) : new MemberReading(page.Status);
    }
}
