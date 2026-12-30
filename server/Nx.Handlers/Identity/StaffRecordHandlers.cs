// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nalix.Codec.DataFrames;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>Handles staff records (<c>0x1080</c>–<c>0x10A2</c>). StaffRecordService decides who may do what.</summary>
[PacketHandler("Nx.Identity.StaffRecords")]
public sealed class StaffRecordHandlers
{
    private static readonly ProvisionMemberOutcome s_badRoles = new(OpStatus.Invalid, default);

    private readonly IStaffRecordService _service;
    private readonly ConnectionRegistry _registry;

    internal StaffRecordHandlers(IStaffRecordService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x1080</c>. Lists records.</summary>
    [PacketOpcode(IdentityOpCode.ListStaffRecords)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission] on the four reads: a denial there is answered with MutationResult; StaffRecordService enforces
    // the staff record nodes and answers with the typed reply.
    public ValueTask HandleListStaffRecordsAsync(IPacketContext<ListStaffRecords> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ListStaffRecords packet = context.Packet;
        StaffListQuery query = StaffRecordWireMapper.ToQuery(packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListStaffRecords, ListStaffRecordsReply, (IStaffRecordService Service, StaffListQuery Query), StaffListOutcome>(
            context,
            _registry,
            (_service, query),
            static (rc, state, ct) => state.Service.ListAsync(rc, state.Query, ct),
            static (reply, outcome) => StaffRecordWireMapper.Fill(reply, outcome),
            static (reply, _) => StaffRecordWireMapper.Fill(reply, StaffListOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x1082</c>. Returns one record without its protected values.</summary>
    [PacketOpcode(IdentityOpCode.GetStaffRecord)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleGetStaffRecordAsync(IPacketContext<GetStaffRecord> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid recordId = context.Packet.RecordId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetStaffRecord, GetStaffRecordReply, (IStaffRecordService Service, Guid RecordId), StaffRecordOutcome>(
            context,
            _registry,
            (_service, recordId),
            static (rc, state, ct) => state.Service.GetAsync(rc, state.RecordId, ct),
            static (reply, outcome) => StaffRecordWireMapper.Fill(reply, outcome),
            static (reply, _) => StaffRecordWireMapper.Fill(reply, StaffRecordOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x10A4</c>. Names the records of accounts.</summary>
    [PacketOpcode(IdentityOpCode.FindStaffRecordsByAccount)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleFindStaffRecordsByAccountAsync(IPacketContext<FindStaffRecordsByAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid[] accounts = context.Packet.AccountMemberIds;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<FindStaffRecordsByAccount, FindStaffRecordsByAccountReply, (IStaffRecordService Service, Guid[] Accounts), (OpStatus Status, IReadOnlyList<StaffAccountLink> Records)>(
            context,
            _registry,
            (_service, accounts),
            static (rc, state, ct) => state.Service.FindByAccountsAsync(rc, state.Accounts, ct),
            static (reply, res) => StaffRecordWireMapper.Fill(reply, res.Status, res.Records),
            static (reply, _) => StaffRecordWireMapper.Fill(reply, OpStatus.Unauthorized, []));
    }

    /// <summary>Opcode <c>0x109C</c>. Opens one protected value; the service writes the audit row first.</summary>
    [PacketOpcode(IdentityOpCode.RevealStaffValue)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleRevealStaffValueAsync(IPacketContext<RevealStaffValue> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid recordId = context.Packet.RecordId;
        StaffProtectedField field = context.Packet.Field;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<RevealStaffValue, RevealStaffValueReply, (IStaffRecordService Service, Guid RecordId, StaffProtectedField Field), StaffRevealOutcome>(
            context,
            _registry,
            (_service, recordId, field),
            static (rc, state, ct) => state.Service.RevealAsync(rc, state.RecordId, state.Field, ct),
            static (reply, outcome) => StaffRecordWireMapper.Fill(reply, outcome),
            static (reply, _) => StaffRecordWireMapper.Fill(reply, StaffRevealOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x10A0</c>. Returns the retention term.</summary>
    [PacketOpcode(IdentityOpCode.GetStaffRetention)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleGetStaffRetentionAsync(IPacketContext<GetStaffRetention> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetStaffRetention, GetStaffRetentionReply, IStaffRecordService, (OpStatus Status, int Months)>(
            context,
            _registry,
            _service,
            static (rc, service, ct) => service.GetRetentionAsync(rc, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Months = res.Months;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Months = 0;
            });
    }

    /// <summary>Opcode <c>0x1084</c>. Creates a record with a name.</summary>
    [PacketOpcode(IdentityOpCode.CreateStaffRecord)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleCreateStaffRecordAsync(IPacketContext<CreateStaffRecord> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid recordId = context.Packet.RecordId;
        string name = context.Packet.Name;
        string email = context.Packet.Email;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (Service: _service, RecordId: recordId, Name: name, Email: email),
            static (rc, state, ct) => state.Service.CreateAsync(rc, state.RecordId, state.Name, state.Email, ct));
    }

    /// <summary>Opcode <c>0x10A6</c>. Lists people.</summary>
    [PacketOpcode(IdentityOpCode.ListPeople)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleListPeopleAsync(IPacketContext<ListPeople> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        PeopleQuery query = StaffRecordWireMapper.ToQuery(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListPeople, ListPeopleReply, (IStaffRecordService Service, PeopleQuery Query), PeopleOutcome>(
            context,
            _registry,
            (_service, query),
            static (rc, state, ct) => state.Service.ListPeopleAsync(rc, state.Query, ct),
            static (reply, outcome) => StaffRecordWireMapper.Fill(reply, outcome),
            static (reply, _) => StaffRecordWireMapper.Fill(reply, PeopleOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x10A8</c>. Names the record of an account, making it when there is none.</summary>
    [PacketOpcode(IdentityOpCode.EnsureStaffRecord)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleEnsureStaffRecordAsync(IPacketContext<EnsureStaffRecord> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid account = context.Packet.AccountMemberId;
        Guid recordId = context.Packet.RecordId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<EnsureStaffRecord, EnsureStaffRecordReply, (IStaffRecordService Service, Guid Account, Guid RecordId), (OpStatus Status, Guid RecordId)>(
            context,
            _registry,
            (_service, account, recordId),
            static (rc, state, ct) => state.Service.EnsureAsync(rc, state.Account, state.RecordId, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RecordId = res.RecordId;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RecordId = Guid.Empty;
            });
    }

    /// <summary>Opcode <c>0x10AA</c>. Gives a person with a record an account, at the level of <c>ProvisionMember</c>.</summary>
    [PacketOpcode(IdentityOpCode.GiveSignIn)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationMemberCreate)]
    public ValueTask HandleGiveSignInAsync(IPacketContext<GiveSignIn> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        GiveSignIn packet = context.Packet;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<GiveSignIn, GiveSignInReply, (IStaffRecordService Service, GiveSignIn Packet), ProvisionMemberOutcome>(
            context,
            _registry,
            (_service, packet),
            static (rc, state, ct) => GiveSignInAsync(state.Service, rc, state.Packet, ct),
            static (reply, outcome) =>
            {
                reply.Status = outcome.Status;
                reply.MemberId = outcome.MemberId.Value;
                reply.MinPasswordLength = outcome.MinPasswordLength;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.MemberId = Guid.Empty;
                reply.MinPasswordLength = 0;
            });
    }

    /// <summary>Opcode <c>0x10AC</c>. Makes one of two records.</summary>
    [PacketOpcode(IdentityOpCode.MergeStaffRecords)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleMergeStaffRecordsAsync(IPacketContext<MergeStaffRecords> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MergeStaffRecords p = context.Packet;
        (Guid FirstId, long FirstVersion, Guid SecondId, long SecondVersion) pair = (p.FirstRecordId, p.FirstVersion, p.SecondRecordId, p.SecondVersion);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<MergeStaffRecords, MergeStaffRecordsReply, (IStaffRecordService Service, (Guid FirstId, long FirstVersion, Guid SecondId, long SecondVersion) Pair), (OpStatus Status, Guid RecordId)>(
            context,
            _registry,
            (_service, pair),
            static (rc, state, ct) => state.Service.MergeAsync(rc, state.Pair.FirstId, state.Pair.FirstVersion, state.Pair.SecondId, state.Pair.SecondVersion, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RecordId = res.RecordId;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RecordId = Guid.Empty;
            });
    }

    /// <summary>Opcode <c>0x1086</c>. Saves the personal section.</summary>
    [PacketOpcode(IdentityOpCode.SaveStaffPersonal)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSaveStaffPersonalAsync(IPacketContext<SaveStaffPersonal> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SaveStaffPersonal p = context.Packet;
        SaveStaffPersonalCommand command = StaffRecordWireMapper.ToCommand(p);
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x1088</c>. Saves the papers section.</summary>
    [PacketOpcode(IdentityOpCode.SaveStaffPapers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSaveStaffPapersAsync(IPacketContext<SaveStaffPapers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SaveStaffPapers p = context.Packet;
        SaveStaffPapersCommand command = StaffRecordWireMapper.ToCommand(p);
        // Drop the packet's reference to the plaintext once the command holds it.
        p.IdNumber = string.Empty;
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x108A</c>. Saves the work section.</summary>
    [PacketOpcode(IdentityOpCode.SaveStaffWork)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSaveStaffWorkAsync(IPacketContext<SaveStaffWork> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SaveStaffWork p = context.Packet;
        SaveStaffWorkCommand command = StaffRecordWireMapper.ToCommand(p);
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x108C</c>. Saves the pay and insurance section.</summary>
    [PacketOpcode(IdentityOpCode.SaveStaffPayInsurance)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSaveStaffPayInsuranceAsync(IPacketContext<SaveStaffPayInsurance> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SaveStaffPayInsurance p = context.Packet;
        SaveStaffPayInsuranceCommand command = StaffRecordWireMapper.ToCommand(p);
        p.TaxCode = string.Empty;
        p.AccountNumber = string.Empty;
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x108E</c>. Saves or clears the leaving date and reason.</summary>
    [PacketOpcode(IdentityOpCode.SaveStaffLeaving)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSaveStaffLeavingAsync(IPacketContext<SaveStaffLeaving> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SaveStaffLeaving p = context.Packet;
        SaveStaffLeavingCommand command = StaffRecordWireMapper.ToCommand(p);
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x1090</c>. Links or unlinks an account.</summary>
    [PacketOpcode(IdentityOpCode.SetStaffRecordAccount)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSetStaffRecordAccountAsync(IPacketContext<SetStaffRecordAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SetStaffRecordAccount p = context.Packet;
        SetStaffAccountCommand command = StaffRecordWireMapper.ToCommand(p);
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x1092</c>. Adds or corrects a contract or an annex.</summary>
    [PacketOpcode(IdentityOpCode.SaveStaffContract)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSaveStaffContractAsync(IPacketContext<SaveStaffContract> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SaveStaffContract p = context.Packet;
        SaveStaffContractCommand command = StaffRecordWireMapper.ToCommand(p);
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x1094</c>. Adds or corrects a pay row.</summary>
    [PacketOpcode(IdentityOpCode.SaveStaffPay)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSaveStaffPayAsync(IPacketContext<SaveStaffPay> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SaveStaffPay p = context.Packet;
        SaveStaffPayCommand command = StaffRecordWireMapper.ToCommand(p);
        p.Salary = 0;
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x1096</c>. Adds or corrects an event.</summary>
    [PacketOpcode(IdentityOpCode.SaveStaffEventEntry)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSaveStaffEventEntryAsync(IPacketContext<SaveStaffEventEntry> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SaveStaffEventEntry p = context.Packet;
        SaveStaffEventCommand command = StaffRecordWireMapper.ToCommand(p);
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x1098</c>. Adds or corrects the figures of a year.</summary>
    [PacketOpcode(IdentityOpCode.SaveStaffYear)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSaveStaffYearAsync(IPacketContext<SaveStaffYear> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SaveStaffYear p = context.Packet;
        SaveStaffYearCommand command = StaffRecordWireMapper.ToCommand(p);
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x109A</c>. Deletes one row.</summary>
    [PacketOpcode(IdentityOpCode.DeleteStaffRow)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleDeleteStaffRowAsync(IPacketContext<DeleteStaffRow> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        DeleteStaffRow p = context.Packet;
        DeleteStaffRowCommand command = StaffRecordWireMapper.ToCommand(p);
        return this.WriteAsync(context, p.RecordId, p.Version, command);
    }

    /// <summary>Opcode <c>0x109E</c>. Deletes a record.</summary>
    [PacketOpcode(IdentityOpCode.DeleteStaffRecord)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleDeleteStaffRecordAsync(IPacketContext<DeleteStaffRecord> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid recordId = context.Packet.RecordId;
        long version = context.Packet.Version;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (Service: _service, RecordId: recordId, Version: version),
            static (rc, state, ct) => state.Service.DeleteAsync(rc, state.RecordId, state.Version, ct));
    }

    /// <summary>Opcode <c>0x10A2</c>. Sets or removes the retention term.</summary>
    [PacketOpcode(IdentityOpCode.SetStaffRetention)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSetStaffRetentionAsync(IPacketContext<SetStaffRetention> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        int months = context.Packet.Months;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (Service: _service, Months: months),
            static (rc, state, ct) => state.Service.SetRetentionAsync(rc, state.Months, ct));
    }

    private ValueTask WriteAsync<TRequest>(IPacketContext<TRequest> context, Guid recordId, long version, StaffWriteCommand command)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        => PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (Service: _service, RecordId: recordId, Version: version, Command: command),
            static (rc, state, ct) => state.Service.WriteAsync(rc, state.RecordId, state.Version, state.Command, ct));

    private static Task<ProvisionMemberOutcome> GiveSignInAsync(
        IStaffRecordService service,
        RequestContext context,
        GiveSignIn packet,
        CancellationToken ct)
        => TryToCommand(packet, out ProvisionMemberCommand? command)
            ? service.GiveSignInAsync(context, packet.RecordId, packet.Version, command, ct)
            : Task.FromResult(s_badRoles);

    private static bool TryToCommand(GiveSignIn packet, [NotNullWhen(true)] out ProvisionMemberCommand? command)
    {
        if (!IdentityWireMapper.TryToRoleGrants(packet.RoleGrants, out string[] slugs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc))
        {
            command = null;
            return false;
        }

        command = new ProvisionMemberCommand
        {
            Email = packet.Email,
            DisplayName = packet.DisplayName,
            InitialPassword = packet.Password,
            MustChangePassword = packet.MustChangePassword,
            RoleSlugs = slugs,
            RoleExpiresAtUtc = expiresAtUtc ?? [],
        };
        return true;
    }
}
