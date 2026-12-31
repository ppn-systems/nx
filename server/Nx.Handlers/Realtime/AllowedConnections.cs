// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

/// <summary>
/// The connections of a group that may receive one event, for a single multicast. It fails closed: a connection whose member
/// is not known (signed out, being disconnected) is left out. Only the members of a group can be read from it.
/// </summary>
internal sealed class AllowedConnections : IConnectionGroupRegistry
{
    private readonly IConnectionGroupRegistry _groups;
    private readonly ConnectionRegistry _registry;
    private readonly HashSet<MemberId> _hidden;
    private readonly IConnection? _excluded;

    public AllowedConnections(IConnectionGroupRegistry groups, ConnectionRegistry registry, MessageHiddenMembers hiddenFrom, IConnection? excluded)
    {
        _groups = groups;
        _registry = registry;
        _hidden = [.. hiddenFrom.MemberIds];
        _excluded = excluded;
    }

    public IReadOnlyCollection<IConnection> GetGroupMembers(string groupName)
    {
        List<IConnection> allowed = [];
        foreach (IConnection connection in _groups.GetGroupMembers(groupName))
        {
            if (!ReferenceEquals(connection, _excluded)
                && _registry.TryGetPrincipal(connection.ConnectionId, out AuthenticatedPrincipal? principal)
                && principal is not null
                && !_hidden.Contains(principal.MemberId))
            {
                allowed.Add(connection);
            }
        }

        return allowed;
    }

    public Task AddToGroupAsync(string groupName, IConnection connection, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task RemoveFromGroupAsync(string groupName, IConnection connection, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task RemoveFromAllGroupsAsync(IConnection connection, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}
