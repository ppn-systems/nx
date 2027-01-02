// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Internal;

/// <summary>
/// Centralized source-generated log definitions for <c>Nx.Application</c>.
/// </summary>
internal static partial class Logging
{
    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Warning,
        Message = "Detected retired token reuse for organization {OrganizationId}, member {MemberId}, session {SessionId}; revoked session.")]
    public static partial void TokenReuseDetected(this ILogger logger, Guid organizationId, Guid memberId, Guid sessionId);

    [LoggerMessage(
        EventId = 2101,
        Level = LogLevel.Information,
        Message = "Room created OrganizationId={OrganizationId}, RoomId={RoomId}, Kind={Kind}.")]
    public static partial void RoomCreated(this ILogger logger, Guid organizationId, Guid roomId, short kind);

    [LoggerMessage(
        EventId = 2102,
        Level = LogLevel.Debug,
        Message = "Message committed OrganizationId={OrganizationId}, RoomId={RoomId}, SenderId={SenderId}, MessageId={MessageId}, RoomSeq={RoomSeq}.")]
    public static partial void MessageCommitted(
        this ILogger logger,
        Guid organizationId,
        Guid roomId,
        Guid senderId,
        Guid messageId,
        long roomSeq);

    [LoggerMessage(
        EventId = 2103,
        Level = LogLevel.Debug,
        Message = "Message edited OrganizationId={OrganizationId}, RoomId={RoomId}, MessageId={MessageId}, ModSeq={ModSeq}.")]
    public static partial void MessageEdited(this ILogger logger, Guid organizationId, Guid roomId, Guid messageId, long modSeq);

    [LoggerMessage(
        EventId = 2104,
        Level = LogLevel.Debug,
        Message = "Message recalled OrganizationId={OrganizationId}, RoomId={RoomId}, MessageId={MessageId}, ModSeq={ModSeq}.")]
    public static partial void MessageRecalled(this ILogger logger, Guid organizationId, Guid roomId, Guid messageId, long modSeq);

    [LoggerMessage(
        EventId = 2105,
        Level = LogLevel.Debug,
        Message = "Reaction set OrganizationId={OrganizationId}, RoomId={RoomId}, MessageId={MessageId}, ModSeq={ModSeq}.")]
    public static partial void ReactionSet(this ILogger logger, Guid organizationId, Guid roomId, Guid messageId, long modSeq);

    [LoggerMessage(
        EventId = 2106,
        Level = LogLevel.Debug,
        Message = "Reaction removed OrganizationId={OrganizationId}, RoomId={RoomId}, MessageId={MessageId}, ModSeq={ModSeq}.")]
    public static partial void ReactionRemoved(this ILogger logger, Guid organizationId, Guid roomId, Guid messageId, long modSeq);

    // A vote is logged without the voter and without an option: in an anonymous poll, who voted when is itself the secret.
    [LoggerMessage(
        EventId = 2111,
        Level = LogLevel.Debug,
        Message = "Poll vote committed OrganizationId={OrganizationId}, RoomId={RoomId}, MessageId={MessageId}, Version={Version}.")]
    public static partial void PollVoteCommitted(this ILogger logger, Guid organizationId, Guid roomId, Guid messageId, long version);

    [LoggerMessage(
        EventId = 2112,
        Level = LogLevel.Debug,
        Message = "Poll closed OrganizationId={OrganizationId}, RoomId={RoomId}, MessageId={MessageId}, ModSeq={ModSeq}.")]
    public static partial void PollClosed(this ILogger logger, Guid organizationId, Guid roomId, Guid messageId, long modSeq);

    [LoggerMessage(
        EventId = 2113,
        Level = LogLevel.Warning,
        Message = "Poll counts push failed OrganizationId={OrganizationId}, RoomId={RoomId}, MessageId={MessageId}, ExceptionType={ExceptionType}.")]
    public static partial void PollPushFailed(this ILogger logger, Guid organizationId, Guid roomId, Guid messageId, string exceptionType);

    [LoggerMessage(
        EventId = 2201,
        Level = LogLevel.Information,
        Message = "Storage pending sweep removed {Count} abandoned upload(s) for organization {OrganizationId}.")]
    public static partial void StoragePendingSwept(this ILogger logger, Guid organizationId, int count);

    [LoggerMessage(
        EventId = 2202,
        Level = LogLevel.Warning,
        Message = "Storage pending sweep removed {Count} pending row(s) for organization {OrganizationId} whose stored object could not be deleted (orphaned object, left to the bucket lifecycle rule).")]
    public static partial void StoragePendingSweepDeferred(this ILogger logger, Guid organizationId, int count);

    [LoggerMessage(
        EventId = 2203,
        Level = LogLevel.Error,
        Message = "Storage pending sweep failed (scope {Scope}). Error={Error}.")]
    public static partial void StoragePendingSweepFailed(this ILogger logger, string scope, string error);

    [LoggerMessage(
        EventId = 2244,
        Level = LogLevel.Error,
        Message = "Storage sweep of unfiled staff uploads failed OrganizationId={OrganizationId}, ExceptionType={ExceptionType}.")]
    public static partial void StoragePendingStaffSweepFailed(this ILogger logger, Guid organizationId, string exceptionType);

    [LoggerMessage(
        EventId = 2204,
        Level = LogLevel.Information,
        Message = "Retention purge OrganizationId={OrganizationId}, Tombstoned={Tombstoned}, ObjectsQueued={ObjectsQueued}, ObjectsDeleted={ObjectsDeleted}, AuditDeleted={AuditDeleted}, SessionsDeleted={SessionsDeleted}, NotificationsDeleted={NotificationsDeleted}, CareFiguresDeleted={CareFiguresDeleted}, AnnouncementsDeleted={AnnouncementsDeleted}, ConnectorCommandsDeleted={ConnectorCommandsDeleted}, PushDevicesDeleted={PushDevicesDeleted}.")]
    public static partial void RetentionPassCompleted(
        this ILogger logger,
        Guid organizationId,
        int tombstoned,
        int objectsQueued,
        int objectsDeleted,
        int auditDeleted,
        int sessionsDeleted,
        int notificationsDeleted,
        int careFiguresDeleted,
        int announcementsDeleted,
        int connectorCommandsDeleted,
        int pushDevicesDeleted);

    [LoggerMessage(
        EventId = 2205,
        Level = LogLevel.Warning,
        Message = "Retention object deletion deferred OrganizationId={OrganizationId}, Count={Count}.")]
    public static partial void RetentionObjectDeletionDeferred(this ILogger logger, Guid organizationId, int count);

    [LoggerMessage(
        EventId = 2206,
        Level = LogLevel.Warning,
        Message = "Retention purge failed OrganizationId={OrganizationId}, ExceptionType={ExceptionType}.")]
    public static partial void RetentionOrganizationFailed(this ILogger logger, Guid organizationId, string exceptionType);

    [LoggerMessage(
        EventId = 2301,
        Level = LogLevel.Warning,
        Message = "Organization unit realtime fan-out failed OrganizationId={OrganizationId}, UnitId={UnitId}, MemberId={MemberId}.")]
    public static partial void OrganizationUnitRealtimeFanOutFailed(this ILogger logger, Exception exception, Guid organizationId, Guid unitId, Guid memberId);

    [LoggerMessage(
        EventId = 2311,
        Level = LogLevel.Information,
        Message = "Data-subject request finished OrganizationId={OrganizationId}, RequestId={RequestId}, Kind={Kind}, Status={Status}, Phase={Phase}.")]
    public static partial void DataSubjectRequestFinished(this ILogger logger, Guid organizationId, Guid requestId, byte kind, byte status, short phase);

    [LoggerMessage(
        EventId = 2312,
        Level = LogLevel.Warning,
        Message = "Data-subject request attempt failed OrganizationId={OrganizationId}, RequestId={RequestId}, Kind={Kind}, Phase={Phase}, Attempts={Attempts}, FailureCode={FailureCode}, ExceptionType={ExceptionType}.")]
    public static partial void DataSubjectRequestAttemptFailed(
        this ILogger logger,
        Guid organizationId,
        Guid requestId,
        byte kind,
        short phase,
        short attempts,
        byte failureCode,
        string exceptionType);

    [LoggerMessage(
        EventId = 2313,
        Level = LogLevel.Warning,
        Message = "Data-subject export expiry deferred OrganizationId={OrganizationId}, RequestId={RequestId}, ExceptionType={ExceptionType}.")]
    public static partial void DataSubjectExpiryDeferred(this ILogger logger, Guid organizationId, Guid requestId, string exceptionType);
}
