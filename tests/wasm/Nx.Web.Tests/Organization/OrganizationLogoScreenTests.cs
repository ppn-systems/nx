// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.Organization;
using Xunit;

namespace Nx.Web.Tests.Organization;

/// <summary>The logo of the settings page: what is asked of the server and the browser, in which order, and what is said.</summary>
public sealed class OrganizationLogoScreenTests
{
    private const string Url = "https://store.example.com/k?sig=1";

    private readonly IStorageSocketClient _storage = Substitute.For<IStorageSocketClient>();
    private readonly IOrganizationSettingsSocketClient _settings = Substitute.For<IOrganizationSettingsSocketClient>();
    private readonly IFileTransfer _transfer = Substitute.For<IFileTransfer>();
    private readonly List<Guid> _changed = [];
    private readonly Guid _object = Guid.CreateVersion7();

    public OrganizationLogoScreenTests()
    {
        this.Choose("image/png", 2048);
        _ = _storage.RequestObjectUploadLinkAsync(StorageObjectPurpose.OrganizationLogo, "logo.png", "image/png", 2048, Arg.Any<CancellationToken>())
            .Returns(new ObjectUploadLinkOutcome(OpStatus.Ok, _object, Url, "image/png", new Dictionary<string, string>()));
        _ = _transfer.UploadAsync("file", Url, "image/png", Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<Action<int>?>(), Arg.Any<CancellationToken>())
            .Returns(TransferResult.Done);
        _ = _storage.CompleteObjectUploadAsync(_object, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = _settings.SetOrganizationLogoAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
    }

    private OrganizationLogoScreen Screen(string origin = "https://store.example.com", bool unknown = false)
        => new(() => _settings, () => _storage, _transfer, new StorageOptions { Origin = origin, IsUnavailable = unknown }, _changed.Add);

    private void Choose(string type, long size)
        => _ = _transfer.InspectAsync("file", Arg.Any<CancellationToken>()).Returns(new ChosenFile("logo.png", type, size));

    [Fact]
    public async Task Change_UploadsCompletesAndSetsTheLogo()
    {
        OrganizationLogoScreen screen = this.Screen();

        Assert.True(await screen.ChangeAsync("file").ConfigureAwait(true));

        Received.InOrder(() =>
        {
            _ = _transfer.UploadAsync("file", Url, "image/png", Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<Action<int>?>(), Arg.Any<CancellationToken>());
            _ = _storage.CompleteObjectUploadAsync(_object, Arg.Any<CancellationToken>());
            _ = _settings.SetOrganizationLogoAsync(_object, Arg.Any<CancellationToken>());
        });
        Assert.Equal([_object], _changed);
        Assert.Null(screen.ErrorKey);
        Assert.False(screen.IsBusy);
    }

    [Theory]
    [InlineData("image/svg+xml", 10L, "Settings_Logo_WrongType")]
    [InlineData("image/png", OrganizationLogoScreen.MaxBytes + 1, "Settings_Logo_TooLarge")]
    public async Task Change_AnUnusableFile_AsksTheServerForNothing(string type, long size, string key)
    {
        this.Choose(type, size);
        OrganizationLogoScreen screen = this.Screen();

        Assert.False(await screen.ChangeAsync("file").ConfigureAwait(true));

        Assert.Equal(key, screen.ErrorKey);
        Assert.Empty(_storage.ReceivedCalls());
    }

    [Theory]
    [InlineData(TransferResult.ForeignOrigin, "Settings_Logo_OtherServer")]
    [InlineData(TransferResult.Failed, "Settings_Logo_Failed")]
    public async Task Change_ATransferThatDidNotHappen_CompletesNothing(TransferResult result, string key)
    {
        _ = _transfer.UploadAsync("file", Url, "image/png", Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<Action<int>?>(), Arg.Any<CancellationToken>()).Returns(result);
        OrganizationLogoScreen screen = this.Screen();

        Assert.False(await screen.ChangeAsync("file").ConfigureAwait(true));

        Assert.Equal(key, screen.ErrorKey);
        _ = await _storage.DidNotReceive().CompleteObjectUploadAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(_changed);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, "Settings_Logo_Refused")]
    [InlineData(OpStatus.Invalid, "Settings_Logo_Refused")]
    [InlineData(OpStatus.Unavailable, "Settings_Logo_Failed")]
    public async Task Change_NoLink_SendsNothing(OpStatus status, string key)
    {
        _ = _storage.RequestObjectUploadLinkAsync(StorageObjectPurpose.OrganizationLogo, "logo.png", "image/png", 2048, Arg.Any<CancellationToken>())
            .Returns(new ObjectUploadLinkOutcome(status, Guid.Empty, string.Empty, string.Empty, new Dictionary<string, string>()));
        OrganizationLogoScreen screen = this.Screen();

        Assert.False(await screen.ChangeAsync("file").ConfigureAwait(true));

        Assert.Equal(key, screen.ErrorKey);
        _ = await _transfer.DidNotReceive().UploadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<Action<int>?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Stop_WhileTheLinkIsOnItsWay_StartsNoTransfer()
    {
        TaskCompletionSource<ObjectUploadLinkOutcome> reply = new();
        _ = _storage.RequestObjectUploadLinkAsync(StorageObjectPurpose.OrganizationLogo, "logo.png", "image/png", 2048, Arg.Any<CancellationToken>())
            .Returns(reply.Task);
        OrganizationLogoScreen screen = this.Screen();
        Task<bool> change = screen.ChangeAsync("file");
        Assert.True(screen.IsBusy);

        await screen.StopAsync().ConfigureAwait(true);
        reply.SetResult(new ObjectUploadLinkOutcome(OpStatus.Ok, _object, Url, "image/png", new Dictionary<string, string>()));

        Assert.False(await change.ConfigureAwait(true));
        await _transfer.Received(1).StopAsync(Arg.Any<TransferGroup>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _transfer.DidNotReceive().UploadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<Action<int>?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("", false, true)]
    [InlineData("", true, false)]
    public async Task WithoutAnAddress_NothingIsAsked_AndUnknownIsNotNotSetUp(string origin, bool unknown, bool notSetUp)
    {
        OrganizationLogoScreen screen = this.Screen(origin, unknown);

        await screen.ShowAsync(_object).ConfigureAwait(true);
        Assert.False(await screen.ChangeAsync("file").ConfigureAwait(true));

        Assert.False(screen.IsSetUp);
        Assert.Equal(notSetUp, screen.IsNotSetUp);
        Assert.Empty(_storage.ReceivedCalls());
        Assert.Empty(_transfer.ReceivedCalls());
    }

    [Fact]
    public async Task Show_ReadsThePictureThroughTheLink()
    {
        _ = _storage.RequestObjectDownloadLinkAsync(_object, Arg.Any<CancellationToken>()).Returns(new ObjectDownloadLinkOutcome(OpStatus.Ok, Url));
        _ = _transfer.ReadImageAsync(Url, Arg.Any<CancellationToken>()).Returns((TransferResult.Done, "data:image/png;base64,QUFB"));
        OrganizationLogoScreen screen = this.Screen();

        await screen.ShowAsync(_object).ConfigureAwait(true);
        Assert.Equal("data:image/png;base64,QUFB", screen.Picture);

        await screen.ShowAsync(Guid.Empty).ConfigureAwait(true);
        Assert.Null(screen.Picture);
    }

    [Fact]
    public async Task Show_ALinkOfAnotherServer_SaysSo()
    {
        _ = _storage.RequestObjectDownloadLinkAsync(_object, Arg.Any<CancellationToken>()).Returns(new ObjectDownloadLinkOutcome(OpStatus.Ok, Url));
        _ = _transfer.ReadImageAsync(Url, Arg.Any<CancellationToken>()).Returns((TransferResult.ForeignOrigin, null));
        OrganizationLogoScreen screen = this.Screen();

        await screen.ShowAsync(_object).ConfigureAwait(true);

        Assert.Null(screen.Picture);
        Assert.Equal("Settings_Logo_OtherServer", screen.ErrorKey);
    }

    [Fact]
    public async Task Remove_NeedsTheConfirmation()
    {
        OrganizationLogoScreen screen = this.Screen();
        Assert.False(await screen.RemoveAsync().ConfigureAwait(true));

        screen.AskRemoval();
        Assert.True(screen.IsConfirmingRemoval);
        Assert.True(await screen.RemoveAsync().ConfigureAwait(true));

        _ = await _settings.Received(1).SetOrganizationLogoAsync(Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.False(screen.IsConfirmingRemoval);
        Assert.Equal([Guid.Empty], _changed);
    }
}
