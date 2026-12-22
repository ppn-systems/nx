// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Socket.Abstractions;

/// <summary>Organization chat privacy settings administration over the encrypted session.</summary>
public interface IOrganizationSettingsSocketClient
{
    /// <summary>Reads whether typing indicators and read receipts are enabled; the flag is <see langword="false"/> on any non-<see cref="OpStatus.Ok"/> status.</summary>
    Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetOrganizationChatSettingsAsync(CancellationToken ct = default);

    /// <summary>Switches typing indicators and read receipts on or off for the whole organization.</summary>
    Task<OpStatus> SetChatReceiptsEnabledAsync(bool enabled, CancellationToken ct = default);
}
