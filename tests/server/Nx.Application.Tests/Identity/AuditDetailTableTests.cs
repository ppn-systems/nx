// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Nx.Abstractions.Persistence.Storage;
using Nx.Application.Identity;
using Nx.Application.Identity.DataSubjects;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.StaffRecords;
using Nx.Application.Omnichannel;
using Nx.Application.Storage;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Sessions;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Xunit;

namespace Nx.Application.Tests.Identity;

/// <summary>The text of every audit detail. Old rows keep their JSON, so a text here never changes.</summary>
public sealed class AuditDetailTableTests
{
    private const string A = "0199aaaa-0000-7000-8000-000000000001";
    private const string B = "0199aaaa-0000-7000-8000-000000000002";
    private const string C = "0199aaaa-0000-7000-8000-000000000003";
    private const string D = "0199aaaa-0000-7000-8000-000000000004";

    private static readonly Guid s_a = Guid.Parse(A);
    private static readonly Guid s_b = Guid.Parse(B);
    private static readonly Guid s_c = Guid.Parse(C);
    private static readonly Guid s_d = Guid.Parse(D);

    private static readonly Type[] s_builders =
    [
        .. new[] { typeof(StoreAuditDetail).Assembly, typeof(AuditDetail).Assembly }
            .SelectMany(static assembly => assembly.GetTypes())
            .Where(static type => type.Name.EndsWith("AuditDetail", StringComparison.Ordinal)),
    ];

    // The call as written beside its text: it names the builder in a failure, and tells which builders have a row.
    private static (string Call, string Expected, string Actual) Row(
        string expected,
        string actual,
        [CallerArgumentExpression(nameof(actual))] string call = "")
        => (call, expected, actual);

