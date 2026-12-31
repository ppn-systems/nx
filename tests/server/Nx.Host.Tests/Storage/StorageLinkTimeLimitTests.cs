// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Packets;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Handlers.Identity;
using Nx.Handlers.Storage;
using Nx.Infrastructure.Storage;
using Xunit;

namespace Nx.Host.Tests.Storage;

/// <summary>A sidecar that does not answer must end as an answer of the server, not as the handler's own time limit.</summary>
public sealed class StorageLinkTimeLimitTests
{
    [Theory]
    [InlineData(typeof(StorageHandlers), nameof(StorageHandlers.HandleRequestObjectUploadLinkAsync))]
    [InlineData(typeof(StorageHandlers), nameof(StorageHandlers.HandleRequestObjectDownloadLinkAsync))]
    [InlineData(typeof(StaffFileHandlers), nameof(StaffFileHandlers.HandleRequestStaffFileUploadAsync))]
    [InlineData(typeof(StaffFileHandlers), nameof(StaffFileHandlers.HandleOpenStaffFileAsync))]
    [InlineData(typeof(StaffFileHandlers), nameof(StaffFileHandlers.HandleDownloadStaffFileAsync))]
    public async Task SilentSidecar_GivesNoLink_ASecondBeforeTheHandlerEnds(Type handlers, string handler)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        int handlerLimit = handlers.GetMethod(handler)!.GetCustomAttribute<PacketTimeoutAttribute>()!.TimeoutMilliseconds;
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero));
        using SilentSidecar sidecar = new();
        using HttpClient http = new(sidecar);
        SidecarStoredObjectWriter writer = new(http, "http://sidecar:8080", new HmacKeccakStorageTicketSigner("unit-test-storage-secret-key-2026"), time);
        StoragePresignTicket ticket = new()
        {
            Method = StoragePresignMethod.Put,
            OrganizationId = OrganizationId.NewVersion7(),
            ObjectId = StorageObjectId.NewVersion7(),
            ObjectKey = "k",
            ContentType = "image/png",
            SizeBytes = 1,
            ExpiresAtUnixMs = time.GetUtcNow().AddMinutes(5).ToUnixTimeMilliseconds(),
        };

        Task<StorageLink?> issued = writer.IssueAsync(ticket, CancellationToken.None);
        await sidecar.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        Assert.False(issued.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(handlerLimit - 1000));

        Assert.Null(await issued.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
    }

    private sealed class SilentSidecar : HttpMessageHandler
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _ = this.Reached.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
