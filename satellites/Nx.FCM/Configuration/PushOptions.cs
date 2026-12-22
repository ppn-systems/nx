// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.FCM.Configuration;

/// <summary>Satellite configuration read from <c>NX_*</c> environment variables. Values are never logged.</summary>
internal sealed record PushOptions
{
    /// <summary>PostgreSQL connection string (required).</summary>
    public required string PostgresConnectionString { get; init; }

    /// <summary>Firebase project id.</summary>
    public string? FcmProjectId { get; init; }

    /// <summary>Base64 (single line) Google service-account JSON.</summary>
    public string? FcmServiceAccountJsonBase64 { get; init; }

    /// <summary>Base64 APNs <c>.p8</c> auth key.</summary>
    public string? ApnsKeyP8Base64 { get; init; }

    /// <summary>APNs key id.</summary>
    public string? ApnsKeyId { get; init; }

    /// <summary>Apple team id.</summary>
    public string? ApnsTeamId { get; init; }

    /// <summary>APNs topic (macOS bundle id).</summary>
    public string? ApnsBundleId { get; init; }

    /// <summary>Use the APNs sandbox host.</summary>
    public bool ApnsUseSandbox { get; init; }

    /// <summary>WNS package SID / client id.</summary>
    public string? WnsClientId { get; init; }

    /// <summary>WNS client secret.</summary>
    public string? WnsClientSecret { get; init; }

    /// <summary>True when FCM can be used.</summary>
    public bool FcmEnabled => !string.IsNullOrWhiteSpace(this.FcmProjectId) && !string.IsNullOrWhiteSpace(this.FcmServiceAccountJsonBase64);

    /// <summary>True when APNs can be used.</summary>
    public bool ApnsEnabled => !string.IsNullOrWhiteSpace(this.ApnsKeyP8Base64)
        && !string.IsNullOrWhiteSpace(this.ApnsKeyId)
        && !string.IsNullOrWhiteSpace(this.ApnsTeamId)
        && !string.IsNullOrWhiteSpace(this.ApnsBundleId);

    /// <summary>True when WNS can be used.</summary>
    public bool WnsEnabled => !string.IsNullOrWhiteSpace(this.WnsClientId) && !string.IsNullOrWhiteSpace(this.WnsClientSecret);

    /// <summary>Reads options through <paramref name="getVariable"/>.</summary>
    /// <exception cref="InvalidOperationException">When <c>NX_POSTGRES_CONNECTION_STRING</c> is missing.</exception>
    public static PushOptions Read(Func<string, string?> getVariable)
    {
        ArgumentNullException.ThrowIfNull(getVariable);

        string connectionString = Trimmed(getVariable("NX_POSTGRES_CONNECTION_STRING"))
            ?? throw new InvalidOperationException("NX_POSTGRES_CONNECTION_STRING is required.");

        return new PushOptions
        {
            PostgresConnectionString = connectionString,
            FcmProjectId = Trimmed(getVariable("NX_FCM_PROJECT_ID")),
            FcmServiceAccountJsonBase64 = Trimmed(getVariable("NX_FCM_SERVICE_ACCOUNT_JSON_B64")),
            ApnsKeyP8Base64 = Trimmed(getVariable("NX_APNS_KEY_P8_B64")),
            ApnsKeyId = Trimmed(getVariable("NX_APNS_KEY_ID")),
            ApnsTeamId = Trimmed(getVariable("NX_APNS_TEAM_ID")),
            ApnsBundleId = Trimmed(getVariable("NX_APNS_BUNDLE_ID")),
            ApnsUseSandbox = string.Equals(Trimmed(getVariable("NX_APNS_USE_SANDBOX")), "true", StringComparison.OrdinalIgnoreCase),
            WnsClientId = Trimmed(getVariable("NX_WNS_CLIENT_ID")),
            WnsClientSecret = Trimmed(getVariable("NX_WNS_CLIENT_SECRET")),
        };
    }

    private static string? Trimmed(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
