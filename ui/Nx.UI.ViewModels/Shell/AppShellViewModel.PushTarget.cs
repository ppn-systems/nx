// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.UI.ViewModels.Shell.Scopes;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>
/// Opens what a tapped notification points at. At most one target waits, in memory only, until nothing stands in the
/// way: the start-up restore, the lock, the privacy notice, or an account of the organization that is not there yet.
/// </summary>
public sealed partial class AppShellViewModel
{
    private static readonly TimeSpan s_pushTargetLife = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_pushRoomWait = TimeSpan.FromSeconds(30);

    private PendingPushTarget? _pushTarget;
    private Action? _stopWaitingForRoom;
    private IWorkspaceSession? _restoredForPushTarget;
    private bool _isStartUpRestoreRunning;
    private bool _isOrganizationRestoreRunning;
    private int _explicitSignOuts;

    /// <summary>
    /// Opens <paramref name="target"/> now, or keeps it until it can be opened; it replaces the one still waiting. It is
    /// dropped ten minutes after this call and by an explicit sign-out. Never throws.
    /// </summary>
    /// <param name="target">What the tapped notification points at.</param>
    public Task OpenPushTargetAsync(PushTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        this.DropPushTarget();
        _pushTarget = new PendingPushTarget(target, _time.GetUtcNow());
        return this.TryOpenPushTargetAsync();
    }

    private void DropPushTarget()
    {
        _pushTarget = null;
        _stopWaitingForRoom?.Invoke();
        _stopWaitingForRoom = null;
    }

    private void DropPushTargetOnSignOut()
    {
        _explicitSignOuts++;
        this.DropPushTarget();
    }

    // What covers the workspace closes, as for a tapped push. A toast that names a conversation the list does not have
    // is a customer's task, which is asked for.
    private Task OpenToastRoomAsync(Guid roomId)
    {
        if (this.ActiveWorkspace is not { } workspace)
        {
            return Task.CompletedTask;
        }

        if (roomId != Guid.Empty)
        {
            this.CloseWhatCoversTheWorkspace();
        }

        return workspace.ShowAndSelectRoomAsync(roomId);
    }

    // Called whenever one of the things a target waits for has ended.
    private async Task TryOpenPushTargetAsync()
    {
        try
        {
            if (_disposed || _pushTarget is not { } pending)
            {
                return;
            }

            DateTimeOffset now = _time.GetUtcNow();
            if (now - pending.TappedAt >= s_pushTargetLife || now > pending.RoomDeadline)
            {
                this.DropPushTarget();
                return;
            }

            if (_isStartUpRestoreRunning)
            {
                return;
            }

            // A resume after the timeout must not show the room first and lock afterwards.
            _ = this.EvaluateIdleLock();
            if (this.IsWorkspaceLocked || this.PrivacyNotice.IsBlocking || _privacyGate.IsHolding)
            {
                return;
            }

            WorkspaceScope[] attached = [.. _scopes.Scopes.Where(scope => scope.Workspace.Account.OrganizationId == pending.Target.OrganizationId)];
            // A closed account of the organization is waited for; restoring it again would not open it sooner.
            if (attached.Length == 0 && _closed.Values.Any(account => account.Account.OrganizationId == pending.Target.OrganizationId))
            {
                return;
            }

            if (attached.Length == 0)
            {
                await this.RestoreForPushTargetAsync(pending).ConfigureAwait(true);
                return;
            }

            // While the server's lists are read, only a room the store brought opens: the rest waits for what they say.
            Guid? wanted = RoomOf(pending.Target);
            WorkspaceViewModel[] loaded =
            [
                .. attached
                    .Where(scope => !scope.IsLoading && (!scope.IsReadingServer || (wanted is { } room && scope.Workspace.HasRoom(room))))
                    .Select(static scope => scope.Workspace),
            ];
            if (loaded.Length > 0)
            {
                await this.ShowPushTargetAsync(pending, loaded).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // A tap that cannot be followed leaves the app where it is; an unreadable vault leaves the target waiting.
        }
    }

    private static Guid? RoomOf(PushTarget target)
        => target switch
        {
            RoomPushTarget room => room.RoomId,
            ConversationPushTarget conversation => conversation.ConversationId,
            _ => null,
        };

    private async Task ShowPushTargetAsync(PendingPushTarget pending, WorkspaceViewModel[] loaded)
    {
        // A customer conversation is a room of the client too, only of another section.
        Guid? roomId = RoomOf(pending.Target);
        WorkspaceSection section = pending.Target is ConversationPushTarget ? WorkspaceSection.Omnichannel : WorkspaceSection.InternalChat;

        // The active account first, then another one that has the room.
        WorkspaceViewModel[] ordered = [.. loaded.OrderByDescending(workspace => ReferenceEquals(workspace, this.ActiveWorkspace))];
        WorkspaceViewModel chosen = ordered.FirstOrDefault(workspace => roomId is { } id && workspace.HasRoom(id)) ?? ordered[0];
        bool hasRoom = roomId is { } wanted && chosen.HasRoom(wanted);
        if (pending.RoomDeadline is not null && !hasRoom)
        {
            return;
        }

        // Leaving the choose-server screen can make the idle lock apply.
        if (!this.SwitchToScope(chosen.Account.ScopeKey) || this.EvaluateIdleLock())
        {
            return;
        }

        this.CloseWhatCoversTheWorkspace();
        switch (pending.Target)
        {
            case CustomerPushTarget customer:
                this.DropPushTarget();
                await chosen.ShowCustomerRecordAsync(customer.ContactId).ConfigureAwait(true);
                break;

            case AnnouncementPushTarget:
                this.DropPushTarget();
                this.Settings.OpenAt(SettingsSection.Announcements);
                await chosen.Announcements.LoadAsync().ConfigureAwait(true);
                break;

            case RoomPushTarget or ConversationPushTarget when hasRoom:
                this.DropPushTarget();
                await chosen.ShowRoomAsync(roomId.GetValueOrDefault()).ConfigureAwait(true);
                break;

            case ConversationPushTarget:
                // Older than the loaded page, perhaps: it is asked for over the customer list.
                this.DropPushTarget();
                chosen.ShowConversationList(section);
                await chosen.OpenCustomerConversationAsync(roomId.GetValueOrDefault()).ConfigureAwait(true);
                break;

            case RoomPushTarget:
                // A room the list does not have is never asked for: it is opened only if the list brings it.
                chosen.ShowConversationList(section);
                this.WaitForRoom(pending, chosen);
                break;

            default:
                this.DropPushTarget();
                break;
        }
    }

    private void WaitForRoom(PendingPushTarget pending, WorkspaceViewModel workspace)
    {
        pending.RoomDeadline = _time.GetUtcNow() + s_pushRoomWait;

        void OnListChanged() => _dispatcher.Post(() => _ = this.TryOpenPushTargetAsync());

        // The member opening any room ends the wait.
        void OnRoomChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(workspace.Room.ActiveRoomId) && workspace.Room.ActiveRoomId != Guid.Empty)
            {
                this.DropPushTarget();
            }
        }

