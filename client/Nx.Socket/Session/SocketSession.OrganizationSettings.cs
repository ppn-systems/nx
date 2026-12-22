// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Settings.C2S;
using Nx.Contracts.Identity.Settings.S2C;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public async Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetOrganizationChatSettingsAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<GetOrganizationChatSettings> lease = PacketFactory<GetOrganizationChatSettings>.Acquire();
        using GetOrganizationChatSettingsReply reply = await this
            .RequestAsync<GetOrganizationChatSettingsReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return ToChatSettingsOutcome(reply);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetChatReceiptsEnabledAsync(bool enabled, CancellationToken ct = default)
        => this.SendMutationAsync<SetChatReceiptsEnabled>(req => PopulateSetChatReceiptsEnabled(req, enabled), ct);

    internal static void PopulateSetChatReceiptsEnabled(SetChatReceiptsEnabled req, bool enabled)
        => req.Enabled = enabled;

    internal static (OpStatus Status, bool ChatReceiptsEnabled) ToChatSettingsOutcome(GetOrganizationChatSettingsReply reply)
        => (reply.Status, reply.Status == OpStatus.Ok && reply.ChatReceiptsEnabled);
}
