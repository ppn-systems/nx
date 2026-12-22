// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// Outcome of a sign-in attempt. Never carries the password.
/// </summary>
/// <param name="Problem">What went wrong, or <see cref="SignInProblem.None"/>.</param>
/// <param name="Failure">Server-reported failure classification when <paramref name="Problem"/> is <see cref="SignInProblem.Rejected"/>.</param>
/// <param name="Refusal">Status of a request the server refused outright; <see cref="OpStatus.Ok"/> when it refused none.</param>
public readonly record struct SignInResult(SignInProblem Problem, IdentityAuthFailure Failure = IdentityAuthFailure.None, OpStatus Refusal = OpStatus.Ok)
{
    /// <summary>Gets a value indicating whether the administrator is now signed in (or must change the password).</summary>
    public bool IsOk => this.Problem == SignInProblem.None;
}
