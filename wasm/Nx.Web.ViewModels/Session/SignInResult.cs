// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Identity.Sessions;

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// Outcome of a sign-in attempt. Never carries the password.
/// </summary>
/// <param name="Problem">What went wrong, or <see cref="SignInProblem.None"/>.</param>
/// <param name="Failure">Server-reported failure classification when <paramref name="Problem"/> is <see cref="SignInProblem.Rejected"/>.</param>
public readonly record struct SignInResult(SignInProblem Problem, IdentityAuthFailure Failure = IdentityAuthFailure.None)
{
    /// <summary>Gets a value indicating whether the administrator is now signed in (or must change the password).</summary>
    public bool IsOk => this.Problem == SignInProblem.None;
}
