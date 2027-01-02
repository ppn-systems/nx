// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nx.Application.Storage;
using Nx.Host.Configuration;
using Nx.Host.Internal;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Storage;

namespace Nx.Host.Composition;

/// <summary>Composes the storage ticket signer, stored-object client, storage service, staff file transfer and object writer.</summary>
internal static class StorageComposition
{
    private static readonly Action<ILogger, Exception?> s_storageVerificationOff = LoggerMessage.Define(
        LogLevel.Information,
        new EventId(2232, "StorageVerificationOff"),
        "NX_SIDECAR_INTERNAL_URL is not set in Development: uploads are completed without verification, abandoned uploads are not swept and queued object deletions are deferred.");

    /// <summary>Creates the storage collaborators; <paramref name="sidecarHttp"/> stays owned and disposed by the caller.</summary>
    /// <param name="options">The host options.</param>
    /// <param name="stores">The composed stores.</param>
    /// <param name="sidecarHttp">The HTTP client used to reach the sidecar.</param>
    /// <param name="logger">The host logger.</param>
    /// <returns>The storage collaborators.</returns>
    internal static StorageServices Create(HostOptions options, PostgresStores stores, System.Net.Http.HttpClient sidecarHttp, ILogger logger)
    {
        string storageSecret = options.StorageTicketSecret
            ?? (string.Equals(options.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase)
                ? HmacKeccakStorageTicketSigner.DeriveDevelopmentDefaultSecret()
                : string.Empty);
        HmacKeccakStorageTicketSigner? storageSigner = string.IsNullOrWhiteSpace(storageSecret)
            ? null
            : new HmacKeccakStorageTicketSigner(storageSecret);
        Nx.Abstractions.Storage.IStoredObjectClient? storageObjectClient = storageSigner is null
            ? null
            : !string.IsNullOrWhiteSpace(options.SidecarInternalUrl)
                ? new SidecarStoredObjectClient(sidecarHttp, options.SidecarInternalUrl, storageSigner, TimeProvider.System)
                : PostgresRuntimeRoleGuard.IsDevelopment(options.EnvironmentName) ? null : new UnavailableStoredObjectClient();
        if (storageObjectClient is UnavailableStoredObjectClient || storageSigner is null)
        {
            logger.StorageVerificationUnconfigured();
        }
        else if (storageObjectClient is null)
        {
            s_storageVerificationOff(logger, null);
        }

        SidecarStoredObjectWriter? sidecarWriter = storageSigner is not null && !string.IsNullOrWhiteSpace(options.SidecarInternalUrl)
            ? new SidecarStoredObjectWriter(sidecarHttp, options.SidecarInternalUrl, storageSigner, TimeProvider.System)
            : null;
        StorageQuota quota = new(stores.StorageUsage, TimeProvider.System, options.StorageCeilingBytes);
        Nx.Abstractions.Storage.IStorageService storageService = storageSigner is null
            ? new UnavailableStorageService()
            : new StorageService(
                stores.StorageObjects,
                stores.Chat.Rooms,
                stores.Chat.RoomAccess,
                stores.Members,
                storageSigner,
                TimeProvider.System,
                options.SidecarPublicUrl,
                OmnichannelComposition.CreateMediaAccess(stores.Omnichannel, stores.Routing),
                storageObjectClient,
                quota,
                sidecarWriter);
        Nx.Abstractions.Storage.IStaffFileTransfer staffFiles = storageSigner is null
            ? new UnavailableStaffFileTransfer()
            : new StaffFileTransfer(stores.StorageObjects, stores.Members, TimeProvider.System, storageObjectClient, quota, sidecarWriter);
        Nx.Abstractions.Storage.IStoredObjectWriter storageWriter = sidecarWriter is null
            ? new UnavailableStoredObjectWriter()
            : sidecarWriter;
        StorageUsageService usage = new(stores.StorageUsage, quota, TimeProvider.System);
        FileLibraryService library = new(stores.Library, sidecarWriter, TimeProvider.System);
        return new StorageServices
        {
            ObjectClient = storageObjectClient,
            Service = storageService,
            StaffFiles = staffFiles,
            Usage = usage,
            Library = library,
            ForgetFigures = organizationId =>
            {
                usage.Forget(organizationId);
                library.Forget(organizationId);
            },
            Writer = storageWriter,
        };
    }
}
