// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell.Scopes;

/// <summary>The attached workspace scopes and the server rail that mirrors them.</summary>
internal sealed class WorkspaceScopeRegistry
{
    private readonly Dictionary<string, WorkspaceScope> _scopes = new(StringComparer.Ordinal);
    // Accounts whose data is closed: on the rail by the name of their organization, with no workspace and no count.
    private readonly Dictionary<string, ServerAccountDescriptor> _closed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _claims = new(StringComparer.Ordinal);
    private readonly IVideoPlaybackFactory? _videoPlayback;
    private readonly IPrivacyNoticeClientSource? _privacyClients;
    private readonly Func<WorkspaceViewModel?> _active;
    private readonly Action<string> _onSelect;
    private readonly Action _serversChanged;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="WorkspaceScopeRegistry"/>.</summary>
    /// <param name="videoPlayback">Per-scope video playback, swept when a scope is removed, or <see langword="null"/>.</param>
    /// <param name="privacyClients">Privacy client source released with each removed session, or <see langword="null"/>.</param>
    /// <param name="active">Returns the currently active workspace.</param>
    /// <param name="onSelect">Invoked with the scope key when a rail item is selected.</param>
    /// <param name="serversChanged">Invoked after the rail, or a badge on it, may have changed.</param>
    /// <param name="time">Bounds how long a sign-out is waited for.</param>
    public WorkspaceScopeRegistry(
        IVideoPlaybackFactory? videoPlayback,
        IPrivacyNoticeClientSource? privacyClients,
        Func<WorkspaceViewModel?> active,
        Action<string> onSelect,
        Action serversChanged,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(active);
        ArgumentNullException.ThrowIfNull(onSelect);
        ArgumentNullException.ThrowIfNull(serversChanged);
        ArgumentNullException.ThrowIfNull(time);

        _videoPlayback = videoPlayback;
        _privacyClients = privacyClients;
        _active = active;
        _onSelect = onSelect;
        _serversChanged = serversChanged;
        _time = time;
    }

    /// <summary>Servers/accounts pinned on the navigation rail.</summary>
    public ObservableRangeList<ServerRailItemViewModel> Servers { get; } = [];

    /// <summary>Number of attached scopes.</summary>
    public int Count => _scopes.Count;

    /// <summary>The attached scopes.</summary>
    public IEnumerable<WorkspaceScope> Scopes => _scopes.Values;

    /// <summary>The attached workspaces.</summary>
    public IEnumerable<WorkspaceViewModel> Values => _scopes.Values.Select(static scope => scope.Workspace);

    /// <summary>Gets the workspace of <paramref name="scopeKey"/>.</summary>
    /// <param name="scopeKey">The scope key.</param>
    /// <param name="workspace">The workspace when found.</param>
    /// <returns>Whether the scope is attached.</returns>
    public bool TryGet(string scopeKey, out WorkspaceViewModel? workspace)
    {
        workspace = _scopes.TryGetValue(scopeKey, out WorkspaceScope? scope) ? scope.Workspace : null;
        return workspace is not null;
    }

    /// <summary>Whether a scope is attached.</summary>
    /// <param name="scopeKey">The scope key.</param>
    /// <returns>Whether the scope is attached.</returns>
    public bool Contains(string scopeKey) => _scopes.ContainsKey(scopeKey);

    /// <summary>Records that an attach of <paramref name="scopeKey"/> started; it supersedes every earlier one of that key.</summary>
    /// <param name="scopeKey">The scope key.</param>
    /// <returns>The claim to pass to <see cref="IsLatest"/>.</returns>
    public object Claim(string scopeKey) => _claims[scopeKey] = new object();

    /// <summary>Whether no attach of <paramref name="scopeKey"/> started after the one holding <paramref name="claim"/>.</summary>
    /// <param name="scopeKey">The scope key.</param>
    /// <param name="claim">The value <see cref="Claim"/> returned.</param>
    /// <returns>Whether the claim is still the latest.</returns>
    public bool IsLatest(string scopeKey, object claim)
        => _claims.TryGetValue(scopeKey, out object? latest) && ReferenceEquals(latest, claim);

    /// <summary>Registers (or replaces) a scope.</summary>
    /// <param name="scope">The scope.</param>
    public void Set(WorkspaceScope scope) => _scopes[scope.ScopeKey] = scope;

    /// <summary>Whether <paramref name="scope"/> is still the one attached under its key.</summary>
    /// <param name="scope">The scope.</param>
    /// <returns>Whether it is attached.</returns>
    public bool IsAttached(WorkspaceScope scope)
        => _scopes.TryGetValue(scope.ScopeKey, out WorkspaceScope? current) && ReferenceEquals(current, scope);

