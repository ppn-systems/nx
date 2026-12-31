// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Workspace;

public sealed class WorkspaceViewModelTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 13, 30, 0, TimeSpan.Zero));
    private readonly FakeSynchronousUIDispatcher _dispatcher = new();
    private readonly LocalizationService _loc = new();

    [Fact]
    public async Task AWorkspace_SupportsUnaccentedSearch_DraftRestore_OverseeLock_AndOmnichannelQuickReplies()
    {
        FakeWorkspaceSession session = new(_time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, _dispatcher, _loc, new FakeFilePickerService(), _time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);

                // Initial room is #điều-phối-dự-án with consecutive-sender grouping (Minh Anh sent seq 4 and 5 within 1 min).
                MessageEntryViewModel[] messages = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
                Assert.Equal(5, messages.Length);
                Assert.False(messages[3].ShowAvatar);
                Assert.True(messages[3].ShowAvatarSpacer);
                Assert.True(messages[4].ShowAvatar);

                // Save draft in room 1, switch to DM room 2, switch back -> draft restored.
                Guid backendId = vm.Room.ActiveRoomId;
                vm.MessageComposer.ComposerText = "Nháp chưa gửi".Normalize(NormalizationForm.FormD);
                Guid dmId = vm.ConversationList.Conversations.First(c => c.Kind == ConversationKind.Direct).RoomId;

                await vm.SelectRoomAsync(dmId).ConfigureAwait(true);
                Assert.Equal(string.Empty, vm.MessageComposer.ComposerText);
                Assert.True(vm.ConversationList.Conversations.First(c => c.RoomId == backendId).HasDraft);

                await vm.SelectRoomAsync(backendId).ConfigureAwait(true);
                Assert.False(string.IsNullOrEmpty(vm.MessageComposer.ComposerText));

                // Send NFC-normalized message.
                await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(string.Empty, vm.MessageComposer.ComposerText);
                MessageEntryViewModel lastSent = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
                Assert.True(lastSent.Model.Content.ShownBody.IsNormalized(NormalizationForm.FormC));
                Assert.Equal("Nháp chưa gửi", lastSent.Model.Content.ShownBody);

                // Diacritic-insensitive search finds #điều-phối-dự-án for "dieu phoi".
                vm.ConversationList.SearchQuery = "dieu phoi";
                _ = Assert.Single(vm.ConversationList.Conversations);
                vm.ConversationList.SearchQuery = string.Empty;

                // Audited Oversee room hides composer.
                Guid overseeId = vm.ConversationList.Conversations.First(c => c.IsOverseeReadOnly).RoomId;
                await vm.SelectRoomAsync(overseeId).ConfigureAwait(true);
                Assert.True(vm.Room.IsOverseeReadOnly);
                Assert.False(vm.MessageComposer.IsComposerVisible);

                // Switch to Omnichannel -> Internal Note mode + / quick reply expansion without auto-send.
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                Assert.True(vm.Room.IsOmnichannelRoom);
                Assert.True(vm.MessageComposer.IsComposerVisible);

                vm.MessageComposer.ComposerText = "/chaomung";
                Assert.True(vm.MessageComposer.Autocomplete.HasSuggestions);
                ComposerSuggestionItemViewModel firstSuggestion = vm.MessageComposer.Autocomplete.Suggestions[0];
                vm.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(firstSuggestion);
                Assert.False(vm.MessageComposer.Autocomplete.HasSuggestions);
                Assert.Contains("PPN Systems", vm.MessageComposer.ComposerText, StringComparison.Ordinal);

                vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
                Assert.True(vm.MessageComposer.IsInternalNoteMode);
                await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                MessageEntryViewModel noteBubble = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
                Assert.True(noteBubble.IsInternalNote);
            }
        }
    }
}
