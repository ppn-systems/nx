// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Profile;
using Xunit;

namespace Nx.UI.Tests.Profile;

/// <summary>A picture replaced or removed on another device is not left on screen when the reply brings no bytes.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources; the shell disposes its scopes.")]
public sealed class ProfileReplacedPictureTests
{
    private static readonly Guid s_old = Guid.Parse("01930000-0000-7000-8000-00000000f311");
    private static readonly Guid s_new = Guid.Parse("01930000-0000-7000-8000-00000000f312");

    public enum Elsewhere
    {
        Replaced,
        Removed,
        Untouched,
    }

    [SingleThreadTheory]
    [InlineData(Elsewhere.Replaced)]
    [InlineData(Elsewhere.Removed)]
    [InlineData(Elsewhere.Untouched)]
    public async Task AReplyWithoutPictureBytes_KeepsAPictureOnlyWhileItsIdStays(Elsewhere elsewhere)
    {
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false, localization: new LocalizationService());
        await using (shell.ConfigureAwait(true))
        {
            ProfileAccount account = new("aaaaaaaaaaaaaaaa", "Old");
            MemberProfileModel opened = new()
            {
                MemberId = account.Probe.Session.Account.MemberId,
                DisplayName = "Old",
                AvatarObjectId = s_old,
                CoverObjectId = s_old,
                AvatarBytes = [2],
                CoverBytes = [4],
            };
            Guid now = elsewhere switch
            {
                Elsewhere.Replaced => s_new,
                Elsewhere.Removed => Guid.Empty,
                Elsewhere.Untouched or _ => s_old,
            };
            MemberProfileModel stored = opened with { AvatarObjectId = now, CoverObjectId = now, AvatarBytes = null, CoverBytes = null };
            _ = account.Probe.Session.Profile.GetMemberProfileAsync(default).ReturnsForAnyArgs((OpStatus.Ok, opened));
            _ = account.Probe.Session.Profile.ReadOwnProfileAsync().ReturnsForAnyArgs((OpStatus.Ok, stored));
            _ = account.Probe.Session.Profile.UpdateOwnProfileAsync(default!, default!, default, default, default, default, default!, default, default)
                .ReturnsForAnyArgs((OpStatus.Ok, stored));
            await shell.AttachSessionAsync(account.Probe.Session).ConfigureAwait(true);
            ProfileDialogViewModel vm = shell.Profile;
            await vm.OpenOwnProfileAsync().ConfigureAwait(true);
            vm.BeginEditCommand.Execute(null);

            await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

            bool kept = elsewhere == Elsewhere.Untouched;
            Assert.Equal((now, now), (vm.Card.AvatarObjectId, vm.Card.CoverObjectId));
            Assert.Equal(kept ? [2] : null, vm.Card.AvatarBytes);
            Assert.Equal(kept ? [4] : null, vm.Card.CoverBytes);
            Assert.Equal(kept ? [2] : null, shell.ActiveAccountAvatarBytes);
        }
    }
}
