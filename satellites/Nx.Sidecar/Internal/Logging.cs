// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Sidecar.Internal;

internal static partial class Logging
{
    [LoggerMessage(EventId = 5100, Level = LogLevel.Information, Message = "Sidecar storage presign initialized (Mode={Mode}).")]
    public static partial void SidecarStorageInitialized(this ILogger logger, string mode);

    [LoggerMessage(EventId = 5101, Level = LogLevel.Warning, Message = "Rejected storage presign request due to invalid or expired ticket.")]
    public static partial void InvalidStorageTicket(this ILogger logger);

    [LoggerMessage(EventId = 5102, Level = LogLevel.Information, Message = "Issued storage presign URL for OrgId={OrganizationId} ObjectId={ObjectId} Method={Method}.")]
    public static partial void PresignUrlIssued(this ILogger logger, Guid organizationId, Guid objectId, string method);

    [LoggerMessage(EventId = 5103, Level = LogLevel.Error, Message = "Storage presign failed because S3 is not configured in Production.")]
    public static partial void StorageNotConfigured(this ILogger logger);
}
