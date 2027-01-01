// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

/// <summary>The stored session keeps whether the password must be changed, so a restart knows it.</summary>
public sealed class SessionLifecyclePasswordTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SignIn_StoresWhetherThePasswordMustChange(bool required)
    {
        using SessionLifecycleHarness h = new();
        h.Transport.EnqueueSignIn(TestData.Reply("tok-1") with { MustChangePassword = required });

        await h.SignInAsync().ConfigureAwait(true);

        Assert.Equal(required, h.Lifecycle.MustChangePassword);
        Assert.Equal(required, (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!.MustChangePassword);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Resume_FollowsTheReply(bool stored, bool replied)
    {
        using SessionLifecycleHarness h = new();
        await h.Vault.WriteAsync(TestData.Entry("tok-1") with { MustChangePassword = stored }).ConfigureAwait(true);
        h.Transport.EnqueueAuth(TestData.Reply("tok-2") with { MustChangePassword = replied });
        Action release = h.Transport.HoldAuth();

        h.Lifecycle.Resume((await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!);
        Assert.Equal(stored, h.Lifecycle.MustChangePassword);
        release();

        await Spin.UntilAsync(() => h.AuthenticatedCount == 1, "resume").ConfigureAwait(true);

        Assert.Equal(replied, h.Lifecycle.MustChangePassword);
        Assert.Equal(replied, (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!.MustChangePassword);
    }

    [Fact]
    public async Task PasswordChanged_ClearsTheStoredFlag()
    {
        using SessionLifecycleHarness h = new();
        h.Transport.EnqueueSignIn(TestData.Reply("tok-1") with { MustChangePassword = true });
        await h.SignInAsync().ConfigureAwait(true);

        await h.Lifecycle.PasswordChangedAsync().ConfigureAwait(true);

        Assert.False(h.Lifecycle.MustChangePassword);
        SessionVaultEntry stored = (await h.Vault.ReadAsync(TestData.Key()).ConfigureAwait(true))!;
        Assert.False(stored.MustChangePassword);
        Assert.Equal("tok-1", stored.Token);
    }
}
