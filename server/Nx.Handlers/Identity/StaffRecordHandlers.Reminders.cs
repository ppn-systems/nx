// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;

namespace Nx.Handlers.Identity;

// Reminders of what is due.
public sealed partial class StaffRecordHandlers
{
    /// <summary>Opcode <c>0x10D0</c>. Counts what is due.</summary>
    [PacketOpcode(IdentityOpCode.CountStaffReminders)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.StaffRecordRead)]
    public ValueTask HandleCountStaffRemindersAsync(IPacketContext<CountStaffReminders> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<CountStaffReminders, CountStaffRemindersReply, IStaffReminderService, (OpStatus Status, DateOnly Today, StaffReminderCounts? Counts)>(
            context,
            _registry,
            _reminders,
            static (rc, service, ct) => service.CountRemindersAsync(rc, ct),
            static (reply, res) => StaffRecordWireMapper.Fill(reply, res.Status, res.Today, res.Counts),
            static (reply, _) => StaffRecordWireMapper.Fill(reply, OpStatus.Unauthorized, default, null));
    }

    /// <summary>Opcode <c>0x10D2</c>. Lists what is due.</summary>
    [PacketOpcode(IdentityOpCode.ListStaffReminders)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.StaffRecordRead)]
    public ValueTask HandleListStaffRemindersAsync(IPacketContext<ListStaffReminders> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        StaffReminderQuery query = StaffRecordWireMapper.ToQuery(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListStaffReminders, ListStaffRemindersReply, (IStaffReminderService Service, StaffReminderQuery Query), StaffReminderListOutcome>(
            context,
            _registry,
            (_reminders, query),
            static (rc, state, ct) => state.Service.ListRemindersAsync(rc, state.Query, ct),
            static (reply, outcome) => StaffRecordWireMapper.Fill(reply, outcome),
            static (reply, _) => StaffRecordWireMapper.Fill(reply, StaffReminderListOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x10D4</c>. Hides a reminder or shows it again.</summary>
    [PacketOpcode(IdentityOpCode.SetStaffReminderHidden)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleSetStaffReminderHiddenAsync(IPacketContext<SetStaffReminderHidden> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid recordId = context.Packet.RecordId;
        StaffReminderKind kind = context.Packet.Kind;
        int dueDate = context.Packet.DueDate;
        bool hidden = context.Packet.Hidden;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (Service: _reminders, RecordId: recordId, Kind: kind, DueDate: dueDate, Hidden: hidden),
            static (rc, state, ct) => state.Service.SetReminderHiddenAsync(rc, state.RecordId, state.Kind, state.DueDate, state.Hidden, ct));
    }
}
