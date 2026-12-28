// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Tests.Updates;

/// <summary>Serves one payload in small pieces, honouring <c>Range</c>, and can drop the connection after 1000 bytes.</summary>
internal sealed class ArtifactServer(byte[] payload) : HttpMessageHandler
{
    public List<long?> RangeStarts { get; } = [];

    public bool IgnoreRange { get; init; }

    public int FailuresLeft { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        long? from = request.Headers.Range?.Ranges.First().From;
        this.RangeStarts.Add(from);
        bool partial = from is not null && !this.IgnoreRange;
        int start = partial ? (int)from!.Value : 0;
        bool fail = this.FailuresLeft > 0;
        if (fail)
        {
            this.FailuresLeft--;
        }

        return Task.FromResult(new HttpResponseMessage(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
        {
            Content = new StreamContent(new PieceStream(payload[start..], fail ? 1000 : int.MaxValue)),
        });
    }

    private sealed class PieceStream(byte[] bytes, int failAfter) : MemoryStream(bytes, writable: false)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (this.Position >= failAfter)
            {
                return ValueTask.FromException<int>(new IOException("Connection reset."));
            }

            int piece = Math.Min(500, Math.Min(buffer.Length, failAfter - (int)this.Position));
            return ValueTask.FromResult(this.Read(buffer.Span[..piece]));
        }
    }
}
