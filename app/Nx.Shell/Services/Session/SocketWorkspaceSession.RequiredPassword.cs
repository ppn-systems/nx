// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Nx.Shell.Push;

namespace Nx.Shell.Services.Session;

/// <summary>What a temporary password holds back, and the start of it once the password is changed.</summary>
public sealed partial class SocketWorkspaceSession
{
    private readonly Lock _passwordGate = new();
    private volatile bool _isPasswordChangeRequired;
    private PushRegistrationCoordinator? _push;

    /// <inheritdoc />
    public bool IsPasswordChangeRequired => _isPasswordChangeRequired;

    /// <inheritdoc />
    public event Action? PasswordChangeRequirementEnded;

    // Member names, then push registration: both ask the server, which refuses them until the password is changed.
    private void StartAccountServices()
    {
        _ = _memberDirectory.HydrateAsync();

        // Push registration starts only after authentication; it never blocks and never throws into the UI.
        if (PushRegistrationHost.IsActive)
        {
            _push = new PushRegistrationCoordinator(
                PushRegistrationHost.TokenSource,
                _socket.PushDevices,
                PushRegistrationHost.DeviceIds,
                this.Account.ScopeKey, PushRegistrationHost.AppId,
                _loc.ActiveCulture.Name, _time);
            _push.Start();
        }
    }

    private void EndPasswordChangeRequirement()
    {
        lock (_passwordGate)
        {
            if (!_isPasswordChangeRequired || _disposed)
            {
                return;
            }

            _isPasswordChangeRequired = false;
            this.StartAccountServices();
        }

        this.PulseLocalData();
        this.PasswordChangeRequirementEnded?.Invoke();
    }
}
