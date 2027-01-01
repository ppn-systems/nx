// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Socket.Identity.Abstractions;

/// <summary>
/// Staff records over the encrypted session. A write names the version that was read and answers
/// <see cref="OpStatus.Stale"/> when the record changed since.
/// </summary>
public interface IStaffRecordSocketClient
{
    /// <summary>Reads one record; it is <see langword="null"/> on any non-<see cref="OpStatus.Ok"/> status.</summary>
    Task<(OpStatus Status, StaffRecordSnapshot? Record)> GetAsync(Guid recordId, CancellationToken ct = default);

    /// <summary>
    /// Creates a record under an id the caller made, with a contact e-mail or none; sending it twice makes one, and the
    /// same id with another name or e-mail is <see cref="OpStatus.Conflict"/>.
    /// </summary>
    Task<OpStatus> CreateAsync(Guid recordId, string name, string email, CancellationToken ct = default);

    /// <summary>Lists one page of people; the page is <see langword="null"/> on any non-<see cref="OpStatus.Ok"/> status.</summary>
    Task<(OpStatus Status, PeoplePage? Page)> ListPeopleAsync(PeopleQuery query, CancellationToken ct = default);

    /// <summary>Names the record of an account, making one under <paramref name="recordId"/> when it has none.</summary>
    Task<(OpStatus Status, Guid RecordId)> EnsureRecordAsync(Guid accountMemberId, Guid recordId, CancellationToken ct = default);

    /// <summary>Makes the account of a person who has a record. Sent once; read the record after a lost answer.</summary>
    Task<GiveSignInOutcome> GiveSignInAsync(Guid recordId, long version, SignInGrant grant, CancellationToken ct = default);

    /// <summary>Makes one record of two; the answer names the one that stays.</summary>
    Task<(OpStatus Status, Guid RecordId)> MergeAsync(
        Guid firstRecordId,
        long firstVersion,
        Guid secondRecordId,
        long secondVersion,
        CancellationToken ct = default);

    /// <summary>Saves the personal section.</summary>
    Task<OpStatus> SavePersonalAsync(Guid recordId, long version, StaffPersonal personal, CancellationToken ct = default);

    /// <summary>Saves the papers section.</summary>
    Task<OpStatus> SavePapersAsync(Guid recordId, long version, StaffPapersEdit papers, CancellationToken ct = default);

    /// <summary>Saves the work section.</summary>
    Task<OpStatus> SaveWorkAsync(Guid recordId, long version, StaffWork work, CancellationToken ct = default);

    /// <summary>Saves the pay and insurance section.</summary>
    Task<OpStatus> SavePayInsuranceAsync(Guid recordId, long version, StaffPayInsuranceEdit payInsurance, CancellationToken ct = default);

    /// <summary>Saves or clears the leaving date and reason.</summary>
    Task<OpStatus> SaveLeavingAsync(Guid recordId, long version, StaffLeaving leaving, CancellationToken ct = default);

    /// <summary>Links the record to an account, or unlinks it with <see cref="Guid.Empty"/>.</summary>
    Task<OpStatus> SetAccountAsync(Guid recordId, long version, Guid memberId, CancellationToken ct = default);

    /// <summary>Adds or corrects a contract or an annex.</summary>
    Task<OpStatus> SaveContractAsync(Guid recordId, long version, StaffContract contract, CancellationToken ct = default);

    /// <summary>Adds or corrects a pay row.</summary>
    Task<OpStatus> SavePayAsync(Guid recordId, long version, StaffPayEdit pay, CancellationToken ct = default);

    /// <summary>Adds or corrects an event.</summary>
    Task<OpStatus> SaveEventAsync(Guid recordId, long version, StaffEvent staffEvent, CancellationToken ct = default);

    /// <summary>Adds or corrects the figures of a year.</summary>
    Task<OpStatus> SaveYearAsync(Guid recordId, long version, StaffYear year, CancellationToken ct = default);

    /// <summary>Deletes one repeated row; a contract takes its annexes.</summary>
    Task<OpStatus> DeleteRowAsync(Guid recordId, long version, StaffRowKind kind, Guid rowId, CancellationToken ct = default);

    /// <summary>Opens one protected value. The server audits each call, so it is sent once and never repeated.</summary>
    Task<StaffRevealOutcome> RevealAsync(Guid recordId, StaffProtectedField field, CancellationToken ct = default);

    /// <summary>Deletes a record whose retention term is over or that was made by mistake.</summary>
    Task<OpStatus> DeleteAsync(Guid recordId, long version, CancellationToken ct = default);

    /// <summary>Reads the retention term in whole months; <c>0</c> is not set.</summary>
    Task<(OpStatus Status, int Months)> GetRetentionAsync(CancellationToken ct = default);

    /// <summary>Sets the retention term; <c>0</c> unsets it.</summary>
    Task<OpStatus> SetRetentionAsync(int months, CancellationToken ct = default);

    /// <summary>Counts what is due; the counts are <see langword="null"/> on any non-<see cref="OpStatus.Ok"/> status.</summary>
    Task<(OpStatus Status, StaffReminderSummary? Summary)> CountRemindersAsync(CancellationToken ct = default);

    /// <summary>Lists one page of what is due; the page is <see langword="null"/> on any non-<see cref="OpStatus.Ok"/> status.</summary>
    Task<(OpStatus Status, StaffReminderList? List)> ListRemindersAsync(StaffReminderPageQuery query, CancellationToken ct = default);

    /// <summary>Hides one reminder seen with <paramref name="dueDate"/>, or shows it again.</summary>
    Task<OpStatus> SetReminderHiddenAsync(Guid recordId, StaffReminderKind kind, int dueDate, bool hidden, CancellationToken ct = default);

    /// <summary>Lists the files of a record, newest first; the list is <see langword="null"/> on any non-<see cref="OpStatus.Ok"/> status.</summary>
    Task<(OpStatus Status, StaffFileList? List)> ListFilesAsync(Guid recordId, CancellationToken ct = default);

    /// <summary>
    /// Asks for an upload link. <see cref="OpStatus.Conflict"/> means the storage is full; <see cref="OpStatus.Unavailable"/>
    /// also means that the store is not set up for staff files. Sent once.
    /// </summary>
    Task<StaffFileUpload> RequestFileUploadAsync(Guid recordId, string contentType, long sizeBytes, CancellationToken ct = default);

    /// <summary>Turns the uploaded object into a file; sending it again answers with the same file.</summary>
    Task<(OpStatus Status, Guid FileId)> CompleteFileUploadAsync(Guid recordId, Guid objectId, StaffFileEdit file, CancellationToken ct = default);

    /// <summary>A link to look at a file. Audited each time, so never repeated on its own.</summary>
    Task<StaffFileLink> OpenFileAsync(Guid fileId, CancellationToken ct = default);

    /// <summary>A link to save a file. Audited each time, so never repeated on its own.</summary>
    Task<StaffFileLink> DownloadFileAsync(Guid fileId, CancellationToken ct = default);

    /// <summary>Changes the name, kind and link of a file of the version that was read.</summary>
    Task<OpStatus> ChangeFileAsync(Guid fileId, long version, StaffFileEdit file, CancellationToken ct = default);

    /// <summary>Deletes a file.</summary>
    Task<OpStatus> DeleteFileAsync(Guid fileId, CancellationToken ct = default);
}
