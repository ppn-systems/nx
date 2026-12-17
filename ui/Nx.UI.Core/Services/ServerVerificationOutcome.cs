// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.UI.Core.Models;

namespace Nx.UI.Core.Services;

/// <summary>
/// Outcome of discovering and verifying a server before sign-in.
/// </summary>
public sealed record ServerVerificationOutcome(
    bool Succeeded,
    ServerVerificationFailure Failure,
    VerifiedServerProfile? Profile,
    string Detail = "");
