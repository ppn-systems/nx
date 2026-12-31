// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// Moves a file between the browser and the configured storage address. The bytes never pass through .NET: they are read
/// from the chosen file and written into the page or a download by the script. Nothing is sent to a link of another origin.
/// </summary>
public interface IFileTransfer
{
    /// <summary>Describes the file chosen in the input with the id <paramref name="inputId"/>, or returns null.</summary>
    Task<ChosenFile?> InspectAsync(string inputId, CancellationToken ct = default);

    /// <summary>Keeps every file chosen in the input for later sending, and empties the input.</summary>
    Task<IReadOnlyList<PickedFile>> TakeAsync(string inputId, CancellationToken ct = default);

    /// <summary>Lets go of files kept by <see cref="TakeAsync"/>.</summary>
    Task DropAsync(IReadOnlyList<string> keys, CancellationToken ct = default);

    /// <summary>
    /// Sends a file to <paramref name="url"/> with the content type and headers of the reply. <paramref name="source"/> is
    /// the key of a kept file, or the id of an input whose first file is meant.
    /// </summary>
    Task<TransferResult> UploadAsync(
        string source,
        string url,
        string contentType,
        IReadOnlyDictionary<string, string> headers,
        Action<int>? progress = null,
        CancellationToken ct = default);

    /// <summary>Reads a raster picture of at most 10 MB as a <c>data:</c> URL, which is null unless the result is <see cref="TransferResult.Done"/>.</summary>
    Task<(TransferResult Result, string? DataUrl)> ReadImageAsync(string url, CancellationToken ct = default);

    /// <summary>Puts a raster picture into the image element <paramref name="elementId"/> without handing it to .NET.</summary>
    Task<TransferResult> ShowAsync(string url, string elementId, long maxBytes, CancellationToken ct = default);

    /// <summary>Empties the image element.</summary>
    Task ClearAsync(string elementId, CancellationToken ct = default);

    /// <summary>
    /// Saves what is behind <paramref name="url"/> to the user's device under <paramref name="name"/>, or under
    /// <paramref name="fallbackName"/> when that is empty, with an extension of <paramref name="contentType"/>.
    /// </summary>
    Task<TransferResult> SaveAsync(string url, string name, string contentType, string fallbackName, long maxBytes, CancellationToken ct = default);

    /// <summary>Drops the bytes of what was saved.</summary>
    Task ReleaseAsync(CancellationToken ct = default);

    /// <summary>Stops the running transfers of a group.</summary>
    Task StopAsync(TransferGroup group = TransferGroup.All, CancellationToken ct = default);
}

/// <summary>Which transfers to stop.</summary>
public enum TransferGroup
{
    /// <summary>Every transfer.</summary>
    All,

    /// <summary>Sending a file.</summary>
    Upload,

    /// <summary>Reading a picture into the page.</summary>
    Show,

    /// <summary>Saving a file.</summary>
    Save,
}

/// <summary>A file the script keeps for sending. Its name is personal data.</summary>
/// <param name="Key">What the script knows it by.</param>
/// <param name="Name">The file name.</param>
/// <param name="ContentType">The type the browser says it has.</param>
/// <param name="Size">Bytes.</param>
public sealed record PickedFile(string Key, string Name, string ContentType, long Size)
{
    /// <summary>The key only.</summary>
    public override string ToString() => $"{nameof(PickedFile)} {this.Key}";
}

/// <summary>A file chosen in the browser. Its name is personal data: it goes to the server and nowhere else.</summary>
/// <param name="Name">The file name.</param>
/// <param name="ContentType">The type the browser says it has.</param>
/// <param name="Size">Bytes.</param>
public sealed record ChosenFile(string Name, string ContentType, long Size);

/// <summary>How a transfer ended.</summary>
public enum TransferResult
{
    /// <summary>The bytes arrived.</summary>
    Done,

    /// <summary>The link is not of the configured origin; nothing was sent.</summary>
    ForeignOrigin,

    /// <summary>The file is larger than the limit.</summary>
    TooLarge,

    /// <summary>The file is not of an accepted type.</summary>
    WrongType,

    /// <summary>The transfer did not happen.</summary>
    Failed,

    /// <summary>It was stopped from the portal.</summary>
    Stopped,
}
