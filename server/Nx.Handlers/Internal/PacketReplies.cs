// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;

namespace Nx.Handlers.Internal;

internal static class PacketReplies
{
    internal static ValueTask SendMutationAsync(
        IPacketSender sender,
        OpStatus status,
        ushort requestOpCode,
        CancellationToken ct = default)
    {
        PacketScope<MutationResult> lease = PacketFactory<MutationResult>.Acquire();
        try
        {
            MutationResult result = lease.Value;
            result.Status = status;
            result.RequestOpCode = requestOpCode;
            return sender.ReplyAsync(result, ct).DisposeOnCompletionAsync(lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }
}
