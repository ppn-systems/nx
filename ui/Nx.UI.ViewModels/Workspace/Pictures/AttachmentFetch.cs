// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Fetches the bytes of an attachment that is about to be saved or copied, or says why there are none.</summary>
internal static class AttachmentFetch
{
    /// <summary>
    /// Runs <paramref name="download"/>. <c>Bytes</c> is <see langword="null"/> exactly when there is nothing real to
    /// write, and <c>Failure</c> then holds the text for the member. An empty answer counts only for an attachment
    /// whose known size is 0.
    /// </summary>
    internal static async Task<(byte[]? Bytes, string Failure)> RunAsync(
        Func<Task<byte[]?>> download,
        long knownSizeBytes,
        IWorkspaceSession session,
        LocalizationService loc)
    {
        try
        {
            byte[]? bytes = await download().ConfigureAwait(true);
            if (bytes is { Length: > 0 } || (bytes is not null && knownSizeBytes == 0))
            {
                return (bytes, string.Empty);
            }

            // The port answers "no bytes" for a refusal and for a removed object alike.
            // A session without the connection capability counts as connected.
            return (null, session is ISessionConnectionWorkspaceSession { ConnectionState: not WorkspaceConnectionState.Connected }
                ? loc.AttachmentNoConnectionNotice
                : loc.AttachmentUnavailableNotice);
        }
        catch (Exception ex) when (SaveCall.IsFailure(ex))
        {
            SaveCall.Record(ex);
            bool noAnswer = ex is TimeoutException or SocketException or IOException or HttpRequestException or OperationCanceledException;
            return (null, noAnswer ? loc.AttachmentNoConnectionNotice : loc.ActionFailedNotice);
        }
    }
}
