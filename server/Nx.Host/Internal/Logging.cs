// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Host.Internal;

/// <summary>
/// Centralized source-generated log definitions for <c>Nx.Host</c>.
/// </summary>
internal static partial class Logging
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Nx.Host listening on ws://{Host}:{Port}{Path} (ServerPublicKeyHex={PublicKeyHex})")]
    public static partial void HostStarting(this ILogger logger, string host, ushort port, string path, string publicKeyHex);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Error,
        Message = "Unhandled dispatch fault CorrelationId={CorrelationId}, OpCode=0x{OpCode:X4}.\n{Fault}")]
    public static partial void DispatchFault(this ILogger logger, Guid correlationId, ushort opCode, string fault);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "Browser clients from any origin are accepted until {VariableName} is set.")]
    public static partial void AllowedOriginsNotConfigured(this ILogger logger, string variableName);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Information,
        Message = "Migrations applied; exiting.")]
    public static partial void MigrationsAppliedExiting(this ILogger logger);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Warning,
        Message = "Database role {Role} is privileged (superuser={Super}, bypassrls={Bypass}); row-level security is NOT enforced; allowed only because NX_ENVIRONMENT=Development.")]
    public static partial void PrivilegedRoleAllowedInDevelopment(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Critical,
        Message = "Refusing to start: database role {Role} has superuser={Super} bypassrls={Bypass}; row-level security would not be enforced. Use a non-superuser, non-BYPASSRLS login role (see docs/deploy/README.md).")]
    public static partial void PrivilegedRoleRefused(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Critical,
        Message = "{Reason}")]
    public static partial void IdentityKeyPathInvalid(this ILogger logger, string reason);

    [LoggerMessage(
        EventId = 8,
        Level = LogLevel.Information,
        Message = "Server identity key found at {Path}.")]
    public static partial void IdentityKeyFound(this ILogger logger, string path);

    [LoggerMessage(
        EventId = 9,
        Level = LogLevel.Warning,
        Message = "Server identity key file {Path} does not exist; a NEW key pair will be generated at start. Record the logged ServerPublicKeyHex and update ADMIN_SERVER_PUBLIC_KEY; every client pinned to the old key must re-trust.")]
    public static partial void IdentityKeyMissing(this ILogger logger, string path);

    [LoggerMessage(
        EventId = 10,
        Level = LogLevel.Critical,
        Message = "NX_MIGRATE_ONLY requires NX_POSTGRES_CONNECTION_STRING; refusing to start the server.")]
    public static partial void MigrateOnlyConnectionStringMissing(this ILogger logger);

    [LoggerMessage(
        EventId = 11,
        Level = LogLevel.Critical,
        Message = "Migration failed (Script={Script}, ExceptionType={ExceptionType}, InnerExceptionType={InnerExceptionType}, SqlState={SqlState}); exiting.")]
    public static partial void MigrationFailed(this ILogger logger, string script, string exceptionType, string innerExceptionType, string sqlState);

    [LoggerMessage(
        EventId = 12,
        Level = LogLevel.Warning,
        Message = "NX_SIDECAR_INTERNAL_URL (or NX_STORAGE_TICKET_SECRET) is not configured: object uploads cannot be completed and abandoned uploads are not swept until it is set.")]
    public static partial void StorageVerificationUnconfigured(this ILogger logger);

    [LoggerMessage(
        EventId = 13,
        Level = LogLevel.Warning,
        Message = "No organization exists and the first-organization bootstrap was skipped, so nobody can sign in. Missing variables: {VariableNames}.")]
    public static partial void BootstrapSkippedWithoutOrganization(this ILogger logger, string variableNames);

    [LoggerMessage(
        EventId = 14,
        Level = LogLevel.Warning,
        Message = "Migration cancelled before it finished (Script={Script}); exiting.")]
    public static partial void MigrationCancelled(this ILogger logger, string script);

    [LoggerMessage(
        EventId = 3601,
        Level = LogLevel.Warning,
        Message = "Reminder pass failed OrganizationId={OrganizationId} ExceptionType={ExceptionType}.")]
    public static partial void ReminderPassFailed(this ILogger logger, Guid organizationId, string exceptionType);

    [LoggerMessage(
        EventId = 3602,
        Level = LogLevel.Warning,
        Message = "Reminder not fired OrganizationId={OrganizationId} BoardItemId={BoardItemId} ExceptionType={ExceptionType}.")]
    public static partial void ReminderFailed(this ILogger logger, Guid organizationId, Guid boardItemId, string exceptionType);

    [LoggerMessage(
        EventId = 3603,
        Level = LogLevel.Warning,
        Message = "Reminder fired but not announced live OrganizationId={OrganizationId} BoardItemId={BoardItemId} ExceptionType={ExceptionType}.")]
    public static partial void ReminderNotAnnounced(this ILogger logger, Guid organizationId, Guid boardItemId, string exceptionType);

    [LoggerMessage(
        EventId = 3801,
        Level = LogLevel.Error,
        Message = "Background worker failed Worker={Worker} ExceptionType={ExceptionType}. It is not started again until the host restarts.")]
    public static partial void WorkerFailed(this ILogger logger, string worker, string exceptionType);

    [LoggerMessage(
        EventId = 3802,
        Level = LogLevel.Error,
        Message = "Background worker ended before the host stopped Worker={Worker}. It is not started again until the host restarts.")]
    public static partial void WorkerEnded(this ILogger logger, string worker);
}