    private static List<(string Call, string Expected, string Actual)> Rows() =>
    [
        Row("""{"slug":"support-lead","priority":5,"permissions":["a.b","c.d"],"inherits":[]}""", RoleAuditDetail.RoleUpserted("support-lead", 5, ["a.b", "c.d"], [])),
        Row("""{"slug":"support-lead"}""", RoleAuditDetail.RoleDeleted("support-lead")),
        Row("""{"roles":["agent","lead"]}""", RoleAuditDetail.MemberRoles(["agent", "lead"])),
        Row("""{"fields":["email","displayName"]}""", AuditDetail.MemberFields([AuditFieldName.MemberEmail, AuditFieldName.MemberDisplayName])),
        Row("""{"via":"operatorAddOwner"}""", AuditDetail.OwnerAddedByOperator()),
        Row("""{"count":12,"filters":["tag","search"]}""", AuditDetail.CustomerListExported(12, ["tag", "search"])),
        Row("""{"count":2}""", AuditDetail.CustomersImported(2)),
        Row("""{"state":3}""", AuditDetail.AvailabilityState(3)),
        Row("""{"reason":8}""", AuditDetail.SessionEnded(8)),
        Row("""{"before":{},"after":{}}""", AuditDetail.SignInRules(new SignInRules(8, 30, 90, 5), new SignInRules(8, 30, 90, 5))),
        Row("""{"before":{"minPasswordLength":8,"sessionIdleDays":30,"sessionMaxDays":90,"maxDevices":5},"after":{"minPasswordLength":10,"sessionIdleDays":7,"sessionMaxDays":60,"maxDevices":2}}""",
            AuditDetail.SignInRules(new SignInRules(8, 30, 90, 5), new SignInRules(10, 7, 60, 2))),

        Row("""{"pollAct":"vote","conversationId":"0199aaaa-0000-7000-8000-000000000001","requestId":"0199aaaa-0000-7000-8000-000000000002","messageId":"0199aaaa-0000-7000-8000-000000000003","pollLimit":"paused"}""",
            ChannelAuditDetail.ChannelPollAction(1, s_a, s_b, s_c, "paused")),
        Row("""{"pollAct":"end","conversationId":"0199aaaa-0000-7000-8000-000000000001","requestId":"0199aaaa-0000-7000-8000-000000000002"}""",
            ChannelAuditDetail.ChannelPollAction(2, s_a, s_b, null)),
        Row("""{"pollAct":"create","conversationId":"0199aaaa-0000-7000-8000-000000000001","requestId":"0199aaaa-0000-7000-8000-000000000002"}""",
            ChannelAuditDetail.ChannelPollAction(3, s_a, s_b, null)),
        Row("""{"channelKind":1,"warningVersion":4,"channelAccountId":"0199aaaa-0000-7000-8000-000000000001"}""",
            ChannelAuditDetail.ChannelAccountWarning(ChannelKind.ZaloPersonal, 4, s_a)),
        Row("""{"channelKind":2,"warningVersion":4}""", ChannelAuditDetail.ChannelAccountWarning(ChannelKind.FacebookPage, 4, null)),
        Row("""{"channelAccountId":"0199aaaa-0000-7000-8000-000000000001","requestId":"0199aaaa-0000-7000-8000-000000000002"}""",
            ChannelAuditDetail.FriendRequest(s_a, s_b)),
        Row("""{"channelAccountId":"0199aaaa-0000-7000-8000-000000000001","conversationId":"0199aaaa-0000-7000-8000-000000000002","messageId":"0199aaaa-0000-7000-8000-000000000003","requestId":"0199aaaa-0000-7000-8000-000000000004"}""",
            ChannelAuditDetail.FriendInvite(s_a, s_b, s_c, s_d)),
        Row("""{"channelAccountId":"0199aaaa-0000-7000-8000-000000000001","conversationId":"0199aaaa-0000-7000-8000-000000000002","messageId":"0199aaaa-0000-7000-8000-000000000003"}""",
            ChannelAuditDetail.FriendInvite(s_a, s_b, s_c, null)),
        Row("""{"channelAccountId":"0199aaaa-0000-7000-8000-000000000001","refusal":5}""", ChannelAuditDetail.FriendAttemptRefused(s_a, 5)),

        Row("""{"fields":["account"]}""", StaffRecordAuditDetail.StaffFieldsChanged([AuditFieldName.StaffAccount])),
        Row("""{"row":"salary","change":"added"}""", StaffRecordAuditDetail.StaffRowChanged("salary", "added")),
        Row("""{"reminder":"paper","change":"hidden","hiddenUntil":20270101}""", StaffRecordAuditDetail.StaffReminderChanged("paper", 20270101)),
        Row("""{"reminder":"paper","change":"shown"}""", StaffRecordAuditDetail.StaffReminderChanged("paper", 0)),
        Row("""{"value":"idNumber"}""", StaffRecordAuditDetail.StaffValueRevealed("idNumber")),
        Row("""{"leavingDate":20260131,"termMonths":24,"filesContract":2,"filesIdCardFront":1,"filesIdCardBack":1,"filesDegree":1,"filesCv":1,"filesDecision":1,"filesHealthCertificate":1,"filesOther":1}""",
            StaffRecordAuditDetail.StaffRecordDeleted(20260131, 24, [StaffFileKind.Other, StaffFileKind.Contract, StaffFileKind.HealthCertificate, StaffFileKind.Decision, StaffFileKind.Cv, StaffFileKind.Degree, StaffFileKind.IdCardBack, StaffFileKind.IdCardFront, StaffFileKind.Contract])),
        Row("""{"leavingDate":0,"termMonths":0}""", StaffRecordAuditDetail.StaffRecordDeleted(0, 0, [])),
        Row("""{"fileId":"0199aaaa-0000-7000-8000-000000000001","fileKind":5}""", StaffRecordAuditDetail.StaffFile(s_a, StaffFileKind.Cv)),
        Row("""{"fileId":"0199aaaa-0000-7000-8000-000000000001","fields":["kind"],"before":{"fileKind":1},"after":{"fileKind":5}}""",
            StaffRecordAuditDetail.StaffFileChanged(s_a, [AuditFieldName.FileKind], StaffFileKind.Contract, StaffFileKind.Cv)),
        Row("""{"before":0,"after":24}""", StaffRecordAuditDetail.StaffRetentionChanged(0, 24)),

        Row("""{"before":{"storageLimitBytes":0},"after":{"storageLimitBytes":1610612736}}""", FileAuditDetail.StorageLimit(0, 1610612736)),
        Row("""{"sort":1,"count":0,"fromDirect":0}""", FileAuditDetail.FileList(new LibraryListFilter(), 0, 0)),
        Row("""{"sort":2,"placeKind":1,"mediaKind":2,"senderId":"0199aaaa-0000-7000-8000-000000000001","roomId":"0199aaaa-0000-7000-8000-000000000002","roomId":"0199aaaa-0000-7000-8000-000000000003","contactId":"0199aaaa-0000-7000-8000-000000000004","fromUnixMs":1000,"toUnixMs":2000,"minSizeBytes":10,"count":7,"fromDirect":3}""",
            FileAuditDetail.FileList(
                new LibraryListFilter
                {
                    Sort = LibrarySort.Biggest,
                    Place = LibraryPlace.Channel,
                    Kind = LibraryFileKind.Video,
                    SenderId = s_a,
                    RoomId = s_b,
                    ConversationId = s_c,
                    SenderContactId = s_d,
                    FromUtc = DateTimeOffset.FromUnixTimeMilliseconds(1000),
                    ToUtc = DateTimeOffset.FromUnixTimeMilliseconds(2000),
                    MinSizeBytes = 10,
                },
                7,
                3)),
        Row("""{"count":2,"objectIds":["0199aaaa-0000-7000-8000-000000000001","0199aaaa-0000-7000-8000-000000000002"]}""", FileAuditDetail.FileLinks([s_a, s_b])),
        Row("""{"refusedCount":1,"objectIds":["0199aaaa-0000-7000-8000-000000000001"]}""", FileAuditDetail.FileRefused([s_a])),
        Row("""{"objectId":"0199aaaa-0000-7000-8000-000000000001","messageId":"0199aaaa-0000-7000-8000-000000000002","roomId":"0199aaaa-0000-7000-8000-000000000003"}""",
            FileAuditDetail.LibraryFile(s_a, s_b, s_c)),
        Row("""{"objectId":"0199aaaa-0000-7000-8000-000000000001"}""", FileAuditDetail.LibraryFile(s_a, Guid.Empty, Guid.Empty)),
        Row("""{"objectId":"0199aaaa-0000-7000-8000-000000000001","messageId":"0199aaaa-0000-7000-8000-000000000002","roomId":"0199aaaa-0000-7000-8000-000000000003","sizeBytes":99}""",
            FileAuditDetail.FileDeleted(s_a, s_b, s_c, 99)),
        Row("""{"fileLimit":500}""", FileAuditDetail.FileLimitReached(500)),

        Row("""{"kind":2}""", DataSubjectAuditDetail.DataSubjectKind(2)),
        Row("""{"kind":2,"requestId":"0199aaaa-0000-7000-8000-000000000001"}""", DataSubjectAuditDetail.DataSubjectErasureRequest(2, s_a)),
        Row("""{"requestId":"0199aaaa-0000-7000-8000-000000000001"}""", DataSubjectAuditDetail.DataSubjectRequestId(s_a)),
        Row("""{"failure":3}""", AuditDetail.SignInFailed(IdentityAuthFailure.InvalidCredentials)),
        Row("""{"lockoutSeconds":30}""", AuditDetail.SignInLockedOut(TimeSpan.FromSeconds(30.9))),

        Row("""{"kind":2}""", StoreAuditDetail.OrganizationUnitCreated(OrganizationUnitKind.Campus)),
        Row("""{"added":3,"removed":1,"roomAdded":2,"roomRemoved":0}""", StoreAuditDetail.OrganizationUnitMembersChanged(3, 1, 2, 0)),
        Row("""{"owner":1}""", StoreAuditDetail.RoomRole(RoomMemberRole.Owner)),
        Row("""{"owner":0}""", StoreAuditDetail.RoomRole(RoomMemberRole.Member)),
        Row("""{"closed":1}""", StoreAuditDetail.RoomClosed(true)),
        Row("""{"closed":0}""", StoreAuditDetail.RoomClosed(false)),
        Row("""{"count":0,"afterRoomId":null}""", StoreAuditDetail.OverseeRoomsListed(0, default)),
        Row("""{"count":2,"afterRoomId":"0199aaaa-0000-7000-8000-000000000001"}""", StoreAuditDetail.OverseeRoomsListed(2, new RoomId(s_a))),
        Row("""{"beforeSeq":100,"limit":50,"fromSeq":41,"toSeq":99,"count":9}""", StoreAuditDetail.OverseeRoomRead(100, 50, 41, 99, 9)),
        Row("""{"reason":"moderator_remove","roomId":"0199aaaa-0000-7000-8000-000000000001","messageId":"0199aaaa-0000-7000-8000-000000000002"}""",
            StoreAuditDetail.MessageRemovedByModerator(new RoomId(s_a), new MessageId(s_b))),
        Row("""{"channelAccountId":"0199aaaa-0000-7000-8000-000000000001"}""", StoreAuditDetail.ChannelAccount(s_a)),
        Row("""{"channelAccountId":"0199aaaa-0000-7000-8000-000000000001","proxyId":"0199aaaa-0000-7000-8000-000000000002","removed":false}""",
            StoreAuditDetail.ChannelAccountProxy(s_a, s_b, removed: false)),
        Row("""{"channelAccountId":"0199aaaa-0000-7000-8000-000000000001","proxyId":"0199aaaa-0000-7000-8000-000000000002","removed":true}""",
            StoreAuditDetail.ChannelAccountProxy(s_a, s_b, removed: true)),
        Row("""{"proxyId":"0199aaaa-0000-7000-8000-000000000001"}""", StoreAuditDetail.EgressProxy(s_a)),
        Row("""{"survivorId":"0199aaaa-0000-7000-8000-000000000001","mergedIds":["0199aaaa-0000-7000-8000-000000000002","0199aaaa-0000-7000-8000-000000000003"],"conversationCount":4}""",
            StoreAuditDetail.ContactsMerged(s_a, [s_b, s_c], 4)),
    ];

