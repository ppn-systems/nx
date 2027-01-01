// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Assignment;

/// <summary>An assignee's name follows what the session knows now, not what it knew first.</summary>
public sealed class AssigneeNameRefreshTests
{
    private const string Erased = "Người dùng đã xóa";
    private static readonly Guid s_agent = Guid.Parse("01930000-0000-7000-8000-00000000e501");

    [Fact]
    public async Task ReopeningTheRoom_ShowsAnErasedAssigneeUnderThePlaceholder()
    {
        (IWorkspaceSession session, Func<string, string> rename) = Session();
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            OmnichannelAssignmentViewModel panel = vm.CustomerInfo.OmnichannelAssignment;
            Assert.Equal("Old Name", Assert.Single(panel.AssignedAgents).DisplayName);
            _ = rename(Erased);

            panel.Reset();
            panel.Show(Assert.Single(await session.LoadRoomsAsync().ConfigureAwait(true)));
            await panel.NamesResolved.ConfigureAwait(true);

            Assert.Equal(Erased, Assert.Single(panel.AssignedAgents).DisplayName);
        }
    }

    [Fact]
    public async Task NameChangeWhileThePanelIsOpen_IsShownAtOnce()
    {
        (IWorkspaceSession session, Func<string, string> rename) = Session();
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            _ = rename(Erased);

            ((IMemberNameWorkspaceSession)session).MemberNamesChanged += Raise.Event<Action>();
            await vm.CustomerInfo.OmnichannelAssignment.NamesResolved.ConfigureAwait(true);

            Assert.Equal(Erased, Assert.Single(vm.CustomerInfo.OmnichannelAssignment.AssignedAgents).DisplayName);
        }
    }

    // A session whose one assignee has the name last handed to the returned function.
    private static (IWorkspaceSession Session, Func<string, string> Rename) Session()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions, assignees: [s_agent]);
        string name = "Old Name";
        _ = session.ResolveMemberNamesAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyDictionary<Guid, string>>(
                call.Arg<IReadOnlyList<Guid>>().ToDictionary(static id => id, _ => name)));
        return (session, next => name = next);
    }
}
