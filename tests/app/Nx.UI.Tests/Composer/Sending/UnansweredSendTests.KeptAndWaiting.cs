// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Composer.Sending;

/// <summary>What is left of messages whose send has not ended: on disk, in the list and in the line of their room.</summary>
public sealed partial class UnansweredSendTests
{
    private const int TooBigForTheDisk = (10 * 1024 * 1024) + 1;

    [SingleThreadFact]
    public async Task TheCaptionOfAFileTooBigToKeep_IsOfferedAfterARestart_AndNeverSentAsTheMessage()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(
            async h =>
            {
                await h.PickSizedAsync(TooBigForTheDisk, "video.pdf").ConfigureAwait(true);
                _ = new Answers(h);
                _ = h.TypeAndSendAsync("chú thích dài");

                // While the app runs the message still has its file.
                Assert.Equal("video.pdf", Assert.Single(h.Rows).AttachmentFileName);
            },
            disk).ConfigureAwait(true);

        await RunAsync(
            async h =>
            {
                MessageEntryViewModel row = Assert.Single(h.Rows);
                Assert.Equal("chú thích dài", row.Message.Body);
                Assert.Null(row.Message.Attachment);
                Assert.Equal(MessageDeliveryState.Failed, row.Message.DeliveryState);
                Assert.Null(row.SendAgainCommand);
                await row.CopyTextCommand!.PressAsync().ConfigureAwait(true);
                Assert.Equal("chú thích dài", h.Copied);
                Assert.NotNull(row.RemoveUnsentCommand);
                Assert.Empty(h.FileSends);
                Assert.Empty(h.TextSends);
            },
            disk).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task AFileTooBigToKeep_ThatWasSent_LeavesNothingOnDisk()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(
            async h =>
            {
                await h.PickSizedAsync(TooBigForTheDisk, "video.pdf").ConfigureAwait(true);
                await h.TypeAndSendAsync("chú thích").ConfigureAwait(true);

                Assert.Empty(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
            },
            disk).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public Task TwoRefusedAsLate_TheListShowsWhatTheRoomHolds() => RunAsync(async h =>
    {
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        Answers answers = new(h);
        string Preview() => h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_customer).PreviewText;
        await h.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        Task first = h.TypeAndSendAsync("A");
        Task second = h.TypeAndSendAsync("B");

        answers.Answer(0, answers.Row(0) with { DeliveryState = MessageDeliveryState.Failed, IsRefusedAsLate = true, RoomSeq = 0 });
        await first.WaitAsync(s_wait).ConfigureAwait(true);
        h.Vm.MessageComposer.ComposerText = string.Empty;
        answers.Answer(1, answers.Row(1) with { DeliveryState = MessageDeliveryState.Failed, IsRefusedAsLate = true, RoomSeq = 0 });
        await second.WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Empty(h.Rows);
        Assert.Contains("câu hỏi của khách", Preview(), StringComparison.Ordinal);
    });

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AWaitingMessageOfARoomThatIsGone_IsNotSent(bool asFiles) => RunAsync(async h =>
    {
        if (asFiles)
        {
            await h.PickAsync("a.pdf", "b.pdf").ConfigureAwait(true);
        }

        Answers answers = new(h);
        Task first = h.TypeAndSendAsync("một");
        Task second = asFiles ? Task.CompletedTask : h.TypeAndSendAsync("hai");

        h.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_internal, false);
        answers.Deliver(0);
        await Task.WhenAll(first, second).WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal(1, h.TextSends.Count + h.FileSends.Count);
    });

    [SingleThreadFact]
    public Task AWaitingStickerOfARoomThatIsGone_IsNotSent() => RunAsync(async h =>
    {
        Answers answers = new(h);
        Task first = h.TypeAndSendAsync("một");
        h.Vm.MessageComposer.StickerEmojiPicker.FilteredStickers[0].SelectCommand.Execute(null);

        h.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_internal, false);
        answers.Deliver(0);
        await first.WaitAsync(s_wait).ConfigureAwait(true);
        await Task.Yield();

        _ = Assert.Single(h.TextSends);
    });
}
