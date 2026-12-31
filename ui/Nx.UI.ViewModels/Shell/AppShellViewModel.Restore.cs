// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.ViewModels.Shell;

/// <summary>
/// Brings back every stored account at start: the one shown last first and on screen, the others one at a time onto the
/// rail, and at the end those that need a new password or their privacy notice. What the member does meanwhile wins.
/// </summary>
public sealed partial class AppShellViewModel
{
    private const int Quiet = -1;

    // A restored session that is not attached yet: Quiet, or the member's action count when it was allowed the screen.
    private readonly Dictionary<IWorkspaceSession, int> _restored = new(ReferenceEqualityComparer.Instance);
    private readonly List<IWorkspaceSession> _waitingForGate = [];

    // Put on the hold after waiting: a sign-in takes the hold from them without signing them out.
    private readonly HashSet<IWorkspaceSession> _served = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _decidedByMember = new(StringComparer.Ordinal);
    private readonly HashSet<string> _listedAtStart = new(StringComparer.Ordinal);
    private int _memberActions;
    private bool _hasShownRestored;
    private bool _isRestoringAccounts;
    private bool _isServingWaiting;

    /// <summary>
    /// True from the start of the restore until the first account is settled: its workspace, its closed data, its privacy
    /// notice or new password, or the need to sign in. Any act of the member ends it too.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingSignInForm))]
    [NotifyPropertyChangedFor(nameof(IsShowingStartScreen))]
    public partial bool IsStarting { get; private set; }

    /// <summary>True when the start screen stands where the sign-in form would.</summary>
    public bool IsShowingStartScreen => this.IsStarting && this.IsShowingChooseServer;

    /// <summary>True when the sign-in form is drawn: <see cref="IsShowingChooseServer"/>, once the start is over.</summary>
    public bool IsShowingSignInForm => this.IsShowingChooseServer && !this.IsStarting;

    private void EndStartScreen() => this.IsStarting = false;

    // A sign-in, a sign-out, a switch or a restored account has settled what the screen shows.
    private bool IsScreenSettled => _memberActions > 0 || _hasShownRestored;

