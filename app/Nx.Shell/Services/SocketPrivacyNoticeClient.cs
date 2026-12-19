// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

/// <summary>Adapts the privacy notice calls of an <see cref="ISocketSession"/> to <see cref="IPrivacyNoticeClient"/>; logs nothing.</summary>
internal sealed class SocketPrivacyNoticeClient(ISocketSession session) : IPrivacyNoticeClient
{
    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed status check must never throw into the UI; it reads as 'unknown'.")]
    public async Task<PrivacyNoticeStatus?> GetStatusAsync(CancellationToken ct = default)
    {
        try
        {
            PrivacyNoticeStatusSnapshot? snapshot = await session.GetPrivacyNoticeStatusAsync(ct).ConfigureAwait(false);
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
            return await session.AcknowledgePrivacyNoticeAsync(version, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return OpStatus.Unavailable;
        }
    }
}
