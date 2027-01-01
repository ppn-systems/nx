// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Xunit;

namespace Nx.UI.Tests.Timeline.MessageActions;

public sealed class MessageDetailsDialogViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d3a1");
    private static readonly DateTimeOffset s_sent = new(2026, 12, 18, 12, 34, 56, TimeSpan.Zero);

    private static ChatMessageItem Message(
        string body = "hello",
        bool recalled = false,
        MessageDeliveryState state = MessageDeliveryState.Sent,
        ChatAttachmentPreview? attachment = null)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_roomId,
            RoomSeq = 1,
            SenderId = Guid.CreateVersion7(),
            SenderName = "An",
            Body = body,
            IsRecalled = recalled,
            IsMine = true,
            DeliveryState = state,
            Attachment = attachment,
            CreatedAtUtc = s_sent,
        };

    [Fact]
    public void Show_FillsEveryFieldAndOpens()
    {
        LocalizationService loc = new();
        MessageDetailsDialogViewModel vm = new(loc, _ => "Team");
        List<string?> raised = [];
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Show(Message());

        Assert.True(vm.IsOpen);
        Assert.Equal("An", vm.SenderName);
        Assert.Equal("Team", vm.RoomTitle);
        Assert.Equal(s_sent.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture), vm.SentAt);
        Assert.Equal(loc.DeliveryPillSentLabel, vm.Status);
        Assert.Equal("hello", vm.Body);
        Assert.Equal(nameof(MessageDetailsDialogViewModel.IsOpen), raised[^1]);
        Assert.Single(raised, nameof(MessageDetailsDialogViewModel.IsOpen));
    }

    [Fact]
    public void Show_UsesTheResolverForTheMessageRoom()
    {
        List<Guid> asked = [];
        MessageDetailsDialogViewModel vm = new(new LocalizationService(), id =>
        {
            asked.Add(id);
            return "Resolved";
        });

        vm.Show(Message());

        Assert.Equal([s_roomId], asked);
        Assert.Equal("Resolved", vm.RoomTitle);
    }

    [Fact]
    public void Show_SeenMessage_ShowsSeenStatus()
    {
        LocalizationService loc = new();
        MessageDetailsDialogViewModel vm = new(loc, _ => "Team");

        vm.Show(Message(state: MessageDeliveryState.Seen));

        Assert.Equal(loc.DeliveryPillSeenLabel, vm.Status);
    }

    [Fact]
    public void Show_RecalledMessage_ShowsTheTombstone()
    {
        LocalizationService loc = new();
        MessageDetailsDialogViewModel vm = new(loc, _ => "Team");

        vm.Show(Message(body: string.Empty, recalled: true));

        Assert.Equal(loc.Get("MessageRecalledTombstone"), vm.Body);
    }

    [Fact]
    public void Show_AttachmentOnlyMessage_ShowsTheFileName()
    {
        MessageDetailsDialogViewModel vm = new(new LocalizationService(), _ => "Team");

        vm.Show(Message(body: " ", attachment: new ChatAttachmentPreview { FileName = "report.pdf", FileSizeLabel = "1 KB", PreviewTitle = "report", PreviewSummary = "pdf" }));

        Assert.Equal("report.pdf", vm.Body);
    }

    [Fact]
    public void Close_HidesTheDialogAndKeepsTheFields()
    {
        MessageDetailsDialogViewModel vm = new(new LocalizationService(), _ => "Team");
        vm.Show(Message());

        vm.CloseCommand.Execute(null);

        Assert.False(vm.IsOpen);
        Assert.Equal("An", vm.SenderName);
        Assert.Equal("hello", vm.Body);
    }
}