    /// <summary>
    /// Restores every stored account without waiting for the network: first the one shown last, with its cached data,
    /// then the others without taking the screen. Does nothing when a scope is already attached or the gateway cannot
    /// restore. Never throws.
    /// </summary>
    public async Task RestoreLastSessionAsync(CancellationToken ct = default)
    {
        if (_gateway is not ISessionRestoreGateway restore || _scopes.Count > 0)
        {
            return;
        }

        IReadOnlyList<string> accounts = [];
        _isStartUpRestoreRunning = true;
        _isRestoringAccounts = true;
        this.IsStarting = true;
        try
        {
            try
            {
                // Vault, preference and local-store I/O must not run on the UI thread: restore off-thread, attach back on
                // the captured context.
                accounts = await Task.Run(() => this.ListAccountsToRestoreAsync(restore, ct), ct).ConfigureAwait(true);
                _listedAtStart.UnionWith(accounts);
                if (accounts.Count > 0)
                {
                    await this.RestoreAccountAsync(restore, accounts[0], isFirst: true, ct).ConfigureAwait(true);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A vault that cannot be read falls back to the choose-server screen.
            }
            finally
            {
                _isStartUpRestoreRunning = false;
                this.EndStartScreenUnlessHeld();
            }

            // A tapped notification waits for the first account only, and the other accounts do not wait for it.
            Task opened = this.TryOpenPushTargetAsync();
            for (int i = 1; i < accounts.Count && !_disposed; i++)
            {
                await this.RestoreAccountAsync(restore, accounts[i], isFirst: false, ct).ConfigureAwait(true);
            }

            await opened.ConfigureAwait(true);
        }
        finally
        {
            _isRestoringAccounts = false;
        }

        await this.ServeWaitingAsync().ConfigureAwait(true);
    }

    // A held account whose notice is still being asked for is not settled: the notice, or the workspace, ends the start.
    private void EndStartScreenUnlessHeld()
    {
        if (!_privacyGate.IsHolding || this.PrivacyNotice.IsBlocking || this.RequiredPassword.IsBlocking)
        {
            this.EndStartScreen();
        }
    }

    private async Task<IReadOnlyList<string>> ListAccountsToRestoreAsync(ISessionRestoreGateway restore, CancellationToken ct)
    {
        IReadOnlyList<string> stored = await restore.ListStoredAccountsAsync(ct).ConfigureAwait(false);
        if (stored.Count < 2)
        {
            return stored;
        }

        string shownLast = await this.Settings.ReadShownAccountAsync().ConfigureAwait(false);
        return [.. stored.OrderByDescending(scopeKey => string.Equals(scopeKey, shownLast, StringComparison.Ordinal))];
    }

    private async Task RestoreAccountAsync(ISessionRestoreGateway restore, string scopeKey, bool isFirst, CancellationToken ct)
    {
        try
        {
            if (this.IsAccountTaken(scopeKey))
            {
                return;
            }

            AccountRestore restored = await Task.Run(() => restore.RestoreAccountAsync(scopeKey, ct), ct).ConfigureAwait(true);
            if (restored.Session is not { } session)
            {
                if (restored is { Status: AccountRestoreStatus.Fault, Account: { } account } && !this.IsAccountTaken(scopeKey))
                {
                    this.HoldUnrestored(restore, account, isFirst && this.CanTakeScreen());
                }

                return;
            }

            if (!(isFirst && this.CanTakeScreen()))
            {
                bool needsGate;
                try
                {
                    needsGate = await _privacyGate.NeedsGateAsync(session, ct).ConfigureAwait(true);
                }
                catch (Exception)
                {
                    await _privacyGate.ReleaseAsync(session).ConfigureAwait(true);
                    throw;
                }

                if (needsGate)
                {
                    await this.WaitForGateAsync(session).ConfigureAwait(true);
                    return;
                }
            }

            await this.AttachRestoredAsync(session, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An account that cannot be restored does not stop the next one.
        }
    }

    private async Task AttachRestoredAsync(IWorkspaceSession session, CancellationToken ct)
    {
        string scopeKey = session.Account.ScopeKey;
        bool takesScreen = this.CanTakeScreen();
        _restored[session] = takesScreen ? _memberActions : Quiet;
        await _privacyGate.AttachOrHoldRestoredAsync(session, ct, () => this.IsAccountTaken(scopeKey)).ConfigureAwait(true);
        _hasShownRestored |= takesScreen;
    }

    // Asked at the moment of queueing: the shell may be gone, or the member may have signed in to the account meanwhile.
    private async Task WaitForGateAsync(IWorkspaceSession session)
    {
        if (this.IsAccountTaken(session.Account.ScopeKey))
        {
            await _privacyGate.ReleaseAsync(session).ConfigureAwait(true);
        }
        else
        {
            _waitingForGate.Add(session);
        }
    }

    private bool CanTakeScreen() => !this.IsScreenSettled && this.ActiveWorkspace is null && !_privacyGate.IsHolding;

    // Its stored session is not to be attached: the member decided about the account, or it is here already.
    private bool IsAccountTaken(string scopeKey)
        => _disposed
            || _decidedByMember.Contains(scopeKey)
            || _scopes.Contains(scopeKey)
            || (_closed.TryGetValue(scopeKey, out HeldAccount? held) && held.Session is not null);

    // Null for a session the member signed in, which takes the screen. A restored one takes it only while the member's action
    // count is still the returned one.
    private int? ScreenAllowance(IWorkspaceSession session)
    {
        _ = _served.Remove(session);
        return _restored.Remove(session, out int allowedAt) ? allowedAt : null;
    }

    // A restored session that is released or discarded is never attached: nothing is kept for it.
    private void ForgetRestored(IWorkspaceSession session)
    {
        _ = _restored.Remove(session);
        _ = _served.Remove(session);
        if (ReferenceEquals(session, _restoredForPushTarget))
        {
            _restoredForPushTarget = null;
        }
    }

    private void ShowOnRail(string scopeKey)
    {
        _scopes.RebuildServerRail(this.ActiveWorkspace?.Account.ScopeKey ?? string.Empty);
        _endedSessions.Forget(scopeKey);
        this.GoOnRestoring();
        _ = this.TryOpenPushTargetAsync();
    }

    // Called whenever the screen, the lock, a gate or the accounts changed.
    private void GoOnRestoring()
    {
        if (_gateway is ISessionRestoreGateway)
        {
            _dispatcher.Post(() =>
            {
                this.PutAccountBehindSignIn();
                _ = this.ServeWaitingAsync();
            });
        }
    }

    // With no account behind the sign-in screen the restored ones on the rail could not be reached: one stands behind it,
    // and the screen stays.
    private void PutAccountBehindSignIn()
    {
        if (_disposed || !this.IsScreenSettled || this.ActiveWorkspace is not null || this.ClosedAccount is not null
            || !this.IsShowingChooseServer || _privacyGate.IsHolding)
        {
            return;
        }

        if (_scopes.Scopes.FirstOrDefault() is not { } scope)
        {
            if (_closed.Values.FirstOrDefault() is { } closed)
            {
                this.ShowClosed(closed);
                this.ChooseServer.CanCancel = true;
                this.IsShowingChooseServer = true;
            }

            return;
        }

        this.ActiveWorkspace = scope.Workspace;
        this.UpdateSettingsAccountSummary(scope.Workspace);
        _ = this.RefreshActiveAccountAvatarAsync(scope.Workspace.Session);
        _scopes.Activate(scope.ScopeKey);
        this.ChooseServer.CanCancel = true;
    }

    // One account at a time, and only while nothing else holds the screen: a held session is never replaced by these.
    private async Task ServeWaitingAsync()
    {
        if (_isRestoringAccounts || _isServingWaiting)
        {
            return;
        }

        _isServingWaiting = true;
        try
        {
            while (_waitingForGate.Count > 0 && this.IsGateFree())
            {
                IWorkspaceSession session = _waitingForGate[0];
                _waitingForGate.RemoveAt(0);
                await this.ServeAsync(session).ConfigureAwait(true);
            }
        }
        finally
        {
            _isServingWaiting = false;
        }
    }

    private bool IsGateFree()
        => !_disposed
            && !_privacyGate.IsHolding
            && !this.PrivacyNotice.IsBlocking
            && !this.RequiredPassword.IsBlocking
            && !this.IsWorkspaceLocked
            && !(this.IsShowingChooseServer && this.IsScreenSettled);

    // A sign-out left no account to stand behind the sign-in screen: the next waiting one comes now, not while the member
    // types, and the one after it when that is declined too.
    private async Task ServeInPlaceOfSignedOutAsync()
    {
        while (!_disposed
            && this.HasNoAccount
            && !_privacyGate.IsHolding
            && !this.PrivacyNotice.IsBlocking
            && _waitingForGate.Count > 0)
        {
            IWorkspaceSession session = _waitingForGate[0];
            _waitingForGate.RemoveAt(0);
            await this.ServeAsync(session).ConfigureAwait(true);
        }
    }

    private async Task ServeAsync(IWorkspaceSession session)
    {
        try
        {
            // The server may have ended it while it waited.
            if (session is ISessionConnectionWorkspaceSession { ConnectionState: WorkspaceConnectionState.SignedOut })
            {
                await _privacyGate.ReleaseAsync(session).ConfigureAwait(true);
                this.OnHeldSessionEnded(session.Account);
            }
            else if (this.IsAccountTaken(session.Account.ScopeKey))
            {
                await _privacyGate.ReleaseAsync(session).ConfigureAwait(true);
            }
            else
            {
                _ = _served.Add(session);
                await this.AttachRestoredAsync(session, CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // As for the others: the next one is served.
        }
    }

    private async Task ReleaseWaitingAsync(Predicate<IWorkspaceSession> matches)
    {
        IWorkspaceSession[] released = [.. _waitingForGate.Where(session => matches(session))];
        _ = _waitingForGate.RemoveAll(matches);
        foreach (IWorkspaceSession session in released)
        {
            await _privacyGate.ReleaseAsync(session).ConfigureAwait(true);
        }
    }

    private async Task OnMemberSignedInAsync(IWorkspaceSession session)
    {
        string scopeKey = session.Account.ScopeKey;
        _memberActions++;
        this.EndStartScreen();
        this.DropMeasurementOf(scopeKey);
        _ = _decidedByMember.Add(scopeKey);
        _isAddingServer = false;
        this.StopSigningOut(scopeKey);
        this.Settings.RememberShownAccount(scopeKey);

        // A restored account of another scope gives up the hold without being signed out, and waits for it again.
        if (_privacyGate.SetAside(held => _served.Contains(held)
            && !string.Equals(held.Account.ScopeKey, scopeKey, StringComparison.Ordinal)) is { } aside)
        {
            _ = _served.Remove(aside);
            await this.WaitForGateAsync(aside).ConfigureAwait(true);
        }

        await this.ReleaseWaitingAsync(waiting => string.Equals(waiting.Account.ScopeKey, scopeKey, StringComparison.Ordinal))
            .ConfigureAwait(true);
        await _privacyGate.OnSignedInAsync(session).ConfigureAwait(true);
    }

    private void OnMemberSignedOut(string scopeKey)
    {
        this.EndStartScreen();
        _ = _decidedByMember.Add(scopeKey);
        this.Settings.ForgetShownAccount(scopeKey);
        this.Settings.ForgetCustomerView(scopeKey);
        this.DropPushTargetOnSignOut();
        this.ForgetWaiting(scopeKey);
    }

    // Sign-out on the notice or password screen: of the held account, or of the shown one, which signs out as usual.
    private void OnHeldSignOut(string? heldScopeKey)
    {
        if (heldScopeKey is null)
        {
            this.DropPushTargetOnSignOut();
        }
        else
        {
            this.OnMemberSignedOut(heldScopeKey);
        }
    }

    // The member chose this account, on the rail or by following a notification.
    private bool SwitchToScope(string scopeKey)
    {
        this.EndStartScreen();
        if (!_scopes.Contains(scopeKey) && _closed.TryGetValue(scopeKey, out HeldAccount? closed))
        {
            closed.AllowedAt = ++_memberActions;
            _isAddingServer = false;
            this.Settings.RememberShownAccount(scopeKey);
            this.ShowClosed(closed);
            return true;
        }

        if (!this.ActivateScopeIfKnown(scopeKey))
        {
            return false;
        }

        _memberActions++;
        _isAddingServer = false;
        this.Settings.RememberShownAccount(scopeKey);
        return true;
    }
}
