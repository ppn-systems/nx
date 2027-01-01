// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;

namespace Nx.Shell.Services.Connection;

/// <summary>Adapts the privacy notice calls of an <see cref="IComplianceSocketClient"/> to <see cref="IPrivacyNoticeClient"/>; logs nothing.</summary>
internal sealed class SocketPrivacyNoticeClient(IComplianceSocketClient compliance) : IPrivacyNoticeClient
{
    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed status check must never throw into the UI; it reads as 'unknown'.")]
    public async Task<PrivacyNoticeStatus?> GetStatusAsync(CancellationToken ct = default)
    {
        try
        {
            PrivacyNoticeStatusSnapshot? snapshot = await compliance.GetPrivacyNoticeStatusAsync(ct).ConfigureAwait(false);
            return snapshot is null ? null : new PrivacyNoticeStatus(snapshot.CurrentVersion, snapshot.AcknowledgedVersion);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed acknowledgement must never throw into the UI; it reads as unavailable.")]
    public async Task<OpStatus> AcknowledgeAsync(int version, CancellationToken ct = default)
    {
        try
        {
            return await compliance.AcknowledgePrivacyNoticeAsync(version, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return OpStatus.Unavailable;
        }
    }
}
