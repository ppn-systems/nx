// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Infrastructure.Migrations;

/// <summary>
/// A migration script did not apply. The message names the script only: the text of the first exception, kept as
/// <see cref="Exception.InnerException"/>, can quote data and is not for logs.
/// </summary>
public sealed class MigrationFailedException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="MigrationFailedException"/> class.</summary>
    /// <param name="scriptName">The script that did not apply.</param>
    /// <param name="innerException">The first failure.</param>
    public MigrationFailedException(string scriptName, Exception innerException)
        : base($"Migration '{scriptName}' failed.", innerException)
        => this.ScriptName = scriptName;

    /// <summary>Gets the name of the script that did not apply.</summary>
    public string ScriptName { get; }
}
