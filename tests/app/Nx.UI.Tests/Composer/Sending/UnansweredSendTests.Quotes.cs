// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Composer.Sending;

/// <summary>Replying with a quote in a customer conversation.</summary>
public sealed partial class UnansweredSendTests
{
    /// <summary>A message of a customer conversation, by what decides whether a reply may quote it.</summary>
    public enum Quoted
    {
        FromTheCustomer,
        Sent,
        PartiallySent,
        Note,
        Recalled,
        Queued,
        Failed,
    }

    [Theory]
    [InlineData(Quoted.FromTheCustomer, true)]
    [InlineData(Quoted.Sent, true)]
    [InlineData(Quoted.PartiallySent, true)]
    [InlineData(Quoted.Note, false)]
    [InlineData(Quoted.Recalled, false)]
    [InlineData(Quoted.Queued, false)]
    [InlineData(Quoted.Failed, false)]
    public Task ACustomerConversation_OffersReply_OnlyForWhatTheServerWouldQuote(Quoted quoted, bool offered) => RunAsync(
        async h =>
        {
            await h.OpenAsync(s_customer).ConfigureAwait(true);
            h.Push(Customer(h, quoted));

            Assert.Equal(offered, Assert.Single(h.Rows).CanReply);
        },
        customer: ChannelKind.ZaloPersonal);

    [Fact]
    public Task AMessengerConversation_OffersReplyToo() => RunAsync(async h =>
    {
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        h.Push(Customer(h, Quoted.FromTheCustomer));

        Assert.True(Assert.Single(h.Rows).CanReply);
    });

    [Fact]
    public Task WhileANoteIsWritten_NoQuoteIsOfferedOrStored_AndTheReplyStillHasIt() => RunAsync(
        async h =>
        {
            await h.OpenAsync(s_customer).ConfigureAwait(true);
            h.Push(Customer(h, Quoted.FromTheCustomer));
            Guid quoted = h.Rows.Single().MessageId;
            h.Rows.Single().ReplyCommand.Execute(null);
            Assert.True(h.Vm.MessageComposer.HasActiveQuoteReply);
            List<string?> raised = [];
            h.Vm.MessageComposer.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            h.Vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);

            // The bar above the composer is bound to this, so the change of mode has to say so.
            Assert.Contains(nameof(h.Vm.MessageComposer.HasActiveQuoteReply), raised);

            Assert.False(h.Rows.Single().CanReply);
            Assert.False(h.Vm.MessageComposer.HasActiveQuoteReply);
            await h.TypeAndSendAsync("ghi chú").ConfigureAwait(true);
            Assert.Null(Assert.Single(h.TextSends).Quote);
            Assert.Null(h.Rows.Last().Message.QuoteReply);

            h.Vm.MessageComposer.SetPublicReplyModeCommand.Execute(null);

            Assert.True(h.Rows.First().CanReply);
            Assert.True(h.Vm.MessageComposer.HasActiveQuoteReply);
            await h.TypeAndSendAsync("trả lời").ConfigureAwait(true);
            Assert.Equal(quoted, h.TextSends[1].Quote?.TargetMessageId);
            Assert.False(h.Vm.MessageComposer.HasActiveQuoteReply);
        },
        customer: ChannelKind.ZaloPersonal);

    [Fact]
    public async Task AnUnansweredCustomerReply_KeepsItsQuoteOverARestart()
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        Guid quoted = Guid.Empty;
        await RunAsync(
            async h =>
            {
                await h.OpenAsync(s_customer).ConfigureAwait(true);
                h.Push(Customer(h, Quoted.FromTheCustomer));
                quoted = h.Rows.Single().MessageId;
                h.Rows.Single().ReplyCommand.Execute(null);
                h.Lose(Loss.Timeout);
                await h.TypeAndSendAsync("trả lời").ConfigureAwait(true);
            },
            disk,
            customer: ChannelKind.ZaloPersonal).ConfigureAwait(true);

        await RunAsync(
            async h =>
            {
                await h.OpenAsync(s_customer).ConfigureAwait(true);

                await h.Rows.Single(r => r.IsKept).SendAgainCommand!.PressAsync().ConfigureAwait(true);

                Assert.Equal(quoted, Assert.Single(h.TextSends).Quote?.TargetMessageId);
            },
            disk,
            customer: ChannelKind.ZaloPersonal).ConfigureAwait(true);
    }

    [Fact]
    public Task ARefusedQuote_SaysWhyUnderTheMessage() => RunAsync(
        async h =>
        {
            await h.OpenAsync(s_customer).ConfigureAwait(true);
            h.Reply = sent => Task.FromResult(sent with { DeliveryState = MessageDeliveryState.Failed, FailureReason = MessageFailureReason.QuoteRefused });

            await h.TypeAndSendAsync("trả lời").ConfigureAwait(true);

            Assert.Equal(s_loc.Get("DeliveryFailureQuoteRefused"), Assert.Single(h.Rows).FailureReasonText);
        },
        customer: ChannelKind.ZaloPersonal);

    [Fact]
    public Task AQuoteWeSent_IsStillShown_OnceTheServersRowReplacedOurs() => RunAsync(
        async h =>
        {
            await h.OpenAsync(s_customer).ConfigureAwait(true);
            h.Push(Customer(h, Quoted.FromTheCustomer));
            Guid quoted = h.Rows.Single().MessageId;
            h.Rows.Single().ReplyCommand.Execute(null);
            await h.TypeAndSendAsync("trả lời").ConfigureAwait(true);
            ChatMessageItem sent = h.Rows.Last().Message;

            // What the server stored says only which message was quoted.
            ChannelMessageSnapshot stored = new(
                Guid.CreateVersion7(), s_customer, 3, MessageDirection.Outbound, Guid.Empty, sent.ClientMessageId, "trả lời",
                Guid.Empty, string.Empty, string.Empty, 0, DeliveryState.Sent, 1_700_000_000_000, quoted, false, Reaction.None, Reaction.None);
            ConversationRoomItem room = new()
            {
                RoomId = s_customer,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = ChannelKind.ZaloPersonal,
                Title = "Khách",
            };
            h.Push(OmnichannelModelMapper.MapMessage(stored, room, ChannelSessionFixture.Me, "Tôi", new Dictionary<Guid, string>()) with { ChangeSeq = 2 });

            MessageEntryViewModel row = h.Rows.Last();
            Assert.Equal(2, h.Rows.Count());
            Assert.Equal(string.Empty, row.Message.QuoteReply?.Snippet);
            Assert.True(row.HasQuoteReply);
            Assert.Equal("câu hỏi", row.QuoteSnippet);
        },
        customer: ChannelKind.ZaloPersonal);

    private static ChatMessageItem Customer(Harness h, Quoted quoted)
    {
        ChatMessageItem message = h.Stored(Guid.CreateVersion7(), Guid.CreateVersion7(), seq: 2) with { RoomId = s_customer, Body = "câu hỏi" };
        if (quoted == Quoted.FromTheCustomer)
        {
            return message with { IsMine = false, IsFromCustomer = true };
        }

        if (quoted == Quoted.Note)
        {
            return message with { IsInternalNote = true };
        }

        if (quoted == Quoted.Recalled)
        {
            return message with { IsRecalled = true, Body = string.Empty };
        }

        if (quoted == Quoted.Queued)
        {
            return message with { IsAwaitingPlatform = true };
        }

        if (quoted == Quoted.PartiallySent)
        {
            return message with { DeliveryState = MessageDeliveryState.PartiallySent };
        }

        return quoted == Quoted.Failed ? message with { DeliveryState = MessageDeliveryState.Failed } : message;
    }
}
