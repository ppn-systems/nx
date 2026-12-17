// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.ViewModels.Onboarding;
using Xunit;

namespace Nx.UI.Tests;

public sealed class ChooseServerViewModelTests
{
    [Fact]
    public async Task VerifyServer_RejectsUnactivatedServer_AndDisplaysKeyPinOnSuccess()
    {
        FakeDiscoveryGateway gateway = new();
        NxLocalizationService loc = new();
        ChooseServerViewModel vm = new(
            gateway,
            loc,
            static (_, _) => Task.CompletedTask,
            static () => { },
            static () => { });

        gateway.NextOutcome = new ServerVerificationOutcome(
            false,
            ServerVerificationFailure.UnactivatedOrInvalidSignature,
            null);
        vm.ServerUrlInput = "https://fake.example.com";

        await vm.VerifyServerCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.HasError);
        Assert.False(vm.HasVerifiedServer);

        gateway.NextOutcome = new ServerVerificationOutcome(
            true,
            ServerVerificationFailure.None,
            new VerifiedServerProfile
            {
                ServerId = "srv-01",
                DisplayName = "PPN Systems",
                OriginUrl = "https://chat.ppnsystems.vn",
                WebSocketUrl = "wss://chat.ppnsystems.vn/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            });
        vm.ServerUrlInput = "chat.ppnsystems.vn";

        await vm.VerifyServerCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(vm.HasError);
        Assert.True(vm.HasVerifiedServer);
        Assert.Equal("PPN Systems", vm.VerifiedServerName);
        Assert.Equal("a1b2c3d4…6d7e8f90", vm.VerifiedKeyFingerprint);
    }

    private sealed class FakeDiscoveryGateway : IServerDiscoveryGateway
    {
        public ServerVerificationOutcome NextOutcome { get; set; } = new(false, ServerVerificationFailure.NetworkError, null);

        public Task<ServerVerificationOutcome> VerifyServerAsync(string userInput, CancellationToken ct = default)
        {
            _ = userInput;
            _ = ct;
            return Task.FromResult(this.NextOutcome);
        }
    }
}
