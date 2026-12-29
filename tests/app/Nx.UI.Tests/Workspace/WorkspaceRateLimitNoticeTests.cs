// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceRateLimitNoticeTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
    private readonly LocalizationService _loc = new();

    [Fact]
    public async Task RateLimited_SetsIsRateLimited()
    {
        IWorkspaceSession session = CreateSession(withRateLimit: true);
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.RateLimit.IsVisible);
            ((IRateLimitWorkspaceSession)session).RateLimited += Raise.Event<Action>();
            Assert.True(vm.RateLimit.IsVisible);
        }
    }

    [Fact]
    public async Task RateLimited_ClearsAfterNoticeDuration()
    {
        IWorkspaceSession session = CreateSession(withRateLimit: true);
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            ((IRateLimitWorkspaceSession)session).RateLimited += Raise.Event<Action>();
            _time.Advance(TimeSpan.FromSeconds(5));
            Assert.False(vm.RateLimit.IsVisible);
        }
    }

    [Fact]
    public async Task RateLimited_RepeatedWithinWindow_RestartsTimer()
    {
        IWorkspaceSession session = CreateSession(withRateLimit: true);
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            IRateLimitWorkspaceSession rl = (IRateLimitWorkspaceSession)session;
            rl.RateLimited += Raise.Event<Action>();
            _time.Advance(TimeSpan.FromSeconds(4));
            rl.RateLimited += Raise.Event<Action>();
            _time.Advance(TimeSpan.FromSeconds(4));
            Assert.True(vm.RateLimit.IsVisible);
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.False(vm.RateLimit.IsVisible);
        }
    }

    [Fact]
    public async Task Dispose_UnsubscribesFromRateLimitedEvent()
    {
        IWorkspaceSession session = CreateSession(withRateLimit: true);
        WorkspaceViewModel vm = this.Create(session);
        await vm.DisposeAsync().ConfigureAwait(true);

        ((IRateLimitWorkspaceSession)session).Received(1).RateLimited -= Arg.Any<Action>();
        ((IRateLimitWorkspaceSession)session).RateLimited += Raise.Event<Action>();
        Assert.False(vm.RateLimit.IsVisible);
    }

    [Fact]
    public async Task Dispose_StopsTheTimerOfAShownNotice()
    {
        IWorkspaceSession session = CreateSession(withRateLimit: true);
        WorkspaceViewModel vm = this.Create(session);
        ((IRateLimitWorkspaceSession)session).RateLimited += Raise.Event<Action>();
        await vm.DisposeAsync().ConfigureAwait(true);

        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.True(vm.RateLimit.IsVisible);
    }

    [Fact]
    public async Task SessionWithoutRateLimitCapability_LeavesFlagFalse()
    {
        IWorkspaceSession session = CreateSession(withRateLimit: false);
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.RateLimit.IsVisible);
        }
    }

    [Fact]
    public void RateLimitedNotice_IsLocalizedInViAndEn()
    {
        LocalizationService loc = new() { Locale = AppLocale.Vietnamese };
        string vi = loc.RateLimitedNotice;
        loc.Locale = AppLocale.English;
        string en = loc.RateLimitedNotice;

        Assert.False(string.IsNullOrWhiteSpace(vi));
        Assert.False(string.IsNullOrWhiteSpace(en));
        Assert.NotEqual(vi, en);
    }

    private WorkspaceViewModel Create(IWorkspaceSession session)
        => new(session, new SynchronousUIDispatcher(), _loc, new InMemoryFilePickerService(), _time);

    private static IWorkspaceSession CreateSession(bool withRateLimit)
    {
        IWorkspaceSession session = withRateLimit
            ? Substitute.For<IWorkspaceSession, IRateLimitWorkspaceSession>()
            : Substitute.For<IWorkspaceSession>();
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        return session;
    }
}
