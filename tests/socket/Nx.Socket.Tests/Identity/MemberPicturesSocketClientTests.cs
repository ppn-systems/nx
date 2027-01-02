// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Xunit;

namespace Nx.Socket.Tests.Identity;

public sealed class MemberPicturesSocketClientTests
{
    private static readonly Guid s_member = Guid.CreateVersion7();
    private static readonly Guid s_picture = Guid.CreateVersion7();

    [Theory]
    [InlineData(OpStatus.Ok, 1)]
    [InlineData(OpStatus.Invalid, 0)]
    public async Task ThePictures_AreKeyedByMember_AndARefusalCarriesNone(OpStatus status, int expected)
    {
        using GetMemberPicturesReply reply = new()
        {
            Status = status,
            Pictures = [new MemberPictureWire { MemberId = s_member, AvatarObjectId = s_picture }],
        };
        Channel channel = new(reply);

        (OpStatus answered, IReadOnlyDictionary<Guid, Guid> pictures) = await new MemberSocketClient(channel).GetMemberPicturesAsync([s_member]);

        Assert.Equal(status, answered);
        Assert.Equal(expected, pictures.Count);
        Assert.Equal(expected == 1 ? s_picture : Guid.Empty, pictures.GetValueOrDefault(s_member));
        Assert.Equal([s_member], channel.Asked);
    }

    private sealed class Channel(object answer) : ISocketRequestChannel
    {
        public Guid[] Asked { get; private set; } = [];

        public ValueTask<TResponse> RequestAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public ValueTask<TResponse> RequestIdempotentAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public Task<OpStatus> SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
            Action<TRequest> populate,
            CancellationToken ct,
            int timeoutMs = 10_000)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
            => throw new NotSupportedException();

        public Task<TResult> RequestPooledAsync<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply,
            TResult>(
            Action<TRequest> populate,
            Func<TReply, TResult> map,
            CancellationToken ct,
            RequestRetryMode retry = RequestRetryMode.None)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
            where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
        {
            TRequest request = new();
            populate(request);
            this.Asked = [.. ((GetMemberPictures)(object)request).MemberIds];
            return Task.FromResult(map((TReply)answer));
        }

        public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
            where TPacket : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public void ThrowIfDisposed()
        {
        }

        public void MarkAuthenticated()
        {
        }
    }
}
