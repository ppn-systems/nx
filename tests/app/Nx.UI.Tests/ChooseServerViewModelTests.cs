// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Core.Trust;
using Nx.UI.ViewModels.Onboarding;
using Xunit;

namespace Nx.UI.Tests;

public sealed class ChooseServerViewModelTests
{
    private const string SampleKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private const string SampleFingerprint = "SHA256:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU";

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
            static (_, _) => Task.CompletedTask,
            static () => { },
            static () => { })
        {
            ServerUrlInput = "chat.ppnsystems.vn",
        };

        // 1. Unknown host -> opens SSH TOFU modal; rejecting does NOT pin.
        await vm.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.IsTofuPromptOpen);
        Assert.False(vm.HasPinnedServer);
        Assert.Equal("chat.ppnsystems.vn:443", vm.TofuPromptHostKey);
        Assert.Equal(SampleFingerprint, vm.TofuPromptFingerprint);
        Assert.Equal("a1b2c3d4…6d7e8f90", vm.TofuPromptPublicKeyHex);

        vm.RejectTofuCommand.Execute(null);
        Assert.False(vm.IsTofuPromptOpen);
        Assert.False(vm.HasPinnedServer);
        Assert.Null(await knownHosts.GetAsync("chat.ppnsystems.vn:443").ConfigureAwait(true));

        // 2. Re-probe & Accept -> pins in IKnownHostStore and unlocks sign-in.
        await vm.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.True(vm.IsTofuPromptOpen);

        await vm.AcceptTofuCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.IsTofuPromptOpen);
        Assert.True(vm.HasPinnedServer);
        Assert.Equal("chat.ppnsystems.vn:443", vm.PinnedHostKey);
        Assert.NotNull(await knownHosts.GetAsync("chat.ppnsystems.vn:443").ConfigureAwait(true));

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
    }

    private sealed class FakeConnectionGateway(IKnownHostStore knownHosts) : IServerConnectionGateway
    {
        public bool ForceMismatch { get; set; }

        public PasswordSignInOutcome NextPasswordOutcome { get; set; } = new(false, IdentityAuthFailure.InvalidCredentials, null);

        public async Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default)
        {
            _ = rawServerInput;
            if (this.ForceMismatch)
            {
                return new ServerConnectionOutcome(false, ServerConnectionFailure.HostKeyMismatch, null, null);
            }

            PinnedServerEndpoint endpoint = new()
            {
                HostKey = "chat.ppnsystems.vn:443",
                WebSocketUrl = "wss://chat.ppnsystems.vn/ws/",
                ServerPublicKeyHex = SampleKeyHex,
                SshFingerprint = SampleFingerprint,
            };

            KnownHostRecord? existing = await knownHosts.GetAsync(endpoint.HostKey, ct).ConfigureAwait(false);
            return existing is null
                ? new ServerConnectionOutcome(false, ServerConnectionFailure.TofuConfirmationRequired, null, endpoint)
                : new ServerConnectionOutcome(true, ServerConnectionFailure.None, endpoint, null);
        }

        public async Task<PinnedServerEndpoint> TrustAndPinHostAsync(PinnedServerEndpoint pendingServer, CancellationToken ct = default)
        {
            await knownHosts.SaveAsync(
                new KnownHostRecord(
                    pendingServer.HostKey,
                    pendingServer.WebSocketUrl,
                    pendingServer.ServerPublicKeyHex,
                    pendingServer.SshFingerprint,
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
