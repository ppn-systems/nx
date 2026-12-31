// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Contacts;

namespace Nx.UI.Storage.LocalStore;

/// <content>Member names.</content>
public sealed partial class SqliteLocalWorkspaceStore
{
    /// <inheritdoc />
    public Task<IReadOnlyList<MemberNameEntry>> LoadMemberNamesAsync(CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyList<MemberNameEntry>>(async workerCt =>
        {
            List<MemberNameEntry> result = [];
            using SqliteCommand cmd = this.Command("SELECT member_id, display_name, is_erased FROM member_names");
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                if (Guid.TryParse(reader.GetString(0), out Guid memberId))
                {
                    result.Add(new MemberNameEntry(memberId, reader.GetString(1), reader.GetInt64(2) != 0));
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task SaveMemberNamesAsync(IReadOnlyList<MemberNameEntry> names, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(names);
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            using SqliteCommand upsert = this.Command(
                "INSERT INTO member_names(member_id, display_name, is_erased) VALUES($member, $name, $erased) " +
                "ON CONFLICT(member_id) DO UPDATE SET display_name = excluded.display_name, is_erased = excluded.is_erased " +
                "WHERE member_names.is_erased = 0 OR excluded.is_erased = 1",
                tx);
            SqliteParameter member = upsert.Parameters.Add("$member", SqliteType.Text);
            SqliteParameter name = upsert.Parameters.Add("$name", SqliteType.Text);
            SqliteParameter erased = upsert.Parameters.Add("$erased", SqliteType.Integer);
            foreach (MemberNameEntry entry in names)
            {
                member.Value = Id(entry.MemberId);
                name.Value = entry.DisplayName;
                erased.Value = entry.IsErased ? 1 : 0;
                _ = await upsert.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
                if (entry.IsErased)
                {
                    await this.ScrubNameAsync(entry.MemberId, tx, workerCt).ConfigureAwait(false);
                }
            }

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    // Every other stored place that holds a member's name, in the transaction that records the erasure.
    private async Task ScrubNameAsync(Guid memberId, SqliteTransaction tx, CancellationToken ct)
    {
        string[] statements =
        [
            "UPDATE members SET payload = json_set(payload, '$.DisplayName', '') WHERE member_id = $member",
            "UPDATE messages SET payload = json_set(payload, '$.SenderName', '') WHERE json_extract(payload, '$.SenderId') = $member",
            "UPDATE rooms SET payload = json_set(payload, '$.AssigneeName', '') " +
            "WHERE EXISTS (SELECT 1 FROM json_each(rooms.payload, '$.AssigneeMemberIds') WHERE value = $member)",
            "UPDATE rooms SET payload = json_set(payload, '$.Title', '') WHERE json_extract(payload, '$.PeerMemberId') = $member",
        ];
        foreach (string statement in statements)
        {
            using SqliteCommand scrub = this.Command(statement, tx);
            _ = scrub.Parameters.AddWithValue("$member", Id(memberId));
            _ = await scrub.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }
}
