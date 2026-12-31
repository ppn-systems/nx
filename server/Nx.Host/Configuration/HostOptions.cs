// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Polls;
using Nx.Infrastructure.Persistence;

namespace Nx.Host.Configuration;

/// <summary>
/// Runtime host options for <c>Nx.Host</c>.
/// </summary>
internal sealed class HostOptions
{
    internal const string AllowedOriginsVariable = "NX_WS_ALLOWED_ORIGINS";

    internal const string AddOwnerVariable = "NX_BOOTSTRAP_ADD_OWNER";

    public string EnvironmentName { get; init; } = "Production";

    public string WebSocketHost { get; init; } = "*";

    public ushort WebSocketPort { get; init; } = 57300;

    public string WebSocketPath { get; init; } = "/ws/";

    public string? CertificatePath { get; init; }

    public int MaxConnections { get; init; } = 4096;

    /// <summary>Optional override of the session-resume admission slots (<c>NX_RESUME_MAX_CONCURRENT</c>); <see langword="null"/> derives them from the node.</summary>
    public int? ResumeMaxConcurrent { get; init; }

    public string? PostgresConnectionString { get; init; }

    public PostgresDataSourceOptions PostgresDataSource { get; init; } = PostgresDataSourceOptions.Default;

    public bool AutoMigrate { get; init; } = true;

    /// <summary>
    /// When true (<c>NX_MIGRATE_ONLY</c>), the process applies migrations as the owner role and exits.
    /// </summary>
    public bool MigrateOnly { get; init; }

    public string? BootstrapOrganizationSlug { get; init; }

    public string? BootstrapOrganizationName { get; init; }

    public string? BootstrapOwnerEmail { get; init; }

    public string? BootstrapOwnerDisplayName { get; init; }

    public string? BootstrapOwnerPassword { get; init; }

    /// <summary>
    /// <c>NX_BOOTSTRAP_ADD_OWNER</c>: the operator asks, for one start, to add the bootstrap owner to an organization
    /// that already exists. Off by default.
    /// </summary>
    public bool BootstrapAddOwner { get; init; }

    public string SidecarPublicUrl { get; init; } = "http://localhost:57301";

    /// <summary>In-network sidecar URL the Host uses for storage object verification and sweeping (no default).</summary>
    public string? SidecarInternalUrl { get; init; }

    public string? StorageTicketSecret { get; init; }

    /// <summary>Name of the operator's ceiling for every organization's storage.</summary>
    internal const string StorageCeilingVariable = "NX_STORAGE_CEILING_GB";

    /// <summary>Gets the operator's storage ceiling in bytes, or <see langword="null"/> when off.</summary>
    public long? StorageCeilingBytes { get; init; }

    /// <summary>Base64 of the 32-byte master key protecting stored Facebook Page tokens (<c>NX_PAGE_TOKEN_KEY</c>); never logged.</summary>
    public string? PageTokenKey { get; init; }

    /// <summary>Base64 of the 32-byte master key protecting the values of staff records (<c>NX_STAFF_RECORD_KEY</c>); never logged.</summary>
    public string? StaffRecordKey { get; init; }

    /// <summary>
    /// What the operator states about the object store (<c>NX_STORAGE_ENCRYPTED_AT_REST</c>), as written. Only a statement
    /// that it encrypts what it keeps lets staff files be uploaded.
    /// </summary>
    public string? StorageEncryptedAtRest { get; init; }

    /// <summary>Base64 of the 32-byte master key protecting egress proxy credentials (<c>NX_CHANNEL_PROXY_KEY</c>); never logged.</summary>
    public string? ChannelProxyKey { get; init; }

    /// <summary>
    /// <c>NX_SERVER_COUNTRY</c> as set: the country the server stands in, given by the deploy or the operator. The Host
    /// never looks it up.
    /// </summary>
    public string? ServerCountry { get; init; }

