// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>
/// The accounts whose stored data is closed. A session opens its store with a value only the server gives, so until it
/// answered the account stands here, not in the workspace; and an account without an authenticated connection for
/// <see cref="OfflineCloseAfter"/> is closed and comes back here.
/// </summary>
/// <remarks>
/// An account is in one of these states: closed (only its stored sign-in exists), waiting for the server (here), open
/// (a workspace), open without a connection (a workspace whose time is running), closing (here, its workspace going).
/// </remarks>
public sealed partial class AppShellViewModel
{
    /// <summary>How long an open account may be without an authenticated connection.</summary>
    public static readonly TimeSpan OfflineCloseAfter = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan s_answerWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_watchInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_storeWait = TimeSpan.FromSeconds(10);

    private readonly Dictionary<string, HeldAccount> _closed = new(StringComparer.Ordinal);

    // Where an account that closed goes back to, until it is open again.
    private readonly Dictionary<string, LeftAt> _leftAt = new(StringComparer.Ordinal);
    private readonly Func<TimeSpan> _sinceBoot;
    private ITimer? _watch;

    /// <summary>The account whose closed data the screen stands for, or <see langword="null"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingClosedData))]
    [NotifyPropertyChangedFor(nameof(IsShowingWorkspace))]
    public partial ClosedAccountViewModel? ClosedAccount { get; set; }

    /// <summary>True when the screen of an account with closed data is shown.</summary>
    public bool IsShowingClosedData => this.ClosedAccount is not null && !this.IsShowingChooseServer;

    /// <summary>True when the workspace is shown.</summary>
    public bool IsShowingWorkspace => this.ClosedAccount is null && !this.IsShowingChooseServer;

    private bool HasNoAccount => _scopes.Count == 0 && _closed.Count == 0;

    // Without its value the session holds no store: it waits here, on the rail, and is attached when it has opened.
    private async Task HoldClosedAsync(IWorkspaceSession session, int? allowedAt)
    {
        string scopeKey = session.Account.ScopeKey;
        bool takesScreen = allowedAt is null || allowedAt == _memberActions;
        _ = _scopes.Claim(scopeKey);
        HeldAccount? replaced = _closed.GetValueOrDefault(scopeKey);
        HeldAccount account = new(session.Account)
        {
            Session = session,
            AllowedAt = takesScreen ? _memberActions : Quiet,
            AskedAt = this.MarkNow(),
            NeedsConnection = replaced?.NeedsConnection ?? _leftAt.ContainsKey(scopeKey),
        };
        _closed[scopeKey] = account;
        this.StartWatch();
        if (replaced is not null)
        {
            await this.DropAsync(replaced).ConfigureAwait(true);
        }

        // A newer sign-in of an account that is shown takes its place, as an attach would.
        if (_scopes.Contains(scopeKey))
        {
            bool wasShown = string.Equals(this.ActiveWorkspace?.Account.ScopeKey, scopeKey, StringComparison.Ordinal);
            _ = await _scopes.RemoveAsync(scopeKey, signOut: false).ConfigureAwait(true);
            if (wasShown)
            {
                this.ActiveWorkspace = null;
                takesScreen = true;
            }
        }

        if (!this.IsCurrent(account))
        {
            return;
        }

        if (session is ISessionConnectionWorkspaceSession connection)
        {
            account.Ended = () => _dispatcher.Post(() => _ = this.EndClosedAsync(account));
            connection.SessionEnded += account.Ended;
        }

        _scopes.SetClosed(session.Account);
        this.RebuildRail();
        if (takesScreen && (this.ActiveWorkspace is null || this.ClosedAccount is not null || allowedAt is null))
        {
            this.ShowClosed(account);
        }
        else if (string.Equals(this.ClosedAccount?.ScopeKey, scopeKey, StringComparison.Ordinal))
        {
            this.ShowClosed(account);
        }

        _hasShownRestored |= takesScreen;
        if (session is ISessionConnectionWorkspaceSession { ConnectionState: WorkspaceConnectionState.SignedOut })
        {
            await this.EndClosedAsync(account).ConfigureAwait(true);
            return;
        }

        _ = this.OpenWhenTheServerAnswersAsync(account);
    }

