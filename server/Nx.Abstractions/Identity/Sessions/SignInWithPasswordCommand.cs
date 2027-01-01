// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Abstractions.Identity.Sessions;

/// <summary>
/// Command to sign in using a pre-provisioned organization slug, email, and password.
/// </summary>
public sealed record SignInWithPasswordCommand
{
    /// <summary>Connection identifier from the active Nalix session.</summary>
    public required ulong ConnectionKey { get; init; }

    /// <summary>Target organization slug.</summary>
    public required string OrganizationSlug { get; init; }

    /// <summary>Member email address.</summary>
    public required string Email { get; init; }

    /// <summary>Plaintext password.</summary>
    public required string Password { get; init; }

    /// <summary>Client device identifier.</summary>
    public required Guid DeviceId { get; init; }

    /// <summary>Client device display name.</summary>
    public string DeviceName { get; init; } = string.Empty;
}