    [Fact]
    public void EveryDetail_KeepsItsText()
        => Assert.All(Rows(), static row => Assert.Equal((row.Call, row.Expected), (row.Call, row.Actual)));

    [Fact]
    public void EveryBuilder_HasARow()
    {
        string[] calls = [.. Rows().Select(static row => row.Call)];
        string[] missing =
        [
            .. s_builders
                .SelectMany(static type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Select(static method => $"{method.DeclaringType!.Name}.{method.Name}(")
                .Where(builder => !calls.Any(call => call.StartsWith(builder, StringComparison.Ordinal))),
        ];

        Assert.True(missing.Length == 0, "Add a row with the text of each of these details: " + string.Join(", ", missing));
    }

    // The audit log compares with this text inside its SQL, out of reach of the builder.
    [Fact]
    public void TheDetailTheAuditLogHides_IsWhatTheBuilderWrites()
    {
        object? hidden = typeof(AuditLogSql).GetField("OnlyTiesAnAccount", BindingFlags.NonPublic | BindingFlags.Static)?.GetRawConstantValue();

        Assert.Equal($"'{StaffRecordAuditDetail.StaffFieldsChanged([AuditFieldName.StaffAccount])}'::jsonb", hidden);
    }

    [Fact]
    public void EveryKey_IsWrittenByABuilder_AndEveryWrittenKeyIsAConstant()
    {
        HashSet<string> written = new(StringComparer.Ordinal);
        foreach ((string _, string _, string actual) in Rows())
        {
            using JsonDocument detail = JsonDocument.Parse(actual);
            AddKeys(written, detail.RootElement);
        }

        HashSet<string> constants = new(
            typeof(AuditDetailKeys)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Select(static field => (string)field.GetRawConstantValue()!),
            StringComparer.Ordinal);

        Assert.Empty(constants.Except(written));
        Assert.Empty(written.Except(constants));
    }

    private static void AddKeys(HashSet<string> keys, JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            _ = keys.Add(property.Name);
            AddKeys(keys, property.Value);
        }
    }
}
