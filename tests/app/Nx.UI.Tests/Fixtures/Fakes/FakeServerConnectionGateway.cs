// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>
/// Offline <see cref="IServerConnectionGateway"/> for headless tests.
/// </summary>
public sealed class FakeServerConnectionGateway : IServerConnectionGateway
{
    /// <inheritdoc />
    public Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default)
        => throw new NotSupportedException();

    /// <inheritdoc />
    public Task<PinnedServerEndpoint> TrustAndPinHostAsync(PinnedServerEndpoint pendingServer, CancellationToken ct = default)
        => throw new NotSupportedException();

    /// <inheritdoc />
    public Task<PasswordSignInOutcome> SignInWithPasswordAsync(
        PinnedServerEndpoint server,
        string organizationSlug,
        string email,
        string password,
        CancellationToken ct = default)
        => throw new NotSupportedException();
}
