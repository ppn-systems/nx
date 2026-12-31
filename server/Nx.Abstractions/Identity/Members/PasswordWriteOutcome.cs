// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;

namespace Nx.Abstractions.Identity.Members;

/// <summary>Result of setting a password.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="MinPasswordLength">The length the organization asks for, when the password was too short; else <c>0</c>.</param>
public readonly record struct PasswordWriteOutcome(OpStatus Status, int MinPasswordLength = 0)
{
    /// <summary>An outcome that says nothing about the password length.</summary>
    public static implicit operator PasswordWriteOutcome(OpStatus status) => new(status);
}
