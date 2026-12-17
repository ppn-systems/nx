// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Services;

/// <summary>
/// Fetches and verifies a server discovery document before allowing OIDC sign-in.
/// </summary>
public interface IServerDiscoveryGateway
{
    /// <summary>Normalizes <paramref name="userInput"/> and verifies the server's discovery document and activation proof.</summary>
    Task<ServerVerificationOutcome> VerifyServerAsync(string userInput, CancellationToken ct = default);
}
