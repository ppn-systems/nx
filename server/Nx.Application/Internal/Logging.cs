// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
        Message = "Storage pending sweep failed (scope {Scope}).")]
    public static partial void StoragePendingSweepFailed(this ILogger logger, Exception exception, string scope);
}
