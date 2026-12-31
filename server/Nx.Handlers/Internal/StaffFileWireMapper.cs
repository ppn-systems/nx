// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Contracts.Storage;

namespace Nx.Handlers.Internal;

/// <summary>Fills the staff file replies. Every field is set on every path; replies come from a pool.</summary>
internal static class StaffFileWireMapper
{
    public static StaffFileCompletion ToCommand(CompleteStaffFileUpload packet)
        => new(packet.RecordId, packet.ObjectId, packet.Kind, packet.Name, packet.ContractRowId, packet.EventRowId);

    public static StaffFileChangeCommand ToCommand(ChangeStaffFile packet)
        => new(packet.FileId, packet.Version, packet.Kind, packet.Name, packet.ContractRowId, packet.EventRowId);

    public static void Fill(ListStaffFilesReply reply, StaffFileListOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.StoreEncrypts = outcome.StoreEncrypts;
        reply.Files =
        [
            .. outcome.Files.Select(static row => new StaffFileWire
            {
                FileId = row.File.Id,
                Kind = row.File.Kind,
                Name = row.File.Name,
                ContentType = row.ContentType,
                SizeBytes = row.SizeBytes,
                CreatedAtUnixMs = row.File.CreatedAt.ToUnixTimeMilliseconds(),
                UploaderName = row.UploaderName,
                ContractRowId = row.File.ContractRowId ?? Guid.Empty,
                EventRowId = row.File.EventRowId ?? Guid.Empty,
                Version = row.File.Version,
            }),
        ];
    }

    public static void Fill(RequestStaffFileUploadReply reply, RequestObjectUploadLinkOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.ObjectId = outcome.ObjectId.Value;
        reply.Url = outcome.Link?.Url ?? string.Empty;
        reply.ContentType = outcome.ContentType;
        reply.Headers = outcome.Link is null
            ? []
            : [.. outcome.Link.Headers.Select(static h => new StorageLinkHeaderWire { Name = h.Key, Value = h.Value })];
    }

    public static void Fill(CompleteStaffFileUploadReply reply, OpStatus status, Guid fileId)
    {
        reply.Status = status;
        reply.FileId = fileId;
    }

    public static void Fill(OpenStaffFileReply reply, StaffFileLinkOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Url = outcome.Url;
    }

    public static void Fill(DownloadStaffFileReply reply, StaffFileLinkOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Url = outcome.Url;
    }
}
