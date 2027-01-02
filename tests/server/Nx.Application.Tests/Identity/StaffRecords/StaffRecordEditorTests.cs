// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.StaffRecords;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;
using Xunit;

namespace Nx.Application.Tests.Identity.StaffRecords;

/// <summary>The rules of a write, a reveal and a join of staff records, without a database.</summary>
public sealed class StaffRecordEditorTests
{
    private static readonly DateTimeOffset s_now = new(2027, 1, 2, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("read")]
    [InlineData("manage")]
    public async Task AChangeWithoutTheRight_IsRefusedBeforeTheStoreIsAsked(string nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        IStaffRecordStore store = Substitute.For<IStaffRecordStore>();

        OpStatus status = await Service(store).WriteAsync(Caller(nodes), Guid.CreateVersion7(), 1, new SetStaffAccountCommand(Guid.Empty)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(store.ReceivedCalls());
    }

    [Theory]
    [InlineData("read,manage")]
    [InlineData("reveal")]
    public async Task ARevealWithoutTheRight_IsRefusedBeforeTheStoreIsAsked(string nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        IStaffRecordStore store = Substitute.For<IStaffRecordStore>();

        StaffRevealOutcome outcome = await Service(store).RevealAsync(Caller(nodes), Guid.CreateVersion7(), StaffProtectedField.IdNumber).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        Assert.Empty(store.ReceivedCalls());
    }

    [Fact]
    public void ASectionSavedAsItStands_WritesNothing_AndAKeptValueStaysTheSameArray()
    {
        StaffRecordAggregate current = Aggregate(Record(idNumber: [1, 2, 3]));

        StaffWriteDecision decision = Decide(current, Papers(StaffValueAction.Keep));

        Assert.Equal(OpStatus.Ok, decision.Status);
        Assert.Null(decision.Record);
        Assert.Null(decision.Audit);
    }

    [Fact]
    public void AValueSetAgain_IsAChange_AndTheAuditNamesTheFieldOnly()
    {
        StaffRecordAggregate current = Aggregate(Record(idNumber: Encoding.UTF8.GetBytes("SENTINEL-1")));

        StaffWriteDecision decision = Decide(current, Papers(StaffValueAction.Set, "SENTINEL-1"));

        Assert.Equal(OpStatus.Ok, decision.Status);
        Assert.NotSame(current.Record.IdNumber, decision.Record!.IdNumber);
        Assert.Equal(AuditAction.StaffRecordChanged, decision.Audit!.Action);
        Assert.Contains("idNumber", decision.Audit.DetailJson, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", decision.Audit.DetailJson, StringComparison.Ordinal);
        Assert.NotNull(decision.KeyCheck);
    }

    [Fact]
    public void AProtectedValueWithoutAKey_IsUnavailable()
    {
        StaffRecordEditor editor = new(protector: null, NullLogger.Instance);

        StaffWriteDecision decision = editor.Decide(Caller("read,manage"), Aggregate(Record()), Papers(StaffValueAction.Set, "X1"), s_now);

        Assert.Equal(OpStatus.Unavailable, decision.Status);
        Assert.Null(decision.Record);
    }

    [Theory]
    [InlineData(true, OpStatus.Conflict)]
    [InlineData(false, OpStatus.Ok)]
    public void UnderALegalHold_NothingIsEmptied(bool hold, OpStatus expected)
    {
        StaffRecordAggregate current = Aggregate(Record(idNumber: [1])) with { LegalHold = hold };

        StaffWriteDecision decision = Decide(current, Papers(StaffValueAction.Clear));

        Assert.Equal(expected, decision.Status);
        Assert.Equal(!hold, decision.Record is not null);
    }

    [Fact]
    public void AStartDate_EndsMadeByMistakeForGood()
    {
        SaveStaffWorkCommand work = new(string.Empty, string.Empty, string.Empty, 20260105, string.Empty, string.Empty, Guid.Empty);

        StaffWriteDecision decision = Decide(Aggregate(Record()), work);

        Assert.False(decision.Record!.RemovableAsMistake);
    }

    [Fact]
    public void AYearEnteredTwice_IsAConflict()
    {
        StaffRecordAggregate current = Aggregate(Record()) with { Years = [new StaffYearRow(Guid.CreateVersion7(), 2026, 10, 0)] };

        StaffWriteDecision decision = Decide(current, new SaveStaffYearCommand(Guid.CreateVersion7(), 2026, 20, 0));

        Assert.Equal(OpStatus.Conflict, decision.Status);
    }

    [Fact]
    public void TwoRecordsThatBothHoldAValue_AreNotJoined()
    {
        StaffMergeCandidate first = Candidate(Record(idNumber: [1]));
        StaffMergeCandidate second = Candidate(Record(idNumber: [2]));

        StaffMergeDecision decision = StaffRecordMerge.Merge(Caller("read,manage"), first, second, s_now);

        Assert.Equal(OpStatus.Conflict, decision.Status);
        Assert.Null(decision.Kept);
        Assert.Null(decision.Audits);
    }

    [Fact]
    public void TwoAccounts_AreNotJoined()
    {
        StaffMergeCandidate first = Candidate(Record() with { MemberId = Guid.CreateVersion7() });
        StaffMergeCandidate second = Candidate(Record() with { MemberId = Guid.CreateVersion7() });

        Assert.Equal(OpStatus.Conflict, StaffRecordMerge.Merge(Caller("read,manage"), first, second, s_now).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheEmptyRecordGoes_AndTheOneThatStaysTakesItsAccountAndEmail(bool emptyFirst)
    {
        Guid account = Guid.CreateVersion7();
        StaffMergeCandidate full = Candidate(Record(idNumber: [1]));
        StaffMergeCandidate empty = Candidate(Record() with { MemberId = account, Email = "an@example.test" });

        StaffMergeDecision decision = StaffRecordMerge.Merge(Caller("read,manage"), emptyFirst ? empty : full, emptyFirst ? full : empty, s_now);

        Assert.Equal(OpStatus.Ok, decision.Status);
        Assert.Equal(full.Aggregate.Record.Id, decision.Kept!.Id);
        Assert.Equal(empty.Aggregate.Record.Id, decision.Removed);
        Assert.Equal(account, decision.Kept.MemberId);
        Assert.Equal("an@example.test", decision.Kept.Email);
        Assert.True(decision.KeptChanged);
        Assert.Equal(
            [(AuditAction.StaffRecordDeleted, (Guid?)empty.Aggregate.Record.Id), (AuditAction.StaffRecordChanged, full.Aggregate.Record.Id)],
            decision.Audits!.Select(a => (a.Action, a.TargetId)));
    }

    private static StaffRecordService Service(IStaffRecordStore store)
        => new(
            store,
            new StubProtector(),
            new MemberProvisioning(
                Substitute.For<IMemberDirectoryReader>(),
                Substitute.For<IOrganizationRoleStore>(),
                Substitute.For<IOrganizationStore>(),
                TimeProvider.System),
            TimeProvider.System,
            NullLogger<StaffRecordService>.Instance);

    private static StaffWriteDecision Decide(StaffRecordAggregate current, StaffWriteCommand command)
        => new StaffRecordEditor(new StubProtector(), NullLogger.Instance).Decide(Caller("read,manage"), current, command, s_now);

    private static SaveStaffPapersCommand Papers(StaffValueAction action, string idNumber = "")
        => new(StaffPaperKind.NotGiven, action, idNumber, 0, string.Empty, 0);

    private static StaffRecord Record(byte[]? idNumber = null)
        => new() { Id = Guid.CreateVersion7(), Name = "Nguyễn Văn An", IdNumber = idNumber };

    private static StaffRecordAggregate Aggregate(StaffRecord record) => new() { Record = record };

    private static StaffMergeCandidate Candidate(StaffRecord record) => new(Aggregate(record), HasFiles: false, IsManager: false);

    private static RequestContext Caller(string nodes)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        OrganizationRoleDefinition role = new()
        {
            Id = RoleId.NewVersion7(),
            OrganizationId = organization,
            Slug = "hr",
            DisplayName = "HR",
            Priority = 100,
            AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
            Permissions = [.. nodes.Split(',').Select(static n => "staff.record." + n)],
            CreatedAt = DateTimeOffset.UnixEpoch,
        };
        return new RequestContext(
            organization,
            MemberId.NewVersion7(),
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            default,
            EffectivePermissionSet.FromDefinitions(new List<OrganizationRoleDefinition> { role }),
            0,
            1,
            CancellationToken.None);
    }

    // Keeps the value readable in the blob, so that a sentinel can be looked for; no cryptography is under test here.
    private sealed class StubProtector : IStaffValueProtector
    {
        public byte[] Protect(OrganizationId organizationId, Guid recordId, Guid rowId, StaffProtectedField field, string value)
            => Encoding.UTF8.GetBytes(value);

        public string? Unprotect(OrganizationId organizationId, Guid recordId, Guid rowId, StaffProtectedField field, byte[] blob)
            => Encoding.UTF8.GetString(blob);

        public byte[] CreateCheck(OrganizationId organizationId) => [9];

        public bool CanOpenCheck(OrganizationId organizationId, byte[] check) => true;
    }
}
