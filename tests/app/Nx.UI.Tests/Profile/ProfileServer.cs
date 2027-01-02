// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace.Profile;

namespace Nx.UI.Tests.Profile;

/// <summary>A server holding one member's profile, and the dialog that talks to it.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
internal sealed class ProfileServer
{
    private readonly IWorkspaceSession _session = TestSessions.Substitute();
    private readonly ServerAccountDescriptor _account = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions).Account;

    public ProfileServer((byte Day, byte Month, short Year) birthday = default)
    {
        this.Stored = new MemberProfileModel
        {
            MemberId = _account.MemberId,
            DisplayName = "Me",
            BirthDay = birthday.Day,
            BirthMonth = birthday.Month,
            BirthYear = birthday.Year,
        };
        _ = _session.Profile.GetMemberProfileAsync(default).ReturnsForAnyArgs(_ => Task.FromResult((OpStatus.Ok, (MemberProfileModel?)this.Stored)));
        _ = _session.Profile.ReadOwnProfileAsync().ReturnsForAnyArgs(_ => Task.FromResult((OpStatus.Ok, (MemberProfileModel?)this.Stored)));
        _ = _session.Profile.UpdateOwnProfileAsync(default!, default!, default, default, default, default, default!, default, default)
            .ReturnsForAnyArgs(call =>
            {
                this.Updates++;
                this.Stored = this.Stored with
                {
                    DisplayName = call.ArgAt<string>(0),
                    BirthDay = call.ArgAt<byte>(3),
                    BirthMonth = call.ArgAt<byte>(4),
                    BirthYear = call.ArgAt<short>(5),
                };
                return Task.FromResult((OpStatus.Ok, (MemberProfileModel?)this.Stored));
            });
    }

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero));

    public MemberProfileModel Stored { get; private set; }

    public int Updates { get; private set; }

    public (int Day, int Month, int Year) Birthday => (this.Stored.BirthDay, this.Stored.BirthMonth, this.Stored.BirthYear);

    public async Task<ProfileDialogViewModel> OpenOwnAsync()
    {
        ProfileDialogViewModel vm = new(new LocalizationService(), new FakeFilePickerService(), () => _session.Profile, () => _account, time: this.Time);
        await vm.OpenOwnProfileAsync().ConfigureAwait(true);
        return vm;
    }
}
