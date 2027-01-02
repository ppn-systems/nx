// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Organizations;
using Nx.Web.ViewModels.Screens.Organization;
using Xunit;

namespace Nx.Web.Tests.Organization;

public sealed class SignInRulesScreenTests
{
    private readonly IOrganizationSettingsSocketClient _client = Substitute.For<IOrganizationSettingsSocketClient>();

    public SignInRulesScreenTests()
    {
        _ = _client.GetSignInRulesAsync(Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, new SignInRulesSnapshot(8, 30, 90, 0), 3));
        _ = _client.SetSignInRulesAsync(Arg.Any<SignInRulesSnapshot>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(OpStatus.Ok);
    }

    [Fact]
    public async Task AStricterSessionOrDeviceRule_IsSavedOnlyAfterSayingWhoSignsInAgain()
    {
        SignInRulesScreen screen = await this.LoadedAsync().ConfigureAwait(true);
        screen.SessionIdleDays = 7;
        screen.MaxDevices = 2;

        Assert.False(await screen.SubmitAsync().ConfigureAwait(true));
        Assert.Equal(
            [new SignInRuleWarning("SignInRules_Warn_Idle", 7), new SignInRuleWarning("SignInRules_Warn_Devices", 2)],
            screen.Warnings);
        _ = await _client.DidNotReceive().SetSignInRulesAsync(Arg.Any<SignInRulesSnapshot>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        Assert.True(await screen.ConfirmAsync().ConfigureAwait(true));
        _ = await _client.Received(1).SetSignInRulesAsync(new SignInRulesSnapshot(8, 7, 90, 2), 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.False(screen.IsConfirming);
    }

    [Fact]
    public async Task ALongerPasswordRule_IsSavedAtOnce()
    {
        SignInRulesScreen screen = await this.LoadedAsync().ConfigureAwait(true);
        screen.MinPasswordLength = 12;

        Assert.True(await screen.SubmitAsync().ConfigureAwait(true));
        Assert.Empty(screen.Warnings);
    }

    [Theory]
    [InlineData(7, 30, 90)]
    [InlineData(8, 31, 90)]
    [InlineData(8, 30, 29)]
    public async Task AValueOutOfRange_IsNotSent(int password, int idle, int max)
    {
        SignInRulesScreen screen = await this.LoadedAsync().ConfigureAwait(true);
        screen.MinPasswordLength = password;
        screen.SessionIdleDays = idle;
        screen.SessionMaxDays = max;

        Assert.False(await screen.SubmitAsync().ConfigureAwait(true));
        Assert.Equal("SignInRules_Error_Range", screen.SaveErrorKey);
        Assert.False(screen.IsConfirming);
        _ = await _client.DidNotReceive().SetSignInRulesAsync(Arg.Any<SignInRulesSnapshot>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ASaveFromAnOlderView_SaysSoAndShowsTheStoredRules()
    {
        SignInRulesScreen screen = await this.LoadedAsync().ConfigureAwait(true);
        _ = _client.SetSignInRulesAsync(Arg.Any<SignInRulesSnapshot>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(OpStatus.Stale);
        _ = _client.GetSignInRulesAsync(Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, new SignInRulesSnapshot(16, 30, 90, 0), 4));
        screen.MinPasswordLength = 12;

        Assert.False(await screen.SubmitAsync().ConfigureAwait(true));
        Assert.Equal("SignInRules_Error_Stale", screen.SaveErrorKey);
        Assert.Equal(16, screen.MinPasswordLength);
        Assert.False(screen.IsChanged);
    }

    // The form puts each fault under its own field.
    [Theory]
    [InlineData(7, 30, 90, true, false, null)]
    [InlineData(8, 45, 90, false, true, null)]
    [InlineData(8, 30, 29, false, false, "SignInRules_Error_MaxBelowIdle")]
    [InlineData(8, 30, 400, false, false, "SignInRules_Error_Between")]
    public async Task EachFault_IsNamedByItsField(int password, int idle, int max, bool passwordFaulty, bool idleFaulty, string? maxKey)
    {
        SignInRulesScreen screen = await this.LoadedAsync().ConfigureAwait(true);
        screen.MinPasswordLength = password;
        screen.SessionIdleDays = idle;
        screen.SessionMaxDays = max;

        Assert.Equal((passwordFaulty, idleFaulty, maxKey), (screen.IsPasswordFaulty, screen.IsIdleFaulty, screen.MaxFaultKey));
    }

    private async Task<SignInRulesScreen> LoadedAsync()
    {
        SignInRulesScreen screen = new(() => _client, static _ => true);
        await screen.LoadAsync().ConfigureAwait(false);
        return screen;
    }
}
