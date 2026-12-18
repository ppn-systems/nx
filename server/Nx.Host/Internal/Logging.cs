// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
        Message = "Unhandled dispatch fault CorrelationId={CorrelationId}, OpCode=0x{OpCode:X4}.")]
    public static partial void DispatchFault(this ILogger logger, Exception exception, Guid correlationId, ushort opCode);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "Browser clients from any origin are accepted until {VariableName} is set.")]
    public static partial void AllowedOriginsNotConfigured(this ILogger logger, string variableName);
}
