// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Nx.Contracts.Storage;
using Nx.Domain.Storage;

namespace Nx.Sidecar.Storage;

/// <summary>
/// The name under which a browser saves a downloaded object. It is built from the signed ticket's ids only, so no text
/// that a person wrote can reach the <c>Content-Disposition</c> header.
/// </summary>
internal static class DownloadFileName
{
    /// <summary>
    /// The name of a data export, or <see langword="null"/> for every other object: the browser then keeps the name it
    /// makes itself.
    /// </summary>
    public static string? For(StoragePresignTicket ticket)
    {
        string exportKey = StorageDomainPolicy.BuildObjectKey(ticket.OrganizationId, StorageObjectPurpose.DataExport, ticket.ObjectId);
        return string.Equals(ticket.ContentType, "application/zip", StringComparison.Ordinal)
            && string.Equals(ticket.ObjectKey, exportKey, StringComparison.Ordinal)
                ? string.Create(CultureInfo.InvariantCulture, $"data-export-{ticket.ObjectId.Value:N}.zip")
                : null;
    }
}