    /// <summary>
    /// Exact browser origins (<c>scheme://host[:port]</c>) allowed to open a WebSocket upgrade, read from
    /// <c>NX_WS_ALLOWED_ORIGINS</c>. Empty means the origin check is disabled.
    /// </summary>
    public IReadOnlyList<string> WebSocketAllowedOrigins { get; init; } = [];

    /// <summary>Trusted-proxy real client address settings (<c>NX_TRUSTED_PROXIES</c>, <c>NX_CLIENT_IP_HEADER</c>).</summary>
    public ClientAddressOptions ClientAddress { get; init; } = new();

    /// <summary>Per-address connection quotas and global token bucket (<c>NX_MAX_CONNECTIONS_PER_IP</c>, <c>NX_CONNECT_ATTEMPTS_PER_IP_WINDOW</c>, <c>NX_RATE_LIMIT_CAPACITY</c>, <c>NX_RATE_LIMIT_REFILL_PER_SECOND</c>, <c>NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER</c>).</summary>
    public ThrottlingOptions Throttling { get; init; } = new();

    /// <summary>Retention purge worker settings (<c>NX_RETENTION_*</c>).</summary>
    public RetentionOptions Retention { get; init; } = new();

    /// <summary>PDP data-subject request settings (<c>NX_DSR_*</c>).</summary>
    public DataSubjectOptions DataSubjects { get; init; } = new();

    /// <summary>Zalo friend lookup and friend request settings (<c>NX_FRIEND_REQUEST_*</c>); on by default.</summary>
    public ChannelFriendRequestSettings FriendRequests { get; init; } = ChannelFriendRequestSettings.Default;

    /// <summary>Channel poll switches (<c>NX_CHANNEL_POLL_*</c>); on by default.</summary>
    public ChannelPollSettings ChannelPolls { get; init; } = ChannelPollSettings.Default;

    /// <summary>Whether agents may answer received friend requests.</summary>
    public ChannelFriendAnswerSettings FriendAnswers { get; init; } = ChannelFriendAnswerSettings.Default;

