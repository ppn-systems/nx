// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;

namespace Nx.Abstractions.Storage;

/// <summary>A page of the file library.</summary>
public sealed record LibraryListOutcome(OpStatus Status, IReadOnlyList<LibraryFileRow> Items, bool HasMore)
{
    /// <summary>A refusal with no rows.</summary>
    public static LibraryListOutcome Refused(OpStatus status) => new(status, [], false);
}

/// <summary>The figures and when they were read.</summary>
public sealed record LibraryFiguresOutcome(OpStatus Status, LibraryFigures? Figures, DateTimeOffset ReadAt);

/// <summary>The answer for one file of a link request.</summary>
public sealed record LibraryLinkResult(Guid ObjectId, OpStatus Status, string Url, string FileName, string SenderName)
{
    /// <summary>The type's name only: the URL is a credential and the names are personal.</summary>
    public override string ToString() => nameof(LibraryLinkResult);
}

/// <summary>The answers of a link request.</summary>
public sealed record LibraryLinksOutcome(OpStatus Status, IReadOnlyList<LibraryLinkResult> Links)
{
    /// <summary>A refusal with no answers.</summary>
    public static LibraryLinksOutcome Refused(OpStatus status) => new(status, []);
}

/// <summary>
/// The file library behind <c>compliance.file.read</c>. Every page, figure and link is audited before it is answered.
/// </summary>
public interface IFileLibraryService
{
    /// <summary>Lists a page.</summary>
    Task<LibraryListOutcome> ListAsync(RequestContext context, LibraryListFilter filter, CancellationToken ct = default);

    /// <summary>Reads the figures.</summary>
    Task<LibraryFiguresOutcome> GetFiguresAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Gives links to the originals.</summary>
    Task<LibraryLinksOutcome> IssueLinksAsync(
        RequestContext context,
        IReadOnlyList<Guid> objectIds,
        LibraryLinkIntent intent,
        CancellationToken ct = default);
}
