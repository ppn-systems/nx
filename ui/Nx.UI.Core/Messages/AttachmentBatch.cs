// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections;
using System.Collections.Generic;

namespace Nx.UI.Core.Messages;

/// <summary>Why items of one add action were not read.</summary>
[Flags]
public enum AttachmentRefusals
{
    /// <summary>Everything was read.</summary>
    None = 0,

    /// <summary>A file is larger than <see cref="ChatAttachmentPreview.MaxChatAttachmentBytes"/>.</summary>
    TooLarge = 1,

    /// <summary>An item is a folder.</summary>
    Folder = 2,

    /// <summary>A file could not be read, or a picture could not be decoded.</summary>
    Unreadable = 4,

    /// <summary>A file holds no bytes; the server takes no empty file.</summary>
    Empty = 8,

    /// <summary>A file is beyond <see cref="AttachmentBatch.MaxFiles"/> or <see cref="AttachmentBatch.MaxBytes"/>.</summary>
    OverLimit = 16,
}

/// <summary>The files of one add action, in the order they were given, and what was refused.</summary>
public sealed class AttachmentBatch : IReadOnlyList<PickedMediaFile>
{
    /// <summary>Files one add action takes, and files the tray of one room holds.</summary>
    public const int MaxFiles = 30;

    /// <summary>Bytes the files of one add action hold together.</summary>
    public const long MaxBytes = 200L * 1024L * 1024L;

    private readonly IReadOnlyList<PickedMediaFile> _files;

    /// <summary>Initializes a new <see cref="AttachmentBatch"/>.</summary>
    public AttachmentBatch(IReadOnlyList<PickedMediaFile> files, AttachmentRefusals refusals)
    {
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
        this.Refusals = refusals;
    }

    /// <summary>What was refused.</summary>
    public AttachmentRefusals Refusals { get; }

    /// <inheritdoc />
    public int Count => _files.Count;

    /// <inheritdoc />
    public PickedMediaFile this[int index] => _files[index];

    /// <inheritdoc />
    public IEnumerator<PickedMediaFile> GetEnumerator() => _files.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
}
