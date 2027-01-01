// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Identity;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Application.Storage;

/// <summary>
/// Deletes files of messages, of any room and of customer conversations, for whoever holds both file rights. A message keeps
/// its text; each file is one transaction with its audit rows, and the changed messages are pushed after it commits. Nothing
/// is sent to a platform: it keeps its own copy.
/// </summary>
public sealed class FileDeletionService : IFileDeletionService
{
    /// <summary>Most files of one request.</summary>
    public const int MaxFiles = 20;

    /// <summary>Most forwarded copies deleted by one request.</summary>
    public const int MaxCopies = 50;

    /// <summary>Most files one member deletes in an hour.</summary>
    public const int HourLimit = 2000;

    // Shorter than the handler's limit, with room for the sum that follows.
    private static readonly TimeSpan s_timeLimit = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan s_sumLimit = TimeSpan.FromSeconds(1);

    private readonly IFileDeletionStore _store;
    private readonly IFileLibraryStore _audit;
    private readonly IMemberDirectoryReader _members;
    private readonly IMemberPermissionResolver _permissions;
    private readonly IChatRealtimeNotifier _notifier;
    private readonly IChannelMessageStore _channelMessages;
    private readonly IConversationRealtimeNotifier _conversations;
    private readonly Action<OrganizationId> _forgetFigures;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LibraryLinkLimiter _limiter;

    /// <summary>Initializes a new <see cref="FileDeletionService"/>.</summary>
    /// <param name="store">The deletion store.</param>
    /// <param name="audit">Writes the audit row of the hour's limit.</param>
    /// <param name="members">Senders of the files.</param>
    /// <param name="permissions">Their rank.</param>
    /// <param name="notifier">Pushes the changed messages of rooms.</param>
    /// <param name="channelMessages">Reads a changed customer message again.</param>
    /// <param name="conversations">Pushes the changed customer messages.</param>
    /// <param name="forgetFigures">Drops the held figures and quota of an organization.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Says that the database failed.</param>
    public FileDeletionService(
        IFileDeletionStore store,
        IFileLibraryStore audit,
        IMemberDirectoryReader members,
        IMemberPermissionResolver permissions,
        IChatRealtimeNotifier notifier,
        IChannelMessageStore channelMessages,
        IConversationRealtimeNotifier conversations,
        Action<OrganizationId> forgetFigures,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(channelMessages);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(forgetFigures);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _audit = audit;
        _members = members;
        _permissions = permissions;
        _notifier = notifier;
        _channelMessages = channelMessages;
        _conversations = conversations;
        _forgetFigures = forgetFigures;
        _time = time;
        _logger = logger;
        _limiter = new LibraryLinkLimiter(time, HourLimit);
    }

    /// <inheritdoc />
    public async Task<FileDeletionOutcome> DeleteAsync(
        RequestContext context,
        IReadOnlyList<Guid> objectIds,
        bool withCopies,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return FileDeletionOutcome.Refused(OpStatus.Unauthorized);
        }

        if (!context.Permissions.HasPermission(Permissions.ComplianceFileRead)
            || !context.Permissions.HasPermission(Permissions.ComplianceFileDelete))
        {
            return FileDeletionOutcome.Refused(OpStatus.Forbidden);
        }

        if (objectIds.Count == 0 || objectIds.Count > MaxFiles)
        {
            return FileDeletionOutcome.Refused(OpStatus.Invalid);
        }

        Guid[] asked = [.. objectIds.Distinct()];
        Run run = new(context);
        using CancellationTokenSource limit = new(s_timeLimit, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);

        Dictionary<Guid, OpStatus> answers = asked.ToDictionary(static id => id, static _ => OpStatus.Unavailable);
        for (int i = 0; i < asked.Length && !limit.IsCancellationRequested && !run.Failed; i++)
        {
            answers[asked[i]] = await this.DeleteOneAsync(run, asked[i], linked.Token, ct).ConfigureAwait(false);
        }

        int copies = 0;
        bool copiesLeft = false;
        if (withCopies && run.Keys.Count > 0 && run.Failed)
        {
            copiesLeft = true;
        }
        else if (withCopies && run.Keys.Count > 0)
        {
            (copies, copiesLeft) = await this.DeleteCopiesAsync(run, asked, linked.Token, ct).ConfigureAwait(false);
        }

