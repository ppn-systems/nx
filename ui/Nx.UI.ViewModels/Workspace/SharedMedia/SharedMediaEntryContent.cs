// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>What one shared-media row shows, taken from the message that carries the file or the link.</summary>
public sealed record SharedMediaEntryContent
{
    /// <summary>Source message identifier.</summary>
    public required Guid MessageId { get; init; }

    /// <summary>True when the source message carries a file, also on the row of a link it holds.</summary>
    public bool MessageHasFile { get; init; }

    /// <summary>S3 storage object identifier (empty for a link).</summary>
    public Guid ObjectId { get; init; }

    /// <summary>File name or link URL.</summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>Formatted file size or domain.</summary>
    public string SizeLabel { get; init; } = string.Empty;

    /// <summary>Sender display name.</summary>
    public required string SenderName { get; init; }

    /// <summary>Formatted timestamp.</summary>
    public required string TimestampText { get; init; }

    /// <summary>Sender account identifier (empty when unknown).</summary>
    public Guid SenderId { get; init; }

    /// <summary>True when the signed-in user sent the item.</summary>
    public bool IsMine { get; init; }

    /// <summary>UTC creation time of the source message (default when unknown).</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>Avatar palette index of the sender.</summary>
    public int SenderColorIndex { get; init; }

    /// <summary>Classified attachment kind (<see cref="SharedMediaKind.Other"/> for links).</summary>
    public SharedMediaKind Kind { get; init; } = SharedMediaKind.Other;

    /// <summary>True when the item is an image.</summary>
    public bool IsImage { get; init; }

    /// <summary>True when the row is a link extracted from a message body.</summary>
    public bool IsLink { get; init; }

    /// <summary>Image bytes the message holds when the row is built. The row does not keep this record.</summary>
    public byte[]? ThumbnailBytes { get; init; }
}
