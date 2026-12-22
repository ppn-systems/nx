// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Core.Services;

/// <summary>
/// Outcome of signing in to a pinned server with organization slug, email, and password.
/// </summary>
/// <param name="Succeeded">Whether a session was opened.</param>
/// <param name="Failure">The reason the server gave; <see cref="IdentityAuthFailure.RateLimited"/> for too many attempts.</param>
/// <param name="Session">The opened session.</param>
/// <param name="MustChangePassword">Whether the member must change the password.</param>
/// <param name="Connection">
/// <see cref="ServerProbeStatus.NetworkError"/> when the server did not answer,
/// <see cref="ServerProbeStatus.ProtocolVersionMismatch"/> when the app must be updated, otherwise <see langword="null"/>.
/// </param>
/// <param name="ServerBusy">Whether the server answered that it cannot serve the request now.</param>
public sealed record PasswordSignInOutcome(
    bool Succeeded,
    IdentityAuthFailure Failure,
    IWorkspaceSession? Session,
    bool MustChangePassword = false,
    ServerProbeStatus? Connection = null,
    bool ServerBusy = false);
