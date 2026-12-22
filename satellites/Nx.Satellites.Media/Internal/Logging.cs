// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Microsoft.Extensions.Logging;
using Nx.Satellites.Http;

namespace Nx.Satellites.Media.Internal;

internal static partial class Logging
{
    [LoggerMessage(EventId = 5434, Level = LogLevel.Warning, Message = "Media download failed (kind {Kind}, failure {Failure}).")]
    public static partial void MediaDownloadFailed(this ILogger logger, string kind, MediaDownloadFailure failure);

    [LoggerMessage(EventId = 5435, Level = LogLevel.Warning, Message = "Media upload failed (kind {Kind}).")]
    public static partial void MediaUploadFailed(this ILogger logger, string kind);

    [LoggerMessage(EventId = 5436, Level = LogLevel.Information, Message = "Media re-hosted (kind {Kind}, content type {ContentType}, {SizeBytes} bytes).")]
    public static partial void MediaRehosted(this ILogger logger, string kind, string contentType, long sizeBytes);
}
