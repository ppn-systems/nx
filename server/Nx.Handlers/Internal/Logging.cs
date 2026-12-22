// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Handlers.Internal;

/// <summary>
/// Centralized source-generated log definitions for <c>Nx.Handlers</c>.
/// EventId blocks: <c>1001</c>-<c>1005</c> pipeline; <c>1101</c>-<c>1199</c> realtime push failures
/// (ids, operation names, exception type names and counts only); <c>1201</c>-<c>1202</c> resume admission gate
/// (sizing and denial counts only, no identifiers); <c>1203</c> a sign-in or resume refused because the authentication
/// journal no longer held everything about it (organization id only).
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
        Message = "Unhandled pipeline exception CorrelationId={CorrelationId}, ConnectionId={ConnectionId}, OpCode=0x{OpCode:X4}.\n{Fault}")]
    public static partial void PipelineFault(
        this ILogger logger,
        Guid correlationId,
        ulong connectionId,
        ushort opCode,
        string fault);

    [LoggerMessage(
        EventId = 1005,
        Level = LogLevel.Warning,
        Message = "Request over its time limit ConnectionId={ConnectionId}, OpCode=0x{OpCode:X4}, LimitMs={LimitMs}.")]
    public static partial void RequestOverTimeLimit(this ILogger logger, ulong connectionId, ushort opCode, int limitMs);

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

    [LoggerMessage(
        EventId = 1201,
        Level = LogLevel.Information,
        Message = "Resume admission gate sized Slots={Slots}, QueueWaitMs={QueueWaitMs}, Source={Source}, PoolMax={PoolMax}, MaxConnections={MaxConnections}, CpuCount={CpuCount}.")]
    public static partial void ResumeGateSized(
        this ILogger logger,
        int slots,
        int queueWaitMs,
        string source,
        int poolMax,
        int maxConnections,
        int cpuCount);

    [LoggerMessage(
        EventId = 1202,
        Level = LogLevel.Warning,
        Message = "Resume admission gate denied a resume Slots={Slots}, Available={Available}, DeniedTotal={DeniedTotal}, SuppressedSinceLast={Suppressed}.")]
    public static partial void ResumeGateDenied(this ILogger logger, int slots, int available, long deniedTotal, int suppressed);

    [LoggerMessage(
        EventId = 1203,
        Level = LogLevel.Warning,
        Message = "Refused a sign-in or resume: the authentication journal no longer held everything since it began. OrganizationId={OrganizationId}.")]
    public static partial void AuthenticationRefusedUnjudged(this ILogger logger, Guid organizationId);
}