    private async Task OpenWhenTheServerAnswersAsync(HeldAccount account)
    {
        IWorkspaceSession session = account.Session!;
        string scopeKey = account.Account.ScopeKey;
        try
        {
            ILocalDataWorkspaceSession data = (ILocalDataWorkspaceSession)session;
            CancellationToken ct = account.Cancel.Token;
            bool opened = await Task.Run(() => data.OpenLocalDataAsync(ct), ct).ConfigureAwait(true);
            if (!this.IsCurrent(account))
            {
                return;
            }

            if (!opened)
            {
                await this.EndClosedAsync(account).ConfigureAwait(true);
                return;
            }

            await this.WriteBackAsync(session, scopeKey).ConfigureAwait(true);
            if (!this.IsCurrent(account))
            {
                return;
            }

            // Whoever looks at its closed screen gets its workspace, however it came to be there.
            bool isLookedAt = !this.IsShowingChooseServer && string.Equals(this.ClosedAccount?.ScopeKey, scopeKey, StringComparison.Ordinal);
            this.Forget(account);
            _restored[session] = isLookedAt ? _memberActions : account.AllowedAt;
            int? allowedAt = this.ScreenAllowance(session);
            await this.AttachAsync(session, allowedAt).ConfigureAwait(true);
            await this.GoBackAsync(scopeKey).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Cancelled, replaced or signed out meanwhile; anything else leaves the screen saying a connection is needed.
            if (this.IsCurrent(account))
            {
                account.NeedsConnection = true;
                this.RefreshClosedScreen(account);
            }
        }
    }

    private bool IsCurrent(HeldAccount account)
        => !_disposed && _closed.TryGetValue(account.Account.ScopeKey, out HeldAccount? held) && ReferenceEquals(held, account);

