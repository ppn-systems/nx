// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Shell.Platform;
using Nx.Shell.Services.Connection;
using Nx.Socket.Abstractions;
using Nx.Socket.Sessions;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Storage.Trust;
using Nx.UI.ViewModels.Onboarding;
using Xunit;

namespace Nx.UI.Tests.Storage;

/// <summary>The list of trusted servers when its file is damaged or cannot be read, with the gateway that rebuilds it.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class DamagedKnownHostsTests : IDisposable
{
    private const string ServerKey = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private const string HostKey = "chat.example.test:443";
    private const string Url = "wss://chat.example.test/ws/";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-hosts-" + Guid.NewGuid().ToString("N"));

    public DamagedKnownHostsTests() => _ = Directory.CreateDirectory(_root);

    private string ListPath => Path.Combine(_root, "known_hosts.json");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("[{\"HostKey\":\"chat.exa")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{}]")]
    public async Task ADamagedFile_IsKeptAside_AndThePinsOfTheStoredAccountsComeBack(string content)
    {
        await File.WriteAllTextAsync(this.ListPath, content).ConfigureAwait(true);
        InMemorySessionTokenVault vault = await VaultWithAnAccountAsync().ConfigureAwait(true);
        JsonFileKnownHostStore hosts = this.HostsBehindAGateway(vault);

        KnownHostRecord? pin = await hosts.GetAsync(HostKey).ConfigureAwait(true);

        Assert.NotNull(pin);
        Assert.Equal((HostKey, Url, ServerKey), (pin.HostKey, pin.WebSocketUrl, pin.PublicKeyHex));
        Assert.Null(await hosts.GetAsync("other.example.test:443").ConfigureAwait(true));
        Assert.Equal(content, await File.ReadAllTextAsync(this.ListPath + ".damaged").ConfigureAwait(true));
        Assert.NotNull(await new JsonFileKnownHostStore(this.ListPath).GetAsync(HostKey).ConfigureAwait(true));
        _ = Assert.Single(await vault.ReadAllAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task ADamagedFile_IsLeftAlone_WhileTheVaultCannotBeRead()
    {
        await File.WriteAllTextAsync(this.ListPath, "[{").ConfigureAwait(true);
        ISessionTokenVault vault = Substitute.For<ISessionTokenVault>();
        _ = vault.ReadAllAsync().ReturnsForAnyArgs<System.Collections.Generic.IReadOnlyList<SessionVaultEntry>>(
            static _ => throw new SessionVaultUnavailableException("locked", null, isPermanent: false));
        JsonFileKnownHostStore hosts = this.HostsBehindAGateway(vault);

        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(() => hosts.GetAsync(HostKey)).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(
            () => hosts.SaveAsync(new KnownHostRecord(HostKey, Url, ServerKey, DateTimeOffset.UnixEpoch))).ConfigureAwait(true);

        Assert.Equal("[{", await File.ReadAllTextAsync(this.ListPath).ConfigureAwait(true));
        Assert.False(File.Exists(this.ListPath + ".damaged"));
    }

    [Fact]
    public async Task ADamagedFile_WithAVaultWhoseKeyIsGone_StartsAgainEmpty()
    {
        await File.WriteAllTextAsync(this.ListPath, "[{").ConfigureAwait(true);
        string vaultPath = Path.Combine(_root, "sessions.bin");
        await File.WriteAllTextAsync(vaultPath, "{}").ConfigureAwait(true);
        FileSessionTokenVault vault = new(
            vaultPath,
            unprotect: static _ => throw new SecretKeyLostException("gone"));
        JsonFileKnownHostStore hosts = this.HostsBehindAGateway(vault);

        Assert.Null(await hosts.GetAsync(HostKey).ConfigureAwait(true));

        Assert.Equal("[{", await File.ReadAllTextAsync(this.ListPath + ".damaged").ConfigureAwait(true));
        Assert.Equal("{}", await File.ReadAllTextAsync(vaultPath).ConfigureAwait(true));
    }

    [Fact]
    public async Task AListThatCannotBeRead_IsNotAnEmptyList()
    {
        // A folder in the place of the file: reading it fails on every system, for every user.
        _ = Directory.CreateDirectory(this.ListPath);
        InMemorySessionTokenVault vault = await VaultWithAnAccountAsync().ConfigureAwait(true);
        LocalizationService loc = new();
        int sockets = 0;
        ServerConnectionGateway gateway = new(
            new JsonFileKnownHostStore(this.ListPath),
            (_, _) =>
            {
                sockets++;
                return Substitute.For<ISocketSession>();
            },
            new FakeTimeProvider(),
            sessionVault: vault);

        string scope = (await gateway.ListStoredAccountsAsync().ConfigureAwait(true))[0];
        Assert.Null((await gateway.RestoreAccountAsync(scope).ConfigureAwait(true)).Session);
        _ = Assert.Single(await vault.ReadAllAsync().ConfigureAwait(true));
        Assert.Equal(0, sockets);

        ChooseServerViewModel probe = Screen(gateway, loc);
        probe.ServerUrlInput = Url;
        await probe.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(loc.Get("ErrorDeviceStorageMessage"), probe.ErrorMessage);
        Assert.Equal(loc.Get("ErrorDeviceStorageTitle"), probe.ErrorTitle);
        Assert.Null(probe.PendingTofuServer);

        ChooseServerViewModel confirm = Screen(gateway, loc);
        confirm.PendingTofuServer = new() { HostKey = HostKey, WebSocketUrl = Url, ServerPublicKeyHex = ServerKey };
        await confirm.AcceptTofuCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(loc.Get("ErrorDeviceStorageMessage"), confirm.ErrorMessage);
        Assert.Null(confirm.PinnedServer);
        Assert.False(File.Exists(this.ListPath + ".damaged"));
    }

    private static ChooseServerViewModel Screen(ServerConnectionGateway gateway, LocalizationService loc)
        => new(gateway, loc, static _ => Task.CompletedTask, null, static () => { });

    private static async Task<InMemorySessionTokenVault> VaultWithAnAccountAsync()
    {
        InMemorySessionTokenVault vault = new();
        SessionVaultKey key = SessionVaultKey.Create(ServerKey, "acme", Guid.CreateVersion7());
        await vault.WriteAsync(new SessionVaultEntry(key, HostKey, Url, Guid.CreateVersion7(), "Tôi", "me@example.test", "stored-token", 1)).ConfigureAwait(true);
        return vault;
    }

    private JsonFileKnownHostStore HostsBehindAGateway(ISessionTokenVault vault)
    {
        JsonFileKnownHostStore hosts = new(this.ListPath);
        _ = new ServerConnectionGateway(hosts, static (_, _) => Substitute.For<ISocketSession>(), new FakeTimeProvider(), sessionVault: vault);
        return hosts;
    }
}
