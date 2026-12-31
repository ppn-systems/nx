// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identity.Members;

namespace Nx.Domain.Identity.Sessions;

/// <summary>
/// The sign-in rules an organization sets for itself. They can only be stricter than the built-in values, which are
/// also the defaults.
/// </summary>
/// <param name="MinPasswordLength">Shortest password that can be set.</param>
/// <param name="SessionIdleDays">A session ends after this many days without use.</param>
/// <param name="SessionMaxDays">A session ends this many days after sign-in at the latest.</param>
/// <param name="MaxDevices">Devices one member is signed in on at the same time; <see cref="UnlimitedDevices"/> for no limit.</param>
public readonly record struct SignInRules(int MinPasswordLength, int SessionIdleDays, int SessionMaxDays, int MaxDevices)
{
    /// <summary>Highest minimum password length an organization can ask for.</summary>
    public const int HighestMinPasswordLength = 64;

    /// <summary>Highest device limit an organization can set.</summary>
    public const int HighestMaxDevices = 20;

    /// <summary>The value of <see cref="MaxDevices"/> for no limit.</summary>
    public const int UnlimitedDevices = 0;

    /// <summary>The rules of an organization that changes nothing.</summary>
    public static SignInRules Default { get; } = new(
        IdentityValidationPolicy.MinPasswordLength,
        (int)DeviceSessionRecord.IdleLifetime.TotalDays,
        (int)DeviceSessionRecord.AbsoluteLifetime.TotalDays,
        UnlimitedDevices);

    /// <summary>Time without use after which a session ends.</summary>
    public TimeSpan IdleLifetime => TimeSpan.FromDays(this.SessionIdleDays);

    /// <summary>Time after sign-in at which a session ends at the latest.</summary>
    public TimeSpan AbsoluteLifetime => TimeSpan.FromDays(this.SessionMaxDays);

    /// <summary>Returns <see langword="true"/> when every value is inside its range.</summary>
    public bool IsValid
        => this.MinPasswordLength >= IdentityValidationPolicy.MinPasswordLength
            && this.MinPasswordLength <= HighestMinPasswordLength
            && this.SessionIdleDays >= 1
            && this.SessionIdleDays <= Default.SessionIdleDays
            && this.SessionMaxDays >= this.SessionIdleDays
            && this.SessionMaxDays <= Default.SessionMaxDays
            && this.MaxDevices >= UnlimitedDevices
            && this.MaxDevices <= HighestMaxDevices;

    /// <summary>Returns <see langword="true"/> when <paramref name="password"/> can be set under these rules.</summary>
    public bool AllowsPassword(string? password)
        => IdentityValidationPolicy.IsValidPassword(password) && password!.Length >= this.MinPasswordLength;

    /// <summary>
    /// The length to tell the client when <paramref name="password"/> is refused for being too short, else <c>0</c>.
    /// </summary>
    public int LengthNeededFor(string? password)
        => (password?.Length ?? 0) < this.MinPasswordLength ? this.MinPasswordLength : 0;
}
