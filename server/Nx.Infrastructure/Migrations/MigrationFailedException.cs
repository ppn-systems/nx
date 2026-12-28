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

    /// <summary>
    /// Initializes a new instance of the <see cref="MigrationFailedException"/> class for a script that never got its locks.
    /// </summary>
    /// <param name="scriptName">The script that did not apply.</param>
    /// <param name="lockWaitedFor">The table, or the kind of lock, that the script was last seen waiting for.</param>
    /// <param name="waited">How long the runner kept trying.</param>
    /// <param name="innerException">The last refusal.</param>
    public MigrationFailedException(string scriptName, string lockWaitedFor, TimeSpan waited, Exception innerException)
        : base(
            $"Migration '{scriptName}' gave up after {(long)waited.TotalSeconds} s waiting for a lock (waited for: {lockWaitedFor}) " +
            "that another session holds. Nothing of this script was applied, and running the migration again is safe.",
            innerException)
    {
        this.ScriptName = scriptName;
        this.LockWaitedFor = lockWaitedFor;
    }

    /// <summary>Gets the name of the script that did not apply.</summary>
    public string ScriptName { get; }

    /// <summary>Gets what the runner waited for when it gave up on a lock, or <c>null</c> for any other failure.</summary>
    public string? LockWaitedFor { get; }
}
