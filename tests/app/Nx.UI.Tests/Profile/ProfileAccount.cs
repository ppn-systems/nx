// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Tests.Fixtures;

namespace Nx.UI.Tests.Profile;

/// <summary>A signed-in account whose next profile call is answered when the test says.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
internal sealed class ProfileAccount
{
    public ProfileAccount(string scopeKey, string name, byte? picture = 2)
    {
        this.Probe = new ConnectedSessionProbe(scopeKey);
        MemberProfileModel profile = new()
        {
            MemberId = this.Probe.Session.Account.MemberId,
            DisplayName = name,
            Email = "member@example.test",
            PhoneNumber = "000",
            BirthDay = 1,
            BirthMonth = 2,
            BirthYear = 1990,
            AvatarBytes = picture is { } shade ? [shade] : null,
        };
        _ = this.Probe.Session.Profile.GetMemberProfileAsync(default).ReturnsForAnyArgs(async call =>
        {
            _ = await this.Answer.ConfigureAwait(true);
            return (this.ReadStatus, this.ReadStatus == OpStatus.Ok ? profile : null);
        });
        // Answered at once, so that Answer holds back the change itself.
        _ = this.Probe.Session.Profile.ReadOwnProfileAsync().ReturnsForAnyArgs((OpStatus.Ok, profile));
        _ = this.Probe.Session.Profile.UpdateOwnProfileAsync(default!, default!, default, default, default, default, default!, default, default)
            .ReturnsForAnyArgs(async _ => (await this.Answer.ConfigureAwait(true), (MemberProfileModel?)profile));
        _ = this.Probe.Session.Profile.UploadProfileImageAsync(default, default!)
            .ReturnsForAnyArgs(async _ => (await this.Answer.ConfigureAwait(true), Guid.CreateVersion7()));
    }

    public ConnectedSessionProbe Probe { get; }

    public Task<OpStatus> Answer { get; set; } = Task.FromResult(OpStatus.Ok);

    public OpStatus ReadStatus { get; init; } = OpStatus.Ok;
}
