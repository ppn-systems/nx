// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Sidecar.Internal;

internal static partial class Logging
{
    [LoggerMessage(EventId = 5100, Level = LogLevel.Information, Message = "Sidecar storage presign initialized (Mode={Mode}).")]
    public static partial void SidecarStorageInitialized(this ILogger logger, string mode);

    [LoggerMessage(EventId = 5101, Level = LogLevel.Warning, Message = "Rejected storage presign request due to invalid or expired ticket.")]
    public static partial void InvalidStorageTicket(this ILogger logger);

    [LoggerMessage(EventId = 5102, Level = LogLevel.Information, Message = "Issued storage presign URL for OrganizationId={OrganizationId} ObjectId={ObjectId} Method={Method}.")]
    public static partial void PresignUrlIssued(this ILogger logger, Guid organizationId, Guid objectId, string method);

    [LoggerMessage(EventId = 5103, Level = LogLevel.Error, Message = "Storage presign failed because S3 is not configured in Production.")]
    public static partial void StorageNotConfigured(this ILogger logger);

    [LoggerMessage(EventId = 5104, Level = LogLevel.Warning, Message = "Rejected Messenger webhook POST: missing or invalid signature.")]
    public static partial void MessengerWebhookSignatureRejected(this ILogger logger);

    [LoggerMessage(EventId = 5105, Level = LogLevel.Information, Message = "Ignored Messenger webhook POST (malformed or non-page payload).")]
    public static partial void MessengerWebhookIgnored(this ILogger logger);

    [LoggerMessage(EventId = 5106, Level = LogLevel.Information, Message = "Processed Messenger webhook (Staged={Staged} Duplicate={Duplicate} Skipped={Skipped} UnknownPage={UnknownPage}).")]
    public static partial void MessengerWebhookProcessed(this ILogger logger, int staged, int duplicate, int skipped, int unknownPage);

    [LoggerMessage(EventId = 5107, Level = LogLevel.Warning, Message = "Messenger webhook events for unknown Pages (Count={Count}); nothing staged.")]
    public static partial void MessengerWebhookUnknownPage(this ILogger logger, int count);

    [LoggerMessage(EventId = 5108, Level = LogLevel.Error, Message = "Messenger webhook staging failed (ExceptionType={ExceptionType}).")]
    public static partial void MessengerWebhookStagingFailed(this ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 5109, Level = LogLevel.Information, Message = "Messenger webhook disabled (Reason={Reason}).")]
    public static partial void MessengerWebhookDisabled(this ILogger logger, string reason);

    [LoggerMessage(EventId = 5110, Level = LogLevel.Warning, Message = "Messenger attachments over the per-message limit were not staged (Count={Count}).")]
    public static partial void MessengerWebhookAttachmentsOverLimit(this ILogger logger, int count);
}
