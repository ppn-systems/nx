// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Session;

public sealed class AdminSessionReconnectTests : AdminSessionFixture
{
    private readonly CreatedProbe _probe;
    private readonly TimerSignalingTimeProvider _time = new();

    public AdminSessionReconnectTests() => this._probe = new CreatedProbe(this.Factory);

    /// <summary>A counter whose waiters complete when it reaches a target; the timeout only guards against a hung test.</summary>
    private sealed class CountGate
    {
        private readonly Lock _gate = new();
        private readonly List<(int Target, TaskCompletionSource Source)> _waiters = [];
        private int _count;

        public int Count
        {
            get
            {
                lock (this._gate)
                {
                    return this._count;
                }
            }
        }

        public void Increment()
        {
            List<TaskCompletionSource> ready = [];
            lock (this._gate)
            {
                this._count++;
                for (int i = this._waiters.Count - 1; i >= 0; i--)
                {
                    if (this._waiters[i].Target <= this._count)
                    {
                        ready.Add(this._waiters[i].Source);
                        this._waiters.RemoveAt(i);
                    }
                }
            }

            foreach (TaskCompletionSource source in ready)
            {
                _ = source.TrySetResult();
            }
        }

        public Task WaitAsync(int target)
        {
            TaskCompletionSource source = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (this._gate)
            {
                if (this._count >= target)
                {
                    return Task.CompletedTask;
                }

                this._waiters.Add((target, source));
            }

            return source.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>A fake clock that signals each created timer, published after the timer is registered, so tests never sleep.</summary>
    private sealed class TimerSignalingTimeProvider : FakeTimeProvider
    {
        public CountGate Timers { get; } = new();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            this.Timers.Increment();
            return timer;
        }
    }

    /// <summary>Wraps the session factory and signals each created session, after the inner factory counted it.</summary>
    private sealed class CreatedProbe(FakeSocketSessionFactory inner) : ISocketSessionFactory
    {
        public CountGate Created { get; } = new();

        public ISocketSession Create()
        {
            ISocketSession session = inner.Create();
            this.Created.Increment();
            return session;
        }
    }

    [Fact]
    public async Task Reconnect_Unreachable_BacksOff_1s_2s_5s_Then_10s()
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        for (int i = 0; i < 12; i++)
        {
            this.Factory.Enqueue(UnreachableSession());
        }

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.True(admin.IsOffline);
        Assert.Equal(1, this.Factory.Created);

        // Delay-first schedule: 1 s, 2 s, 5 s, then the steady 10 s.
        // Each wait step is parked in exactly one delay timer, so "timer registered" is the quiescence signal.
        int expected = 1;
        int timers = 0;
        foreach (int seconds in new[] { 1, 2, 5, 10, 10 })
        {
            timers++;
            await this._time.Timers.WaitAsync(timers).ConfigureAwait(true);
            this._time.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromMilliseconds(1));

            // Negative check ("no early reconnect"): a too-short backoff would fire asynchronously, so a settle is kept
            // to give such a regression time to show; the unchanged timer count is a deterministic complement.
            await Task.Delay(75).ConfigureAwait(true);
            Assert.Equal(expected, this.Factory.Created);
            Assert.Equal(timers, this._time.Timers.Count);

            this._time.Advance(TimeSpan.FromMilliseconds(1));
            expected++;
            await this._probe.Created.WaitAsync(expected).ConfigureAwait(true);
            Assert.Equal(expected, this.Factory.Created);
        }

