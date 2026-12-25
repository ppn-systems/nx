// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Storage;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Storage;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Storage;

/// <summary>The media cache is a copy: a disk that does not take it fails neither an upload nor a download.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The client disposes the HttpClient and its handler.")]
public sealed class UnwritableMediaCacheTests
{
    private static readonly byte[] s_file = [1, 2, 3, 4];

    [Fact]
    public async Task AnUpload_SucceedsWhenTheCacheDirectoryCannotBeMade()
    {
        using Broken b = new();
        Guid id = Guid.CreateVersion7();
        b.BlockDirectory();

        Assert.True(await b.Client.UploadAsync("https://sidecar.invalid", "ticket", id, "text/plain", s_file).ConfigureAwait(true));
        Assert.False(b.Client.Cache.Contains(id));
    }

    [Fact]
    public async Task ADownload_ReturnsTheBytesWhenTheCacheDirectoryCannotBeMade()
    {
        using Broken b = new();
        b.BlockDirectory();

        Assert.Equal(s_file, await b.DownloadAsync(Guid.CreateVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task AFileThatCannotBeMovedIntoPlace_LeavesNoPartialFileBehind()
    {
        using Broken b = new();
        Guid upload = Guid.CreateVersion7();
        Guid download = Guid.CreateVersion7();
        _ = Directory.CreateDirectory(b.Client.Cache.GetPath(upload));
        _ = Directory.CreateDirectory(b.Client.Cache.GetPath(download));

        Assert.True(await b.Client.UploadAsync("https://sidecar.invalid", "ticket", upload, "text/plain", s_file).ConfigureAwait(true));
        Assert.Equal(s_file, await b.DownloadAsync(download).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(b.Directory, "*.tmp"));
    }

    [Fact]
    public async Task ACancelledTransfer_StillThrows()
    {
        using Broken b = new();
        b.BlockDirectory();
        using CancellationTokenSource cancel = new();
        b.Handler.Transferring = cancel.Cancel;

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => b.Client.UploadAsync("https://sidecar.invalid", "ticket", Guid.CreateVersion7(), "text/plain", s_file, cancel.Token)).ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => b.DownloadAsync(Guid.CreateVersion7(), cancel.Token)).ConfigureAwait(true);
    }

    [Fact]
    public async Task AWriteCancelledWhileTheDiskFails_ThrowsTheCancellation()
    {
        using CancellationTokenSource cancel = new();
        IScopeKeyStore keys = Substitute.For<IScopeKeyStore>();
        _ = keys.GetOrCreateDatabaseKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await cancel.CancelAsync().ConfigureAwait(false);
            return new byte[32];
        });
        string root = Path.GetTempFileName();
        try
        {
            // The root is a file, so the directory under it cannot be made.
            MediaDiskCache cache = new(SessionHarness.RandomScope(), root, keys);

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => cache.WriteAsync(Guid.CreateVersion7(), s_file, cancel.Token)).ConfigureAwait(true);
        }
        finally
        {
            File.Delete(root);
        }
    }

    // A refused access is not an I/O error to the runtime; the clock is the one step of a write a test can make fail so.
    [Fact]
    public async Task AWriteTheSystemRefuses_Succeeds_AndLeavesNoPartialFileBehind()
    {
        string root = System.IO.Directory.CreateTempSubdirectory("nx-cache-").FullName;
        try
        {
            MediaDiskCache cache = new(SessionHarness.RandomScope(), root, time: new RefusingClock());
            Guid id = Guid.CreateVersion7();

            await cache.WriteAsync(id, s_file).ConfigureAwait(true);
            await cache.WhenStartupSweepCompletedAsync().ConfigureAwait(true);

            Assert.False(File.Exists(cache.GetPath(id)));
            Assert.Empty(System.IO.Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        }
        finally
        {
            System.IO.Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task TheTransferService_CompletesTheUpload_TheMessageIsSent_AndADownloadReturnsItsBytes()
    {
        using Broken b = new();
        b.BlockDirectory();
        ISocketSession socket = Substitute.For<ISocketSession>();
        Guid objectId = Guid.CreateVersion7();
        Guid room = Guid.CreateVersion7();
        _ = socket.Storage.RequestObjectUploadAsync(
                Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new ObjectUploadTicketOutcome(OpStatus.Ok, objectId, "https://sidecar.invalid", "ticket", 0));
        _ = socket.Storage.CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = socket.Storage.RequestObjectDownloadAsync(objectId, Arg.Any<CancellationToken>())
            .Returns(new ObjectDownloadTicketOutcome(OpStatus.Ok, objectId, "https://sidecar.invalid", "ticket", "a.txt", "text/plain", s_file.Length, 0));
        _ = socket.Messages.SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendMessageOutcome(OpStatus.Ok, room, Guid.CreateVersion7(), Guid.CreateVersion7(), 3, 1_700_000_000_000));
        using WorkspaceObjectTransferService transfer = new(socket.Storage, b.Client);
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        AttachmentSessionService attachments = new(socket.Messages, socket.ChannelMessages, transfer, new ChannelRoomStore(store), store, new FakeWorkspaceSessionState(), TimeProvider.System);

        ChatMessageItem sent = await attachments.SendAsync(
            room, Guid.CreateVersion7(), new PickedMediaFile { FileName = "a.txt", ContentType = "text/plain", Data = s_file }, string.Empty, null, [], false, default).ConfigureAwait(true);
        byte[]? downloaded = await transfer.DownloadBytesAsync(objectId).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
        _ = await socket.Storage.Received(1).CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(s_file, downloaded);
    }

    // A client over a cache of its own, whose directory or files a test puts something in the way of.
    private sealed class Broken : IDisposable
    {
        public Broken()
        {
            this.Handler = new Sidecar();
            this.Client = new SidecarStorageHttpClient(SessionHarness.RandomScope(), new HttpClient(this.Handler));
            this.Directory = Path.GetDirectoryName(this.Client.Cache.GetPath(Guid.CreateVersion7()))!;
        }

        public Sidecar Handler { get; }

        public SidecarStorageHttpClient Client { get; }

        public string Directory { get; }

        /// <summary>Puts a file where the cache directory belongs.</summary>
        public void BlockDirectory()
        {
            _ = System.IO.Directory.CreateDirectory(Path.GetDirectoryName(this.Directory)!);
            File.WriteAllBytes(this.Directory, []);
        }

        public Task<byte[]?> DownloadAsync(Guid id, CancellationToken ct = default)
            => this.Client.DownloadAsync(id, _ => Task.FromResult<(string, string)?>(("https://sidecar.invalid", "ticket")), ct);

        public void Dispose()
        {
            this.Client.Dispose();
            if (System.IO.Directory.Exists(this.Directory))
            {
                System.IO.Directory.Delete(this.Directory, recursive: true);
            }
            else
            {
                File.Delete(this.Directory);
            }
        }
    }

    private sealed class RefusingClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => throw new UnauthorizedAccessException();
    }

    private sealed class Sidecar : HttpMessageHandler
    {
        /// <summary>Runs while the file itself is on the way.</summary>
        public Action? Transferring { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"url\":\"https://files.invalid/obj\",\"method\":\"PUT\",\"expiresAtUnixMs\":1}", Encoding.UTF8, "application/json"),
                });
            }

            this.Transferring?.Invoke();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(s_file),
            });
        }
    }
}
