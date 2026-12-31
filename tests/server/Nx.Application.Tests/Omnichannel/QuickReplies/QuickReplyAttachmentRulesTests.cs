// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Storage;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.QuickReplies;

public sealed class QuickReplyAttachmentRulesTests
{
    private static readonly MemberId s_caller = MemberId.NewVersion7();

    [Fact]
    public void IsAttachableStoredObject_DecisionTable()
    {
        Assert.False(QuickReplyRules.IsAttachableStoredObject(Stored(StorageObjectPurpose.OmniMedia, "image/png", false, null, StorageObjectStatus.Committed), s_caller, true));
        Assert.False(QuickReplyRules.IsAttachableStoredObject(Stored(StorageObjectPurpose.ChatAttachment, "image/png", false, null, StorageObjectStatus.Pending), s_caller, true));
        Assert.False(QuickReplyRules.IsAttachableStoredObject(Stored(StorageObjectPurpose.ChatAttachment, "application/pdf", false, null, StorageObjectStatus.Committed), s_caller, true));
        Assert.True(QuickReplyRules.IsAttachableStoredObject(Stored(StorageObjectPurpose.ChatAttachment, "image/png", false, null, StorageObjectStatus.Committed), s_caller, false));
        Assert.False(QuickReplyRules.IsAttachableStoredObject(Stored(StorageObjectPurpose.ChatAttachment, "image/png", true, null, StorageObjectStatus.Committed), s_caller, false));
        Assert.True(QuickReplyRules.IsAttachableStoredObject(Stored(StorageObjectPurpose.ChatAttachment, "image/png", true, null, StorageObjectStatus.Committed), s_caller, true));
        Assert.False(QuickReplyRules.IsAttachableStoredObject(Stored(StorageObjectPurpose.ChatAttachment, "image/png", false, new RoomId(System.Guid.CreateVersion7()), StorageObjectStatus.Committed), s_caller, false));
    }

    private static StorageObjectRecord Stored(StorageObjectPurpose purpose, string contentType, bool other, RoomId? room, StorageObjectStatus status)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = StorageObjectId.NewVersion7(),
            UploaderId = other ? MemberId.NewVersion7() : s_caller,
            RoomId = room,
            Purpose = purpose,
            ObjectKey = "k",
            OriginalFileName = "f",
            ContentType = contentType,
            Status = status,
        };
}
