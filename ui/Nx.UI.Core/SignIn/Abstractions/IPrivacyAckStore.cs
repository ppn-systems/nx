// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Per-scope local record of the acknowledged privacy notice version. There is deliberately no delete method:
/// signing out never deletes local data.
/// </summary>
public interface IPrivacyAckStore
{
    /// <summary>Gets the stored record, or <see langword="null"/> when missing or unreadable.</summary>
    Task<PrivacyAckRecord?> GetAsync(string scopeKey, CancellationToken ct = default);

    /// <summary>Stores <paramref name="record"/>; a record that does not raise the stored version is ignored.</summary>
    Task SaveAsync(string scopeKey, PrivacyAckRecord record, CancellationToken ct = default);
}
