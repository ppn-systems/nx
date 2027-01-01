// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Reports;
using Nx.Contracts.Omnichannel.Reports.C2S;
using Nx.Contracts.Omnichannel.Reports.S2C;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>Customer-care figures.</summary>
internal sealed class CareReportSocketClient : ICareReportSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public CareReportSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<CareReportOutcome> GetCareReportAsync(
        long fromUnixMs,
        long toUnixMs,
        int utcOffsetMinutes,
        Guid channelAccountId,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetCareReport, GetCareReportReply, CareReportOutcome>(
            req =>
            {
                req.FromUnixMs = fromUnixMs;
                req.ToUnixMs = toUnixMs;
                req.UtcOffsetMinutes = utcOffsetMinutes;
                req.ChannelAccountId = channelAccountId;
            },
            static reply => new CareReportOutcome(reply.Status, reply.Status == OpStatus.Ok ? Copy(reply) : null),
            ct);

    internal static CareReportSnapshot Copy(GetCareReportReply reply)
    {
        CareDaySnapshot[] days = new CareDaySnapshot[reply.Days.Length];
        for (int i = 0; i < days.Length; i++)
        {
            days[i] = new CareDaySnapshot(reply.Days[i].DayStartAtUnixMs, Copy(reply.Days[i].Figures));
        }

        CareMemberSnapshot[] members = new CareMemberSnapshot[reply.Members.Length];
        for (int i = 0; i < members.Length; i++)
        {
            CareMemberWire member = reply.Members[i];
            members[i] = new CareMemberSnapshot(
                member.MemberId,
                member.DisplayName,
                member.IsErased,
                member.Replies,
                member.AnsweredWaits,
                member.MedianWaitMs,
                member.AssignedNow);
        }

        return new CareReportSnapshot(
            reply.OpenNow,
            reply.UnassignedNow,
            reply.WaitingNow,
            reply.LongestWaitSinceAtUnixMs,
            Copy(reply.Totals),
            days,
            members,
            reply.MembersTruncated);
    }

    private static CareFiguresSnapshot Copy(CareFiguresWire figures)
        => new(
            figures.NewConversations,
            figures.CustomerMessages,
            figures.Replies,
            figures.AnsweredWaits,
            figures.MedianWaitMs,
            figures.P90WaitMs,
            figures.Within5Minutes,
            figures.Within15Minutes,
            figures.Within60Minutes);
}
