// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>A quick reply goes into the composer with the names of the open conversation, and no placeholder reaches a customer.</summary>
public sealed class QuickReplyExpansionTests
{
    private const string Template = "Chào {{contact.first_name}}, em là {{agent.name}} của {{account.name}}.";

    private static readonly QuickReplyTemplate s_reply = new("/xinchao", "Chào khách", Template);

    [Fact]
    public Task Library_InsertsTheNamesOfTheConversationOpenAtTheClick()
        => WithCustomerAsync(async (ws, session, zalo, facebook) =>
        {
            QuickReplyEntryViewModel entry = Show(ws);
            Assert.StartsWith("Chào Tâm),", entry.Preview, StringComparison.Ordinal);

            // The list stays as it was built while the agent opens another conversation.
            await ws.SelectRoomAsync(facebook).ConfigureAwait(true);
            Assert.StartsWith("Chào Kiệt,", entry.Preview, StringComparison.Ordinal);
            entry.InsertCommand.Execute(null);

            Assert.Equal($"Chào Kiệt, em là {session.Account.DisplayName} của PPN Systems.", ws.MessageComposer.ComposerText);
            Assert.False(ws.MessageComposer.HasPlaceholderNotice);

            await ws.SelectRoomAsync(zalo).ConfigureAwait(true);
            Assert.Equal(string.Empty, ws.MessageComposer.ComposerText);
            await ws.SelectRoomAsync(facebook).ConfigureAwait(true);
            Assert.StartsWith("Chào Kiệt,", ws.MessageComposer.ComposerText, StringComparison.Ordinal);
        });

    [Fact]
    public Task Library_KeepsWhatWasTyped_AndReplacesATypedShortcut()
        => WithCustomerAsync((ws, session, zalo, facebook) =>
        {
            QuickReplyEntryViewModel entry = Show(ws, new QuickReplyTemplate("/ok", "Ok", "Dạ vâng"));
            ws.MessageComposer.ComposerText = "Em chào. ";
            entry.InsertCommand.Execute(null);
            Assert.Equal("Em chào. Dạ vâng", ws.MessageComposer.ComposerText);

            ws.MessageComposer.ComposerText = "/o";
            entry.InsertCommand.Execute(null);
            Assert.Equal("Dạ vâng", ws.MessageComposer.ComposerText);
            return Task.CompletedTask;
        });

    [Fact]
    public Task ShortcutSuggestion_ShowsAndInsertsTheNames()
        => WithCustomerAsync(async (ws, session, zalo, facebook) =>
        {
            await ws.SelectRoomAsync(facebook).ConfigureAwait(true);
            QuickReplyLibraryViewModel library = ws.MessageComposer.QuickReplyLibrary;
            library.OpenNewQuickReplyEditorCommand.Execute(null);
            library.QuickReplyShortcutInput = "/xinchao";
            library.QuickReplyTitleInput = "Chào khách";
            library.QuickReplyContentInput = Template;
            await library.SaveQuickReplyCommand.ExecuteAsync(null).ConfigureAwait(true);

            ws.MessageComposer.ComposerText = "/xin";
            ComposerSuggestionItemViewModel suggestion = Assert.Single(ws.MessageComposer.Autocomplete.Suggestions);
            string expected = $"Chào Kiệt, em là {session.Account.DisplayName} của PPN Systems.";
            Assert.Equal(expected, suggestion.Subtitle);
            ws.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(suggestion);

            Assert.Equal(expected, ws.MessageComposer.ComposerText);
            Assert.False(ws.MessageComposer.Autocomplete.HasSuggestions);
        });