    public static HostOptions FromEnvironment()
    {
        ushort port = 57300;
        if (ushort.TryParse(Environment.GetEnvironmentVariable("NX_WS_PORT"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort envPort) && envPort > 0)
        {
            port = envPort;
        }

        int maxConnections = 4096;
        if (int.TryParse(Environment.GetEnvironmentVariable("NX_MAX_CONNECTIONS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int envMax) && envMax > 0)
        {
            maxConnections = envMax;
        }

        bool autoMigrate = true;
        if (bool.TryParse(Environment.GetEnvironmentVariable("NX_AUTO_MIGRATE"), out bool envMigrate))
        {
            autoMigrate = envMigrate;
        }

        bool migrateOnly = false;
        if (bool.TryParse(Environment.GetEnvironmentVariable("NX_MIGRATE_ONLY"), out bool envMigrateOnly))
        {
            migrateOnly = envMigrateOnly;
        }

        string environmentName = ReadOptional("NX_ENVIRONMENT") ?? "Production";
        string host = ReadOptional("NX_WS_HOST") ?? "*";
        string path = NormalizeWebSocketPath(ReadOptional("NX_WS_PATH") ?? "/ws/");

        return new HostOptions
        {
            EnvironmentName = environmentName,
            WebSocketHost = host,
            WebSocketPort = port,
            WebSocketPath = path,
            CertificatePath = ReadOptional("NX_CERT_PATH"),
            MaxConnections = maxConnections,
            PostgresConnectionString = ReadOptional("NX_POSTGRES_CONNECTION_STRING"),
            PostgresDataSource = ParsePostgresDataSourceOptions(
                Environment.GetEnvironmentVariable("NX_POSTGRES_MAX_AUTO_PREPARE"),
                Environment.GetEnvironmentVariable("NX_POSTGRES_AUTO_PREPARE_MIN_USAGES")),
            AutoMigrate = autoMigrate,
            MigrateOnly = migrateOnly,
            BootstrapOrganizationSlug = ReadOptional("NX_BOOTSTRAP_ORGANIZATION_SLUG"),
            BootstrapOrganizationName = ReadOptional("NX_BOOTSTRAP_ORGANIZATION_NAME"),
            BootstrapOwnerEmail = ReadOptional("NX_BOOTSTRAP_OWNER_EMAIL"),
            BootstrapOwnerDisplayName = ReadOptional("NX_BOOTSTRAP_OWNER_NAME"),
            BootstrapOwnerPassword = ReadOptional("NX_BOOTSTRAP_OWNER_PASSWORD"),
            BootstrapAddOwner = ParseAddOwner(ReadOptional(AddOwnerVariable)),
            SidecarPublicUrl = ReadOptional("NX_SIDECAR_PUBLIC_URL") ?? "http://localhost:57301",
            SidecarInternalUrl = ReadOptional("NX_SIDECAR_INTERNAL_URL"),
            StorageTicketSecret = ReadOptional("NX_STORAGE_TICKET_SECRET"),
            StorageCeilingBytes = ParseStorageCeiling(ReadOptional(StorageCeilingVariable)),
            PageTokenKey = ReadOptional("NX_PAGE_TOKEN_KEY"),
            ChannelProxyKey = ReadOptional("NX_CHANNEL_PROXY_KEY"),
            StaffRecordKey = ReadOptional("NX_STAFF_RECORD_KEY"),
            StorageEncryptedAtRest = ReadOptional("NX_STORAGE_ENCRYPTED_AT_REST"),
            ServerCountry = ReadOptional("NX_SERVER_COUNTRY"),
            WebSocketAllowedOrigins = ParseAllowedOrigins(Environment.GetEnvironmentVariable(AllowedOriginsVariable)),
            ClientAddress = ClientAddressOptions.Parse(ReadOptional(ClientAddressOptions.TrustedProxiesVariable), ReadOptional(ClientAddressOptions.HeaderVariable)),
            Retention = RetentionOptions.FromEnvironment(),
            DataSubjects = DataSubjectOptions.FromEnvironment(),
            FriendRequests = ChannelFriendRequestSettings.Parse(ReadOptional(ChannelFriendRequestSettings.EnabledVariable), ReadOptional(ChannelFriendRequestSettings.DailyCapVariable)),
            ChannelPolls = ChannelPollSettings.Parse(ReadOptional(ChannelPollSettings.ReadEnabledVariable), ReadOptional(ChannelPollSettings.ActionsEnabledVariable)),
            FriendAnswers = ChannelFriendAnswerSettings.Parse(ReadOptional(ChannelFriendAnswerSettings.EnabledVariable)),
            ResumeMaxConcurrent = ResumeAdmissionSizing.ParseOverride(ReadOptional(ResumeAdmissionSizing.OverrideVariable)),
            Throttling = ThrottlingOptions.Parse(ReadOptional(ThrottlingOptions.MaxConnectionsPerIpVariable), ReadOptional(ThrottlingOptions.ConnectAttemptsVariable), ReadOptional(ThrottlingOptions.RateLimitCapacityVariable), ReadOptional(ThrottlingOptions.RateLimitRefillVariable), ReadOptional(ThrottlingOptions.RateLimitAggregateMultiplierVariable)),
        };
    }

    /// <summary>Whole gigabytes (1 GB = 1,073,741,824 bytes); unset, empty or <c>0</c> is off.</summary>
    /// <exception cref="InvalidOperationException">The value is not a whole number from 0 to 1,000,000,000.</exception>
    internal static long? ParseStorageCeiling(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!long.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long gigabytes) || gigabytes > 1_000_000_000)
        {
            throw new InvalidOperationException($"Invalid {StorageCeilingVariable}: use a whole number of gigabytes, or 0.");
        }

        return gigabytes == 0 ? null : gigabytes * (1L << 30);
    }

    /// <summary>Unset or empty is off.</summary>
    /// <exception cref="InvalidOperationException">The value is neither <c>true</c> nor <c>false</c>.</exception>
    internal static bool ParseAddOwner(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return bool.TryParse(raw, out bool value)
            ? value
            : throw new InvalidOperationException($"Invalid {AddOwnerVariable}: use true or false.");
    }

    /// <summary>
    /// Validates that the server identity key has a persistent, absolute path outside Development.
    /// </summary>
    /// <returns><see langword="null"/> when valid; otherwise a one-line error.</returns>
    internal string? ValidateIdentityKeyPath()
    {
        if (string.Equals(this.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(this.CertificatePath) || !Path.IsPathRooted(this.CertificatePath)
            ? "NX_CERT_PATH must be set to an absolute path on a persistent volume outside Development; otherwise the server identity key can change on redeploy and break every pinned client."
            : null;
    }

    /// <summary>
    /// Parses the Npgsql auto-prepare variables. An unset, unparsable or out-of-range value keeps that property's default.
    /// </summary>
    internal static PostgresDataSourceOptions ParsePostgresDataSourceOptions(string? maxAutoPrepare, string? autoPrepareMinUsages)
    {
        int max = PostgresDataSourceOptions.Default.MaxAutoPrepare;
        if (int.TryParse(maxAutoPrepare, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMax)
            && parsedMax is >= 0 and <= 1024)
        {
            max = parsedMax;
        }

        int minUsages = PostgresDataSourceOptions.Default.AutoPrepareMinUsages;
        if (int.TryParse(autoPrepareMinUsages, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMin)
            && parsedMin is >= 2 and <= 1000)
        {
            minUsages = parsedMin;
        }

        return new PostgresDataSourceOptions { MaxAutoPrepare = max, AutoPrepareMinUsages = minUsages };
    }

    /// <summary>
    /// Parses a comma-separated list of exact origins. Entries are trimmed, lower-cased, stripped of one
    /// trailing slash and de-duplicated; wildcards, paths, non-http(s) schemes and plain <c>http</c> for
    /// non-loopback hosts are rejected.
    /// </summary>
    /// <exception cref="InvalidOperationException">An entry is not a valid exact origin.</exception>
    internal static IReadOnlyList<string> ParseAllowedOrigins(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        List<string> result = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string part in raw.Split(','))
        {
            string entry = part.Trim();
            if (entry.Length == 0)
            {
                continue;
            }

            string origin = NormalizeOrigin(entry);
            if (seen.Add(origin))
            {
                result.Add(origin);
            }
        }

        return result;
    }

    private static string NormalizeOrigin(string entry)
    {
        if (entry.Contains('*', StringComparison.Ordinal))
        {
            throw Invalid("wildcards are not supported");
        }

        string candidate = entry.EndsWith('/') ? entry[..^1] : entry;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri)
            || candidate.Contains('?', StringComparison.Ordinal)
            || candidate.Contains('#', StringComparison.Ordinal)
            || candidate.Contains('@', StringComparison.Ordinal)
            || uri.AbsolutePath != "/"
            || candidate.AsSpan(candidate.IndexOf("://", StringComparison.Ordinal) + 3).Contains('/'))
        {
            throw Invalid("each entry must be an exact origin of the form scheme://host[:port] without path, query or fragment");
        }

        string scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is not ("http" or "https"))
        {
            throw Invalid("only http and https origins are supported");
        }

        string hostName = uri.Host.ToLowerInvariant();
        if (scheme == "http" && hostName is not ("localhost" or "127.0.0.1" or "[::1]"))
        {
            throw Invalid("http origins are only allowed for localhost, 127.0.0.1 and [::1]");
        }

        return uri.IsDefaultPort
            ? scheme + "://" + hostName
            : scheme + "://" + hostName + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
    }

    private static InvalidOperationException Invalid(string reason)
        => new($"Invalid {AllowedOriginsVariable}: {reason}.");

    internal static string NormalizeWebSocketPath(string path)
    {
        string trimmed = string.IsNullOrWhiteSpace(path) ? "/ws/" : path.Trim();
        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        if (!trimmed.EndsWith('/'))
        {
            trimmed += "/";
        }

        return trimmed;
    }

    private static string? ReadOptional(string name)
        => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value.Trim() : null;
}
