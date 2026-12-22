// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Domain.Identifiers;
using Nx.Handlers.Internal;
using Nx.Host.Tests.Realtime;
using Xunit;

namespace Nx.Host.Tests;

public sealed class AuthenticatedReplyHelperTests
{
    private sealed record Captured(OpStatus Status, Guid ConversationId);

    private static (IPacketContext<SyncConversation> Context, Func<Captured?> Reply) BuildContext(IConnection connection)
    {
        IPacketSender sender = Substitute.For<IPacketSender>();
        Captured? captured = null;
#pragma warning disable CA2012 // NSubstitute configuration, the ValueTask is never consumed.
        sender.When(x => x.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()))
            .Do(ci =>
            {
                SyncConversationReply reply = (SyncConversationReply)ci.Arg<IPacket>();
                captured = new Captured(reply.Status, reply.ConversationId);
            });
        _ = sender.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(ValueTask.CompletedTask);
#pragma warning restore CA2012

        IPacketContext<SyncConversation> context = Substitute.For<IPacketContext<SyncConversation>>();
        _ = context.Sender.Returns(sender);
        _ = context.Connection.Returns(connection);
        _ = context.CancellationToken.Returns(CancellationToken.None);
        return (context, () => captured);
    }

    [Fact]
    public async Task ExecuteAuthenticatedReplyAsync_NoPrincipal_RepliesUnauthorizedAndNeverCallsAction()
    {
        RealtimeTestKit kit = new();
        IConnection anonymous = Substitute.For<IConnection>();
        _ = anonymous.ConnectionId.Returns(9_999UL);
        (IPacketContext<SyncConversation> context, Func<Captured?> reply) = BuildContext(anonymous);
        int calls = 0;

        await PacketReplies.ExecuteAuthenticatedReplyAsync<SyncConversation, SyncConversationReply, int, OpStatus>(
            context,
            kit.Registry,
            0,
            (rc, state, ct) =>
            {
                calls++;
                return Task.FromResult(OpStatus.Ok);
            },
            static (r, status) => r.Status = status,
            static (r, _) => r.Status = OpStatus.Unauthorized);

        Assert.Equal(0, calls);
        Assert.Equal(OpStatus.Unauthorized, reply()?.Status);
    }

    [Fact]
    public async Task ExecuteAuthenticatedReplyAsync_WithPrincipal_PassesRequestContextAndFillsReply()
    {
        RealtimeTestKit kit = new();
        OrganizationId organizationId = OrganizationId.NewVersion7();
        TestConnection connection = kit.Connect(organizationId, MemberId.NewVersion7());
        (IPacketContext<SyncConversation> context, Func<Captured?> reply) = BuildContext(connection.Connection);
        int calls = 0;
        OrganizationId seen = default;
        Guid filled = Guid.CreateVersion7();

        await PacketReplies.ExecuteAuthenticatedReplyAsync<SyncConversation, SyncConversationReply, int, Guid>(
            context,
            kit.Registry,
            0,
            (rc, state, ct) =>
            {
                calls++;
                seen = rc.OrganizationId;
                return Task.FromResult(filled);
            },
            static (r, value) =>
            {
                r.Status = OpStatus.Ok;
                r.ConversationId = value;
            },
            static (r, _) => r.Status = OpStatus.Unauthorized);

        Assert.Equal(1, calls);
        Assert.Equal(organizationId, seen);
        Assert.Equal(new Captured(OpStatus.Ok, filled), reply());
    }

    [Fact]
    public async Task ExecuteAuthenticatedReplyAsync_UnauthorizedFill_CanEchoRequestState()
    {
        RealtimeTestKit kit = new();
        IConnection anonymous = Substitute.For<IConnection>();
        _ = anonymous.ConnectionId.Returns(9_998UL);
        (IPacketContext<SyncConversation> context, Func<Captured?> reply) = BuildContext(anonymous);
        Guid conversationId = Guid.CreateVersion7();

        await PacketReplies.ExecuteAuthenticatedReplyAsync<SyncConversation, SyncConversationReply, Guid, OpStatus>(
            context,
            kit.Registry,
            conversationId,
            static (rc, state, ct) => Task.FromResult(OpStatus.Ok),
            static (r, status) => r.Status = status,
            static (r, state) =>
            {
                r.Status = OpStatus.Unauthorized;
                r.ConversationId = state;
            });

        Assert.Equal(new Captured(OpStatus.Unauthorized, conversationId), reply());
    }
}
