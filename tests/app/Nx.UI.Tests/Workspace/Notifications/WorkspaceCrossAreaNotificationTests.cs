// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace.Notifications;

/// <summary>A source that changes on one area raises its dependants on the area that derives them.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed by the caller.")]
public sealed class WorkspaceCrossAreaNotificationTests
{
    private static readonly string[] s_sendGate = ["IsSendBlocked", "IsComposerInputEnabled", "CanSendMessage", "CanSubmitComposer"];

    [Fact]
    public Task RoomKind_RaisesTheComposerDependants_AndTheAssignmentPanel()
        => RunAsync((vm, _) =>
        {
            List<string?> composer = Listen(vm.MessageComposer);
            List<string?> assignment = Listen(vm.CustomerInfo.OmnichannelAssignment);

            vm.Room.IsOmnichannelRoom = false;

            AssertRaised(composer, [.. s_sendGate, "IsComposerVisible", "ComposerWatermark", "IsInternalNoteMode", "SendButtonLabel"]);
            AssertRaised(assignment, ["CanAssignToSelf"]);
        });

    [Fact]
    public Task RoomSendGates_RaiseTheComposerSendState()
        => RunAsync((vm, _) =>
        {
            List<string?> composer = Listen(vm.MessageComposer);

            vm.Room.IsExternalSendUnavailable = true;
            AssertRaised(composer, s_sendGate);

            composer.Clear();
            vm.Room.ActiveRoomRefusesSend = true;
            AssertRaised(composer, s_sendGate);
        });

    [Fact]
    public Task RoomTitleAndOversee_RaiseTheComposerWatermarkAndVisibility()
        => RunAsync((vm, _) =>
        {
            List<string?> composer = Listen(vm.MessageComposer);

            vm.Room.ActiveRoomTitle = "Another title";
            vm.Room.IsOverseeReadOnly = true;

            AssertRaised(composer, ["ComposerWatermark", "IsComposerVisible"]);
        });

    [Fact]
    public Task CompactLayout_RaisesTheMobilePanels_AndContentProtection()
        => RunAsync((vm, _) =>
        {
            List<string?> panels = Listen(vm.MessageComposer.Panels);
            List<string?> room = Listen(vm.Room);

            vm.Navigation.IsCompactLayout = true;
            AssertRaised(panels, ["IsMobileToolsPanelVisible", "IsMobileQuickRepliesPanelVisible", "IsMobileStickerPanelVisible"]);
            AssertRaised(room, ["IsActiveRoomSharingBlocked"]);

            room.Clear();
            vm.Navigation.IsMobileConversationOpen = !vm.Navigation.IsMobileConversationOpen;
            AssertRaised(room, ["IsActiveRoomSharingBlocked"]);
        });

    [Fact]
    public Task Section_SwitchesTheActiveLabelManagerOfTheList()
        => RunAsync((vm, _) =>
        {
            List<string?> list = Listen(vm.ConversationList);

            vm.Navigation.ActiveSection = WorkspaceSection.InternalChat;

            AssertRaised(list, ["ActiveLabels"]);
            Assert.Same(vm.ConversationList.Labels, vm.ConversationList.ActiveLabels);
        });

    [Fact]
    public Task ChannelAccountNotices_RaiseTheMarkerRightsOfTheRoom()
        => RunAsync((vm, session) =>
        {
            List<string?> room = Listen(vm.Room);

            session.ChannelAccounts.ChannelAccountNoticesChanged += Raise.Event<Action<IReadOnlyList<ChannelAccountNoticeItem>>>(
                (IReadOnlyList<ChannelAccountNoticeItem>)[new("Shop A")]);

            AssertRaised(room, ["CanSetActiveRoomMarkers"]);
        });

    [Fact]
    public Task AFileInTheTray_RaisesTheComposerSendStateAndContent()
        => RunAsync((vm, _) =>
        {
            List<string?> composer = Listen(vm.MessageComposer);

            Assert.True(vm.MessageComposer.Attachments.PrepareScreenshotAttachment()(
                ChatAttachmentPreview.Create(Guid.Empty, "plan.pdf", "application/pdf", 10), null));

            AssertRaised(composer, ["CanSendMessage", "CanSubmitComposer", "HasComposerContent"]);
        });

    [Fact]
    public Task FormattingBarToggled_RaisesTheComposerWatermark()
        => RunAsync((vm, _) =>
        {
            List<string?> composer = Listen(vm.MessageComposer);

            vm.MessageComposer.Formatting.ToggleFormattingToolbarCommand.Execute(null);

            AssertRaised(composer, ["ComposerWatermark"]);
        });

    [Fact]
    public Task LocaleChange_RaisesTheLocalizedTextsOfTheComposerAndTimeline()
    {
        LocalizationService loc = new();
        return RunAsync(
            (vm, _) =>
            {
                List<string?> composer = Listen(vm.MessageComposer);
                List<string?> timeline = Listen(vm.MessageTimeline);

                loc.Locale = AppLocale.English;

                AssertRaised(composer, ["ComposerWatermark", "SendButtonLabel"]);
                AssertRaised(timeline, ["FloatingNewMessagesText"]);
            },
            loc);
    }

    private static async Task RunAsync(Action<WorkspaceViewModel, IWorkspaceSession> body, LocalizationService? loc = null)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc ?? new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.True(vm.Room.IsOmnichannelRoom);
            body(vm, session);
        }
    }

    private static List<string?> Listen(INotifyPropertyChanged source)
    {
        List<string?> raised = [];
        source.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        return raised;
    }

    private static void AssertRaised(List<string?> raised, IEnumerable<string> expected)
    {
        foreach (string name in expected)
        {
            Assert.Contains(name, raised);
        }
    }
}
