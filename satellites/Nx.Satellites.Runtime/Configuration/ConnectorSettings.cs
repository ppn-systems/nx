// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;

namespace Nx.Satellites.Runtime.Configuration;

/// <summary>The settings every connector reads, and the limits on them. The options of a connector extend it.</summary>
public record ConnectorSettings
{
    /// <summary>Variable of the connection string.</summary>
    public const string PostgresVariable = "NX_POSTGRES_CONNECTION_STRING";

    /// <summary>Variable of the environment name.</summary>
    public const string EnvironmentVariable = "NX_ENVIRONMENT";

    private const int MaxCallTimeoutSeconds = 40;

    // The sweep stamps served_at and the server calls an active account not served once the stamp is 5 minutes old, so the
    // interval plus the duration of the sweep itself has to stay well under that.
    private const int MaxSweepSeconds = 120;

    /// <summary>Creates settings with the defaults.</summary>
    public ConnectorSettings()
    {
    }

    /// <summary>Copies <paramref name="settings"/> into the options of a connector.</summary>
    [SetsRequiredMembers]
    protected ConnectorSettings(ConnectorSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.ConnectionString = settings.ConnectionString;
        this.Environment = settings.Environment;
        this.SweepInterval = settings.SweepInterval;
        this.CallTimeout = settings.CallTimeout;
    }

    /// <summary>PostgreSQL connection string.</summary>
    public required string ConnectionString { get; init; }

    /// <summary>Environment name.</summary>
    public string Environment { get; init; } = "production";

    /// <summary>Time between two fallback sweeps.</summary>
    public TimeSpan SweepInterval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Deadline of one provider call; a timed-out call is an unknown outcome and is never retried.</summary>
    public TimeSpan CallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Reads the settings. The two variables of the platform are passed by their full names, so that a search for one finds it.
    /// </summary>
    /// <param name="reader">The environment reader of the connector.</param>
    /// <param name="sweepVariable">Variable of the sweep interval in seconds.</param>
    /// <param name="callTimeoutVariable">Variable of the call timeout in seconds.</param>
    public static ConnectorSettings Load(EnvironmentReader reader, string sweepVariable, string callTimeoutVariable)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentException.ThrowIfNullOrEmpty(sweepVariable);
        ArgumentException.ThrowIfNullOrEmpty(callTimeoutVariable);

        int callTimeoutSeconds = reader.ReadInt(callTimeoutVariable, 30, 1);
        if (callTimeoutSeconds > MaxCallTimeoutSeconds)
        {
            throw reader.Failure($"Environment variable {callTimeoutVariable} must be an integer between 1 and {MaxCallTimeoutSeconds}.");
        }

        return new ConnectorSettings
        {
            ConnectionString = reader.Require(PostgresVariable),
            Environment = reader.Optional(EnvironmentVariable) ?? "production",
            SweepInterval = TimeSpan.FromSeconds(reader.ReadLong(sweepVariable, 30, 1, MaxSweepSeconds)),
            CallTimeout = TimeSpan.FromSeconds(callTimeoutSeconds),
        };
    }

    /// <summary>The type name only: the members hold secrets.</summary>
    public sealed override string ToString() => this.GetType().Name;
}
