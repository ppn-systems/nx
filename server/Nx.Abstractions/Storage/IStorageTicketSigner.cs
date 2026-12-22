// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Storage;

namespace Nx.Abstractions.Storage;

/// <summary>
/// Signs and verifies short-lived <see cref="StoragePresignTicket"/> payloads shared between <c>Nx.Host</c> and <c>Nx.Sidecar</c>.
/// </summary>
public interface IStorageTicketSigner
{
    /// <summary>Encodes and signs <paramref name="ticket"/>.</summary>
    string Sign(StoragePresignTicket ticket);

    /// <summary>Verifies signature and expiry of <paramref name="encodedTicket"/> and decodes the payload.</summary>
    bool TryVerify(string? encodedTicket, System.DateTimeOffset nowUtc, out StoragePresignTicket? ticket);
}
