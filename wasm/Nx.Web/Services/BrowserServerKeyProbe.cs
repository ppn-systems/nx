// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Trust;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.Services;

/// <summary>
/// <see cref="IServerKeyProbe"/> over the shared <see cref="ServerProbeClient"/>. The only place in the portal that
/// reaches the observation-only TOFU probe; the probe client owns its flags and never persists a key.
/// </summary>
internal sealed class BrowserServerKeyProbe(BuildInfo build) : IServerKeyProbe
{
    public async Task<ServerKeyProbeResult> ProbeAsync(Uri webSocketUri, string? pinnedPublicKeyHex, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(webSocketUri);
        ServerProbeOutcome outcome = await ServerProbeClient
            .ProbeAsync(webSocketUri.ToString(), pinnedPublicKeyHex, ClientPlatform.Web, build.Id, ct)
            .ConfigureAwait(false);
        return new ServerKeyProbeResult(outcome.Status, outcome.ServerPublicKeyHex, outcome.HostKey);
    }
}
