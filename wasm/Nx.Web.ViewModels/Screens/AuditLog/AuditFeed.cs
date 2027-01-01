// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>
/// The pages of one set of filters, newest first. The server filters by one action at a time, so a question over
/// several actions keeps one keyset stream per action and merges them in the server's order (entry id, descending).
/// A row is added only while every unfinished stream has a buffered entry, so no later answer can belong above it.
/// </summary>
internal sealed class AuditFeed
{
    private readonly AuditLogFilter _filter;
    private readonly Stream[] _streams;
    private readonly List<AuditRow> _rows = [];
    private int _wanted;

    public AuditFeed(AuditLogFilter filter, IReadOnlyList<AuditAction> actions)
    {
        _filter = filter;
        _streams = new Stream[actions.Count];
        for (int i = 0; i < _streams.Length; i++)
        {
            _streams[i] = new Stream(actions[i]);
        }

        _wanted = filter.Limit;
    }

    public IReadOnlyList<AuditRow> Rows => _rows;

    /// <summary>Gets a value indicating whether older rows than the shown ones may exist.</summary>
    public bool HasMore => Array.Exists(_streams, static s => s.Buffer.Count > 0 || !s.Done);

    /// <summary>Gets or sets a value indicating whether newer filters replaced this feed, so it asks for nothing more.</summary>
    public bool IsAbandoned { get; set; }

    /// <summary>Asks for one more page on the next load.</summary>
    public void WantNextPage() => _wanted = _rows.Count + _filter.Limit;

    /// <summary>
    /// Loads up to the wanted row count, asking each stream at most once, so one call costs at most one request per
    /// action. A refusal or a failure keeps the rows already added; calling again asks only for what is missing.
    /// </summary>
    public async Task<OpStatus> LoadAsync(IComplianceSocketClient client, CancellationToken ct)
    {
        bool[] asked = new bool[_streams.Length];
        while (_rows.Count < _wanted)
        {
            Stream? newest = null;
            for (int i = 0; i < _streams.Length; i++)
            {
                Stream stream = _streams[i];
                if (stream.Buffer.Count == 0 && !stream.Done)
                {
                    if (asked[i] || this.IsAbandoned)
                    {
                        return OpStatus.Ok;
                    }

                    asked[i] = true;
                    (OpStatus status, IReadOnlyList<AuditEntrySnapshot> entries, bool hasMore) = await client
                        .ListAuditLogAsync(_filter with { Action = stream.Action, BeforeId = stream.BeforeId }, ct)
                        .ConfigureAwait(false);
                    if (status != OpStatus.Ok)
                    {
                        return status;
                    }

                    foreach (AuditEntrySnapshot entry in entries)
                    {
                        stream.Buffer.Enqueue(entry);
                        stream.BeforeId = entry.Id;
                    }

                    stream.Done = !hasMore || entries.Count == 0;
                }

                if (stream.Buffer.Count > 0 && (newest is null || stream.Buffer.Peek().Id.CompareTo(newest.Buffer.Peek().Id) > 0))
                {
                    newest = stream;
                }
            }

            if (newest is null)
            {
                break;
            }

            _rows.Add(new AuditRow(newest.Buffer.Dequeue()));
        }

        return OpStatus.Ok;
    }

    private sealed class Stream(AuditAction action)
    {
        public AuditAction Action { get; } = action;

        public Queue<AuditEntrySnapshot> Buffer { get; } = new();

        public Guid BeforeId { get; set; }

        public bool Done { get; set; }
    }
}