    [Theory]
    [InlineData("")]
    [InlineData("0912 345 678")]
    public async Task ErasedOrNumberOnlyContact_KeepsThePlaceholder_AndSaysWhich(string contactName)
    {
        // An erased contact has no name on the server; the title it gets instead is not one.
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), contactName: contactName).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Show(h.Vm, new QuickReplyTemplate("/a", "A", "Chào {{contact.name}}")).InsertCommand.Execute(null);

            Assert.Equal("Chào {{contact.name}}", h.Vm.MessageComposer.ComposerText);
            Assert.Equal("Cần tự điền {{contact.name}} (tên khách hàng) trước khi gửi.", h.Vm.MessageComposer.PlaceholderNoticeText);
        }
    }

    [Fact]
    public Task SendWithAPlaceholder_IsStopped_AndWorksOnceCorrected()
        => WithCustomerAsync(async (ws, session, zalo, facebook) =>
        {
            ws.MessageComposer.ComposerText = "Mã {{order.id}} của {{contact.name}}";
            int before = Sent(ws);

            await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(before, Sent(ws));
            Assert.Equal("Mã {{order.id}} của {{contact.name}}", ws.MessageComposer.ComposerText);
            Assert.Equal(
                "Chưa gửi được vì tin nhắn còn {{contact.name}} (tên khách hàng), hãy điền vào rồi gửi lại.",
                ws.MessageComposer.PlaceholderNoticeText);

            ws.MessageComposer.ComposerText = "Mã {{order.id}} của chị Mai";
            Assert.False(ws.MessageComposer.HasPlaceholderNotice);
            await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(before + 1, Sent(ws));
            Assert.Equal(string.Empty, ws.MessageComposer.ComposerText);
        });

    [Fact]
    public Task InternalNote_MayHoldAPlaceholder()
        => WithCustomerAsync(async (ws, session, zalo, facebook) =>
        {
            ws.MessageComposer.SetInternalNoteModeCommand.Execute(null);
            ws.MessageComposer.ComposerText = "Mẫu dùng {{contact.name}}";
            int before = Sent(ws);
            Assert.False(ws.MessageComposer.HasPlaceholderNotice);

            await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(before + 1, Sent(ws));
        });

    [Fact]
    public Task PollWithAPlaceholder_IsNotSent_AndStaysAsText()
        => WithCustomerAsync(async (ws, session, zalo, facebook) =>
        {
            int before = Sent(ws);
            ws.MessageComposer.PollModal.Open();
            ws.MessageComposer.PollModal.Question = "{{contact.name}} chọn giờ nào?";
            ws.MessageComposer.PollModal.Options[0].Text = "Sáng";
            ws.MessageComposer.PollModal.Options[1].Text = "Chiều";

            await ws.MessageComposer.PollModal.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(before, Sent(ws));
            Assert.Contains("{{contact.name}} chọn giờ nào?", ws.MessageComposer.ComposerText, StringComparison.Ordinal);
            Assert.True(ws.MessageComposer.HasPlaceholderNotice);
        });

    [Fact]
    public Task ForwardToACustomerWithAPlaceholder_SendsNothing_AndKeepsTheDialog()
        => WithCustomerAsync(async (ws, session, zalo, facebook) =>
        {
            MessageEntryViewModel row = ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First();
            row.ShareCommand.Execute(null);
            ShareMessageModalViewModel modal = ws.MessageTimeline.ShareModal;
            modal.FilteredTargets.First(t => t.RoomId == zalo).IsSelected = true;
            modal.DescriptionText = "Gửi {{contact.name}}";
            int before = Sent(ws);

            await modal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(modal.IsOpen);
            Assert.Equal("Gửi {{contact.name}}", modal.DescriptionText);
            Assert.Equal(before, Sent(ws));
        });

    private static int Sent(WorkspaceViewModel ws) => ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count();

    private static QuickReplyEntryViewModel Show(WorkspaceViewModel ws, QuickReplyTemplate? reply = null)
    {
        ws.MessageComposer.QuickReplyLibrary.Rebuild([reply ?? s_reply]);
        return Assert.Single(ws.MessageComposer.QuickReplyLibrary.QuickReplyEntries);
    }

    private static async Task WithCustomerAsync(Func<WorkspaceViewModel, ShowcaseWorkspaceSession, Guid, Guid, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                await ws.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                ConversationListItemViewModel facebook = ws.ConversationList.Conversations.First(c => c.ChannelBadgeText == "M");
                ConversationListItemViewModel zalo = ws.ConversationList.Conversations.First(c => c.ChannelBadgeText != "M");
                await ws.SelectRoomAsync(zalo.RoomId).ConfigureAwait(true);
                await body(ws, session, zalo.RoomId, facebook.RoomId).ConfigureAwait(true);
            }
        }
    }
}
