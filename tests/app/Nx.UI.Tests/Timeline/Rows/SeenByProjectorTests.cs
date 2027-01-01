// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

public sealed class SeenByProjectorTests
{
    private static readonly string[] s_names = ["Dung", "Binh", "An", "Cuong", "Em"];

    private readonly Guid _room = Guid.CreateVersion7();
    private readonly Dictionary<Guid, string> _names = [];

    [Fact]
    public void Direct_OtherReadPastMessage_YieldsSeenState()
    {
        Guid other = this.Member("An");
        List<ChatMessageItem> messages = [this.Message(1, mine: true), this.Message(2, mine: true)];

        SeenByResult? result = SeenByProjector.Project(messages, this.Summary((other, 2)), this.NameOf);
        IReadOnlyList<ChatMessageItem> applied = SeenByProjector.ApplySeenState(messages, result);

        Assert.Equal(1, result!.SeenCount);
        Assert.Equal(["An"], result.Names);
        Assert.Equal(MessageDeliveryState.Seen, applied[1].DeliveryState);
        Assert.Equal(MessageDeliveryState.Sent, applied[0].DeliveryState);
        Assert.Equal(string.Empty, SeenByProjector.FormatInlineLabel(result, ConversationKind.Direct, new LocalizationService()));
    }

    [Fact]
    public void Direct_OtherReadBeforeMessage_StaysSent()
    {
        Guid other = this.Member("An");
        List<ChatMessageItem> messages = [this.Message(5, mine: true)];

        SeenByResult? result = SeenByProjector.Project(messages, this.Summary((other, 4)), this.NameOf);
        IReadOnlyList<ChatMessageItem> applied = SeenByProjector.ApplySeenState(messages, result);

        Assert.Equal(0, result!.SeenCount);
        Assert.Equal(MessageDeliveryState.Sent, applied[0].DeliveryState);
    }

    [Fact]
    public void SmallGroup_ListsUpToThreeNamesThenPlusN()
    {
        (Guid, long)[] readers = [.. s_names.Select(n => (this.Member(n), 3L))];
        List<ChatMessageItem> messages = [this.Message(3, mine: true)];
        LocalizationService loc = new() { Locale = AppLocale.English };

        SeenByResult? result = SeenByProjector.Project(messages, this.Summary(readers), this.NameOf);

        Assert.Equal(5, result!.SeenCount);
        Assert.Equal("Seen by An, Binh, Cuong +2", SeenByProjector.FormatInlineLabel(result, ConversationKind.PrivateChannel, loc));

        SeenByResult? two = SeenByProjector.Project(messages, this.Summary(readers[..2]), this.NameOf);
        Assert.Equal("Seen by Binh, Dung", SeenByProjector.FormatInlineLabel(two, ConversationKind.PrivateChannel, loc));
    }

    [Fact]
    public void OnlyLatestOwnMessageCarriesSeenBy()
    {
        Guid other = this.Member("An");
        List<ChatMessageItem> messages = [this.Message(1, mine: true), this.Message(2, mine: false), this.Message(3, mine: true), this.Message(4, mine: false)];

        SeenByResult? result = SeenByProjector.Project(messages, this.Summary((other, 9)), this.NameOf);
        IReadOnlyList<ChatMessageItem> applied = SeenByProjector.ApplySeenState(messages, result);

        Assert.Equal(messages[2].MessageId, result!.MessageId);
        Assert.Equal(MessageDeliveryState.Seen, applied[2].DeliveryState);
        Assert.Equal(MessageDeliveryState.Sent, applied[0].DeliveryState);
    }

    [Fact]
    public void Aggregate_CountsReadSeqsAtOrAboveMessageSeq()
    {
        List<ChatMessageItem> messages = [this.Message(10, mine: true)];
        RoomReadReceiptSummary summary = new(true, true, new Dictionary<Guid, long>(), [9L, 10L, 11L, 50L]);

        SeenByResult? result = SeenByProjector.Project(messages, summary, this.NameOf);

        Assert.True(result!.IsAggregate);
        Assert.Equal(3, result.SeenCount);
        Assert.Same(messages, SeenByProjector.ApplySeenState(messages, result));
    }

    [Fact]
    public void ReceiptsDisabled_ShowsNothing()
    {
        List<ChatMessageItem> messages = [this.Message(1, mine: true)];

        Assert.Null(SeenByProjector.Project(messages, RoomReadReceiptSummary.Disabled, this.NameOf));
        Assert.Same(messages, SeenByProjector.ApplySeenState(messages, null));
    }

    private Guid Member(string name)
    {
        Guid id = Guid.CreateVersion7();
        _names[id] = name;
        return id;
    }

    private string? NameOf(Guid id) => _names.GetValueOrDefault(id);

    [Fact]
    public void FindLatestOwn_SkipsSystemInternalNoteAndOthersMessages()
    {
        ChatMessageItem own = this.Message(2, mine: true);
        List<ChatMessageItem> messages =
        [
            this.Message(1, mine: false),
            own,
            this.Message(3, mine: true) with { IsInternalNote = true },
            this.Message(4, mine: true) with { IsSystem = true },
            this.Message(5, mine: false),
        ];

        Assert.Same(own, SeenByProjector.FindLatestOwn(messages));
    }

    [Fact]
    public void FindLatestOwn_NoOwnMessage_ReturnsNull()
    {
        Assert.Null(SeenByProjector.FindLatestOwn([this.Message(1, mine: false), this.Message(2, mine: false)]));
        Assert.Null(SeenByProjector.FindLatestOwn([]));
    }

    private RoomReadReceiptSummary Summary(params (Guid Member, long Seq)[] readers)
        => new(true, false, readers.ToDictionary(static r => r.Member, static r => r.Seq), []);

    private ChatMessageItem Message(long seq, bool mine)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = _room,
            RoomSeq = seq,
            SenderId = Guid.CreateVersion7(),
            SenderName = "x",
            IsMine = mine,
        };
}
