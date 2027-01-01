// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Identity.Organizations;

/// <summary>Log definitions of the server bootstrap (variable names only; EventId 3410-3411).</summary>
public static class BootstrapLogging
{
    private static readonly Action<ILogger, Exception?> s_ownerAdded = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(3410, nameof(OwnerAddedByOperator)),
        "An owner account was added because NX_BOOTSTRAP_ADD_OWNER is set. Recreate the host without it and without the bootstrap password now; the next start with the same values fails.");

    private static readonly Action<ILogger, string, Exception?> s_noMember = LoggerMessage.Define<string>(
        LogLevel.Warning,
        new EventId(3411, nameof(BootstrapSkippedWithoutMember)),
        "No organization has a member account and the first-organization bootstrap was skipped, so nobody can sign in. Missing variables: {VariableNames}.");

    /// <summary>The operator's setting added an owner.</summary>
    public static void OwnerAddedByOperator(this ILogger logger) => s_ownerAdded(logger, null);

    /// <summary>An organization exists but was left without its first owner.</summary>
    public static void BootstrapSkippedWithoutMember(this ILogger logger, string variableNames) => s_noMember(logger, variableNames, null);
}
