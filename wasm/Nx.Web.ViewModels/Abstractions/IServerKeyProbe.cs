// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common.Server;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>Probes the server key. The probe never persists a key.</summary>
public interface IServerKeyProbe
{
    /// <summary>
    /// Probes <paramref name="webSocketUri"/>: pinned when <paramref name="pinnedPublicKeyHex"/> is a valid key,
    /// otherwise an observation-only TOFU probe.
    /// </summary>
    Task<ServerKeyProbeResult> ProbeAsync(Uri webSocketUri, string? pinnedPublicKeyHex, CancellationToken ct);
}

/// <summary>Outcome of <see cref="IServerKeyProbe.ProbeAsync"/>.</summary>
/// <param name="Status">Probe status.</param>
/// <param name="ServerPublicKeyHex">Observed server key (TOFU confirmation or trusted pinned), else empty.</param>
/// <param name="HostKey">Normalized <c>host:port</c> key reported by the probe.</param>
public sealed record ServerKeyProbeResult(ServerProbeStatus Status, string ServerPublicKeyHex, string HostKey);
