// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Client gateway for direct WebSocket probing, SSH-style TOFU key pinning, and standalone sign-in. Every call throws
/// <see cref="System.IO.IOException"/> or <see cref="System.UnauthorizedAccessException"/> when what the device stores
/// cannot be read or written now; nothing was changed then, and a later attempt may succeed.
/// </summary>
public interface IServerConnectionGateway
{
    /// <summary>Probes <paramref name="rawServerInput"/>, returning a pinned server or a pending TOFU prompt.</summary>
    Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default);

    /// <summary>Persists user-confirmed TOFU server key into the known-hosts store.</summary>
    Task<PinnedServerEndpoint> TrustAndPinHostAsync(PinnedServerEndpoint pendingServer, CancellationToken ct = default);

    /// <summary>Connects with <c>AllowTofu = false</c> and signs in using pre-provisioned organization slug, email, and password.</summary>
    Task<PasswordSignInOutcome> SignInWithPasswordAsync(
        PinnedServerEndpoint server,
        string organizationSlug,
        string email,
        string password,
        CancellationToken ct = default);
}
