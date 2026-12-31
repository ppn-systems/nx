// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// Offline <see cref="IServerConnectionGateway"/> used when running the UI in standalone showcase or headless test mode.
/// </summary>
public sealed class FakeServerConnectionGateway : IServerConnectionGateway
{
    /// <inheritdoc />
    public Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default)
    {
        _ = rawServerInput;
        _ = ct;
        return Task.FromResult(new ServerConnectionOutcome(
            false,
            ServerProbeStatus.NetworkError,
            null,
            null));
    }

    /// <inheritdoc />
    public Task<PinnedServerEndpoint> TrustAndPinHostAsync(PinnedServerEndpoint pendingServer, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(pendingServer);
    }

    /// <inheritdoc />
    public Task<PasswordSignInOutcome> SignInWithPasswordAsync(
        PinnedServerEndpoint server,
        string organizationSlug,
        string email,
        string password,
        CancellationToken ct = default)
    {
        _ = server;
        _ = organizationSlug;
        _ = email;
        _ = password;
        _ = ct;
        return Task.FromResult(new PasswordSignInOutcome(
            false,
            IdentityAuthFailure.None,
            null,
            Connection: ServerProbeStatus.NetworkError));
    }
}
