// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using Nalix.Database.Abstractions.Exceptions;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>Deletion of expired messages.</content>
public sealed partial class DiskLocalWorkspaceStore
{
    private const int PurgeBatchSize = 5000;
    private static readonly TimeSpan s_purgeInterval = TimeSpan.FromMinutes(15);

    private void PurgeIfDue()
    {
        if (_time.GetUtcNow().ToUnixTimeMilliseconds() >= _nextPurgeAtUnixMs)
        {
            this.PurgeNow();
        }
    }

    // One batch of expired messages and their saved paths, by the rule LoadMessagesAsync hides rows with. Files and
    // cursors stay. A failure never fails the caller, whose write is committed.
    private void PurgeNow()
    {
        DateTimeOffset now = _time.GetUtcNow();
        long nowMs = now.ToUnixTimeMilliseconds();
        try
        {
            List<Guid> expired = this.Read(s =>
            {
                List<Guid> ids = [];
                foreach (MessageRow row in s.Table<Guid, MessageRow>().WhereRange(MessageRow.IndexByExpiry, long.MinValue, nowMs, true, true))
                {
                    ids.Add(row.Id);
                    if (ids.Count == PurgeBatchSize)
                    {
                        break;
                    }
                }

                return ids;
            });
            if (expired.Count > 0)
            {
                this.Write(w =>
                {
                    foreach (Guid messageId in expired)
                    {
                        _ = w.Delete<SavedPathRow>(messageId);
                        _ = w.Delete<MessageRow>(messageId);
                    }

                    w.NoteRemoval();
                });
            }

            this.ScrubExpiredRooms(this.ReadRooms(), now);
            _nextPurgeAtUnixMs = expired.Count >= PurgeBatchSize ? nowMs : nowMs + (long)s_purgeInterval.TotalMilliseconds;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DatabaseException or InvalidOperationException)
        {
            this.NoteFailure(ex);
        }
    }
}
