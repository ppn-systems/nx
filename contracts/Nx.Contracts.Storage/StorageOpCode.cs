// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Storage;

/// <summary>
/// Wire opcodes for the Nx object storage metadata and presign ticket module (<c>0x6000–0x63FF</c>).
/// Development phase: values may change with their handlers, clients, tests and manifest in one PR; retired values are not reused in the same cycle.
/// </summary>
public static class StorageOpCode
{
    /// <summary>Client request allocating an object identifier and short-lived upload ticket.</summary>
    public const ushort RequestObjectUpload = 0x6000;

    /// <summary>Server reply carrying the allocated object identifier and signed upload ticket.</summary>
    public const ushort RequestObjectUploadReply = 0x6001;

    /// <summary>Client notification confirming object upload completion for server-side commit.</summary>
    public const ushort CompleteObjectUpload = 0x6002;

    /// <summary>Client request obtaining a short-lived download ticket for an authorized object.</summary>
    public const ushort RequestObjectDownload = 0x6004;

    /// <summary>Server reply carrying the signed download ticket and object metadata.</summary>
    public const ushort RequestObjectDownloadReply = 0x6005;

    /// <summary>Client request for the storage use and limit of the organization.</summary>
    public const ushort RequestStorageUsage = 0x6006;

    /// <summary>Server reply carrying the storage use and limit.</summary>
    public const ushort RequestStorageUsageReply = 0x6007;

    /// <summary>Client mutation setting or removing the organization's storage limit.</summary>
    public const ushort SetStorageLimit = 0x6008;

    /// <summary>Client request for the use against the limit, without the figures.</summary>
    public const ushort RequestStorageLevel = 0x6009;

    /// <summary>Server reply carrying the use and the limit that applies.</summary>
    public const ushort RequestStorageLevelReply = 0x600A;

    /// <summary>Client request for a finished upload link, for a client that cannot reach the sidecar.</summary>
    public const ushort RequestObjectUploadLink = 0x600C;

    /// <summary>Server reply carrying the allocated object identifier and the finished upload link.</summary>
    public const ushort RequestObjectUploadLinkReply = 0x600D;

    /// <summary>Client request for a finished download link, for a client that cannot reach the sidecar.</summary>
    public const ushort RequestObjectDownloadLink = 0x600E;

    /// <summary>Server reply carrying the finished download link.</summary>
    public const ushort RequestObjectDownloadLinkReply = 0x600F;

    /// <summary>Client request for a page of the pictures members sent.</summary>
    public const ushort ListPictures = 0x6010;

    /// <summary>Server reply carrying the page.</summary>
    public const ushort ListPicturesReply = 0x6011;

    /// <summary>Client request for the figures of the pictures members sent.</summary>
    public const ushort RequestPictureFigures = 0x6012;

    /// <summary>Server reply carrying the figures.</summary>
    public const ushort RequestPictureFiguresReply = 0x6013;

    /// <summary>Client request for finished links to pictures.</summary>
    public const ushort RequestPictureLinks = 0x6014;

    /// <summary>Server reply carrying one answer for each picture.</summary>
    public const ushort RequestPictureLinksReply = 0x6015;
}
