// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore.Files;

/// <summary>The store of one account in a folder of its own, with invented rows.</summary>
internal sealed class StoreFolder : IDisposable
{
    public const string Scope = "0123456789abcdef";
    public const string Draft = "invented draft";
    public const string Unsent = "invented unsent message";

    public static readonly Guid Room = Guid.Parse("01930000-0000-7000-8000-00000000f001");

    private readonly TempFolder _temp = new("nx-files-");

    public string Root => _temp.Path;

    public string Path_ => System.IO.Path.Combine(_temp.Path, "store-1");

    public static byte[] Key => [.. Enumerable.Range(1, 32).Select(static n => (byte)n)];

    public void Dispose() => _temp.Dispose();

    public Task<DiskLocalWorkspaceStore> OpenAsync(byte[]? key, TimeProvider? time = null)
        => DiskLocalWorkspaceStore.OpenAsync(Scope, this.Path_, time, key);

    public Task<DiskLocalWorkspaceStore> OpenAsync(byte[]? key, LocalStoreSettings settings)
        => DiskLocalWorkspaceStore.OpenAsync(Scope, this.Path_, key, mediaDirectory: null, settings);

    /// <summary>Opens, writes <paramref name="messages"/> messages, a draft and a kept message, and closes.</summary>
    public async Task SeedAsync(byte[]? key, int messages = 200)
    {
        DiskLocalWorkspaceStore store = await this.OpenAsync(key).ConfigureAwait(false);
        await using (store.ConfigureAwait(false))
        {
            await FillAsync(store, messages).ConfigureAwait(false);
        }
    }

    public static async Task FillAsync(ILocalWorkspaceStore store, int messages)
    {
        await store.UpsertMessagesAsync(Room, [.. Enumerable.Range(1, messages).Select(static n => Message(n, "m" + n))]).ConfigureAwait(false);
        await store.SaveDraftAsync(Room, new RoomDraftState(Draft, null, ComposerMode.PublicReply)).ConfigureAwait(false);
        await store.SaveKeptMessageAsync(Kept(Guid.CreateVersion7(), Unsent)).ConfigureAwait(false);
    }

    public static StoredMessage Message(int seq, string body)
        => new(
            new ChatMessageItem
            {
                MessageId = Id(seq),
                RoomId = Room,
                RoomSeq = seq,
                SenderId = Guid.Parse("01930000-0000-7000-8000-00000000f002"),
                SenderName = "An",
                Body = body,
                CreatedAtUtc = DateTimeOffset.UnixEpoch,
            },
            seq);

    public static Guid Id(int seq) => Guid.Parse($"01930000-0000-7000-8000-{seq:x12}");

    public static KeptMessage Kept(Guid client, string body)
        => new(
            new OutgoingMessage(Room, client, body)
            {
                File = new PickedMediaFile { FileName = "a.bin", ContentType = "application/octet-stream", Data = [1, 2, 3] },
            },
            new ChatMessageItem { MessageId = client, RoomId = Room, RoomSeq = 0, SenderId = Guid.CreateVersion7(), SenderName = "An", Body = body, CreatedAtUtc = DateTimeOffset.UnixEpoch },
            1);

    public static async Task AssertDraftAndUnsentAsync(ILocalWorkspaceStore store)
    {
        Assert.Equal(Draft, (await store.LoadDraftsAsync().ConfigureAwait(false))[Room].Text);
        KeptMessage kept = Assert.Single(await store.LoadKeptMessagesAsync().ConfigureAwait(false));
        Assert.Equal(Unsent, kept.Message.Body);
        Assert.Equal([1, 2, 3], kept.Message.File!.Data);
    }

    /// <summary>The files and folders beside and including the store.</summary>
    public string[] Entries() => [.. Directory.GetFileSystemEntries(this.Root).Select(static p => System.IO.Path.GetFileName(p)).Order(StringComparer.Ordinal)];

    public static async Task<bool> AnyFileHoldsAsync(string folder, string text)
    {
        byte[] needle = Encoding.UTF8.GetBytes(text);
        // The lock file is empty, and an open store holds it alone.
        foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(static f => System.IO.Path.GetFileName(f) != "db.lock"))
        {
            // Shared for writing and deleting: the store may have the file open.
            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using MemoryStream bytes = new();
            await stream.CopyToAsync(bytes).ConfigureAwait(false);
            if (bytes.ToArray().AsSpan().IndexOf(needle) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Waits for work the store does by itself.</summary>
    public static async Task UntilAsync(Func<bool> done)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The store did not get there.");
            await Task.Delay(10).ConfigureAwait(false);
        }
    }
}
