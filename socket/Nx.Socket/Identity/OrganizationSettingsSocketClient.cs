// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Settings.C2S;
using Nx.Contracts.Identity.Settings.S2C;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;

namespace Nx.Socket.Identity;

/// <summary>Organization chat settings.</summary>
internal sealed class OrganizationSettingsSocketClient : IOrganizationSettingsSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public OrganizationSettingsSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public async Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetOrganizationChatSettingsAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<GetOrganizationChatSettings> lease = PacketFactory<GetOrganizationChatSettings>.Acquire();
        using GetOrganizationChatSettingsReply reply = await _channel
            .RequestAsync<GetOrganizationChatSettingsReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return ToChatSettingsOutcome(reply);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetChatReceiptsEnabledAsync(bool enabled, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetChatReceiptsEnabled>(req => PopulateSetChatReceiptsEnabled(req, enabled), ct);

    internal static void PopulateSetChatReceiptsEnabled(SetChatReceiptsEnabled req, bool enabled)
        => req.Enabled = enabled;

    internal static (OpStatus Status, bool ChatReceiptsEnabled) ToChatSettingsOutcome(GetOrganizationChatSettingsReply reply)
        => (reply.Status, reply.Status == OpStatus.Ok && reply.ChatReceiptsEnabled);
}