        Assert.Equal(0, this.Vault.ClearCount);
    }

    [Theory]
    [InlineData(OpStatus.RateLimited)]
    [InlineData(OpStatus.Unavailable)]
    [InlineData(OpStatus.Fault)]
    public async Task Restore_TransientStatus_KeepsVaultAndStaysOffline(OpStatus transient)
    {
        this.Vault.Local = new VaultEntry("nxs_keep", "acme", s_member.ToString(), "Owner");
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(transient, IdentityAuthFailure.None, string.Empty, Guid.Empty, Guid.Empty, Guid.Empty, string.Empty)));
        this.Factory.Enqueue(session);

        AdminSession admin = this.Create();
        await admin.StartAsync();

        Assert.Equal(0, this.Vault.ClearCount);
        Assert.Equal("nxs_keep", this.Vault.Local!.Token);
        Assert.True(admin.IsOffline);
        Assert.NotEqual(AdminState.SignedOut, admin.State);
    }

    [Fact]
    public async Task Reconnect_ServerRejectsToken_SignsOutAndClearsVault()
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession first = FakeSocketSessionFactory.NewSession();
        _ = first.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk("nxs_rotated")));
        this.Factory.Enqueue(first);
        AdminSession admin = this.Create();
        await admin.StartAsync();
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal(0, this.Vault.ClearCount);

        _ = first.IsNegotiated.Returns(false);
        ISocketSession second = FakeSocketSessionFactory.NewSession();
        _ = second.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(OpStatus.Unauthorized, IdentityAuthFailure.SessionRevoked, string.Empty, Guid.Empty, Guid.Empty, Guid.Empty, string.Empty)));
        this.Factory.Enqueue(second);

        TaskCompletionSource signedOut = new(TaskCreationOptions.RunContinuationsAsynchronously);
        admin.Changed += () =>
        {
            if (admin.State == AdminState.SignedOut)
            {
                _ = signedOut.TrySetResult();
            }
        };

        // The monitor delay must be registered before time can release it.
        await this._time.Timers.WaitAsync(1).ConfigureAwait(true);
        this._time.Advance(TimeSpan.FromSeconds(3));
        await signedOut.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Equal(1, this.Vault.ClearCount);
        Assert.Null(this.Vault.Local);
    }

    [Fact]
    public async Task Restore_ThenAcknowledgeNotice_DoesNotRewriteVault()
    {
        this.Vault.Local = new VaultEntry("nxs_stored", "acme", s_member.ToString(), "Owner");
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AuthOk("nxs_rotated")));
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(PrivacyNoticeText.CurrentVersion, 0)));
        this.Factory.Enqueue(session);
        AdminSession admin = this.Create();
        await admin.StartAsync();
        Assert.Equal(AdminState.PrivacyNoticeRequired, admin.State);
        int writesAfterRestore = this.Vault.WriteCount;
        Assert.Equal(1, writesAfterRestore);

        OpStatus status = await admin.AcknowledgePrivacyNoticeAsync();

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal(writesAfterRestore, this.Vault.WriteCount);
        Assert.Equal("nxs_rotated", this.Vault.Local!.Token);
    }

    [Fact]
    public async Task ChangePassword_NoticeStatusUnreadable_RevokesAndSignsOut()
    {
        ISocketSession session = this.QueueSignIn(mustChange: true);
        _ = session.DeviceSessions.ChangeOwnPasswordAsync("temp", "new-pass", false, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new PasswordWriteSnapshot(OpStatus.Ok)));
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<PrivacyNoticeStatusSnapshot?>(null));
        AdminSession admin = this.Create();
        await admin.StartAsync();
        _ = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: true);
        Assert.Equal(AdminState.MustChangePassword, admin.State);

        (OpStatus status, _) = await admin.ChangePasswordAsync("temp", "new-pass");

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Null(this.Vault.Local);
        _ = session.DeviceSessions.Received(1).RevokeDeviceSessionAsync(s_member, s_deviceSession, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Vault_NeverContainsPasswordOrPermissions()
    {
        const string Password = "Sup3r-Secret-pw";
        _ = this.QueueSignIn(mustChange: false);
        AdminSession admin = this.Create();
        await admin.StartAsync();

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", Password, remember: true);

        Assert.True(result.IsOk);
        VaultEntry stored = Assert.IsType<VaultEntry>(this.Vault.Local);
        string joined = string.Join('|', stored.Token, stored.OrganizationSlug, stored.MemberId, stored.DisplayName);
        Assert.DoesNotContain(Password, joined, StringComparison.Ordinal);
        Assert.DoesNotContain("*", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("owner", joined, StringComparison.Ordinal);
        Assert.Equal("nxs_signin", stored.Token);
        Assert.Equal("acme", stored.OrganizationSlug);
        Assert.Equal(s_member.ToString(), stored.MemberId);
        Assert.Equal("Owner", stored.DisplayName);
        Assert.True(stored.Persistent);
    }

    private static ISocketSession UnreachableSession()
    {
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new WireHelloOutcome(WireHelloStatus.AlreadyNegotiated, 0)));
        return session;
    }

    private AdminSession Create() => this.Create(this._probe, this._time);
}
