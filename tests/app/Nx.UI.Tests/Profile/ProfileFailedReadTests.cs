// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace.Profile;
using Xunit;

namespace Nx.UI.Tests.Profile;

/// <summary>A profile that is loading, or could not be read, shows nobody else.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ProfileFailedReadTests
{
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000c901");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000c902");

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AColleagueWhoseReadFails_NeverShowsThePreviousMember(bool throws)
    {
        IWorkspaceSession session = TestSessions.Substitute();
        ServerAccountDescriptor account = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions).Account;
        TaskCompletionSource<(OpStatus, MemberProfileModel?)> second = new();
        _ = session.Profile.GetMemberProfileAsync(s_first).Returns(Task.FromResult((
            OpStatus.Ok,
            (MemberProfileModel?)new MemberProfileModel { MemberId = s_first, DisplayName = "First", Email = "first@example.test", PhoneNumber = "000" })));
        _ = session.Profile.GetMemberProfileAsync(s_second).Returns(second.Task);
        ProfileDialogViewModel vm = new(new LocalizationService(), new FakeFilePickerService(), () => session.Profile, () => account);
        await vm.OpenMemberProfileAsync(s_first).ConfigureAwait(true);
        vm.CloseCommand.Execute(null);

        Task open = vm.OpenMemberProfileAsync(s_second);
        AssertNobody(vm);
        if (throws)
        {
            second.SetException(new TimeoutException());
        }
        else
        {
            second.SetResult((OpStatus.NotFound, null));
        }

        await open.ConfigureAwait(true);

        AssertNobody(vm);
        Assert.True(vm.IsOpen);
        Assert.Equal(vm.L.ActionFailedNotice, vm.Notice.Text);
    }

    private static void AssertNobody(ProfileDialogViewModel vm)
    {
        Assert.Empty(vm.Card.DisplayName);
        Assert.Empty(vm.Card.Email);
        Assert.Empty(vm.Card.PhoneNumber);
    }
}
