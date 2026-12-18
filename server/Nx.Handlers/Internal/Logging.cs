// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Handlers.Internal;

/// <summary>
/// Centralized source-generated log definitions for <c>Nx.Handlers</c>.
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
}
