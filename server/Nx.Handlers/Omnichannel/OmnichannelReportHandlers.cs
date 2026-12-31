// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Reports;
using Nx.Contracts.Omnichannel.Reports.C2S;
using Nx.Contracts.Omnichannel.Reports.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Reports;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles the customer-care figures (<c>0x40C0</c>). Authorized by <see cref="RequirePermissionAttribute"/> and re-checked by the service.
/// </summary>
[PacketHandler("Nx.OmnichannelReport")]
public sealed class OmnichannelReportHandlers
{
    private readonly ICareReportService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelReportHandlers(ICareReportService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x40C0</c>. Returns the customer-care figures of a period.</summary>
    [PacketOpcode(OmnichannelOpCode.GetCareReport)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.OmnichannelReportRead)]
    public ValueTask HandleGetCareReportAsync(IPacketContext<GetCareReport> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        GetCareReport packet = context.Packet;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, packet.FromUnixMs, packet.ToUnixMs, packet.UtcOffsetMinutes, packet.ChannelAccountId),
            static (rc, state, ct) => state._service.GetAsync(rc, state.FromUnixMs, state.ToUnixMs, state.UtcOffsetMinutes, state.ChannelAccountId, ct),
            static (GetCareReportReply reply, CareReportResult result) => Fill(reply, result),
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    private static void Fill(GetCareReportReply reply, CareReportResult result)
    {
        reply.Status = result.Status;
        if (result.Report is not { } report)
        {
            return;
        }

        reply.OpenNow = report.Now.Open;
        reply.UnassignedNow = report.Now.Unassigned;
        reply.WaitingNow = report.Now.Waiting;
        reply.LongestWaitSinceAtUnixMs = report.Now.LongestWaitSinceUtc?.ToUnixTimeMilliseconds() ?? 0;
        reply.Totals = ToWire(report.Totals);
        reply.Days = new CareDayWire[report.Days.Count];
        for (int i = 0; i < report.Days.Count; i++)
        {
            reply.Days[i] = new CareDayWire
            {
                DayStartAtUnixMs = report.Days[i].StartUtc.ToUnixTimeMilliseconds(),
                Figures = ToWire(report.Days[i].Figures),
            };
        }

        reply.Members = ToWire(report.Members);
        reply.MembersTruncated = report.MembersTruncated;
    }

    private static CareMemberWire[] ToWire(IReadOnlyList<CareMember> members)
    {
        CareMemberWire[] wire = new CareMemberWire[members.Count];
        for (int i = 0; i < wire.Length; i++)
        {
            CareMember member = members[i];
            wire[i] = new CareMemberWire
            {
                MemberId = member.MemberId,
                DisplayName = member.DisplayName,
                IsErased = member.IsErased,
                Replies = member.Replies,
                AnsweredWaits = member.AnsweredWaits,
                MedianWaitMs = member.MedianWaitMs,
                AssignedNow = member.AssignedNow,
            };
        }

        return wire;
    }

    private static CareFiguresWire ToWire(CareFigures figures)
        => new()
        {
            NewConversations = figures.NewConversations,
            CustomerMessages = figures.CustomerMessages,
            Replies = figures.Replies,
            AnsweredWaits = figures.AnsweredWaits,
            MedianWaitMs = figures.MedianWaitMs,
            P90WaitMs = figures.P90WaitMs,
            Within5Minutes = figures.Within5Minutes,
            Within15Minutes = figures.Within15Minutes,
            Within60Minutes = figures.Within60Minutes,
        };
}
