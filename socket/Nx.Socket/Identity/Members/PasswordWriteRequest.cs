// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;

namespace Nx.Socket.Identity.Members;

internal static class PasswordWriteRequest
{
    /// <summary>
    /// Sends a password write. The server refuses a request it does not allow with a FAIL directive; like a mutation,
    /// the caller gets that refusal as a status.
    /// </summary>
    public static async Task<PasswordWriteSnapshot> RequestPasswordWriteAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply>(
        this ISocketRequestChannel channel,
        Action<TRequest> populate,
        Func<TReply, PasswordWriteSnapshot> map,
        CancellationToken ct)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
    {
        try
        {
            return await channel.RequestPooledAsync(populate, map, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.ToStatus(ex) is OpStatus.Unauthorized or OpStatus.Forbidden)
        {
            return new PasswordWriteSnapshot(RequestRejectionMapper.ToStatus(ex));
        }
    }
}
