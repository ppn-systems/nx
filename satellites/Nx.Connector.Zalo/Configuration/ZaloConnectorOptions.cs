// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Satellites.Runtime;
using Nx.Connector.Zalo.Media;

namespace Nx.Connector.Zalo.Configuration;

/// <summary>Runtime settings of the Zalo connector, read from environment variables.</summary>
internal sealed class ZaloConnectorOptions
{
    public const string PostgresVariable = "NX_POSTGRES_CONNECTION_STRING";
    public const string SecretKeyVariable = "NX_OMNI_SECRET_KEY";
    public const string LogContentShapesVariable = "NX_ZALO_LOG_CONTENT_SHAPES";
    public const string ConversationMarkerSyncVariable = "NX_ZALO_CONVERSATION_MARKER_SYNC";
    public const string HistoryLoadVariable = "NX_ZALO_HISTORY_LOAD";

    public const string ProxyKeyVariable = "NX_CHANNEL_PROXY_KEY";

    private const int SecretKeyLength = 32;
    private const int MaxCallTimeoutSeconds = 40;

    // The sweep stamps served_at and the server calls an active account not served once the stamp is 5 minutes old, so the
    // interval plus the duration of the sweep itself has to stay well under that.
    private const int MaxSweepSeconds = 120;

    public required string ConnectionString { get; init; }

    public required byte[] SecretKey { get; init; }

    /// <summary>Base64 key of the stored proxy credentials, as written by Nx.Host; <see langword="null"/> when unset.</summary>
    public string? ChannelProxyKey { get; init; }

    public string Environment { get; init; } = "production";

    public TimeSpan SweepInterval { get; init; } = TimeSpan.FromSeconds(30);

    public int MaxAccounts { get; init; } = 50;

    public TimeSpan SendMinInterval { get; init; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>Deadline of one provider call; a timed-out call is an unknown outcome and is never retried.</summary>
    public TimeSpan CallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Media re-hosting settings; <see langword="null"/> when <c>NX_S3_BUCKET</c> is not set (attachments then keep a placeholder).</summary>
    public ZaloMediaOptions? Media { get; init; }

    /// <summary>When <see langword="true"/>, records only the message type, action and JSON property names of unclassified content (never values). Default off.</summary>
    public bool LogContentShapes { get; init; }

    /// <summary>
    /// Kill switch of the conversation pin, mute and manual-unread push. Default on; when off the connector neither claims nor calls Zalo
    /// and intents stay pending.
    /// </summary>
    public bool ConversationMarkerSyncEnabled { get; init; } = true;

    /// <summary>
    /// Kill switch of the on-demand "load older" group history call. Default on; when off the connector finishes the command as disabled
    /// without calling Zalo.
    /// </summary>
    public bool HistoryLoadEnabled { get; init; } = true;

    /// <summary>Reads the options through <paramref name="lookup"/> (the process environment in production).</summary>
    public static ZaloConnectorOptions Load(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        EnvironmentReader reader = new(lookup, static message => new ConnectorConfigurationException(message));
        string connectionString = reader.Require(PostgresVariable);
        string keyText = reader.Require(SecretKeyVariable);

        byte[] key = new byte[SecretKeyLength];
        if (!Convert.TryFromBase64String(keyText, key, out int written) || written != SecretKeyLength)
        {
            throw new ConnectorConfigurationException($"{SecretKeyVariable} must be the base64 encoding of exactly {SecretKeyLength} bytes.");
        }

        int callTimeoutSeconds = reader.ReadInt("NX_ZALO_CALL_TIMEOUT_SECONDS", 30, 1);
        if (callTimeoutSeconds > MaxCallTimeoutSeconds)
        {
            throw new ConnectorConfigurationException("Environment variable NX_ZALO_CALL_TIMEOUT_SECONDS must be an integer between 1 and 40.");
        }

        return new ZaloConnectorOptions
        {
            ConnectionString = connectionString,
            SecretKey = key,
            ChannelProxyKey = lookup(ProxyKeyVariable) is { Length: > 0 } proxyKey ? proxyKey : null,
            Environment = lookup("NX_ENVIRONMENT") is { Length: > 0 } environment ? environment : "production",
            SweepInterval = TimeSpan.FromSeconds(reader.ReadRange("NX_ZALO_SWEEP_SECONDS", 30, 1, MaxSweepSeconds)),
            MaxAccounts = reader.ReadInt("NX_ZALO_MAX_ACCOUNTS", 50, 1),
            SendMinInterval = TimeSpan.FromMilliseconds(reader.ReadInt("NX_ZALO_SEND_MIN_INTERVAL_MS", 1500, 0)),
            CallTimeout = TimeSpan.FromSeconds(callTimeoutSeconds),
            Media = ZaloMediaOptions.Load(lookup),
            LogContentShapes = ParseFlag(lookup(LogContentShapesVariable)),
            ConversationMarkerSyncEnabled = ParseKillSwitch(ConversationMarkerSyncVariable, lookup(ConversationMarkerSyncVariable)),
            HistoryLoadEnabled = ParseKillSwitch(HistoryLoadVariable, lookup(HistoryLoadVariable)),
        };
    }

    // A feature that is on unless turned off: unknown text must not leave it on, so it stops the start.
    private static bool ParseKillSwitch(string variable, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        string value = raw.Trim();
        if (ParseFlag(value))
        {
            return true;
        }

        return value.Equals("false", StringComparison.OrdinalIgnoreCase) || value == "0"
            ? false
            : throw new ConnectorConfigurationException($"Environment variable {variable} must be true, false, 1 or 0.");
    }

    private static bool ParseFlag(string? value)
        => value is not null && (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase));
}
