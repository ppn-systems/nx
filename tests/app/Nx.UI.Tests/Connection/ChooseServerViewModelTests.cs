// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Onboarding;
using Xunit;

namespace Nx.UI.Tests.Connection;

public sealed class ChooseServerViewModelTests
{
    private const string SampleKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";

    [Fact]
    public async Task ProbeAcceptRejectRepinMismatchAndPasswordSignIn_WorkAsExpected()
    {
        InMemoryKnownHostStore knownHosts = new();
        FakeConnectionGateway gateway = new(knownHosts);
        LocalizationService loc = new();
        IWorkspaceSession? signedInSession = null;

        ChooseServerViewModel vm = new(
            gateway,
            loc,
            session =>
            {
                signedInSession = session;
                return Task.CompletedTask;
            },
            static () => Task.CompletedTask,
            static () => { })
        {
            ServerUrlInput = "chat.ppnsystems.vn",
        };

        // 1. Unknown host -> opens confirmation modal with clean hostname & grouped verification code; rejecting does NOT pin.
        await vm.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.IsTofuPromptOpen);
        Assert.False(vm.HasPinnedServer);
        Assert.Equal("chat.ppnsystems.vn:443", vm.TofuPromptHostKey);
        Assert.Equal("chat.ppnsystems.vn", vm.TofuPromptDisplayHost);
        Assert.Equal("A1B2-C3D4-E5F6-0718-293A-4B5C", vm.TofuPromptVerificationCode);
        Assert.Equal(SampleKeyHex, vm.TofuPromptPublicKeyHex);

        vm.RejectTofuCommand.Execute(null);
        Assert.False(vm.IsTofuPromptOpen);
        Assert.False(vm.HasPinnedServer);
        Assert.Null(await knownHosts.GetAsync("chat.ppnsystems.vn:443").ConfigureAwait(true));

        // 2. Re-probe & Accept -> pins in IKnownHostStore and unlocks sign-in with clean DisplayHost.
        await vm.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.True(vm.IsTofuPromptOpen);

        await vm.AcceptTofuCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.IsTofuPromptOpen);
        Assert.True(vm.HasPinnedServer);
        Assert.Equal("chat.ppnsystems.vn:443", vm.PinnedHostKey);
        Assert.Equal("chat.ppnsystems.vn", vm.PinnedDisplayHost);
        Assert.NotNull(await knownHosts.GetAsync("chat.ppnsystems.vn:443").ConfigureAwait(true));

        // 2b. ChangeServerCommand clears current pinned server cleanly.
        vm.ChangeServerCommand.Execute(null);
        Assert.False(vm.HasPinnedServer);

        // 3. Second probe on pinned host skips TOFU modal.
        await vm.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.IsTofuPromptOpen);
        Assert.True(vm.HasPinnedServer);

        // 4. Invalid credentials shows localized error; valid credentials attaches IWorkspaceSession.
        vm.OrganizationSlugInput = "ppn";
        vm.EmailInput = "alice@ppn.vn";
        vm.PasswordInput = "wrong";
        gateway.NextPasswordOutcome = new PasswordSignInOutcome(false, IdentityAuthFailure.InvalidCredentials, null);
        await vm.SignInPasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.True(vm.HasError);
        Assert.Null(signedInSession);

        ShowcaseWorkspaceSession fakeSession = new();
        await using (fakeSession.ConfigureAwait(true))
        {
            gateway.NextPasswordOutcome = new PasswordSignInOutcome(true, IdentityAuthFailure.None, fakeSession);
            vm.PasswordInput = "correct";
            await vm.SignInPasswordCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(vm.HasError);
            Assert.Same(fakeSession, signedInSession);
        }

        // 5. Key mismatch blocks connection and displays ErrorHostKeyChangedTitle.
        gateway.ForceMismatch = true;
        await vm.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.HasPinnedServer);
        Assert.True(vm.HasError);
        Assert.Equal(loc.Get("ErrorHostKeyChangedTitle"), vm.ErrorTitle);

        // A sign-in that meets a changed key after the probe reads as the probe does.
        gateway.ForceMismatch = false;
        await vm.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        gateway.NextPasswordOutcome = new PasswordSignInOutcome(false, IdentityAuthFailure.None, null, Connection: ServerProbeStatus.HostKeyMismatch);
        vm.PasswordInput = "secret";
        await vm.SignInPasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(loc.Get("ErrorHostKeyChangedTitle"), vm.ErrorTitle);
        Assert.Equal(loc.Format("ErrorHostKeyChangedMessageFormat", vm.ServerUrlInput.Trim()), vm.ErrorMessage);

        // 6. Network error with raw technical Detail must NOT leak technical detail into ErrorMessage.
        gateway.ForceMismatch = false;
        gateway.ForceTechnicalNetworkError = true;
        await vm.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.True(vm.HasError);
        Assert.Equal(loc.Get("ErrorNetworkDefaultMessage"), vm.ErrorMessage);
        Assert.DoesNotContain("WebSocket", vm.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeConnectionGateway(IKnownHostStore knownHosts) : IServerConnectionGateway
    {
        public bool ForceMismatch { get; set; }

        public bool ForceTechnicalNetworkError { get; set; }

        public PasswordSignInOutcome NextPasswordOutcome { get; set; } = new(false, IdentityAuthFailure.InvalidCredentials, null);

        public async Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default)
        {
            _ = rawServerInput;
            if (this.ForceTechnicalNetworkError)
            {
                return new ServerConnectionOutcome(
                    false,
                    ServerProbeStatus.NetworkError,
                    null,
                    null,
                    Detail: "System.Net.WebSockets.WebSocketException: Unable to connect");
            }

            if (this.ForceMismatch)
            {
                return new ServerConnectionOutcome(false, ServerProbeStatus.HostKeyMismatch, null, null);
            }

            PinnedServerEndpoint endpoint = new()
            {
                HostKey = "chat.ppnsystems.vn:443",
                WebSocketUrl = "wss://chat.ppnsystems.vn/ws/",
                ServerPublicKeyHex = SampleKeyHex,
            };

            KnownHostRecord? existing = await knownHosts.GetAsync(endpoint.HostKey, ct).ConfigureAwait(false);
            return existing is null
                ? new ServerConnectionOutcome(false, ServerProbeStatus.TofuConfirmationRequired, null, endpoint)
                : new ServerConnectionOutcome(true, ServerProbeStatus.TrustedPinned, endpoint, null);
        }

        public async Task<PinnedServerEndpoint> TrustAndPinHostAsync(PinnedServerEndpoint pendingServer, CancellationToken ct = default)
        {
            await knownHosts.SaveAsync(
                new KnownHostRecord(
                    pendingServer.HostKey,
                    pendingServer.WebSocketUrl,
                    pendingServer.ServerPublicKeyHex,
                    DateTimeOffset.UtcNow),
                ct).ConfigureAwait(false);
            return pendingServer;
        }

        public Task<PasswordSignInOutcome> SignInWithPasswordAsync(
            PinnedServerEndpoint server,
            string organizationSlug,
            string email,
            string password,
            CancellationToken ct = default)
        {
            _ = server;
            _ = organizationSlug;
            _ = email;
            _ = password;
            _ = ct;
            return Task.FromResult(this.NextPasswordOutcome);
        }
    }
}
