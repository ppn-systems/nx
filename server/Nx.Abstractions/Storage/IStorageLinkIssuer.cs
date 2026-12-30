// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Storage;

namespace Nx.Abstractions.Storage;

/// <summary>
/// Redeems a storage ticket at the sidecar on behalf of a client that cannot, within the time a request may take.
/// </summary>
public interface IStorageLinkIssuer
{
    /// <summary>
    /// Exchanges <paramref name="ticket"/> for a finished link, or returns null when none can be had in time.
    /// The link is a bearer credential; never log it.
    /// </summary>
    Task<StorageLink?> IssueAsync(StoragePresignTicket ticket, CancellationToken ct);
}

/// <summary>A finished link to the object store.</summary>
public sealed record StorageLink
{
    /// <summary>Initializes a new <see cref="StorageLink"/>.</summary>
    /// <param name="url">The signed URL.</param>
    /// <param name="headers">The signed headers to send besides the content type and length.</param>
    public StorageLink(string url, IReadOnlyDictionary<string, string> headers)
    {
        this.Url = url;
        this.Headers = headers;
    }

    /// <summary>Gets the signed URL.</summary>
    public string Url { get; }

    /// <summary>Gets the signed headers to send besides the content type and length.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>The type's name only: the URL is a credential and must not appear in a generated text form.</summary>
    public override string ToString() => nameof(StorageLink);
}
