// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Sessions;

namespace Nx.Socket.Sessions;

/// <summary>Result of <see cref="SessionLifecycle.SignInAsync"/>.</summary>
/// <param name="Status">Outcome class.</param>
/// <param name="Failure">Failure detail when rejected, or <see cref="IdentityAuthFailure.RateLimited"/>.</param>
/// <param name="MustChangePassword">Whether the member must change the password.</param>
public readonly record struct SessionSignInResult(SessionSignInStatus Status, IdentityAuthFailure Failure, bool MustChangePassword);
