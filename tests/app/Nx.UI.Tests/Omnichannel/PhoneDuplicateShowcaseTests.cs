// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The offline showcase has one pair of customers with the same number.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The workspace view model disposes the showcase session.")]
public sealed class PhoneDuplicateShowcaseTests
{
    private static readonly Guid s_zalo = Guid.Parse("01930000-0000-7000-8000-000000002001");
    private static readonly Guid s_facebook = Guid.Parse("01930000-0000-7000-8000-000000002002");

    [Fact]
    public async Task ThePair_IsOffered_Merged_AndThenGone()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero));
        WorkspaceViewModel vm = new(new ShowcaseWorkspaceSession(time), new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_zalo).ConfigureAwait(true);
            PhoneDuplicateViewModel line = vm.CustomerInfo.PhoneDuplicates;
            Assert.True(line.CanOpen);

            await line.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(s_facebook, vm.Room.ActiveRoomId);
            Assert.True(line.CanOpen);

            await vm.SelectRoomAsync(s_zalo).ConfigureAwait(true);
            line.MergeCommand.Execute(null);
            OmnichannelMergeViewModel merge = vm.CustomerInfo.OmnichannelMerge;
            Assert.True(Assert.Single(merge.MergeCandidates, static c => c.IsSelected).ContactId != Guid.Empty);
            await merge.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);
            await merge.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(line.HasLine);

            // The other conversation is the same customer now.
            await vm.SelectRoomAsync(s_facebook).ConfigureAwait(true);
            Assert.Equal(2, vm.CustomerInfo.CustomerChannels.Rows.Count);
            Assert.False(line.HasLine);
        }
    }
}
