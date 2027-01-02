// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Domain.Identifiers;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Realtime;

/// <summary>Best-effort realtime operations whose failures are reported (throttled) instead of silently swallowed.</summary>
internal enum RealtimeOperation
{
    RoomListChanged,
    ConversationLabelsChanged,
    ContactsChanged,
    RoomTimeline,
    MemberPermissionsChanged,
    SessionRevoked,
    ChannelMessage,
    ConversationChanged,
    ConversationRemoved,
    ConversationMarkerChanged,
    ConversationHistoryFetchFinished,
    RoutingSettingsChanged,
    AgentAvailabilityChanged,
    ChannelAccountStatusChanged,
    QrLoginUpdated,
    TagsChanged,
    ConversationTagsChanged,
    ChannelContactChanged,
    FollowUpChanged,
    FollowUpDue,
    QuickRepliesChanged,
    AudienceResolution,
    AudienceFanOutManagers, AudienceFanOutAssignee,
    AudienceResolverMissing,
    RoomTyping, RoomReadReceipt,
    OrganizationProfileChanged,
    AnnouncementsChanged,
    PasswordGateReleased,
    RoomMembersChanged,
    DealsChanged, DealStagesChanged,
    ChannelPollChanged, ChannelPollReadFinished, ChannelPollActionFinished,
    ChannelFriendInviteChanged,
    ChannelOperationFinished, ChannelLiveSignal,
}

/// <summary>
/// Throttled reporter for swallowed realtime push failures. Logs ids, the operation name, the exception type name and
/// counts only; never the exception object, message or any payload. Cancellation is never reported.
/// </summary>
internal sealed class RealtimeFailureLog
{
    internal static readonly TimeSpan DefaultWindow = TimeSpan.FromSeconds(30);

    private static readonly string[] s_names = Enum.GetNames<RealtimeOperation>();

    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly TimeSpan _window;
    private readonly long[] _lastLogged = new long[s_names.Length];
    private readonly bool[] _everLogged = new bool[s_names.Length];
    private readonly int[] _suppressed = new int[s_names.Length];
    private readonly Lock _gate = new();

    public RealtimeFailureLog(ILogger logger, TimeProvider time, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(time);
        _logger = logger;
        _time = time;
        _window = window;
    }

    public static RealtimeFailureLog Disabled { get; } = new(NullLogger.Instance, TimeProvider.System, DefaultWindow);

    public void Report(RealtimeOperation operation, OrganizationId organizationId, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is OperationCanceledException || !this.TryAcquire(operation, out int suppressed))
        {
            return;
        }

        _logger.RealtimePushFailed(s_names[(int)operation], organizationId.Value, exception.GetType().Name, suppressed);
    }

    public void ReportAudienceResolutionFailed(OrganizationId organizationId, Guid conversationId, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is OperationCanceledException || !this.TryAcquire(RealtimeOperation.AudienceResolution, out int suppressed))
        {
            return;
        }

        _logger.RealtimeAudienceResolutionFailed(organizationId.Value, conversationId, exception.GetType().Name, suppressed);
    }

    public void ReportResolverMissing(OrganizationId organizationId)
    {
        if (!this.TryAcquire(RealtimeOperation.AudienceResolverMissing, out int suppressed))
        {
            return;
        }

        _logger.RealtimeAudienceResolverMissing(organizationId.Value, suppressed);
    }

    // The lock only guards the timestamp/counter bookkeeping; logging happens outside it.
    private bool TryAcquire(RealtimeOperation operation, out int suppressed)
    {
        int index = (int)operation;
        long now = _time.GetTimestamp();
        lock (_gate)
        {
            if (_everLogged[index] && _time.GetElapsedTime(_lastLogged[index], now) < _window)
            {
                _suppressed[index]++;
                suppressed = 0;
                return false;
            }

            _everLogged[index] = true;
            _lastLogged[index] = now;
            suppressed = _suppressed[index];
            _suppressed[index] = 0;
            return true;
        }
    }
}