        void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(workspace.Navigation.IsMobileConversationOpen) && workspace.Navigation.IsMobileConversationOpen)
            {
                this.DropPushTarget();
            }
        }

        workspace.ConversationList.Refreshed += OnListChanged;
        workspace.Room.PropertyChanged += OnRoomChanged;
        workspace.Navigation.PropertyChanged += OnNavigationChanged;
        _stopWaitingForRoom = () =>
        {
            workspace.ConversationList.Refreshed -= OnListChanged;
            workspace.Room.PropertyChanged -= OnRoomChanged;
            workspace.Navigation.PropertyChanged -= OnNavigationChanged;
        };
    }

    private void CloseWhatCoversTheWorkspace()
    {
        if (this.Settings.IsOpen)
        {
            this.Settings.Close();
        }

        if (this.Profile.IsOpen)
        {
            this.Profile.LeaveAccount();
        }

        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            workspace.MessageTimeline.PhotoViewer.IsOpen = false;
        }
    }

    // Asked once for a target, and by one target at a time, so that a stored session is never restored twice.
    private async Task RestoreForPushTargetAsync(PendingPushTarget pending)
    {
        if (pending.IsRestoreAsked || _isOrganizationRestoreRunning || _gateway is not ISessionRestoreGateway restore)
        {
            return;
        }

        pending.IsRestoreAsked = true;
        _isOrganizationRestoreRunning = true;
        int signOuts = _explicitSignOuts;
        Guid organizationId = pending.Target.OrganizationId;

        bool isGivenUp = false;

        // Something else came to stand for this organization, or for the shell, while the session was being restored.
        bool IsSuperseded()
        {
            // Holding this one would sign the held one out; a sign-in made meanwhile wins over the stored session.
            bool superseded = _disposed || signOuts != _explicitSignOuts
                || _privacyGate.IsHolding
                || _scopes.Scopes.Any(scope => scope.Workspace.Account.OrganizationId == organizationId);
            if (superseded)
            {
                isGivenUp = true;
                pending.IsRestoreAsked = false;
            }

            return superseded;
        }

        try
        {
            // Off the UI thread, as the start-up restore is.
            IWorkspaceSession? session = await Task.Run(() => restore.RestoreSessionAsync(organizationId)).ConfigureAwait(true);
            if (session is not null)
            {
                // Attaching this session does not unlock the workspace, should it have been locked meanwhile.
                _restoredForPushTarget = session;
                await _privacyGate.AttachOrHoldRestoredAsync(session, CancellationToken.None, IsSuperseded).ConfigureAwait(true);

                // While it was here the start-up restore could not get this account: it comes back as if never asked for.
                if (isGivenUp && _listedAtStart.Contains(session.Account.ScopeKey))
                {
                    await this.RestoreAccountAsync(restore, session.Account.ScopeKey, isFirst: false, CancellationToken.None)
                        .ConfigureAwait(true);
                    this.GoOnRestoring();
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // A restore that fails leaves the target waiting for a sign-in.
        }
        finally
        {
            _isOrganizationRestoreRunning = false;
        }

        // However the restore ended, a newer target may have been waiting for it, or an account may now be there.
        await this.TryOpenPushTargetAsync().ConfigureAwait(true);
    }

    private sealed class PendingPushTarget(PushTarget target, DateTimeOffset tappedAt)
    {
        public PushTarget Target { get; } = target;

        public DateTimeOffset TappedAt { get; } = tappedAt;

        public bool IsRestoreAsked { get; set; }

        /// <summary>Set once the list is shown in place of a room it does not have yet.</summary>
        public DateTimeOffset? RoomDeadline { get; set; }
    }
}
