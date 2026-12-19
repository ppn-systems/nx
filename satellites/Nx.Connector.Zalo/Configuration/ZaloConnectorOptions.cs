// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using Nx.Connector.Zalo.Media;

namespace Nx.Connector.Zalo.Configuration;

/// <summary>Thrown when a required environment variable is missing or malformed; names the variable, never its value.</summary>
internal sealed class ZaloConfigurationException : Exception
{
    public ZaloConfigurationException(string message)
        : base(message)
    {
    }
}

/// <summary>Runtime settings of the Zalo connector, read from environment variables.</summary>
internal sealed class ZaloConnectorOptions
{
    public const string PostgresVariable = "NX_POSTGRES_CONNECTION_STRING";
    public const string SecretKeyVariable = "NX_OMNI_SECRET_KEY";

    private const int SecretKeyLength = 32;
    private const int MaxCallTimeoutSeconds = 40;

    public required string ConnectionString { get; init; }

    public required byte[] SecretKey { get; init; }

    public string Environment { get; init; } = "production";

    public TimeSpan SweepInterval { get; init; } = TimeSpan.FromSeconds(30);

    public int MaxAccounts { get; init; } = 50;

    public TimeSpan SendMinInterval { get; init; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>Deadline of one provider call; a timed-out call is an unknown outcome and is never retried.</summary>
    public TimeSpan CallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Media re-hosting settings; <see langword="null"/> when <c>NX_S3_BUCKET</c> is not set (attachments then keep a placeholder).</summary>
    public ZaloMediaOptions? Media { get; init; }

    /// <summary>Reads the options through <paramref name="lookup"/> (the process environment in production).</summary>
    public static ZaloConnectorOptions Load(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        string connectionString = Require(lookup, PostgresVariable);
        string keyText = Require(lookup, SecretKeyVariable);

        byte[] key = new byte[SecretKeyLength];
        if (!Convert.TryFromBase64String(keyText, key, out int written) || written != SecretKeyLength)
        {
            throw new ZaloConfigurationException($"{SecretKeyVariable} must be the base64 encoding of exactly {SecretKeyLength} bytes.");
        }

        int callTimeoutSeconds = ReadInt(lookup, "NX_ZALO_CALL_TIMEOUT_SECONDS", 30, 1);
        if (callTimeoutSeconds > MaxCallTimeoutSeconds)
        {
            throw new ZaloConfigurationException("Environment variable NX_ZALO_CALL_TIMEOUT_SECONDS must be an integer between 1 and 40.");
        }

        return new ZaloConnectorOptions
        {
            ConnectionString = connectionString,
            SecretKey = key,
            Environment = lookup("NX_ENVIRONMENT") is { Length: > 0 } environment ? environment : "production",
            SweepInterval = TimeSpan.FromSeconds(ReadInt(lookup, "NX_ZALO_SWEEP_SECONDS", 30, 1)),
            MaxAccounts = ReadInt(lookup, "NX_ZALO_MAX_ACCOUNTS", 50, 1),
            SendMinInterval = TimeSpan.FromMilliseconds(ReadInt(lookup, "NX_ZALO_SEND_MIN_INTERVAL_MS", 1500, 0)),
            CallTimeout = TimeSpan.FromSeconds(callTimeoutSeconds),
            Media = ZaloMediaOptions.Load(lookup),
        };
    }

    internal static string Require(Func<string, string?> lookup, string name)
        => lookup(name) is { Length: > 0 } value
            ? value
            : throw new ZaloConfigurationException($"Required environment variable {name} is not set.");

    internal static int ReadInt(Func<string, string?> lookup, string name, int fallback, int minimum)
    {
        if (lookup(name) is not { Length: > 0 } text)
        {
            return fallback;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= minimum
            ? value
            : throw new ZaloConfigurationException($"Environment variable {name} must be an integer >= {minimum}.");
    }
}
