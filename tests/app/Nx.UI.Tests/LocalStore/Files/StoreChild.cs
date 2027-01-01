// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Storage.LocalStore;

namespace Nx.UI.Tests.LocalStore.Files;

/// <summary>
/// This test assembly started as its own process: another writer of a store, which a test can kill. The test runner does
/// not use this entry point.
/// </summary>
internal static class StoreChild
{
    public const string Hold = "--hold-store";
    public const string Write = "--write-store";
    public const string Remove = "--remove-from-store";
    public const string Ready = "ready";
    public const string RemovedText = "invented text that was removed";

    public static async Task<int> Main(string[] args)
    {
        if (args is not [string mode, string folder])
        {
            return 0;
        }

        using StreamReader input = new(Console.OpenStandardInput());
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore
            .OpenAsync(StoreFolder.Scope, folder, databaseKey: mode == Remove ? null : StoreFolder.Key).ConfigureAwait(false);
        await using (store.ConfigureAwait(false))
        {
            if (mode == Write)
            {
                // Each line is said only after the store has acknowledged the write, and the next round waits for an answer, so
                // the writes the test counts on are the newest ones when it kills this process.
                for (int n = 1; ; n++)
                {
                    await store.UpsertMessagesAsync(StoreFolder.Room, [StoreFolder.Message(n, "m" + n)]).ConfigureAwait(false);
                    await store.SaveDraftAsync(StoreFolder.Room, new("draft " + n.ToString(CultureInfo.InvariantCulture), null, ComposerMode.PublicReply)).ConfigureAwait(false);
                    await store.SaveKeptMessageAsync(StoreFolder.Kept(StoreFolder.Id(n), "kept " + n.ToString(CultureInfo.InvariantCulture))).ConfigureAwait(false);
                    await Console.Out.WriteLineAsync(n.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                    _ = await input.ReadLineAsync().ConfigureAwait(false);
                }
            }

            if (mode == Remove)
            {
                await store.UpsertMessagesAsync(StoreFolder.Room, [StoreFolder.Message(1, RemovedText)]).ConfigureAwait(false);
                await store.DeleteMessageAsync(StoreFolder.Room, StoreFolder.Id(1)).ConfigureAwait(false);
            }

            await Console.Out.WriteLineAsync(Ready).ConfigureAwait(false);
            _ = await input.ReadLineAsync().ConfigureAwait(false);
        }

        return 0;
    }

    public static Process Start(string mode, string folder)
    {
        // The host that runs these tests, so that the child is of the same architecture.
        string root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        ProcessStartInfo start = new(Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"))
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(typeof(StoreChild).Assembly.Location);
        start.ArgumentList.Add(mode);
        start.ArgumentList.Add(folder);
        return Process.Start(start)!;
    }
}