        FileRemovalSum sum = await this.SumAsync(context.OrganizationId, run.Keys, ct).ConfigureAwait(false);
        return new FileDeletionOutcome(
            run.LimitHit ? OpStatus.RateLimited : OpStatus.Ok,
            [.. asked.Select(id => new FileDeletionItem(id, answers[id]))],
            copies,
            sum.FreedBytes,
            sum.KeptElsewhere || copiesLeft);
    }

    // Looks again after each batch: a forward that was being sent while its source went is found then.
    private async Task<(int Deleted, bool Left)> DeleteCopiesAsync(Run run, Guid[] asked, CancellationToken limited, CancellationToken ct)
    {
        int deleted = 0;
        List<Guid> tried = [.. asked];
        try
        {
            while (true)
            {
                IReadOnlyList<Guid> found = await _store
                    .ListCopiesAsync(run.Context.OrganizationId, [.. run.Keys], tried, MaxCopies, _time.GetUtcNow(), limited)
                    .ConfigureAwait(false);
                if (found.Count == 0)
                {
                    return (deleted, false);
                }

                for (int i = 0; i < found.Count; i++)
                {
                    if (tried.Count - asked.Length >= MaxCopies || limited.IsCancellationRequested || run.LimitHit || run.Failed)
                    {
                        return (deleted, true);
                    }

                    tried.Add(found[i]);
                    if (await this.DeleteOneAsync(run, found[i], limited, ct).ConfigureAwait(false) == OpStatus.Ok)
                    {
                        deleted++;
                    }
                }

                if (run.Failed)
                {
                    return (deleted, true);
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (deleted, true);
        }
        catch (DbException ex)
        {
            _logger.FileDeletionDatabaseFailed(run.Context.OrganizationId.Value, ex.GetType().Name);
            return (deleted, true);
        }
    }

    private async Task<OpStatus> DeleteOneAsync(Run run, Guid objectId, CancellationToken limited, CancellationToken ct)
    {
        RequestContext context = run.Context;
        try
        {
            FileDeletionCandidate candidate = await _store
                .InspectAsync(context.OrganizationId, objectId, _time.GetUtcNow(), limited)
                .ConfigureAwait(false);
            if (candidate.State != FileDeletionState.Deletable)
            {
                return candidate.State == FileDeletionState.NotFound ? OpStatus.NotFound : OpStatus.Forbidden;
            }

            HashSet<Guid> allowed = [];
            foreach (FileHolder holder in candidate.Holders)
            {
                if (!await this.MayActOnAsync(run, holder, limited).ConfigureAwait(false))
                {
                    return OpStatus.Forbidden;
                }

                _ = allowed.Add(holder.SenderId);
            }

            LibraryGrant grant = _limiter.Take(context.OrganizationId, context.MemberId, [objectId]);
            if (!grant.Allowed.Contains(objectId))
            {
                run.LimitHit = true;
                await this.ReportLimitAsync(context, grant, limited).ConfigureAwait(false);
                return OpStatus.Unavailable;
            }

            FileRemovalStatus? status = null;
            try
            {
                status = candidate.RoomId.Value == Guid.Empty
                    ? await this.RemoveFromConversationsAsync(run, objectId, allowed, limited).ConfigureAwait(false)
                    : await this.RemoveFromRoomAsync(run, objectId, candidate.RoomId, allowed, limited).ConfigureAwait(false);
            }
            finally
            {
                if (status != FileRemovalStatus.Removed)
                {
                    _limiter.GiveBack(context.OrganizationId, context.MemberId, grant);
                }
            }

            return status switch
            {
                FileRemovalStatus.Removed => OpStatus.Ok,
                FileRemovalStatus.NotFound => OpStatus.NotFound,
                FileRemovalStatus.UnderHold => OpStatus.Conflict,
                FileRemovalStatus.Pending => OpStatus.Unavailable,
                FileRemovalStatus.NotAllowed or null or _ => OpStatus.Forbidden,
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return OpStatus.Unavailable;
        }
        catch (DbException ex)
        {
            // The request ends here and still says what it deleted; what was not reached may be asked for again.
            run.Failed = true;
            _logger.FileDeletionDatabaseFailed(context.OrganizationId.Value, ex.GetType().Name);
            return OpStatus.Unavailable;
        }
    }

    private async Task<FileRemovalStatus> RemoveFromRoomAsync(
        Run run,
        Guid objectId,
        RoomId roomId,
        HashSet<Guid> allowed,
        CancellationToken limited)
    {
        RequestContext context = run.Context;
        DateTimeOffset now = _time.GetUtcNow();
        FileRemovalResult result = await _store
            .RemoveAsync(
                context.OrganizationId,
                new FileRemoval(objectId, roomId, allowed, context.MemberId, now),
                (messageId, senderId, sizeBytes) => Audit(
                    context,
                    AuditDetail.FileDeleted(objectId, messageId, roomId.Value, sizeBytes),
                    now,
                    new MemberId(senderId),
                    messageId),
                limited)
            .ConfigureAwait(false);
        if (result.Status != FileRemovalStatus.Removed)
        {
            return result.Status;
        }

        this.Removed(run, result.ObjectKey);
        foreach (FileRemovedMessage removed in result.Messages)
        {
            // The change is committed: it is pushed whatever became of the caller.
            await _notifier.PublishRoomMessageChangedAsync(
                context.OrganizationId,
                removed.Message,
                removed.HiddenFrom,
                RoomTimelineEventKind.MessageEdited,
                excludeConnectionKey: null,
                ct: CancellationToken.None).ConfigureAwait(false);
        }

        return FileRemovalStatus.Removed;
    }

    private async Task<FileRemovalStatus> RemoveFromConversationsAsync(
        Run run,
        Guid objectId,
        HashSet<Guid> allowed,
        CancellationToken limited)
    {
        RequestContext context = run.Context;
        DateTimeOffset now = _time.GetUtcNow();
        CustomerFileRemovalResult result = await _store
            .RemoveFromConversationsAsync(
                context.OrganizationId,
                new CustomerFileRemoval(objectId, allowed, context.MemberId, now),
                (holder, sizeBytes) => Audit(
                    context,
                    AuditDetail.FileDeleted(objectId, holder.MessageId, holder.ConversationId, sizeBytes),
                    now,
                    holder.SenderMemberId == Guid.Empty ? null : new MemberId(holder.SenderMemberId),
                    holder.MessageId),
                limited)
            .ConfigureAwait(false);
        if (result.Status != FileRemovalStatus.Removed)
        {
            return result.Status;
        }

        this.Removed(run, result.ObjectKey);
        for (int i = 0; i < result.Messages.Count; i++)
        {
            await this.PushAsync(context.OrganizationId, result.Messages[i].MessageId).ConfigureAwait(false);
        }

        return FileRemovalStatus.Removed;
    }

    private void Removed(Run run, string objectKey)
    {
        _ = run.Keys.Add(objectKey);
        _forgetFigures(run.Context.OrganizationId);
    }

    [SuppressMessage("Design", "CA1031", Justification = "The file is deleted; a device that misses the push catches up by its change cursor.")]
    private async Task PushAsync(OrganizationId organizationId, Guid messageId)
    {
        try
        {
            ChannelMessageRecord? message = await _channelMessages
                .GetMessageAsync(organizationId, messageId, CancellationToken.None)
                .ConfigureAwait(false);
            if (message is not null)
            {
                await _conversations.PublishChannelMessageAsync(organizationId, message, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.FileRemovalPushFailed(organizationId.Value, ex.GetType().Name);
        }
    }

    // One's own file, an erased sender's, a file no member sent, and a sender whose rank is strictly lower; a standing owner
    // acts on everyone.
    private async Task<bool> MayActOnAsync(Run run, FileHolder holder, CancellationToken ct)
    {
        if (holder.SenderId == Guid.Empty
            || holder.SenderId == run.Context.MemberId.Value
            || holder.SenderIsErased
            || RoleAuthorizationPolicy.IsStandingOwner(run.Context.Permissions))
        {
            return true;
        }

        if (run.Ranks.TryGetValue(holder.SenderId, out bool held))
        {
            return held;
        }

        MemberRecord? sender = await _members
            .GetMemberAsync(run.Context.OrganizationId, new MemberId(holder.SenderId), ct)
            .ConfigureAwait(false);
        bool may = false;
        if (sender is not null)
        {
            EffectivePermissionSet rank = await _permissions.ResolveEffectivePermissionsAsync(sender, ct).ConfigureAwait(false);
            may = RoleAuthorizationPolicy.HasStrictPriorityAuthority(run.Context.Permissions, rank.MaxPriority);
        }

        run.Ranks[holder.SenderId] = may;
        return may;
    }

    private async Task ReportLimitAsync(RequestContext context, LibraryGrant grant, CancellationToken ct)
    {
        if (!grant.ReportLimit)
        {
            return;
        }

        bool written = false;
        try
        {
            await _audit
                .RecordAsync(context.OrganizationId, Audit(context, AuditDetail.FileLimitReached(HourLimit), _time.GetUtcNow()), ct)
                .ConfigureAwait(false);
            written = true;
        }
        finally
        {
            if (!written)
            {
                _limiter.GiveBack(context.OrganizationId, context.MemberId, grant);
            }
        }
    }

    // The files are deleted by now, so a slow sum does not hold the answer back.
    private async Task<FileRemovalSum> SumAsync(OrganizationId organizationId, HashSet<string> keys, CancellationToken ct)
    {
        if (keys.Count == 0)
        {
            return new FileRemovalSum(0, false);
        }

        using CancellationTokenSource limit = new(s_sumLimit, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        try
        {
            return await _store.SumFreedAsync(organizationId, [.. keys], linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new FileRemovalSum(0, false);
        }
        catch (DbException ex)
        {
            _logger.FileDeletionDatabaseFailed(organizationId.Value, ex.GetType().Name);
            return new FileRemovalSum(0, false);
        }
    }

    private static AuditLogEntry Audit(
        RequestContext context,
        string detail,
        DateTimeOffset now,
        MemberId? sender = null,
        Guid? messageId = null)
        => AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.FileDeleted,
            now,
            targetMemberId: sender,
            detailJson: detail,
            targetKind: messageId is null ? null : AuditTargetKind.Message,
            targetId: messageId);

    // What one request has found and done.
    private sealed class Run(RequestContext context)
    {
        public RequestContext Context { get; } = context;

        public Dictionary<Guid, bool> Ranks { get; } = [];

        public HashSet<string> Keys { get; } = new(StringComparer.Ordinal);

        public bool LimitHit { get; set; }

        // The database failed: no further file is tried.
        public bool Failed { get; set; }
    }
}
