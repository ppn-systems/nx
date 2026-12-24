// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;

namespace Nx.Infrastructure.Migrations;

/// <summary>A migration was cancelled while it waited for the migration lock or was in a script.</summary>
public sealed class MigrationCancelledException : OperationCanceledException
{
    /// <summary>Initializes a new instance of the <see cref="MigrationCancelledException"/> class.</summary>
    /// <param name="scriptName">The script that was running, or <c>null</c> for the wait for the migration lock.</param>
    /// <param name="innerException">The cancellation.</param>
    /// <param name="token">The token that was cancelled.</param>
    public MigrationCancelledException(string? scriptName, OperationCanceledException innerException, CancellationToken token)
        : base("The migration was cancelled.", innerException, token)
        => this.ScriptName = scriptName;

    /// <summary>Gets the script that was running, or <c>null</c> when the run was waiting for the migration lock.</summary>
    public string? ScriptName { get; }
}
