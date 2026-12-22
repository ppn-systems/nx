// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Internal;

internal static class StorageWireMapper
{
    public static RequestObjectUploadCommand ToUploadCommand(RequestObjectUpload packet)
        => new()
        {
            Purpose = packet.Purpose,
            RoomId = packet.RoomId == Guid.Empty ? null : new RoomId(packet.RoomId),
            OriginalFileName = packet.OriginalFileName,
            ContentType = packet.ContentType,
            SizeBytes = packet.SizeBytes,
            ImageWidth = packet.ImageWidth,
            ImageHeight = packet.ImageHeight,
        };
}
