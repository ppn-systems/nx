// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Media;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Media;

/// <summary>The re-hosting class of a Zalo attachment; it decides which sniffed types and size cap apply.</summary>
internal enum ZaloMediaKind
{
    Image,
    Video,
    Audio,
    Document,
    Avatar,
}

/// <summary>What Zalo adds to the shared re-hosting: the family and cap of each provider type, its file names and one download at a time.</summary>
internal sealed class ZaloMediaRehoster : IDisposable
{
    private readonly MediaRehoster _rehoster;
    private readonly long _maxBytes;
    private readonly long _videoMaxBytes;

    // The downloader buffers the whole body (about 3x its size at peak), so one download runs at a time per process.
    private readonly SemaphoreSlim _downloadGate = new(1, 1);

    public ZaloMediaRehoster(MediaRehoster rehoster, long maxBytes = ZaloMediaOptions.DefaultMaxBytes, long videoMaxBytes = ZaloMediaOptions.VideoMaxBytes)
    {
        ArgumentNullException.ThrowIfNull(rehoster);
        _rehoster = rehoster;
        _maxBytes = maxBytes;
        _videoMaxBytes = videoMaxBytes;
    }

    public void Dispose() => _downloadGate.Dispose();

    /// <summary>Maps a Zalo.Net attachment type to its re-hosting kind; <see langword="null"/> for a type that is never downloaded.</summary>
    internal static ZaloMediaKind? KindFor(string providerType)
        => providerType switch
        {
            "chat.photo" or "chat.gif" or "chat.sticker" => ZaloMediaKind.Image,
            "chat.video.msg" => ZaloMediaKind.Video,
            "chat.voice" => ZaloMediaKind.Audio,
            "share.file" => ZaloMediaKind.Document,
            _ => null,
        };

    /// <summary>
    /// Re-hosts one inbound attachment and returns its payload entry (no URL). A failed download or store keeps the
    /// entry with <see cref="Guid.Empty"/> so the host shows a placeholder.
    /// </summary>
    public async Task<InboundEventAttachment> RehostAttachmentAsync(OrganizationId organizationId, ZaloAttachment attachment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        string type = attachment.Type ?? string.Empty;
        string fileName = attachment.FileName ?? string.Empty;

        ZaloMediaKind? kind = KindFor(type);
        MediaRehostResult? stored = kind is null || string.IsNullOrEmpty(attachment.Url)
            ? null
            : await this.RehostAsync(organizationId, attachment.Url, fileName, kind.Value, ct).ConfigureAwait(false);
        return stored is { IsSuccess: true }
            ? new InboundEventAttachment(type, fileName, stored.ObjectId, stored.ContentType, stored.SizeBytes)
            : new InboundEventAttachment(type, fileName);
    }

    /// <summary>Re-hosts a contact avatar.</summary>
    public Task<MediaRehostResult> RehostAvatarAsync(OrganizationId organizationId, string avatarUrl, CancellationToken ct)
        => this.RehostAsync(organizationId, avatarUrl, string.Empty, ZaloMediaKind.Avatar, ct);

    private async Task<MediaRehostResult> RehostAsync(OrganizationId organizationId, string url, string fileName, ZaloMediaKind kind, CancellationToken ct)
    {
        MediaRehostRequest request = new(
            organizationId,
            url,
            kind.ToString(),
            FamilyFor(kind),
            CleanFileName(fileName),
            kind == ZaloMediaKind.Video ? _videoMaxBytes : _maxBytes);
        await _downloadGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await _rehoster.RehostAsync(request, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _downloadGate.Release();
        }
    }

    private static MediaFamily FamilyFor(ZaloMediaKind kind)
        => kind switch
        {
            ZaloMediaKind.Image or ZaloMediaKind.Avatar => MediaFamily.Image,
            ZaloMediaKind.Video => MediaFamily.Video,
            ZaloMediaKind.Audio => MediaFamily.Audio,
            ZaloMediaKind.Document => MediaFamily.Any,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    // The provider's name is kept without any path; an empty result takes the default of the sniffed type.
    private static string CleanFileName(string rawName)
    {
        string name = System.IO.Path.GetFileName(rawName.Trim());
        return name.Length > StorageDomainPolicy.MaxFileNameLength ? name[..StorageDomainPolicy.MaxFileNameLength] : name;
    }
}
