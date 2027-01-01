// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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

/// <summary>A message is in the conversation, and held on this device, from the moment it is sent.</summary>
public sealed partial class UnansweredSendTests
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    /// <summary>What one press of Send carries.</summary>
    public enum Payload
    {
        Text,
        OneFile,
        SeveralFiles,
    }

    /// <summary>How a send ends.</summary>
    public enum Ending
    {
        FinalRefusal,
        TransientRefusal,
        Offline,
        TimeLimit,
    }

    [SingleThreadFact]
    public Task WhileUnanswered_TheRowSaysSendingAndTheComposerTakesTheNextMessage() => RunAsync(async h =>
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        _ = h.Session.SaveKeptMessageAsync(Arg.Any<KeptMessage>(), Arg.Any<CancellationToken>())
            .Returns(call => disk.SaveKeptMessageAsync(call.Arg<KeptMessage>()));
        Answers answers = new(h);
        int completed = 0;
        h.Vm.MessageComposer.SendCompleted += () => completed++;

        Task first = h.TypeAndSendAsync("một");

        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal(MessageDeliveryState.Sending, row.Message.DeliveryState);
        Assert.Equal(s_loc.DeliveryPillSendingLabel, row.SendStatusText);
        Assert.Null(row.SendAgainCommand);
        Assert.Null(row.RemoveUnsentCommand);
        Assert.False(row.HasMessageActions);
        Assert.Equal(string.Empty, h.Vm.MessageComposer.ComposerText);
        Assert.Equal(1, completed);
        Assert.Equal("một", Assert.Single(await disk.LoadKeptMessagesAsync().ConfigureAwait(true)).Message.Body);
        Assert.True(h.Vm.MessageComposer.SendMessageCommand.CanExecute(null));

        Task second = h.TypeAndSendAsync("hai");

        Assert.Equal(["một", "hai"], h.Rows.Select(r => r.Message.Body));
        Assert.All(h.Rows, r => Assert.Equal(MessageDeliveryState.Sending, r.Message.DeliveryState));
        // The second waits for the first.
        Assert.Equal(["một"], h.TextSends.Select(s => s.Body));

        // Another room does not wait for this one.
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        Task elsewhere = h.TypeAndSendAsync("phòng khác");
        Assert.Equal(["một", "phòng khác"], h.TextSends.Select(s => s.Body));
        Assert.Equal(MessageDeliveryState.Sending, Assert.Single(h.Rows).Message.DeliveryState);

        answers.Deliver(0);
        Assert.Equal(["một", "phòng khác", "hai"], h.TextSends.Select(s => s.Body));
        answers.Deliver(1);
        answers.Deliver(2);
        await Task.WhenAll(first, second, elsewhere).WaitAsync(s_wait).ConfigureAwait(true);

        // Starting again did not cancel the send that was running.
        Assert.All(
            h.Session.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(h.Session.SendMessageAsync)),
            c => Assert.False(((CancellationToken)c.GetArguments()[8]!).IsCancellationRequested));
        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Equal(["một", "hai"], h.Rows.Select(r => r.Message.Body));
        Assert.All(h.Rows, r => Assert.Equal(MessageDeliveryState.Sent, r.Message.DeliveryState));
    });

    [SingleThreadTheory]
    [InlineData(Payload.Text, false, false)]
    [InlineData(Payload.Text, true, false)]
    [InlineData(Payload.Text, false, true)]
    [InlineData(Payload.Text, true, true)]
    [InlineData(Payload.OneFile, false, false)]
    [InlineData(Payload.OneFile, true, false)]
    [InlineData(Payload.OneFile, false, true)]
    [InlineData(Payload.OneFile, true, true)]
    [InlineData(Payload.SeveralFiles, false, false)]
    [InlineData(Payload.SeveralFiles, true, false)]
    [InlineData(Payload.SeveralFiles, false, true)]
    [InlineData(Payload.SeveralFiles, true, true)]
    public async Task InEveryOrderOfAnswerAndPush_EachMessageHasOneRow(Payload payload, bool pushFirst, bool roomLeft)
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            string[] files = payload switch
            {
                Payload.OneFile => ["a.pdf"],
                Payload.SeveralFiles => ["a.pdf", "b.pdf", "c.pdf"],
                Payload.Text => [],
                _ => throw new ArgumentOutOfRangeException(nameof(payload)),
            };
            await h.PickAsync(files).ConfigureAwait(true);
            Answers answers = new(h);
            Task sending = h.TypeAndSendAsync("Xin chào");
            int count = Math.Max(1, files.Length);
            Assert.Equal(count, h.Rows.Count());
            Assert.Equal(count, (await disk.LoadKeptMessagesAsync().ConfigureAwait(true)).Count);
            Guid[] ids = [.. h.Rows.Select(r => r.Message.ClientMessageId)];
            if (roomLeft)
            {
                await h.OpenAsync(s_customer).ConfigureAwait(true);
            }

            for (int i = 0; i < count; i++)
            {
                ChatMessageItem stored = answers.Row(i) with { Attachment = null };
                if (pushFirst)
                {
                    h.Push(stored);
                    answers.Deliver(i);
                }
                else
                {
                    answers.Deliver(i);
                    h.Push(stored);
                }
            }

            await sending.WaitAsync(s_wait).ConfigureAwait(true);
            await h.OpenAsync(s_internal).ConfigureAwait(true);

            Assert.Equal(ids, h.Rows.Select(r => r.Message.ClientMessageId));
            Assert.All(h.Rows, r => Assert.Equal(MessageDeliveryState.Sent, r.Message.DeliveryState));
            Assert.All(h.Rows, r => Assert.False(r.IsKept));
            Assert.Empty(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
        }, disk).ConfigureAwait(true);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AnAnswerAfterThePush_ChangesNothingTheServersRowSays(bool answered) => RunAsync(async h =>
    {
        Answers answers = new(h);
        Task sending = h.TypeAndSendAsync("Xin chào");
        h.Push(answers.Row(0) with { Body = "bản trên máy chủ" });

        if (answered)
        {
            answers.Deliver(0);
        }
        else
        {
            answers.Fail(0, new TimeoutException());
        }

        await sending.WaitAsync(s_wait).ConfigureAwait(true);

        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal("bản trên máy chủ", row.Message.Body);
        Assert.False(row.IsKept);
    });

    [SingleThreadFact]
    public Task APushWithoutThePicture_GetsTheOneThatWasSent() => RunAsync(async h =>
    {
        await h.PickImageAsync("ảnh.png", 16).ConfigureAwait(true);
        Answers answers = new(h);
        Task sending = h.TypeAndSendAsync(string.Empty);
        ChatAttachmentPreview sent = h.Rows.Single().Message.Attachment!;
        h.Push(answers.Row(0) with { Body = "trên máy chủ", Attachment = sent with { ImageBytes = null } });
        Assert.Null(h.Rows.Single().Message.Attachment!.ImageBytes);

        answers.Deliver(0);
        await sending.WaitAsync(s_wait).ConfigureAwait(true);

        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal("trên máy chủ", row.Message.Body);
        Assert.Equal(16, row.Message.Attachment!.ImageBytes!.Length);
    });

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AReloadWhileSending_KeepsOneRowAndTheServersCopyEndsIt(bool answered) => RunAsync(async h =>
    {
        Answers answers = new(h);
        Task sending = h.TypeAndSendAsync("Xin chào");
        await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
        Assert.Equal(MessageDeliveryState.Sending, Assert.Single(h.Rows).Message.DeliveryState);

        h.Loads(s_internal, answers.Row(0) with { Body = "bản trên máy chủ" });
        await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
        if (answered)
        {
            answers.Deliver(0);
        }
        else
        {
            answers.Fail(0, new TimeoutException());
        }

        await sending.WaitAsync(s_wait).ConfigureAwait(true);

        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal("bản trên máy chủ", row.Message.Body);
        Assert.False(row.IsKept);
    });

    [SingleThreadFact]
    public async Task TheAppEndingWhileSending_BringsEveryMessageBackOnceAsNotConfirmed()
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(h =>
        {
            _ = new Answers(h);
            _ = h.TypeAndSendAsync("một");
            _ = h.TypeAndSendAsync("hai");
            return Task.CompletedTask;
        }, disk).ConfigureAwait(true);

        await RunAsync(h =>
        {
            Assert.Equal(["một", "hai"], h.Rows.Select(r => r.Message.Body));
            Assert.All(h.Rows, r => Assert.Equal(MessageDeliveryState.NotConfirmed, r.Message.DeliveryState));
            Assert.All(h.Rows, r => Assert.NotNull(r.SendAgainCommand));
            Assert.Empty(h.TextSends);
            return Task.CompletedTask;
        }, disk).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public Task TheMessageIsHeldBeforeItsDraftGoes() => RunAsync(async h =>
    {
        List<string> writes = [];
        _ = h.Session.SaveKeptMessageAsync(Arg.Any<KeptMessage>(), Arg.Any<CancellationToken>())
            .Returns(_ => { writes.Add("held"); return Task.CompletedTask; });
        _ = h.Session.SaveDraftAsync(s_internal, null, Arg.Any<CancellationToken>())
            .Returns(_ => { writes.Add("draft gone"); return Task.CompletedTask; });
        _ = new Answers(h);

        _ = h.TypeAndSendAsync("Xin chào");

        Assert.Equal(["held", "draft gone"], writes);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [SingleThreadTheory]
    [InlineData(Ending.FinalRefusal, MessageDeliveryState.Failed, false, 0)]
    [InlineData(Ending.TransientRefusal, MessageDeliveryState.Failed, true, 1)]
    [InlineData(Ending.Offline, MessageDeliveryState.NotConfirmed, true, 1)]
    [InlineData(Ending.TimeLimit, MessageDeliveryState.NotConfirmed, true, 1)]
    public async Task HoweverTheSendEnds_TheRowAndTheDeviceSayTheSame(Ending ending, MessageDeliveryState state, bool offersSendAgain, int onDevice)
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            Answers answers = new(h);
            Task sending = h.TypeAndSendAsync("Xin chào");
            _ = Assert.Single(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));

            answers.End(0, ending);
            await sending.WaitAsync(s_wait).ConfigureAwait(true);

            MessageEntryViewModel row = Assert.Single(h.Rows);
            Assert.Equal(state, row.Message.DeliveryState);
            Assert.Equal(offersSendAgain, row.SendAgainCommand is not null);
            Assert.Equal(string.Empty, h.Vm.MessageComposer.ComposerText);
            Assert.Equal(onDevice, (await disk.LoadKeptMessagesAsync().ConfigureAwait(true)).Count);
        }, disk).ConfigureAwait(true);
    }

    [SingleThreadTheory]
    [InlineData(Ending.TransientRefusal)]
    [InlineData(Ending.TimeLimit)]
    public Task AMessageWaitingBehindOneThatIsHeld_IsHeldUnsent(Ending ending) => RunAsync(async h =>
    {
        Answers answers = new(h);
        Task first = h.TypeAndSendAsync("một");
        Task second = h.TypeAndSendAsync("hai");

        answers.End(0, ending);
        Assert.Equal(["một"], h.TextSends.Select(s => s.Body));
        await Task.WhenAll(first, second).WaitAsync(s_wait).ConfigureAwait(true);
        MessageEntryViewModel row = h.Rows.Last();
        Assert.Equal(MessageDeliveryState.Failed, row.Message.DeliveryState);
        Assert.NotNull(row.SendAgainCommand);

        // One pressed after that is known goes out as ever.
        h.Answer();
        await h.TypeAndSendAsync("ba").ConfigureAwait(true);
        Assert.Equal(["một", "ba"], h.TextSends.Select(s => s.Body));
    });

    [SingleThreadFact]
    public Task AMessageWaitingBehindAFinalRefusal_StillGoes() => RunAsync(async h =>
    {
        Answers answers = new(h);
        Task first = h.TypeAndSendAsync("một");
        Task second = h.TypeAndSendAsync("hai");

        answers.End(0, Ending.FinalRefusal);
        answers.Deliver(1);
        await Task.WhenAll(first, second).WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal(["một", "hai"], h.TextSends.Select(s => s.Body));
    });

    [SingleThreadFact]
    public Task AMessageWaitingBehindAFullOrganization_SaysSoToo() => RunAsync(async h =>
    {
        await h.PickAsync("a.pdf").ConfigureAwait(true);
        Answers answers = new(h);
        Task first = h.TypeAndSendAsync(string.Empty);
        Task second = h.TypeAndSendAsync("hai");

        answers.Answer(0, answers.Row(0) with
        {
            DeliveryState = MessageDeliveryState.Failed,
            IsRefusalTransient = true,
            FailureReason = MessageFailureReason.StorageFull,
            RoomSeq = 0,
        });
        await Task.WhenAll(first, second).WaitAsync(s_wait).ConfigureAwait(true);

        Assert.All(h.Rows, r => Assert.Equal(MessageFailureReason.StorageFull, r.Message.FailureReason));
    });

    [SingleThreadFact]
    public async Task SigningOutWhileSending_SendsNothingMoreAndKeepsWhatHasNoAnswer()
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            Answers answers = new(h);
            Task first = h.TypeAndSendAsync("một");
            Task second = h.TypeAndSendAsync("hai");

            await h.Vm.DisposeAsync().ConfigureAwait(true);
            int shown = 0;
            h.Vm.MessageComposer.MessageSent += (_, _) => shown++;
            answers.Fail(0, new TimeoutException());
            _ = Assert.Single(h.TextSends);
            await Task.WhenAll(first, second).WaitAsync(s_wait).ConfigureAwait(true);

            // Nothing is told to a workspace that is closed.
            Assert.Equal(0, shown);
            Assert.Equal(["một", "hai"], (await disk.LoadKeptMessagesAsync().ConfigureAwait(true)).Select(k => k.Message.Body));
        }, disk).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task AnAnswerAfterSigningOut_DropsTheCopyOfTheStoredMessage()
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            Answers answers = new(h);
            Task sending = h.TypeAndSendAsync("Xin chào");

            await h.Vm.DisposeAsync().ConfigureAwait(true);
            answers.Deliver(0);
            await sending.WaitAsync(s_wait).ConfigureAwait(true);

            Assert.Empty(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
        }, disk).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public Task AnAnswerAfterTheStoreClosed_IsNoFault() => RunAsync(async h =>
    {
        Answers answers = new(h);
        Task sending = h.TypeAndSendAsync("Xin chào");
        await h.Vm.DisposeAsync().ConfigureAwait(true);
        _ = h.Session.RemoveKeptMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new ObjectDisposedException("store"));

        answers.Deliver(0);

        await sending.WaitAsync(s_wait).ConfigureAwait(true);
    });

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARoomLostWhileSending_KeepsNothing(bool answered)
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            Answers answers = new(h);
            Task sending = h.TypeAndSendAsync("Xin chào");

            h.Session.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_internal, false);
            if (answered)
            {
                answers.Deliver(0);
            }
            else
            {
                answers.Fail(0, new TimeoutException());
            }

            await sending.WaitAsync(s_wait).ConfigureAwait(true);

            Assert.Empty(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
            Assert.DoesNotContain(h.Rows, r => r.Message.Body == "Xin chào");
        }, disk).ConfigureAwait(true);
    }

    [SingleThreadTheory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ASendOutlastingTheDisappearingTime_KeepsItsRowUntilItEnds(bool answered, int rows)
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(
            async h =>
            {
                Answers answers = new(h);
                Task sending = h.TypeAndSendAsync("Xin chào");
                Assert.True(Assert.Single(await disk.LoadKeptMessagesAsync().ConfigureAwait(true)).ExpiresAtUnixMs > 0);

                Assert.Null(Assert.Single(h.Rows).Message.ExpiresAtUtc);

                // A reload past that time takes the ended messages out; one still being sent is not among them.
                h.Time.Advance(TimeSpan.FromSeconds(61));
                await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
                Assert.Equal(MessageDeliveryState.Sending, Assert.Single(h.Rows).Message.DeliveryState);
                _ = Assert.Single(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));

                if (answered)
                {
                    answers.Answer(0, answers.Row(0) with { CreatedAtUtc = h.Time.GetUtcNow() });
                }
                else
                {
                    answers.Fail(0, new TimeoutException());
                }

                await sending.WaitAsync(s_wait).ConfigureAwait(true);
                h.Time.Advance(TimeSpan.FromSeconds(1));

                Assert.Equal(rows, h.Rows.Count());
                Assert.Empty(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
            },
            disk,
            disappearingSeconds: 60).ConfigureAwait(true);
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALateReplyGivenBack_LeavesNoRowNoCopyAndTheListAsItWas(bool withFiles)
    {
        DiskLocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            await h.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await h.OpenAsync(s_customer).ConfigureAwait(true);
            if (withFiles)
            {
                await h.PickAsync("a.pdf", "b.pdf").ConfigureAwait(true);
            }

            string Preview() => h.Vm.ConversationList.Conversations.Single(r => r.RoomId == s_customer).PreviewText;
            Assert.Contains("câu hỏi của khách", Preview(), StringComparison.Ordinal);
            Answers answers = new(h);
            Task sending = h.TypeAndSendAsync("trả lời muộn");
            Assert.Equal(withFiles ? 2 : 1, h.Rows.Count());
            Assert.DoesNotContain("câu hỏi của khách", Preview(), StringComparison.Ordinal);

            answers.Answer(0, answers.Row(0) with { DeliveryState = MessageDeliveryState.Failed, IsRefusedAsLate = true, RoomSeq = 0 });
            await sending.WaitAsync(s_wait).ConfigureAwait(true);

            Assert.Empty(h.Rows);
            Assert.Empty(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
            Assert.Equal("trả lời muộn", h.Vm.MessageComposer.ComposerText);
            Assert.Equal(withFiles ? 2 : 0, h.Vm.MessageComposer.Attachments.PendingAttachments.Count);
            Assert.Contains("câu hỏi của khách", Preview(), StringComparison.Ordinal);
        }, disk).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public Task AFileSaysItIsBeingSent() => RunAsync(async h =>
    {
        await h.PickAsync("a.pdf").ConfigureAwait(true);
        _ = new Answers(h);

        _ = h.TypeAndSendAsync(string.Empty);

        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal("a.pdf", row.AttachmentFileName);
        Assert.True(row.HasSendStatus);
        Assert.Equal(s_loc.DeliveryPillSendingLabel, row.SendStatusText);
    });

    [SingleThreadFact]
    public Task AStickerShowsAtOnceAndWaitsItsTurn() => RunAsync(async h =>
    {
        Answers answers = new(h);
        Task text = h.TypeAndSendAsync("một");

        h.Vm.MessageComposer.StickerEmojiPicker.FilteredStickers[0].SelectCommand.Execute(null);

        Assert.Equal(2, h.Rows.Count());
        Assert.All(h.Rows, r => Assert.Equal(MessageDeliveryState.Sending, r.Message.DeliveryState));
        _ = Assert.Single(h.TextSends);
        answers.Deliver(0);
        answers.Deliver(1);
        await text.WaitAsync(s_wait).ConfigureAwait(true);
        Assert.All(h.Rows, r => Assert.Equal(MessageDeliveryState.Sent, r.Message.DeliveryState));
    });

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AStickerBehindAHeldMessage_IsHeldAndNothingLeavesAfterSigningOut(bool signOut) => RunAsync(async h =>
    {
        Answers answers = new(h);
        Task text = h.TypeAndSendAsync("một");
        h.Vm.MessageComposer.StickerEmojiPicker.FilteredStickers[0].SelectCommand.Execute(null);
        if (signOut)
        {
            await h.Vm.DisposeAsync().ConfigureAwait(true);
            answers.Deliver(0);
        }
        else
        {
            answers.Fail(0, new TimeoutException());
        }

        _ = Assert.Single(h.TextSends);
        await text.WaitAsync(s_wait).ConfigureAwait(true);
        if (!signOut)
        {
            Assert.Equal(MessageDeliveryState.Failed, h.Rows.Last().Message.DeliveryState);
        }
    });

    // Leaves every send unanswered until the test answers it, in the order the sends started.
    private sealed class Answers
    {
        private readonly List<(ChatMessageItem Row, TaskCompletionSource<ChatMessageItem> Source)> _sends = [];

        public Answers(Harness harness)
            => harness.Reply = row =>
            {
                TaskCompletionSource<ChatMessageItem> source = new();
                _sends.Add((row, source));
                return source.Task;
            };

        public ChatMessageItem Row(int send) => _sends[send].Row;

        public void Answer(int send, ChatMessageItem result) => _sends[send].Source.SetResult(result);

        public void Deliver(int send) => this.Answer(send, this.Row(send));

        public void Fail(int send, Exception error) => _sends[send].Source.SetException(error);

        public void End(int send, Ending ending)
        {
            ChatMessageItem refused = this.Row(send) with { DeliveryState = MessageDeliveryState.Failed, RoomSeq = 0, MessageId = this.Row(send).ClientMessageId };
            switch (ending)
            {
                case Ending.FinalRefusal:
                    this.Answer(send, refused);
                    break;
                case Ending.TransientRefusal:
                    this.Answer(send, refused with { IsRefusalTransient = true });
                    break;
                case Ending.Offline:
                    this.Fail(send, new Nalix.Abstractions.Exceptions.NetworkException("Offline."));
                    break;
                case Ending.TimeLimit:
                    this.Fail(send, new TimeoutException());
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(ending));
            }
        }
    }
}
