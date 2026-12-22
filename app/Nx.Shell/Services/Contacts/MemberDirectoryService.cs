// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Contacts;

/// <summary>The organization member directory and the cached member-name map the omnichannel concern reads.</summary>
internal sealed class MemberDirectoryService
{
    private readonly IMemberSocketClient _socket;
    private readonly IWorkspaceSessionState _state;
    private readonly Lock _lock = new();
    private static readonly IReadOnlyDictionary<Guid, string> s_noNames = System.Collections.Frozen.FrozenDictionary<Guid, string>.Empty;

    private IReadOnlyDictionary<Guid, string>? _names;

    public MemberDirectoryService(IMemberSocketClient socket, IWorkspaceSessionState state)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(state);
        _socket = socket;
        _state = state;
    }

    /// <summary>Returns the cached names, or an empty map when no directory was loaded yet; never calls the socket.</summary>
    internal IReadOnlyDictionary<Guid, string> CachedNames()
    {
        lock (_lock)
        {
            return _names ?? s_noNames;
        }
    }

    /// <summary>Lists the other members of the organization; a failed or empty listing is an empty list.</summary>
    public async Task<IReadOnlyList<ConversationMemberItem>> LoadOrganizationDirectoryAsync(CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<OrganizationMemberSnapshot> members) = await _socket
            .ListOrganizationMembersAsync(ct)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok || members.Count == 0)
        {
            return [];
        }

        List<ConversationMemberItem> result = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            OrganizationMemberSnapshot member = members[i];
            if (member.MemberId == _state.Account.MemberId)
            {
                continue;
            }

            result.Add(WorkspaceModelMapper.MapDirectoryMember(member));
        }

        return result;
    }

    /// <summary>Returns member id to display name, refreshing the cached directory when an id is unknown.</summary>
    internal async Task<IReadOnlyDictionary<Guid, string>> GetMemberNamesAsync(IReadOnlyList<Guid> neededIds, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, string>? current;
        lock (_lock)
        {
            current = _names;
        }

        if (current is not null)
        {
            bool allKnown = true;
            for (int i = 0; i < neededIds.Count; i++)
            {
                if (neededIds[i] != Guid.Empty && !current.ContainsKey(neededIds[i]))
                {
                    allKnown = false;
                    break;
                }
            }

            if (allKnown)
            {
                return current;
            }
        }

        try
        {
            IReadOnlyList<ConversationMemberItem> directory = await this.LoadOrganizationDirectoryAsync(ct).ConfigureAwait(false);
            Dictionary<Guid, string> map = new(directory.Count + 1)
            {
                [_state.Account.MemberId] = _state.Account.DisplayName,
            };
            for (int i = 0; i < directory.Count; i++)
            {
                map[directory[i].MemberId] = directory[i].DisplayName;
            }

            lock (_lock)
            {
                _names = map;
            }

            return map;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return current ?? new Dictionary<Guid, string> { [_state.Account.MemberId] = _state.Account.DisplayName };
        }
    }
}
