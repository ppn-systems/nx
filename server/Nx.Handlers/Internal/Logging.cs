// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Handlers.Internal;

/// <summary>
/// Centralized source-generated log definitions for <c>Nx.Handlers</c>.
/// EventId blocks: <c>1001</c>-<c>1004</c> pipeline; <c>1101</c>-<c>1199</c> realtime push failures
/// (ids, operation names, exception type names and counts only).
/// </summary>
internal static partial class Logging
{
    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Warning,
        Message = "Refused opcode 0x{OpCode:X4} before WireHello negotiation (required version {RequiredVersion}).")]
    public static partial void RefusedBeforeWireHello(this ILogger logger, ushort opCode, ushort requiredVersion);

    [LoggerMessage(
        EventId = 1002,
        Level = LogLevel.Warning,
        Message = "Rejected unauthenticated opcode 0x{OpCode:X4} on connection {ConnectionId}.")]
    public static partial void MissingPrincipal(this ILogger logger, ulong connectionId, ushort opCode);

    [LoggerMessage(
        EventId = 1003,
        Level = LogLevel.Warning,
        Message = "Permission denied for organization {OrganizationId}, member {MemberId} on opcode 0x{OpCode:X4}.")]
    public static partial void PermissionDenied(this ILogger logger, Guid organizationId, Guid memberId, ushort opCode);

    [LoggerMessage(
        EventId = 1004,
        Level = LogLevel.Error,
        Message = "Unhandled handler exception CorrelationId={CorrelationId}, ConnectionId={ConnectionId}, OpCode=0x{OpCode:X4}.")]
    public static partial void UnhandledHandlerFault(
        this ILogger logger,
        Exception exception,
        Guid correlationId,
        ulong connectionId,
        ushort opCode);

    [LoggerMessage(
        EventId = 1101,
        Level = LogLevel.Warning,
        Message = "Realtime push failed Operation={Operation}, OrganizationId={OrganizationId}, ExceptionType={ExceptionType}, SuppressedSinceLast={Suppressed}.")]
    public static partial void RealtimePushFailed(
        this ILogger logger,
        string operation,
        Guid organizationId,
        string exceptionType,
        int suppressed);

    [LoggerMessage(
        EventId = 1102,
        Level = LogLevel.Warning,
        Message = "Realtime audience resolution failed (managers-only fallback) OrganizationId={OrganizationId}, ConversationId={ConversationId}, ExceptionType={ExceptionType}, SuppressedSinceLast={Suppressed}.")]
    public static partial void RealtimeAudienceResolutionFailed(
        this ILogger logger,
        Guid organizationId,
        Guid conversationId,
        string exceptionType,
        int suppressed);

    [LoggerMessage(
        EventId = 1103,
        Level = LogLevel.Warning,
        Message = "No audience resolver is configured; omnichannel pushes are limited to managers. OrganizationId={OrganizationId}, SuppressedSinceLast={Suppressed}.")]
    public static partial void RealtimeAudienceResolverMissing(this ILogger logger, Guid organizationId, int suppressed);
}
