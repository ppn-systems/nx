// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>Decision table of the pure <see cref="AttachmentForwardPolicy"/>.</summary>
public sealed class AttachmentForwardPolicyTests
{
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();
    private static readonly RoomId s_source = RoomId.NewVersion7();
    private static readonly RoomId s_destination = RoomId.NewVersion7();

    public static TheoryData<AttachmentForwardDecision, string, bool, bool, bool, bool> Table()
    {
        TheoryData<AttachmentForwardDecision, string, bool, bool, bool, bool> data = [];
        data.Add(AttachmentForwardDecision.Allowed, "committed", true, true, false, false);
        data.Add(AttachmentForwardDecision.NotAForward, "destination", false, false, true, false);
        data.Add(AttachmentForwardDecision.Allowed, "destination", true, true, false, true);
        data.Add(AttachmentForwardDecision.SourceSharingBlocked, "destination", true, true, true, true);
        data.Add(AttachmentForwardDecision.ObjectUnavailable, "none", true, true, false, false);
        data.Add(AttachmentForwardDecision.ObjectUnavailable, "pending", true, true, false, false);
        data.Add(AttachmentForwardDecision.ObjectUnavailable, "recalled", true, true, false, false);
        data.Add(AttachmentForwardDecision.ObjectUnavailable, "pendingdelete", true, true, false, false);
        data.Add(AttachmentForwardDecision.ObjectUnavailable, "noroom", true, true, false, false);
        data.Add(AttachmentForwardDecision.WrongPurpose, "omni", true, true, false, false);
        data.Add(AttachmentForwardDecision.SourceRoomUnavailable, "committed", false, false, false, false);
        data.Add(AttachmentForwardDecision.SourceNotMember, "committed", true, false, false, false);
        data.Add(AttachmentForwardDecision.SourceSharingBlocked, "committed", true, true, true, false);
        // Precedence rows: the first failing rule wins.
        data.Add(AttachmentForwardDecision.ObjectUnavailable, "recalled", true, true, true, false);
        data.Add(AttachmentForwardDecision.SourceNotMember, "committed", true, false, true, false);
        data.Add(AttachmentForwardDecision.WrongPurpose, "omni", true, false, true, false);
        data.Add(AttachmentForwardDecision.SourceRoomUnavailable, "committed", false, false, true, false);
        return data;
    }

    [Theory]
    [MemberData(nameof(Table))]
    public void Evaluate_DecisionTable_ReturnsExpectedDecision(
        AttachmentForwardDecision expected,
        string objectKind,
        bool sourceFound,
        bool member,
        bool blocked,
        bool referenced)
        => Assert.Equal(expected, AttachmentForwardPolicy.Evaluate(new AttachmentForwardFacts(s_organization, FromKind(objectKind), s_destination, sourceFound, member, blocked, referenced)));

    [Fact]
    public void Evaluate_ObjectInOtherOrganization_IsObjectUnavailable()
    {
        StorageObjectRecord other = Obj() with { OrganizationId = OrganizationId.NewVersion7() };

        Assert.Equal(
            AttachmentForwardDecision.ObjectUnavailable,
            AttachmentForwardPolicy.Evaluate(new AttachmentForwardFacts(s_organization, other, s_destination, true, true, false, false)));
    }

    [Fact]
    public void Evaluate_SameRoom_IsNotAForward()
        => Assert.Equal(
            AttachmentForwardDecision.NotAForward,
            AttachmentForwardPolicy.Evaluate(new AttachmentForwardFacts(s_organization, Obj(room: s_destination), s_destination, false, false, true, false)));

    private static StorageObjectRecord? FromKind(string kind) => kind switch
    {
        "none" => null,
        "destination" => Obj(room: s_destination),
        "pending" => Obj(status: StorageObjectStatus.Pending),
        "recalled" => Obj(status: StorageObjectStatus.Recalled),
        "pendingdelete" => Obj(status: StorageObjectStatus.PendingDelete),
        "noroom" => Obj(noRoom: true),
        "omni" => Obj(purpose: StorageObjectPurpose.OmniMedia),
        _ => Obj(),
    };

    private static StorageObjectRecord Obj(
        RoomId? room = default, bool noRoom = false,
        StorageObjectStatus status = StorageObjectStatus.Committed,
        StorageObjectPurpose purpose = StorageObjectPurpose.ChatAttachment)
        => new()
        {
            OrganizationId = s_organization,
            Id = StorageObjectId.NewVersion7(),
            UploaderId = MemberId.NewVersion7(),
            RoomId = noRoom ? null : room ?? s_source,
            Purpose = purpose,
            ObjectKey = "k",
            OriginalFileName = "f.pdf",
            ContentType = "application/pdf",
            SizeBytes = 1,
            Status = status,
        };
}
