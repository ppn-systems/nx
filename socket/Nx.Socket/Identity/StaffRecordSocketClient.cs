// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;

namespace Nx.Socket.Identity;

/// <summary>Staff records.</summary>
internal sealed class StaffRecordSocketClient : IStaffRecordSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public StaffRecordSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public async Task<(OpStatus Status, StaffRecordPage? Page)> ListAsync(StaffRecordQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        try
        {
            return await _channel.RequestPooledAsync<ListStaffRecords, ListStaffRecordsReply, (OpStatus, StaffRecordPage?)>(
                req => Populate(req, query),
                ToPage,
                ct,
                RequestRetryMode.Idempotent).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), null);
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, StaffRecordSnapshot? Record)> GetAsync(Guid recordId, CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<GetStaffRecord, GetStaffRecordReply, (OpStatus, StaffRecordSnapshot?)>(
                req => req.RecordId = recordId,
                ToRecord,
                ct,
                RequestRetryMode.Idempotent).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), null);
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<StaffAccountRecord> Records)> FindByAccountsAsync(Guid[] accountMemberIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(accountMemberIds);
        try
        {
            return await _channel.RequestPooledAsync<FindStaffRecordsByAccount, FindStaffRecordsByAccountReply, (OpStatus, IReadOnlyList<StaffAccountRecord>)>(
                req => req.AccountMemberIds = accountMemberIds,
                static reply => (reply.Status, [.. reply.Records.Select(static r => new StaffAccountRecord(r.AccountMemberId, r.RecordId))]),
                ct,
                RequestRetryMode.Idempotent).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), []);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> CreateAsync(Guid recordId, string name, CancellationToken ct = default)
        => _channel.SendMutationAsync<CreateStaffRecord>(
            req =>
            {
                req.RecordId = recordId;
                req.Name = Text(name);
            },
            ct);

    /// <inheritdoc />
    public Task<OpStatus> CreateWithEmailAsync(Guid recordId, string name, string email, CancellationToken ct = default)
        => _channel.SendMutationAsync<CreateStaffRecord>(
            req =>
            {
                req.RecordId = recordId;
                req.Name = Text(name);
                req.Email = Text(email);
            },
            ct);

    /// <inheritdoc />
    public async Task<(OpStatus Status, PeoplePage? Page)> ListPeopleAsync(PeopleQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        try
        {
            return await _channel.RequestPooledAsync<ListPeople, ListPeopleReply, (OpStatus, PeoplePage?)>(
                req => Populate(req, query),
                ToPeople,
                ct,
                RequestRetryMode.Idempotent).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), null);
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid RecordId)> EnsureRecordAsync(Guid accountMemberId, Guid recordId, CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<EnsureStaffRecord, EnsureStaffRecordReply, (OpStatus, Guid)>(
                req =>
                {
                    req.AccountMemberId = accountMemberId;
                    req.RecordId = recordId;
                },
                static reply => (reply.Status, reply.RecordId),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), Guid.Empty);
        }
    }

    /// <inheritdoc />
    public async Task<SignInGranted> GiveSignInAsync(Guid recordId, long version, SignInGrant grant, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(grant);

        try
        {
            // No retry: a second try would meet the account the first one made.
            return await _channel.RequestPooledAsync<GiveSignIn, GiveSignInReply, SignInGranted>(
                req => Populate(req, recordId, version, grant),
                static reply => new SignInGranted(reply.Status, reply.MemberId, reply.MinPasswordLength),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return new SignInGranted(RequestRejectionMapper.ToStatus(ex), Guid.Empty, 0);
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid RecordId)> MergeAsync(
        Guid firstRecordId,
        long firstVersion,
        Guid secondRecordId,
        long secondVersion,
        CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<MergeStaffRecords, MergeStaffRecordsReply, (OpStatus, Guid)>(
                req =>
                {
                    req.FirstRecordId = firstRecordId;
                    req.FirstVersion = firstVersion;
                    req.SecondRecordId = secondRecordId;
                    req.SecondVersion = secondVersion;
                },
                static reply => (reply.Status, reply.RecordId),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), Guid.Empty);
        }
    }

    internal static void Populate(ListPeople req, PeopleQuery query)
    {
        req.Search = Text(query.Search);
        req.Employment = query.Employment;
        req.MissingOnly = query.MissingOnly;
        req.ContractExpiringDays = query.ContractExpiringDays;
        req.RetentionOverOnly = query.RetentionOverOnly;
        req.SignIn = query.SignIn;
        req.RecordId = query.RecordId;
        req.AccountMemberId = query.AccountMemberId;
        req.AfterName = query.After?.Name ?? string.Empty;
        req.AfterRecordId = query.After?.RecordId ?? Guid.Empty;
        req.AfterAccountId = query.After?.AccountId ?? Guid.Empty;
    }

    internal static void Populate(GiveSignIn req, Guid recordId, long version, SignInGrant grant)
    {
        req.RecordId = recordId;
        req.Version = version;
        req.Email = Text(grant.Email);
        req.DisplayName = Text(grant.DisplayName);
        req.Password = grant.Password ?? string.Empty;
        req.MustChangePassword = grant.MustChangePassword;
        req.RoleGrants = [.. grant.RoleGrants];
    }

    internal static (OpStatus Status, PeoplePage? Page) ToPeople(ListPeopleReply reply)
    {
        if (reply.Status != OpStatus.Ok)
        {
            return (reply.Status, null);
        }

        Dictionary<Guid, AdminMemberSnapshot> accounts = MemberSocketClient.CopyAdminMembers(reply.Accounts).ToDictionary(static a => a.MemberId);
        PersonRow[] people =
        [
            .. reply.People.Select(p => new PersonRow(
                p.RecordId,
                p.AccountMemberId,
                p.Name,
                p.AccountName,
                p.AccountEmail,
                p.ContactEmail,
                p.EmployeeCode,
                p.Position,
                p.Department,
                p.LeavingDate,
                p.ContractExpiry,
                p.Missing,
                accounts.GetValueOrDefault(p.AccountMemberId))),
        ];
        return (reply.Status, new PeoplePage(
            reply.Protection,
            people,
            reply.HasMore ? new PeopleCursor(reply.NextName, reply.NextRecordId, reply.NextAccountId) : null));
    }

    /// <inheritdoc />
    public Task<OpStatus> SavePersonalAsync(Guid recordId, long version, StaffPersonal personal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(personal);
        return _channel.SendMutationAsync<SaveStaffPersonal>(req => Populate(req, recordId, version, personal), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SavePapersAsync(Guid recordId, long version, StaffPapersEdit papers, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(papers);
        return _channel.SendMutationAsync<SaveStaffPapers>(req => Populate(req, recordId, version, papers), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SaveWorkAsync(Guid recordId, long version, StaffWork work, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        return _channel.SendMutationAsync<SaveStaffWork>(req => Populate(req, recordId, version, work), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SavePayInsuranceAsync(Guid recordId, long version, StaffPayInsuranceEdit payInsurance, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(payInsurance);
        return _channel.SendMutationAsync<SaveStaffPayInsurance>(req => Populate(req, recordId, version, payInsurance), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SaveLeavingAsync(Guid recordId, long version, StaffLeaving leaving, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(leaving);
        return _channel.SendMutationAsync<SaveStaffLeaving>(
            req =>
            {
                req.RecordId = recordId;
                req.Version = version;
                req.Date = leaving.Date;
                req.Reason = Text(leaving.Reason);
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetAccountAsync(Guid recordId, long version, Guid memberId, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetStaffRecordAccount>(
            req =>
            {
                req.RecordId = recordId;
                req.Version = version;
                req.MemberId = memberId;
            },
            ct);

    /// <inheritdoc />
    public Task<OpStatus> SaveContractAsync(Guid recordId, long version, StaffContract contract, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return _channel.SendMutationAsync<SaveStaffContract>(
            req =>
            {
                req.RecordId = recordId;
                req.Version = version;
                req.RowId = contract.RowId;
                req.ContractRowId = contract.ContractRowId;
                req.Type = contract.Type;
                req.Number = Text(contract.Number);
                req.SigningDate = contract.SigningDate;
                req.Expiry = contract.Expiry;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SavePayAsync(Guid recordId, long version, StaffPayEdit pay, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pay);
        return _channel.SendMutationAsync<SaveStaffPay>(
            req =>
            {
                req.RecordId = recordId;
                req.Version = version;
                req.RowId = pay.RowId;
                req.EffectiveDate = pay.EffectiveDate;
                req.SalaryAction = pay.SalaryAction;
                req.Salary = pay.Salary;
                req.PayGrade = Text(pay.PayGrade);
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SaveEventAsync(Guid recordId, long version, StaffEvent staffEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(staffEvent);
        return _channel.SendMutationAsync<SaveStaffEventEntry>(
            req =>
            {
                req.RecordId = recordId;
                req.Version = version;
                req.RowId = staffEvent.RowId;
                req.Kind = staffEvent.Kind;
                req.Date = staffEvent.Date;
                req.Text = Text(staffEvent.Text);
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SaveYearAsync(Guid recordId, long version, StaffYear year, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(year);
        return _channel.SendMutationAsync<SaveStaffYear>(
            req =>
            {
                req.RecordId = recordId;
                req.Version = version;
                req.RowId = year.RowId;
                req.Year = year.Year;
                req.DaysOffTenths = year.DaysOffTenths;
                req.OvertimeTenths = year.OvertimeTenths;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteRowAsync(Guid recordId, long version, StaffRowKind kind, Guid rowId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteStaffRow>(
            req =>
            {
                req.RecordId = recordId;
                req.Version = version;
                req.Kind = kind;
                req.RowId = rowId;
            },
            ct);

    /// <inheritdoc />
    public async Task<StaffRevealOutcome> RevealAsync(Guid recordId, StaffProtectedField field, CancellationToken ct = default)
    {
        try
        {
            // No retry: every request the server takes is an audited opening.
            return await _channel.RequestPooledAsync<RevealStaffValue, RevealStaffValueReply, StaffRevealOutcome>(
                req =>
                {
                    req.RecordId = recordId;
                    req.Field = field;
                },
                ToReveal,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return new StaffRevealOutcome(RequestRejectionMapper.ToStatus(ex), string.Empty, []);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteAsync(Guid recordId, long version, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteStaffRecord>(
            req =>
            {
                req.RecordId = recordId;
                req.Version = version;
            },
            ct);

    /// <inheritdoc />
    public async Task<(OpStatus Status, int Months)> GetRetentionAsync(CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<GetStaffRetention, GetStaffRetentionReply, (OpStatus, int)>(
                static _ => { },
                static reply => (reply.Status, reply.Months),
                ct,
                RequestRetryMode.Idempotent).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), 0);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> SetRetentionAsync(int months, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetStaffRetention>(req => req.Months = months, ct);

    internal static void Populate(ListStaffRecords req, StaffRecordQuery query)
    {
        req.Search = Text(query.Search);
        req.Employment = query.Employment;
        req.MissingOnly = query.MissingOnly;
        req.ContractExpiringDays = query.ContractExpiringDays;
        req.RetentionOverOnly = query.RetentionOverOnly;
        req.AfterName = query.AfterName ?? string.Empty;
        req.AfterRecordId = query.AfterRecordId;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, StaffFileList? List)> ListFilesAsync(Guid recordId, CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<ListStaffFiles, ListStaffFilesReply, (OpStatus, StaffFileList?)>(
                req => req.RecordId = recordId,
                ToFiles,
                ct,
                RequestRetryMode.Idempotent).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), null);
        }
    }

    /// <inheritdoc />
    public async Task<StaffFileUpload> RequestFileUploadAsync(Guid recordId, string contentType, long sizeBytes, CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<RequestStaffFileUpload, RequestStaffFileUploadReply, StaffFileUpload>(
                req =>
                {
                    req.RecordId = recordId;
                    req.ContentType = Text(contentType);
                    req.SizeBytes = sizeBytes;
                },
                static reply => new StaffFileUpload(
                    reply.Status,
                    reply.ObjectId,
                    reply.Url ?? string.Empty,
                    reply.ContentType ?? string.Empty,
                    reply.Headers.ToDictionary(static h => h.Name, static h => h.Value, StringComparer.Ordinal)),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return new StaffFileUpload(RequestRejectionMapper.ToStatus(ex), Guid.Empty, string.Empty, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid FileId)> CompleteFileUploadAsync(Guid recordId, Guid objectId, StaffFileEdit file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            return await _channel.RequestPooledAsync<CompleteStaffFileUpload, CompleteStaffFileUploadReply, (OpStatus, Guid)>(
                req =>
                {
                    req.RecordId = recordId;
                    req.ObjectId = objectId;
                    req.Kind = file.Kind;
                    req.Name = Text(file.Name);
                    req.ContractRowId = file.ContractRowId;
                    req.EventRowId = file.EventRowId;
                },
                static reply => (reply.Status, reply.FileId),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), Guid.Empty);
        }
    }

    /// <inheritdoc />
    public async Task<StaffFileLink> OpenFileAsync(Guid fileId, CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<OpenStaffFile, OpenStaffFileReply, StaffFileLink>(
                req => req.FileId = fileId,
                static reply => new StaffFileLink(reply.Status, reply.Url ?? string.Empty),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return new StaffFileLink(RequestRejectionMapper.ToStatus(ex), string.Empty);
        }
    }

    /// <inheritdoc />
    public async Task<StaffFileLink> DownloadFileAsync(Guid fileId, CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<DownloadStaffFile, DownloadStaffFileReply, StaffFileLink>(
                req => req.FileId = fileId,
                static reply => new StaffFileLink(reply.Status, reply.Url ?? string.Empty),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return new StaffFileLink(RequestRejectionMapper.ToStatus(ex), string.Empty);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> ChangeFileAsync(Guid fileId, long version, StaffFileEdit file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        return _channel.SendMutationAsync<ChangeStaffFile>(
            req =>
            {
                req.FileId = fileId;
                req.Version = version;
                req.Kind = file.Kind;
                req.Name = Text(file.Name);
                req.ContractRowId = file.ContractRowId;
                req.EventRowId = file.EventRowId;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteFileAsync(Guid fileId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteStaffFile>(req => req.FileId = fileId, ct);

    internal static (OpStatus Status, StaffFileList? List) ToFiles(ListStaffFilesReply reply)
        => reply.Status != OpStatus.Ok
            ? (reply.Status, null)
            : (reply.Status, new StaffFileList(
                reply.StoreEncrypts,
                [.. reply.Files.Select(static f => new StaffFile(
                    f.FileId,
                    f.Kind,
                    f.Name,
                    f.ContentType,
                    f.SizeBytes,
                    f.CreatedAtUnixMs,
                    f.UploaderName,
                    f.ContractRowId,
                    f.EventRowId,
                    f.Version))]));

    internal static void Populate(SaveStaffPersonal req, Guid recordId, long version, StaffPersonal personal)
    {
        req.RecordId = recordId;
        req.Version = version;
        req.Name = Text(personal.Name);
        req.Gender = personal.Gender;
        req.BirthDate = personal.BirthDate;
        req.Nationality = Text(personal.Nationality);
        req.Residence = Text(personal.Residence);
        req.Phone = Text(personal.Phone);
        req.EmergencyName = Text(personal.EmergencyName);
        req.EmergencyRelation = Text(personal.EmergencyRelation);
        req.EmergencyPhone = Text(personal.EmergencyPhone);
        req.Email = Text(personal.Email);
    }

    internal static void Populate(SaveStaffPapers req, Guid recordId, long version, StaffPapersEdit papers)
    {
        req.RecordId = recordId;
        req.Version = version;
        req.Kind = papers.Kind;
        req.IdNumberAction = papers.IdNumber.Action;
        req.IdNumber = Text(papers.IdNumber.Value);
        req.IssueDate = papers.IssueDate;
        req.IssuePlace = Text(papers.IssuePlace);
        req.Expiry = papers.Expiry;
    }

    internal static void Populate(SaveStaffWork req, Guid recordId, long version, StaffWork work)
    {
        req.RecordId = recordId;
        req.Version = version;
        req.EmployeeCode = Text(work.EmployeeCode);
        req.Position = Text(work.Position);
        req.Department = Text(work.Department);
        req.StartDate = work.StartDate;
        req.Qualification = Text(work.Qualification);
        req.SkillGrade = Text(work.SkillGrade);
        req.ManagerRecordId = work.ManagerRecordId;
    }

    internal static void Populate(SaveStaffPayInsurance req, Guid recordId, long version, StaffPayInsuranceEdit edit)
    {
        req.RecordId = recordId;
        req.Version = version;
        req.SocialInsurance = edit.SocialInsurance;
        req.SocialInsuranceSince = edit.SocialInsuranceSince;
        req.TaxCodeAction = edit.TaxCode.Action;
        req.TaxCode = Text(edit.TaxCode.Value);
        req.Bank = Text(edit.Bank);
        req.AccountNumberAction = edit.AccountNumber.Action;
        req.AccountNumber = Text(edit.AccountNumber.Value);
    }

    internal static (OpStatus Status, StaffRecordPage? Page) ToPage(ListStaffRecordsReply reply)
        => reply.Status != OpStatus.Ok
            ? (reply.Status, null)
            : (reply.Status, new StaffRecordPage(
                reply.Protection,
                [.. reply.Records.Select(static r => new StaffRecordRow(
                    r.RecordId,
                    r.Name,
                    r.EmployeeCode,
                    r.Position,
                    r.Department,
                    r.StartDate,
                    r.LeavingDate,
                    r.IsLinked,
                    r.ContractExpiry,
                    r.Missing))],
                reply.HasMore,
                reply.NextName,
                reply.NextRecordId));

    internal static (OpStatus Status, StaffRecordSnapshot? Record) ToRecord(GetStaffRecordReply reply)
    {
        if (reply.Status != OpStatus.Ok)
        {
            return (reply.Status, null);
        }

        StaffPersonalWire personal = reply.Personal;
        StaffPapersWire papers = reply.Papers;
        StaffWorkWire work = reply.Work;
        StaffPayInsuranceWire pay = reply.PayInsurance;
        return (reply.Status, new StaffRecordSnapshot(
            reply.RecordId,
            reply.Version,
            reply.Protection,
            reply.AccountMemberId,
            reply.AccountName,
            reply.RemovableAsMistake,
            reply.RetentionOver,
            new StaffPersonal(
                personal.Name,
                personal.Gender,
                personal.BirthDate,
                personal.Nationality,
                personal.Residence,
                personal.Phone,
                personal.EmergencyName,
                personal.EmergencyRelation,
                personal.EmergencyPhone,
                personal.Email),
            new StaffPapers(papers.Kind, papers.HasIdNumber, papers.IssueDate, papers.IssuePlace, papers.Expiry),
            new StaffWork(
                work.EmployeeCode,
                work.Position,
                work.Department,
                work.StartDate,
                work.Qualification,
                work.SkillGrade,
                work.ManagerRecordId,
                work.ManagerName),
            new StaffPayInsurance(pay.SocialInsurance, pay.SocialInsuranceSince, pay.HasTaxCode, pay.Bank, pay.HasAccountNumber),
            new StaffLeaving(reply.Leaving.Date, reply.Leaving.Reason),
            [.. reply.Contracts.Select(static c => new StaffContract(c.RowId, c.ContractRowId, c.Type, c.Number, c.SigningDate, c.Expiry))],
            [.. reply.Pay.Select(static p => new StaffPayRow(p.RowId, p.EffectiveDate, p.HasSalary, p.PayGrade))],
            [.. reply.Events.Select(static e => new StaffEvent(e.RowId, e.Kind, e.Date, e.Text))],
            [.. reply.Years.Select(static y => new StaffYear(y.RowId, y.Year, y.DaysOffTenths, y.OvertimeTenths))],
            reply.Missing));
    }

    internal static StaffRevealOutcome ToReveal(RevealStaffValueReply reply)
        => new(
            reply.Status,
            reply.Value,
            [.. reply.Salaries.Select(static s => new StaffSalary(s.RowId, s.Amount, s.Readable))]);

    private static bool IsRefusal(Exception ex)
        => RequestRejectionMapper.ToStatus(ex) is OpStatus.Unauthorized or OpStatus.Forbidden or OpStatus.RateLimited;

    private static string Text(string? value) => value?.Trim() ?? string.Empty;
}
