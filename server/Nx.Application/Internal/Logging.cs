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
}
