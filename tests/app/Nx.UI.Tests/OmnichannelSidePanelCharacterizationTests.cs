// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

[Collection("Headless")]
public sealed class OmnichannelSidePanelCharacterizationTests
{
    [Fact]
    public async Task OmnichannelDetailsPane_Characterization_ListsTheOtherCardsAndCommands()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            LocalizationService loc = new();
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

                Assert.True(vm.Room.IsOmnichannelRoom);
                Assert.NotNull(vm.Room.DetailsDrawer.ToggleCustomerChannelsCommand);
                Assert.NotNull(vm.Room.DetailsDrawer.ToggleAssigneeCommand);
                Assert.NotNull(vm.CustomerInfo.CopyCustomerHandleCommand);
                Assert.NotNull(vm.CustomerInfo.BeginEditCustomerInfoCommand);
                Assert.NotNull(vm.CustomerInfo.OmnichannelAssignment);

                foreach (AppLocale locale in new[] { AppLocale.Vietnamese, AppLocale.English })
                {
                    loc.Locale = locale;
                    Assert.False(string.IsNullOrWhiteSpace(vm.L.OmnichannelUnassignedLabel));
                    Assert.False(string.IsNullOrWhiteSpace(vm.L.OmnichannelAssignToMeButton));
                }
            }
        }
    }
}
