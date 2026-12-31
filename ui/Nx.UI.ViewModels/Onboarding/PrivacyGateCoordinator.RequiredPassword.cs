// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.ViewModels.Onboarding;

/// <summary>
/// Holds a session with a temporary password in front of the privacy notice, in the same single hold: it is replaced,
/// discarded and released like a session that waits for its notice.
/// </summary>
internal sealed partial class PrivacyGateCoordinator
{
    private readonly RequiredPasswordViewModel _password;
    private readonly IUIDispatcher _dispatcher;
    private readonly Action<ServerAccountDescriptor> _sessionEnded;

    // Set while the held session is held for its password: takes the screen down.
    private Action? _leavePasswordScreen;

    private async Task HoldForPasswordAsync(IWorkspaceSession session, bool isRestored)
    {
        await this.HoldAsync(session).ConfigureAwait(true);
        if (!ReferenceEquals(_held, session))
        {
            return;
        }

        ISessionConnectionWorkspaceSession? connection = session as ISessionConnectionWorkspaceSession;

        // Both come from the connection, on any thread.
        void OnRequirementEnded() => _dispatcher.Post(() => _ = this.PassPasswordAsync(session, isRestored));
        void OnSessionEnded() => _dispatcher.Post(() => _ = this.DropEndedAsync(session));

        session.PasswordChangeRequirementEnded += OnRequirementEnded;
        connection?.SessionEnded += OnSessionEnded;

        _leavePasswordScreen = () =>
        {
            session.PasswordChangeRequirementEnded -= OnRequirementEnded;
            connection?.SessionEnded -= OnSessionEnded;

            _password.Hide();
        };
        _password.Show(session);

        // A resume may have ended the session or the requirement before this listened, and neither is raised twice.
        if (connection?.ConnectionState == WorkspaceConnectionState.SignedOut)
        {
            OnSessionEnded();
        }
        else if (!session.IsPasswordChangeRequired)
        {
            OnRequirementEnded();
        }
    }

    private void LeavePasswordScreen()
    {
        Action? leave = _leavePasswordScreen;
        _leavePasswordScreen = null;
        leave?.Invoke();
    }

    // The session goes on to the privacy notice, the way it came in.
    private async Task PassPasswordAsync(IWorkspaceSession session, bool isRestored)
    {
        if (!ReferenceEquals(_held, session))
        {
            return;
        }

        _ = this.Take();
        try
        {
            if (isRestored)
            {
                await this.AttachOrHoldRestoredAsync(session, CancellationToken.None).ConfigureAwait(true);
            }
            else
            {
                await this.OnSignedInAsync(session).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // The session was released or the attach disposed it; the choose-server screen stays.
        }
    }

    // The server ended a session that was still held: there is no password left to change on it.
    private async Task DropEndedAsync(IWorkspaceSession session)
    {
        if (!ReferenceEquals(_held, session))
        {
            return;
        }

        _ = this.Take();
        if (!_hasActiveWorkspace())
        {
            _setShowingChooseServer(true);
        }

        _sessionEnded(session.Account);

        await this.DiscardAsync(session).ConfigureAwait(true);
    }

    private async Task SignOutFromPasswordScreenAsync()
    {
        if (_leavePasswordScreen is not null)
        {
            await this.SignOutFromPrivacyGateAsync().ConfigureAwait(true);
        }
    }
}
