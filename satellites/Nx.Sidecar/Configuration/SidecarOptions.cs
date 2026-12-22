// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Nx.Infrastructure.Storage;

namespace Nx.Sidecar.Configuration;

/// <summary>
/// Runtime configuration for <c>Nx.Sidecar</c> S3 presigning and development local fallback storage.
/// </summary>
internal sealed class SidecarOptions
{
    public string EnvironmentName { get; init; } = "Production";

    public string StorageTicketSecret { get; init; } = string.Empty;

    public string? S3Endpoint { get; init; }

    public string? S3PublicEndpoint { get; init; }

    public string? S3Bucket { get; init; }

    public string S3Region { get; init; } = "us-east-1";

    public string? S3AccessKey { get; init; }

    public string? S3SecretKey { get; init; }

    public bool S3ForcePathStyle { get; init; } = true;

    public string? FacebookAppSecret { get; init; }

    public string? FacebookAppSecretPrevious { get; init; }

    public string? FacebookVerifyToken { get; init; }

    public string? PostgresConnectionString { get; init; }

    public string LocalStorageDir { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Nx",
        "SidecarStorage");

    public bool IsDevelopment => string.Equals(this.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase);

    public bool HasS3Configured =>
        !string.IsNullOrWhiteSpace(this.S3Endpoint)
        && !string.IsNullOrWhiteSpace(this.S3Bucket)
        && !string.IsNullOrWhiteSpace(this.S3AccessKey)
        && !string.IsNullOrWhiteSpace(this.S3SecretKey);

    public bool HasMessengerWebhookConfigured =>
        !string.IsNullOrWhiteSpace(this.FacebookAppSecret)
        && !string.IsNullOrWhiteSpace(this.FacebookVerifyToken)
        && !string.IsNullOrWhiteSpace(this.PostgresConnectionString);

    public static SidecarOptions FromEnvironment()
    {
        string envName = ReadOptional("NX_ENVIRONMENT") ?? "Production";
        string ticketSecret = ReadOptional("NX_STORAGE_TICKET_SECRET")
            ?? (string.Equals(envName, "Development", StringComparison.OrdinalIgnoreCase)
                ? HmacKeccakStorageTicketSigner.DeriveDevelopmentDefaultSecret()
                : string.Empty);

        bool forcePathStyle = true;
        if (bool.TryParse(ReadOptional("NX_S3_FORCE_PATH_STYLE"), out bool parsedForcePath))
        {
            forcePathStyle = parsedForcePath;
        }

        return new SidecarOptions
        {
            EnvironmentName = envName,
            StorageTicketSecret = ticketSecret,
            S3Endpoint = ReadOptional("NX_S3_ENDPOINT"),
            S3PublicEndpoint = ReadOptional("NX_S3_PUBLIC_ENDPOINT"),
            S3Bucket = ReadOptional("NX_S3_BUCKET"),
            S3Region = ReadOptional("NX_S3_REGION") ?? "us-east-1",
            S3AccessKey = ReadOptional("NX_S3_ACCESS_KEY"),
            S3SecretKey = ReadOptional("NX_S3_SECRET_KEY"),
            S3ForcePathStyle = forcePathStyle,
            FacebookAppSecret = ReadOptional("FACEBOOK_APP_SECRET"),
            FacebookAppSecretPrevious = ReadOptional("FACEBOOK_APP_SECRET_PREVIOUS"),
            FacebookVerifyToken = ReadOptional("FACEBOOK_VERIFY_TOKEN"),
            PostgresConnectionString = ReadOptional("NX_POSTGRES_CONNECTION_STRING"),
            LocalStorageDir = ReadOptional("NX_LOCAL_STORAGE_DIR")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nx", "SidecarStorage"),
        };
    }

    private static string? ReadOptional(string name)
        => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value.Trim() : null;
}
