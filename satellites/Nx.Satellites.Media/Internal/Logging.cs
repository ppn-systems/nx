// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nx.Satellites.Http;

namespace Nx.Satellites.Media.Internal;

internal static partial class Logging
{
    [LoggerMessage(EventId = 5434, Level = LogLevel.Warning, Message = "Media download failed (kind {Kind}, failure {Failure}).")]
    public static partial void MediaDownloadFailed(this ILogger logger, string kind, MediaDownloadFailure failure);

    [LoggerMessage(EventId = 5435, Level = LogLevel.Warning, Message = "Media upload failed (kind {Kind}, error {Error}).")]
    public static partial void MediaUploadFailed(this ILogger logger, string kind, string error);

    [LoggerMessage(EventId = 5436, Level = LogLevel.Information, Message = "Media re-hosted (kind {Kind}, content type {ContentType}, {SizeBytes} bytes).")]
    public static partial void MediaRehosted(this ILogger logger, string kind, string contentType, long sizeBytes);

    [LoggerMessage(EventId = 5441, Level = LogLevel.Warning, Message = "Media record failed (kind {Kind}, error {Error}).")]
    public static partial void MediaRecordFailed(this ILogger logger, string kind, string error);

    [LoggerMessage(EventId = 5442, Level = LogLevel.Error, Message = "A media file is kept; its record may be missing or unreferenced (kind {Kind}, organization {OrganizationId}, object {ObjectId}, error {Error}).")]
    public static partial void MediaFileUnsettled(this ILogger logger, string kind, Guid organizationId, Guid objectId, string error);

    [LoggerMessage(EventId = 5444, Level = LogLevel.Warning, Message = "A media put had no answer and may still be applied after the removal (kind {Kind}, organization {OrganizationId}, object {ObjectId}).")]
    public static partial void MediaPutUnanswered(this ILogger logger, string kind, Guid organizationId, Guid objectId);

    [LoggerMessage(EventId = 5443, Level = LogLevel.Error, Message = "A media file could not be removed (kind {Kind}, organization {OrganizationId}, object {ObjectId}, error {Error}).")]
    public static partial void MediaRemovalFailed(this ILogger logger, string kind, Guid organizationId, Guid objectId, string error);
}