    /// <summary>Disposes the scope of <paramref name="scopeKey"/>, if any, and leaves it on the rail to be replaced.</summary>
    /// <param name="scopeKey">The scope key.</param>
    public async Task DisposeScopeAsync(string scopeKey)
    {
        if (_scopes.TryGetValue(scopeKey, out WorkspaceScope? scope))
        {
            await scope.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Disposes and removes every scope; nothing is signed out.</summary>
    public async Task DisposeAllAsync()
    {
        // A copy: the dictionary may change while a scope closes.
        foreach (WorkspaceScope scope in _scopes.Values.ToArray())
        {
            await scope.DisposeAsync().ConfigureAwait(true);
            _privacyClients?.Release(scope.Workspace.Session);
        }

        _scopes.Clear();
    }

    /// <summary>Puts an account with closed data on the rail; it goes with the next rebuild after it is attached.</summary>
    /// <param name="account">The account.</param>
    public void SetClosed(ServerAccountDescriptor account) => _closed[account.ScopeKey] = account;

    /// <summary>Takes a closed account off the rail at the next rebuild.</summary>
    /// <param name="scopeKey">The scope key.</param>
    public void RemoveClosed(string scopeKey) => _ = _closed.Remove(scopeKey);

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
        List<ServerRailItemViewModel> items = new(_scopes.Count + _closed.Count);
        foreach (KeyValuePair<string, WorkspaceScope> kvp in _scopes)
        {
            ServerAccountDescriptor account = kvp.Value.Workspace.Account;
            string initials = VietnameseTextFolder.ExtractInitials(account.OrganizationName);
            items.Add(new ServerRailItemViewModel(
                account.ScopeKey,
                initials,
                account.OrganizationName,
                _onSelect)
            {
                Workspace = kvp.Value.Workspace,
                IsSelected = string.Equals(kvp.Key, activeScopeKey, StringComparison.Ordinal),
                BadgeCount = kvp.Value.Workspace.ConversationList.ScopePriorityBadgeCount,
            });
        }

        foreach (ServerAccountDescriptor account in _closed.Values.Where(account => !_scopes.ContainsKey(account.ScopeKey)))
        {
            items.Add(new ServerRailItemViewModel(
                account.ScopeKey,
                VietnameseTextFolder.ExtractInitials(account.OrganizationName),
                account.OrganizationName,
                _onSelect)
            {
                IsSelected = string.Equals(account.ScopeKey, activeScopeKey, StringComparison.Ordinal),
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
            if (this.TryGet(item.ScopeKey, out WorkspaceViewModel? workspace) && workspace is not null)
            {
                item.BadgeCount = workspace.ConversationList.ScopePriorityBadgeCount;
            }
        }

        _serversChanged();
    }

    /// <summary>
    /// Removes a scope: sweeps its video copies, signs out when asked and disposes the workspace. A sign-out also
    /// invalidates the claim of the account, so an attach still pending is never shown.
    /// </summary>
    /// <param name="scopeKey">The scope key.</param>
    /// <param name="signOut">Whether to sign out; false when the server ended the session or its load failed.</param>
    /// <returns>What was removed, or <see langword="null"/> when the scope is not attached.</returns>
    public async Task<RemovedScope?> RemoveAsync(string scopeKey, bool signOut)
    {
        if (!_scopes.TryGetValue(scopeKey, out WorkspaceScope? scope))
        {
            return null;
        }

        if (signOut)
        {
            _ = _claims.Remove(scopeKey);
        }

        WorkspaceViewModel workspace = scope.Workspace;

        // By key: while the same account signs in again, the shell still shows the disposed workspace this scope replaced.
        bool wasActive = string.Equals(_active()?.Account.ScopeKey, scopeKey, StringComparison.Ordinal);
        _ = _scopes.Remove(scopeKey);
        _videoPlayback?.ForScope(scopeKey).SweepTemporaryCopies();

        // Explicit sign-out only: stop pushes to this device and tell the server before the socket closes. A session ended
        // by the server, a failed load, and app quit (which disposes workspaces elsewhere), send nothing.
        IWorkspaceSession session = workspace.Session;
        if (signOut)
        {
            // The stored token goes first: quitting during the steps below must not leave the account signed in.
            if (session is ISessionConnectionWorkspaceSession stored)
            {
                await BoundedSignOut.TryAsync(stored.ForgetTokenAsync, _time).ConfigureAwait(true);
            }

            if (session is IPushRegistrationWorkspaceSession push)
            {
                await BoundedSignOut.TryAsync(push.UnregisterPushAsync, _time).ConfigureAwait(true);
            }

            if (session is ISessionConnectionWorkspaceSession connection)
            {
                await BoundedSignOut.TryAsync(connection.SignOutAsync, _time).ConfigureAwait(true);
            }
        }

        await scope.DisposeAsync().ConfigureAwait(true);
        _privacyClients?.Release(session);

        string? nextScopeKey = null;
        using (Dictionary<string, WorkspaceScope>.Enumerator enumerator = _scopes.GetEnumerator())
        {
            if (enumerator.MoveNext())
            {
                nextScopeKey = enumerator.Current.Key;
            }
        }

        return new RemovedScope(wasActive, nextScopeKey, scope.IsLoading);
    }
}

/// <summary>Runs a step of a sign-out so that the caller can always go on to dispose the session.</summary>
internal static class BoundedSignOut
{
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(15);

    /// <summary>Waits for <paramref name="step"/> until the time limit; a failure or a timeout is not reported.</summary>
    /// <param name="step">The step, given the token that is cancelled at the limit.</param>
    /// <param name="time">The clock of the limit.</param>
    public static async Task TryAsync(Func<CancellationToken, Task> step, TimeProvider time)
    {
        using CancellationTokenSource limit = new(s_limit, time);
        try
        {
            await step(limit.Token).WaitAsync(limit.Token).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best effort and silent: if the server was not reached, the session stays active there. The steps themselves
            // remove the stored token and discard the push token, whatever this wait does.
        }
    }
}

/// <summary>Result of removing a scope from the registry.</summary>
/// <param name="WasActive">Whether the removed scope was the active one.</param>
/// <param name="NextScopeKey">The first remaining scope key, or <see langword="null"/> when none remain.</param>
/// <param name="WasLoading">Whether the scope was removed before its first load finished.</param>
internal readonly record struct RemovedScope(bool WasActive, string? NextScopeKey, bool WasLoading);
