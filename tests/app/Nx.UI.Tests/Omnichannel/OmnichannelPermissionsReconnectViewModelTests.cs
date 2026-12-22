// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions and view models are disposed via await using.")]
public sealed class OmnichannelPermissionsReconnectViewModelTests
{
    [Fact]
    public async Task PermissionsPush_SameGrants_DoesNotRebuildQuickReplyLibrary()
    {
        ChannelSessionFixture fixture = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (fixture.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await Open(fixture).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                int resets = 0;
                vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.CollectionChanged += (_, e) =>
                {
                    if (e.Action == NotifyCollectionChangedAction.Reset)
                    {
                        resets++;
                    }
                };

                fixture.PushPermissions(OmnichannelPermissions.Handle, OmnichannelPermissions.Read);

                Assert.Equal(0, resets);
                Assert.True(vm.CustomerInfo.CanHandleOmnichannel);
            }
        }
    }

    [Fact]
    public async Task PermissionsPush_ChangedGrants_RebuildsQuickReplyLibraryExactlyOnce()
    {
        ChannelSessionFixture fixture = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (fixture.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await Open(fixture).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                int resets = 0;
                vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.CollectionChanged += (_, e) =>
                {
                    if (e.Action == NotifyCollectionChangedAction.Reset)
                    {
                        resets++;
                    }
                };

                fixture.PushPermissions(OmnichannelPermissions.Read);

                Assert.Equal(1, resets);
                Assert.False(vm.CustomerInfo.CanHandleOmnichannel);
            }
        }
    }

    [Fact]
    public async Task ViewModelOpenedAfterGrantsChanged_ReadsCurrentGrantsWithoutAnEvent()
    {
        ChannelSessionFixture fixture = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (fixture.ConfigureAwait(true))
        {
            fixture.PushPermissions(OmnichannelPermissions.Read);

            WorkspaceViewModel vm = await Open(fixture).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                Assert.False(vm.CustomerInfo.CanHandleOmnichannel);
            }
        }
    }

    private static Task<WorkspaceViewModel> Open(ChannelSessionFixture fixture)
    {
        _ = fixture.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>())
            .Returns(new ListQuickRepliesOutcome(OpStatus.Ok, []));
        _ = fixture.Socket.Tags.ListTagsAsync(false, Arg.Any<CancellationToken>())
            .Returns(new ListTagsOutcome(OpStatus.Ok, []));
        _ = fixture.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>())
            .Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));
        return ChannelVmFixture.OpenAsync(fixture.Session, new LocalizationService());
    }
}
