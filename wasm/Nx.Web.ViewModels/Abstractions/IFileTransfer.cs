// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// Moves a file between the browser and the configured storage address. The bytes of an upload never pass through
/// .NET: they are read from the file input. Nothing is sent to a link of another origin.
/// </summary>
public interface IFileTransfer
{
    /// <summary>Describes the file chosen in the input with the id <paramref name="inputId"/>, or returns null.</summary>
    Task<ChosenFile?> InspectAsync(string inputId, CancellationToken ct = default);

    /// <summary>Sends the chosen file to <paramref name="url"/> with the content type and headers of the reply.</summary>
    Task<TransferResult> UploadAsync(
        string inputId,
        string url,
        string contentType,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken ct = default);

    /// <summary>Reads a raster picture of at most 10 MB as a <c>data:</c> URL, which is null unless the result is <see cref="TransferResult.Done"/>.</summary>
    Task<(TransferResult Result, string? DataUrl)> ReadImageAsync(string url, CancellationToken ct = default);

    /// <summary>Stops every running transfer.</summary>
    Task StopAsync(CancellationToken ct = default);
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
