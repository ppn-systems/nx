// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>The attached workspace scopes and the server rail that mirrors them.</summary>
internal sealed class WorkspaceScopeRegistry
{
    private readonly Dictionary<string, WorkspaceViewModel> _scopes = new(StringComparer.Ordinal);
    private readonly IVideoPlaybackFactory? _videoPlayback;
    private readonly IPrivacyNoticeClientSource? _privacyClients;
    private readonly Func<WorkspaceViewModel?> _active;
    private readonly Action<string> _onSelect;
    private readonly Action _serversChanged;

    /// <summary>Initializes a new <see cref="WorkspaceScopeRegistry"/>.</summary>
    /// <param name="videoPlayback">Per-scope video playback, swept when a scope is removed, or <see langword="null"/>.</param>
    /// <param name="privacyClients">Privacy client source released with each removed session, or <see langword="null"/>.</param>
    /// <param name="active">Returns the currently active workspace.</param>
    /// <param name="onSelect">Invoked with the scope key when a rail item is selected.</param>
    /// <param name="serversChanged">Invoked after the rail contents were replaced or cleared.</param>
    public WorkspaceScopeRegistry(
        IVideoPlaybackFactory? videoPlayback,
        IPrivacyNoticeClientSource? privacyClients,
        Func<WorkspaceViewModel?> active,
        Action<string> onSelect,
        Action serversChanged)
    {
        ArgumentNullException.ThrowIfNull(active);
        ArgumentNullException.ThrowIfNull(onSelect);
        ArgumentNullException.ThrowIfNull(serversChanged);

        _videoPlayback = videoPlayback;
        _privacyClients = privacyClients;
        _active = active;
        _onSelect = onSelect;
        _serversChanged = serversChanged;
    }

    /// <summary>Servers/accounts pinned on the navigation rail.</summary>
    public ObservableRangeList<ServerRailItemViewModel> Servers { get; } = [];

    /// <summary>Number of attached scopes.</summary>
    public int Count => _scopes.Count;

    /// <summary>The attached workspaces.</summary>
    public IEnumerable<WorkspaceViewModel> Values => _scopes.Values;

    /// <summary>Gets the workspace of <paramref name="scopeKey"/>.</summary>
    /// <param name="scopeKey">The scope key.</param>
    /// <param name="workspace">The workspace when found.</param>
    /// <returns>Whether the scope is attached.</returns>
    public bool TryGet(string scopeKey, out WorkspaceViewModel? workspace) => _scopes.TryGetValue(scopeKey, out workspace);

    /// <summary>Whether a scope is attached.</summary>
    /// <param name="scopeKey">The scope key.</param>
    /// <returns>Whether the scope is attached.</returns>
    public bool Contains(string scopeKey) => _scopes.ContainsKey(scopeKey);

    /// <summary>Registers (or replaces) the workspace of a scope.</summary>
    /// <param name="scopeKey">The scope key.</param>
    /// <param name="workspace">The workspace.</param>
    public void Set(string scopeKey, WorkspaceViewModel workspace) => _scopes[scopeKey] = workspace;

    /// <summary>Removes every scope without disposing it.</summary>
    public void Clear() => _scopes.Clear();

    /// <summary>Marks the rail item of <paramref name="scopeKey"/> as the only selected one.</summary>
    /// <param name="scopeKey">The scope key.</param>
    public void Activate(string scopeKey)
    {
        for (int i = 0; i < this.Servers.Count; i++)
        {
            this.Servers[i].IsSelected = string.Equals(this.Servers[i].ScopeKey, scopeKey, StringComparison.Ordinal);
        }
    }

    /// <summary>Rebuilds the rail from the attached scopes.</summary>
    /// <param name="activeScopeKey">The scope key to mark selected.</param>
    public void RebuildServerRail(string activeScopeKey)
    {
        List<ServerRailItemViewModel> items = new(_scopes.Count);
        foreach (KeyValuePair<string, WorkspaceViewModel> kvp in _scopes)
        {
            ServerAccountDescriptor account = kvp.Value.Account;
            string initials = VietnameseTextFolder.ExtractInitials(account.OrganizationName);
            items.Add(new ServerRailItemViewModel(
                account.ScopeKey,
                initials,
                account.OrganizationName,
                _onSelect)
            {
                IsSelected = string.Equals(kvp.Key, activeScopeKey, StringComparison.Ordinal),
                BadgeCount = kvp.Value.ConversationList.ScopePriorityBadgeCount,
            });
        }

        this.Servers.ReplaceAll(items);
        _serversChanged();
    }

    /// <summary>Clears the rail.</summary>
    public void ClearServerRail()
    {
        this.Servers.Clear();
        _serversChanged();
    }

    /// <summary>Copies each workspace's priority badge count onto its rail item.</summary>
    public void RefreshRailBadges()
    {
        for (int i = 0; i < this.Servers.Count; i++)
        {
            ServerRailItemViewModel item = this.Servers[i];
            if (_scopes.TryGetValue(item.ScopeKey, out WorkspaceViewModel? workspace))
            {
                item.BadgeCount = workspace.ConversationList.ScopePriorityBadgeCount;
            }
        }
    }

    /// <summary>Removes a scope: sweeps its video copies, signs out (unless the server ended it) and disposes the workspace.</summary>
    /// <param name="scopeKey">The scope key.</param>
    /// <param name="endedByServer">Whether the server already ended the session.</param>
    /// <returns>What was removed, or <see langword="null"/> when the scope is not attached.</returns>
    public async Task<RemovedScope?> RemoveAsync(string scopeKey, bool endedByServer)
    {
        if (!_scopes.TryGetValue(scopeKey, out WorkspaceViewModel? workspace))
        {
            return null;
        }

        bool wasActive = ReferenceEquals(_active(), workspace);
        _ = _scopes.Remove(scopeKey);
        _videoPlayback?.ForScope(scopeKey).SweepTemporaryCopies();

        // Explicit sign-out only: stop pushes to this device and tell the server before the socket closes. A session ended
        // by the server, and app quit (which disposes workspaces elsewhere), send nothing.
        IWorkspaceSession session = workspace.Session;
        if (!endedByServer)
        {
            if (session is IPushRegistrationWorkspaceSession push)
            {
                await push.UnregisterPushAsync().ConfigureAwait(true);
            }

            if (session is ISessionConnectionWorkspaceSession connection)
            {
                await connection.SignOutAsync().ConfigureAwait(true);
            }
        }

        await workspace.DisposeAsync().ConfigureAwait(true);
        _privacyClients?.Release(session);

        string? nextScopeKey = null;
        using (Dictionary<string, WorkspaceViewModel>.Enumerator enumerator = _scopes.GetEnumerator())
        {
            if (enumerator.MoveNext())
            {
                nextScopeKey = enumerator.Current.Key;
            }
        }

        return new RemovedScope(wasActive, nextScopeKey);
    }
}

/// <summary>Result of removing a scope from the registry.</summary>
/// <param name="WasActive">Whether the removed scope was the active one.</param>
/// <param name="NextScopeKey">The first remaining scope key, or <see langword="null"/> when none remain.</param>
internal readonly record struct RemovedScope(bool WasActive, string? NextScopeKey);