    // What could not be stored before the account closed is written now; what the store has stays as it is.
    private async Task WriteBackAsync(IWorkspaceSession session, string scopeKey)
    {
        if (!_leftAt.TryGetValue(scopeKey, out LeftAt? left))
        {
            return;
        }

        try
        {
            IReadOnlyDictionary<Guid, RoomDraftState> drafts = await session.LoadDraftsAsync().ConfigureAwait(true);
            foreach ((Guid roomId, RoomDraftState draft) in left.Drafts)
            {
                if (!drafts.TryGetValue(roomId, out RoomDraftState? stored)
                    || !string.Equals(stored.Text, draft.Text, StringComparison.Ordinal)
                    || stored.Mode != draft.Mode)
                {
                    await session.SaveDraftAsync(roomId, draft).ConfigureAwait(true);
                }
            }

            IReadOnlyList<KeptMessage> kept = await session.LoadKeptMessagesAsync().ConfigureAwait(true);
            HashSet<Guid> held = [.. kept.Select(static k => k.Message.ClientMessageId)];
            foreach (KeptMessage message in left.Messages.Where(m => !held.Contains(m.Message.ClientMessageId)))
            {
                await session.SaveKeptMessageAsync(message).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // A store that still cannot write changes nothing of what it holds.
        }
    }

    // The conversation the account was closed on.
    private async Task GoBackAsync(string scopeKey)
    {
        if (!_leftAt.Remove(scopeKey, out LeftAt? left)
            || _pushTarget is not null
            || !_scopes.TryGet(scopeKey, out WorkspaceViewModel? workspace)
            || workspace is null
            || !workspace.HasRoom(left.RoomId))
        {
            return;
        }

        await workspace.ShowRoomAsync(left.RoomId).ConfigureAwait(true);
    }

    // Leaves the list of closed accounts; the session is not touched.
    private void Forget(HeldAccount account)
    {
        _ = _closed.Remove(account.Account.ScopeKey);
        _scopes.RemoveClosed(account.Account.ScopeKey);
        account.Unsubscribe();
    }

    // Ends the waiting of one that is not to be opened, and releases its session.
    private async Task DropAsync(HeldAccount account)
    {
        account.Unsubscribe();
        await account.Cancel.CancelAsync().ConfigureAwait(true);
        if (account.Session is { } session)
        {
            await _privacyGate.ReleaseAsync(session).ConfigureAwait(true);
        }
    }

    // The server ended the session, or refused the value for the member's own state: as for an attached account.
    private async Task EndClosedAsync(HeldAccount account)
    {
        if (!this.IsCurrent(account))
        {
            return;
        }

        bool wasShown = string.Equals(this.ClosedAccount?.ScopeKey, account.Account.ScopeKey, StringComparison.Ordinal);
        this.Forget(account);
        _ = _leftAt.Remove(account.Account.ScopeKey);
        if (!this.HasNoAccount)
        {
            _endedSessions.Add(account.Account, account.Account.OrganizationName, wasShown);
        }

        this.LeaveClosedScreen(wasShown, endedByServer: true);
        await this.DropAsync(account).ConfigureAwait(true);
    }

    private async Task SignOutClosedAsync(string scopeKey)
    {
        if (!_closed.TryGetValue(scopeKey, out HeldAccount? account))
        {
            return;
        }

        this.OnMemberSignedOut(scopeKey);
        this.Forget(account);
        _ = _leftAt.Remove(scopeKey);
        this.LeaveClosedScreen(wasShown: true, endedByServer: false);
        await account.Cancel.CancelAsync().ConfigureAwait(true);
        if (account.Session is { } session)
        {
            // As for an attached account: the stored token goes first.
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

            await _privacyGate.ReleaseAsync(session).ConfigureAwait(true);
        }

        _ = this.ServeInPlaceOfSignedOutAsync();
    }

    // What stands in place of a closed account that is gone.
    private void LeaveClosedScreen(bool wasShown, bool endedByServer)
    {
        this.RebuildRail();
        if (!wasShown)
        {
            return;
        }

        this.ClosedAccount = null;
        if (_scopes.Scopes.FirstOrDefault() is { } open)
        {
            _ = this.ActivateScopeIfKnown(open.ScopeKey);
        }
        else if (_closed.Count > 0)
        {
            this.ShowClosed(_closed.Values.First());
        }
        else
        {
            this.ShowSignInScreen(endedByServer);
        }
    }

    private void ShowClosed(HeldAccount account)
    {
        string scopeKey = account.Account.ScopeKey;
        if (this.ActiveWorkspace is { } shown)
        {
            _ = shown.StoreDraftAsync();
        }

        if (this.Settings.IsOpen)
        {
            this.Settings.Close();
        }

        this.ActiveWorkspace = null;
        this.ClosedAccount = new ClosedAccountViewModel(scopeKey, account.Account.OrganizationName, _loc, () => this.SignOutClosedAsync(scopeKey))
        {
            NeedsConnection = account.NeedsConnection,
        };
        this.IsShowingChooseServer = false;
        _scopes.Activate(scopeKey);
        this.ChooseServer.CanCancel = true;
    }

    private void RefreshClosedScreen(HeldAccount account)
    {
        if (this.ClosedAccount is { } screen && string.Equals(screen.ScopeKey, account.Account.ScopeKey, StringComparison.Ordinal))
        {
            screen.NeedsConnection = account.NeedsConnection;
        }
    }

    private void RebuildRail()
        => _scopes.RebuildServerRail(this.ActiveWorkspace?.Account.ScopeKey ?? this.ClosedAccount?.ScopeKey ?? string.Empty);

    private AliveMark MarkNow() => new(_time.GetTimestamp(), _time.GetUtcNow(), _sinceBoot());

    // The longest of three clocks: one stops while the device sleeps, one can be set back, one may not be readable.
    private TimeSpan Since(AliveMark mark)
    {
        TimeSpan running = _time.GetElapsedTime(mark.Stamp);
        TimeSpan date = _time.GetUtcNow() - mark.Date;
        TimeSpan boot = _sinceBoot() - mark.SinceBoot;
        TimeSpan longest = running > date ? running : date;
        return longest > boot ? longest : boot;
    }

    private void StartWatch()
        => _watch ??= _time.CreateTimer(_ => _dispatcher.Post(this.CheckLocalData), null, s_watchInterval, s_watchInterval);

    // Runs each second, and before anything is shown when the app comes back to the front.
    private void CheckLocalData()
    {
        if (_disposed)
        {
            return;
        }

        foreach (WorkspaceScope scope in _scopes.Scopes.ToArray())
        {
            if (scope.LastAlive is not { } alive || scope.Workspace.Session is not ILocalDataWorkspaceSession data)
            {
                continue;
            }

            // Looked at before the connection: after a sleep it may still call itself up.
            if (this.Since(alive) >= OfflineCloseAfter)
            {
                _ = this.CloseAccountAsync(scope);
            }
            else if (data.HasAuthenticatedConnection)
            {
                scope.LastAlive = this.MarkNow();
            }
        }

        foreach (HeldAccount account in _closed.Values)
        {
            if (!account.NeedsConnection && this.Since(account.AskedAt) >= s_answerWait)
            {
                account.NeedsConnection = true;
                this.RefreshClosedScreen(account);
            }
        }
    }

    // Drafts and unsent messages are written first; then the workspace, the session with its store and the value go, and
    // the stored sign-in is resumed as at start.
    private async Task CloseAccountAsync(WorkspaceScope scope)
    {
        if (_gateway is not ISessionRestoreGateway restore)
        {
            return;
        }

        scope.LastAlive = null;
        WorkspaceViewModel workspace = scope.Workspace;
        string scopeKey = scope.ScopeKey;
        bool wasShown = ReferenceEquals(this.ActiveWorkspace, workspace);
        Guid roomId = workspace.Room.ActiveRoomId;
        HeldAccount account = new(workspace.Account)
        {
            AllowedAt = wasShown ? _memberActions : Quiet,
            AskedAt = this.MarkNow(),
            NeedsConnection = true,
        };
        _closed[scopeKey] = account;

        // Everything that shows something of the account goes before anything is waited for.
        workspace.MessageTimeline.PhotoViewer.IsOpen = false;
        Task written = workspace.StoreDraftAsync();
        (IReadOnlyDictionary<Guid, RoomDraftState> drafts, IReadOnlyList<KeptMessage> messages) = workspace.CopyUnsent();
        _leftAt[scopeKey] = new LeftAt(roomId, drafts, messages);
        _scopes.SetClosed(account.Account);
        if (wasShown)
        {
            this.Profile.ForgetAccount(scopeKey);
            this.Toast.HideAllButStanding();
            _alerts?.Clear();
            this.ShowClosed(account);
        }

        try
        {
            await written.WaitAsync(s_storeWait, _time).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Written again from the copy once the account is open.
        }

        _ = await _scopes.RemoveAsync(scopeKey, signOut: false).ConfigureAwait(true);
        if (!this.IsCurrent(account))
        {
            return;
        }

        this.RebuildRail();
        await this.ResumeClosedAsync(restore, account).ConfigureAwait(true);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The session is owned by the closed account or by the gate.")]
    private async Task ResumeClosedAsync(ISessionRestoreGateway restore, HeldAccount account)
    {
        string scopeKey = account.Account.ScopeKey;
        IWorkspaceSession? session = null;
        try
        {
            session = await Task.Run(() => restore.RestoreAccountAsync(scopeKey)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // As when the stored sign-in is gone.
        }

        if (!this.IsCurrent(account))
        {
            if (session is not null)
            {
                await _privacyGate.ReleaseAsync(session).ConfigureAwait(true);
            }

            return;
        }

        if (session is null)
        {
            // No stored sign-in to resume, so nothing can open the data before the member signs in again.
            await this.EndClosedAsync(account).ConfigureAwait(true);
            return;
        }

        // The way a restored account comes in: a new password or the privacy notice stands before it.
        _restored[session] = account.AllowedAt;
        await _privacyGate.AttachOrHoldRestoredAsync(session, CancellationToken.None).ConfigureAwait(true);
    }

    private async Task DisposeClosedAsync()
    {
        if (_watch is not null)
        {
            await _watch.DisposeAsync().ConfigureAwait(true);
        }

        foreach (HeldAccount account in _closed.Values.ToArray())
        {
            this.Forget(account);
            await this.DropAsync(account).ConfigureAwait(true);
        }
    }

    private sealed class HeldAccount(ServerAccountDescriptor account)
    {
        public ServerAccountDescriptor Account { get; } = account;

        public IWorkspaceSession? Session { get; set; }

        /// <summary>The member's action count when it was allowed the screen, or <see cref="Quiet"/>.</summary>
        public int AllowedAt { get; set; }

        public AliveMark AskedAt { get; set; }

        public bool NeedsConnection { get; set; }

        public CancellationTokenSource Cancel { get; } = new();

        public Action? Ended { get; set; }

        public void Unsubscribe()
        {
            if (this.Ended is not null && this.Session is ISessionConnectionWorkspaceSession connection)
            {
                connection.SessionEnded -= this.Ended;
                this.Ended = null;
            }
        }
    }

    private sealed record LeftAt(Guid RoomId, IReadOnlyDictionary<Guid, RoomDraftState> Drafts, IReadOnlyList<KeptMessage> Messages);
}

/// <summary>A moment on the three clocks an account's time without a connection is measured by.</summary>
public readonly record struct AliveMark(long Stamp, DateTimeOffset Date, TimeSpan SinceBoot);
