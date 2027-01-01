// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Composer;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>Which composer tools are on screen, on the desktop toolbar and in the mobile grid.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "The conversation view host disposes the view model; the file picker holds no resources.")]
public sealed class CustomerConversationToolsHeadlessTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tools_FollowTheConversationAndTheMode(bool compact)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        FakeWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
            await vm.InitializeAsync().ConfigureAwait(true);
            Guid internalRoom = vm.ConversationList.Conversations[0].RoomId;
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Guid customer = vm.ConversationList.Conversations[0].RoomId;
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            await vm.SelectRoomAsync(internalRoom).ConfigureAwait(true);
            vm.Navigation.IsCompactLayout = compact;

            await ConversationViewHost.RunAsync(
                vm,
                async host =>
                {
                    MessageComposerViewModel composer = vm.MessageComposer;
                    void AssertShown(bool roomTools, bool contactCard)
                    {
                        composer.Panels.IsMobileToolsOpen = compact;
                        host.Pump();
                        if (compact)
                        {
                            Assert.Equal(roomTools, Tile(host, composer.QuickBoardDialog.OpenReminderCommand).IsEffectivelyVisible);
                            Assert.Equal(roomTools, Tile(host, composer.OpenCreatePollCommand).IsEffectivelyVisible);
                            Assert.Equal(roomTools, Tile(host, composer.QuickBoardDialog.OpenNoteCommand).IsEffectivelyVisible);
                            Assert.Equal(contactCard, Tile(host, composer.SendContactDialog.OpenCommand).IsEffectivelyVisible);
                        }
                        else
                        {
                            Button[] toolbar = [.. host.View.GetVisualDescendants().OfType<ComposerToolbarView>().Single()
                                .GetVisualDescendants().OfType<Button>()];
                            Assert.Equal(roomTools, toolbar.Single(b => AutomationProperties.GetName(b) == vm.L.ComposerMoreToolsTooltip).IsEffectivelyVisible);
                            Assert.Equal(contactCard, toolbar.Single(b => ReferenceEquals(b.Command, composer.SendContactDialog.OpenCommand)).IsEffectivelyVisible);
                        }
                    }

                    AssertShown(roomTools: true, contactCard: true);

                    await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                    await vm.SelectRoomAsync(customer).ConfigureAwait(true);
                    composer.SetPublicReplyModeCommand.Execute(null);
                    AssertShown(roomTools: false, contactCard: false);

                    composer.SetInternalNoteModeCommand.Execute(null);
                    AssertShown(roomTools: false, contactCard: true);

                    composer.SetPublicReplyModeCommand.Execute(null);
                    AssertShown(roomTools: false, contactCard: false);
                },
                compact ? 390 : 900).ConfigureAwait(true);
        }
    }

    private static Button Tile(ConversationViewHost host, ICommand command)
        => host.View.GetVisualDescendants().OfType<ComposerMobileToolsView>().Single()
            .GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.Command, command));
}
