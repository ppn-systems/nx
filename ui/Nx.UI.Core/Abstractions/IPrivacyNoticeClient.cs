// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>Privacy notice calls of one signed-in session; never throws for transport failures.</summary>
public interface IPrivacyNoticeClient
{
    /// <summary>Gets the acknowledgement status, or <see langword="null"/> when it could not be determined (offline, timeout, non-OK).</summary>
    Task<PrivacyNoticeStatus?> GetStatusAsync(CancellationToken ct = default);

    /// <summary>Acknowledges <paramref name="version"/>; <see cref="OpStatus.Ok"/> only after the server recorded it.</summary>
    Task<OpStatus> AcknowledgeAsync(int version, CancellationToken ct = default);
}
