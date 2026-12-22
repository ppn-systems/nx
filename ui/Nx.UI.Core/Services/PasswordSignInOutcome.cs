// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Identity.Sessions;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Core.Services;

/// <summary>
/// Outcome of signing in to a pinned server with organization slug, email, and password.
/// </summary>
public sealed record PasswordSignInOutcome(
    bool Succeeded,
    IdentityAuthFailure Failure,
    IWorkspaceSession? Session,
    bool MustChangePassword = false);
