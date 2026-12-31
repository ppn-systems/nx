// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;

namespace Nx.Abstractions.Storage;

/// <summary>A page of the picture library.</summary>
public sealed record PictureListOutcome(OpStatus Status, IReadOnlyList<PictureRow> Items, bool HasMore)
{
    /// <summary>A refusal with no rows.</summary>
    public static PictureListOutcome Refused(OpStatus status) => new(status, [], false);
}

/// <summary>The figures and when they were read.</summary>
public sealed record PictureFiguresOutcome(OpStatus Status, PictureFigures? Figures, DateTimeOffset ReadAt);

/// <summary>The answer for one message of a link request.</summary>
public sealed record PictureLinkResult(Guid MessageId, OpStatus Status, string Url, string FileName)
{
    /// <summary>The type's name only: the URL is a credential and the file name is personal.</summary>
    public override string ToString() => nameof(PictureLinkResult);
}

/// <summary>The answers of a link request.</summary>
public sealed record PictureLinksOutcome(OpStatus Status, IReadOnlyList<PictureLinkResult> Links)
{
    /// <summary>A refusal with no answers.</summary>
    public static PictureLinksOutcome Refused(OpStatus status) => new(status, []);
}

/// <summary>
/// The picture library behind <c>compliance.picture.read</c>. Every page, figure and link is audited before it is answered.
/// </summary>
public interface IPictureLibraryService
{
    /// <summary>Lists a page.</summary>
    Task<PictureListOutcome> ListAsync(RequestContext context, PictureListFilter filter, CancellationToken ct = default);

    /// <summary>Reads the figures.</summary>
    Task<PictureFiguresOutcome> GetFiguresAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Gives links to the originals.</summary>
    Task<PictureLinksOutcome> GetLinksAsync(
        RequestContext context,
        IReadOnlyList<Guid> messageIds,
        PictureLinkIntent intent,
        CancellationToken ct = default);
}
