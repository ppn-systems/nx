// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Storage;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Storage;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// In-memory implementation of every omnichannel persistence port for application-layer tests. It models the inbox, outbound job, and
/// connector-command behavior the omnichannel service relies on; connector-only operations are intentionally unsupported.
/// </summary>
public sealed class InMemoryOmnichannelStore :
    IChannelRegistryStore,
    IOrganizationDirectory,
    IChannelAccountStore,
    IEgressProxyStore,
    IAccessTokenAccountStore,
    IConnectorCommandStore,
    IInboundEventStore,
    IInboundMediaStore,
    IInboundMessageStore,
    IConversationStore,
    IChannelMessageStore,
    IOutboundMessageStore,
    IOutboundJobStore,
    IReactionJobStore,
    IChannelMessageStateStore,
    IChannelLiveSignalStore,
    IMediaObjectStore,
    IContactAvatarStore
{
    private readonly System.Threading.Lock _gate = new();

    // Change cursors, as the database triggers stamp them: a message that is new or differs from what was last seen
    // gets the next value of its organization. Stamping happens at the reads, so no write can forget it.
    private readonly Dictionary<(OrganizationId OrganizationId, Guid MessageId), ChannelMessageRecord> _stamped = [];
    private readonly Dictionary<OrganizationId, long> _modSeqs = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), ChannelAccountRecord> _accounts = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), ConversationRecord> _conversations = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), string> _contactNames = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), string> _keptNames = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), string> _contactNameOverrides = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid AccountId, string ProviderUserId), (Guid ContactId, string Name)> _identities = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), (string Phone, bool AgentSet)> _contactPhones = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid ConversationId), List<ChannelMessageRecord>> _messages = [];
    private readonly Dictionary<Guid, IReadOnlyList<ChannelMention>> _mentions = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid ConversationId, MemberId MemberId), long> _reads = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), ConnectorCommandRecord> _commands = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), byte[]> _material = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), EgressProxyRecord> _proxies = [];
    private readonly List<RecordedAudit> _audits = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), StorageObjectRecord> _mediaObjects = [];
    private readonly List<OutboundJobRecord> _jobs = [];
    private readonly Dictionary<Guid, OutboundPart> _jobParts = [];
    private readonly HashSet<Guid> _sendStarted = [];
    private readonly List<(InboundEventRecord Event, DateTimeOffset? ProcessedAt)> _inboundEvents = [];
    private readonly Dictionary<Guid, DateTimeOffset> _inboundDeadLetteredAt = [];
    private readonly Dictionary<Guid, DateTimeOffset> _inboundReceivedAt = [];
    private readonly TimeProvider _time;

    /// <summary>Initializes a new instance of the <see cref="InMemoryOmnichannelStore"/> class.</summary>
    /// <param name="time">Clock used for processed and outbound timestamps; the system clock when <see langword="null"/>.</param>
    public InMemoryOmnichannelStore(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>Gets or sets the in-memory routing store used to evaluate inbox visibility modes in list queries.</summary>
    public InMemoryRoutingStore? Routing { get; set; }

    /// <summary>Gets which <see cref="OutboundPart"/> each send job (by job id) delivers; a job absent from the map is <see cref="OutboundPart.Whole"/>.</summary>
    public IReadOnlyDictionary<Guid, OutboundPart> OutboundJobParts
    {
        get
        {
            lock (_gate)
            {
                return new Dictionary<Guid, OutboundPart>(_jobParts);
            }
        }
    }

    /// <summary>Gets a snapshot of every outbound job created through the store.</summary>
    public IReadOnlyList<OutboundJobRecord> OutboundJobs
    {
        get
        {
            lock (_gate)
            {
                return [.. _jobs];
            }
        }
    }

    /// <summary>Gets a snapshot of every connector command created through the store.</summary>
    public IReadOnlyList<ConnectorCommandRecord> Commands
    {
        get
        {
            lock (_gate)
            {
                return [.. _commands.Values];
            }
        }
    }

    /// <summary>Audit rows the store wrote together with its changes, in write order.</summary>
    public IReadOnlyList<RecordedAudit> Audits
    {
        get
        {
            lock (_gate)
            {
                return [.. _audits];
            }
        }
    }

    /// <summary>Returns the stored ciphertext of an account regardless of organization-scoped access checks (for assertions).</summary>
    public byte[]? PeekMaterial(OrganizationId organizationId, Guid channelAccountId)
    {
        lock (_gate)
        {
            return _material.TryGetValue((organizationId, channelAccountId), out byte[]? blob) ? blob : null;
        }
    }

    /// <summary>One audit entry written by the in-memory store.</summary>
    public sealed record RecordedAudit(OrganizationId OrganizationId, MemberId ActorMemberId, AuditAction Action, Guid? TargetId, string DetailJson);

    /// <summary>Seeds a channel account.</summary>
    public void SeedAccount(ChannelAccountRecord account)
    {
        ArgumentNullException.ThrowIfNull(account);
        lock (_gate)
        {
            _accounts[(account.OrganizationId, account.Id)] = account;
        }
    }

    /// <summary>Seeds a conversation and its contact name.</summary>
    public void SeedConversation(ConversationRecord conversation, string contactDisplayName)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        lock (_gate)
        {
            _conversations[(conversation.OrganizationId, conversation.Id)] = conversation;
            _contactNames[(conversation.OrganizationId, conversation.ContactId)] = contactDisplayName;
            if (!_messages.ContainsKey((conversation.OrganizationId, conversation.Id)))
            {
                _messages[(conversation.OrganizationId, conversation.Id)] = [];
            }
        }
    }

    /// <summary>Seeds an inbound customer message and advances the conversation head.</summary>
    public ChannelMessageRecord SeedInboundMessage(OrganizationId organizationId, Guid conversationId, string body, DateTimeOffset at, Guid? attachmentObjectId = null)
    {
        lock (_gate)
        {
            ConversationRecord conversation = _conversations[(organizationId, conversationId)];
            long seq = conversation.LastSeq + 1;
            ChannelMessageRecord message = new()
            {
                OrganizationId = organizationId,
                ConversationId = conversationId,
                Seq = seq,
                Id = Guid.CreateVersion7(),
                Direction = MessageDirection.Inbound,
                ProviderMessageId = Guid.NewGuid().ToString("N"),
                Body = body,
                DeliveryState = DeliveryState.None,
                AttachmentObjectId = attachmentObjectId,
                AttachmentContentType = attachmentObjectId is null ? string.Empty : "image/png",
                CreatedAt = at,
            };
            _messages[(organizationId, conversationId)].Add(message);
            _conversations[(organizationId, conversationId)] = conversation with { LastSeq = seq, LastMessageAt = at, LastInboundAt = at };
            return message;
        }
    }

    public Task<IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)>> ListRegisteredChannelAccountsAsync(
        ChannelKind kind,
        CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<OrganizationId> ids = [.. _accounts.Keys.Select(static k => k.OrganizationId).Distinct()];
            return Task.FromResult(ids);
        }
    }

    /// <summary>Seeds an egress proxy.</summary>
    public void SeedProxy(EgressProxyRecord proxy)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        lock (_gate)
        {
            _proxies[(proxy.OrganizationId, proxy.Id)] = proxy;
        }
    }

    public Task<IReadOnlyList<EgressProxyUsage>> ListEgressProxiesAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<EgressProxyUsage> rows =
            [
                .. _proxies.Values
                    .Where(p => p.OrganizationId == organizationId)
                    .OrderBy(static p => p.Name, StringComparer.Ordinal)
                    .Select(p => new EgressProxyUsage(p, _accounts.Values.Count(a => a.OrganizationId == organizationId && a.EgressProxyId == p.Id))),
            ];
            return Task.FromResult(rows);
        }
    }

    public Task<EgressProxyRecord?> GetEgressProxyAsync(OrganizationId organizationId, Guid proxyId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _ = _proxies.TryGetValue((organizationId, proxyId), out EgressProxyRecord? proxy);
            return Task.FromResult(proxy);
        }
    }

    public Task<EgressProxyChange> CreateEgressProxyAsync(EgressProxyRecord proxy, MemberId actorMemberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        _ = nowUtc;
        _ = ct;
        lock (_gate)
        {
            if (_proxies.Values.Count(p => p.OrganizationId == proxy.OrganizationId) >= EgressProxyRules.MaxPerOrganization)
            {
                return Task.FromResult(EgressProxyChange.LimitReached);
            }

            _proxies[(proxy.OrganizationId, proxy.Id)] = proxy;
            _audits.Add(new RecordedAudit(proxy.OrganizationId, actorMemberId, AuditAction.EgressProxyCreated, proxy.Id, ProxyDetailFor(proxy.Id)));
            return Task.FromResult(EgressProxyChange.Applied);
        }
    }

    public Task<EgressProxyChange> UpdateEgressProxyAsync(
        EgressProxyRecord proxy,
        int expectedRevision,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        _ = nowUtc;
        _ = ct;
        lock (_gate)
        {
            if (!_proxies.TryGetValue((proxy.OrganizationId, proxy.Id), out EgressProxyRecord? stored) || stored.Revision != expectedRevision)
            {
                return Task.FromResult(EgressProxyChange.Conflict);
            }

            _proxies[(proxy.OrganizationId, proxy.Id)] = proxy;
            _audits.Add(new RecordedAudit(proxy.OrganizationId, actorMemberId, AuditAction.EgressProxyChanged, proxy.Id, ProxyDetailFor(proxy.Id)));
            return Task.FromResult(EgressProxyChange.Applied);
        }
    }

    public Task<EgressProxyChange> DeleteEgressProxyAsync(
        OrganizationId organizationId,
        Guid proxyId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = nowUtc;
        _ = ct;
        lock (_gate)
        {
            if (!_proxies.ContainsKey((organizationId, proxyId)))
            {
                return Task.FromResult(EgressProxyChange.NotFound);
            }

            if (_accounts.Values.Any(a => a.OrganizationId == organizationId && a.EgressProxyId == proxyId))
            {
                return Task.FromResult(EgressProxyChange.Conflict);
            }

            _ = _proxies.Remove((organizationId, proxyId));
            _audits.Add(new RecordedAudit(organizationId, actorMemberId, AuditAction.EgressProxyDeleted, proxyId, ProxyDetailFor(proxyId)));
            return Task.FromResult(EgressProxyChange.Applied);
        }
    }

    public Task<EgressProxyChange> SetChannelAccountProxyAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        Guid? proxyId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = nowUtc;
        _ = ct;
        lock (_gate)
        {
            if (!_accounts.TryGetValue((organizationId, channelAccountId), out ChannelAccountRecord? account)
                || (proxyId is { } wanted && !_proxies.ContainsKey((organizationId, wanted))))
            {
                return Task.FromResult(EgressProxyChange.NotFound);
            }

            if (account.EgressProxyId == proxyId)
            {
                return Task.FromResult(EgressProxyChange.Unchanged);
            }

            _accounts[(organizationId, channelAccountId)] = account with { EgressProxyId = proxyId };
            string detail = string.Concat(
                "{\"channelAccountId\":\"",
                channelAccountId.ToString("D"),
                "\",\"proxyId\":\"",
                (proxyId ?? account.EgressProxyId!.Value).ToString("D"),
                "\"}");
            _audits.Add(new RecordedAudit(
                organizationId,
                actorMemberId,
                AuditAction.ChannelAccountProxyChanged,
                channelAccountId,
                detail));
            return Task.FromResult(EgressProxyChange.Applied);
        }
    }

    public Task<IReadOnlyDictionary<Guid, EgressProxyBinding>> ListProxyBindingsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyDictionary<Guid, EgressProxyBinding> bindings = _accounts.Values
                .Where(a => a.OrganizationId == organizationId)
                .ToDictionary(
                    static a => a.Id,
                    a => new EgressProxyBinding(
                        a.EgressProxyId,
                        a.EgressProxyId is { } id && _proxies.TryGetValue((organizationId, id), out EgressProxyRecord? proxy) ? proxy.Revision : 0));
            return Task.FromResult(bindings);
        }
    }

    public Task<EgressProxyChange> TryCreateProxyCheckAsync(ConnectorCommandRecord command, Guid proxyId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        _ = ct;
        lock (_gate)
        {
            if (!_proxies.ContainsKey((command.OrganizationId, proxyId)))
            {
                return Task.FromResult(EgressProxyChange.NotFound);
            }

            string marker = proxyId.ToString("D");
            if (_commands.Values.Any(c => c.OrganizationId == command.OrganizationId
                && c.Kind == ConnectorCommandKind.CheckProxy
                && c.State is ConnectorCommandState.Pending or ConnectorCommandState.Running
                && c.ExpiresAt > command.CreatedAt
                && c.PayloadJson?.Contains(marker, StringComparison.Ordinal) == true))
            {
                return Task.FromResult(EgressProxyChange.Conflict);
            }

            _commands[(command.OrganizationId, command.Id)] = command;
            return Task.FromResult(EgressProxyChange.Applied);
        }
    }

    public Task SaveProxyCheckAsync(
        OrganizationId organizationId,
        Guid proxyId,
        int revision,
        EgressProxyCheckOutcome outcome,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (_proxies.TryGetValue((organizationId, proxyId), out EgressProxyRecord? proxy) && proxy.Revision == revision)
            {
                _proxies[(organizationId, proxyId)] = proxy with { CheckOutcome = outcome, CheckedAt = nowUtc };
            }
        }

        return Task.CompletedTask;
    }

    private static string ProxyDetailFor(Guid proxyId) => string.Concat("{\"proxyId\":\"", proxyId.ToString("D"), "\"}");

    public Task<ChannelAccountRecord> UpsertChannelAccountAsync(ChannelAccountRecord account, CancellationToken ct = default)
    {
        _ = ct;
        this.SeedAccount(account);
        return Task.FromResult(account);
    }

    public Task<bool> TryCreateProxiedChannelAccountAsync(ChannelAccountRecord account, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        _ = ct;
        lock (_gate)
        {
            if (account.EgressProxyId is not { } proxyId || !_proxies.ContainsKey((account.OrganizationId, proxyId)))
            {
                return Task.FromResult(false);
            }

            this.SeedAccount(account);
            _audits.Add(new RecordedAudit(account.OrganizationId, account.CreatedByMemberId, AuditAction.ChannelAccountProxyChanged, account.Id, ProxyDetailFor(proxyId)));
            return Task.FromResult(true);
        }
    }

    public Task<ChannelAccountRecord?> GetChannelAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _ = _accounts.TryGetValue((organizationId, channelAccountId), out ChannelAccountRecord? account);
            return Task.FromResult(account);
        }
    }

    public Task<ChannelAccountRecord?> FindChannelAccountByExternalUidAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        string externalAccountUid,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            ChannelAccountRecord? found = _accounts.Values.FirstOrDefault(a =>
                a.OrganizationId == organizationId
                && a.Kind == kind
                && string.Equals(a.ExternalAccountUid, externalAccountUid, StringComparison.Ordinal));
            return Task.FromResult(found);
        }
    }

    public Task<IReadOnlyList<ChannelAccountRecord>> ListChannelAccountsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<ChannelAccountRecord> rows = [.. _accounts.Values.Where(a => a.OrganizationId == organizationId).OrderBy(static a => a.CreatedAt)];
            return Task.FromResult(rows);
        }
    }

    public Task<ChannelAccountManagerChange> SetChannelAccountManagerAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        MemberId? managerMemberId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = actorMemberId;
        _ = nowUtc;
        _ = ct;
        lock (_gate)
        {
            if (!_accounts.TryGetValue((organizationId, channelAccountId), out ChannelAccountRecord? account))
            {
                return Task.FromResult(ChannelAccountManagerChange.NotFound);
            }

            if (account.ManagerMemberId == managerMemberId)
            {
                return Task.FromResult(ChannelAccountManagerChange.Unchanged);
            }

            _accounts[(organizationId, channelAccountId)] = account with { ManagerMemberId = managerMemberId };
            return Task.FromResult(ChannelAccountManagerChange.Applied);
        }
    }

    // Who is served is judged by the database's clock when an account is read, which only PostgreSQL tests can show.
    public Task MarkChannelAccountsServedAsync(OrganizationId organizationId, IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task SetChannelAccountStateAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ChannelAccountState state,
        string reason,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (_accounts.TryGetValue((organizationId, channelAccountId), out ChannelAccountRecord? account))
            {
                _accounts[(organizationId, channelAccountId)] = account with { State = state, StateReason = reason };
            }
        }

        return Task.CompletedTask;
    }

    public Task<bool> TryExpireChannelAccountAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        DateTimeOffset? lastConnectedAt,
        string reason,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_accounts.TryGetValue((organizationId, channelAccountId), out ChannelAccountRecord? account)
                || account.State != ChannelAccountState.Active
                || account.LastConnectedAt != lastConnectedAt)
            {
                return Task.FromResult(false);
            }

            _accounts[(organizationId, channelAccountId)] = account with { State = ChannelAccountState.NeedsRelogin, StateReason = reason };
            return Task.FromResult(true);
        }
    }

    public Task SaveSessionMaterialAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        byte[] encryptedMaterial,
        string externalAccountUid,
        string displayName,
        CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<byte[]?> GetSessionMaterialAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            return Task.FromResult(_material.TryGetValue((organizationId, channelAccountId), out byte[]? blob) ? (byte[]?)blob.Clone() : null);
        }
    }

    public Task<AccessTokenAccountChange> ConnectAccessTokenAccountAsync(
        ChannelAccountRecord account,
        byte[] encryptedToken,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        bool replacesExistingToken = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(encryptedToken);
        _ = ct;
        lock (_gate)
        {
            bool exists = _accounts.TryGetValue((account.OrganizationId, account.Id), out ChannelAccountRecord? current);
            if (exists && current!.Kind != account.Kind)
            {
                return Task.FromResult(AccessTokenAccountChange.NotFound);
            }

            // ux_omni_registry_facebook_page (deployment-wide) and ux_omni_channel_account_external (per organization).
            string? uid = exists ? current!.ExternalAccountUid : account.ExternalAccountUid;
            bool taken = _accounts.Values.Any(a =>
                a.Kind == account.Kind
                && string.Equals(a.ExternalAccountUid, uid, StringComparison.Ordinal)
                && !(a.OrganizationId == account.OrganizationId && a.Id == account.Id));
            if (taken)
            {
                return Task.FromResult(AccessTokenAccountChange.Conflict);
            }

            ChannelAccountRecord saved = exists
                ? current! with
                {
                    DisplayName = account.DisplayName,
                    State = ChannelAccountState.Active,
                    StateReason = string.Empty,
                    UpdatedAt = nowUtc,
                    LastConnectedAt = nowUtc,
                }
                : account with
                {
                    State = ChannelAccountState.Active,
                    StateReason = string.Empty,
                    CreatedAt = nowUtc,
                    UpdatedAt = nowUtc,
                    LastConnectedAt = nowUtc,
                };
            _accounts[(account.OrganizationId, account.Id)] = saved;
            _material[(account.OrganizationId, account.Id)] = (byte[])encryptedToken.Clone();
            _audits.Add(new RecordedAudit(account.OrganizationId, actorMemberId, replacesExistingToken ? AuditAction.ChannelAccountTokenUpdated : AuditAction.ChannelAccountConnected, account.Id, DetailFor(account.Id)));
            return Task.FromResult(AccessTokenAccountChange.Applied);
        }
    }

    public Task<AccessTokenAccountChange> DisconnectAccessTokenAccountAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        Guid channelAccountId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_accounts.TryGetValue((organizationId, channelAccountId), out ChannelAccountRecord? account)
                || account.Kind != kind)
            {
                return Task.FromResult(AccessTokenAccountChange.NotFound);
            }

            if (account.State == ChannelAccountState.Disabled && !_material.ContainsKey((organizationId, channelAccountId)))
            {
                return Task.FromResult(AccessTokenAccountChange.Unchanged);
            }

            _accounts[(organizationId, channelAccountId)] = account with
            {
                State = ChannelAccountState.Disabled,
                StateReason = "disconnected",
                UpdatedAt = nowUtc,
            };
            _ = _material.Remove((organizationId, channelAccountId));
            _audits.Add(new RecordedAudit(organizationId, actorMemberId, AuditAction.ChannelAccountDisconnected, channelAccountId, DetailFor(channelAccountId)));
            return Task.FromResult(AccessTokenAccountChange.Applied);
        }
    }

    private static string DetailFor(Guid channelAccountId)
        => string.Concat("{\"channelAccountId\":\"", channelAccountId.ToString("D"), "\"}");

    public Task<bool> InboundEventExistsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerEventKey,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            foreach ((InboundEventRecord existing, _) in _inboundEvents)
            {
                if (existing.OrganizationId == organizationId
                    && existing.ChannelAccountId == channelAccountId
                    && string.Equals(existing.ProviderEventKey, providerEventKey, StringComparison.Ordinal))
                {
                    return Task.FromResult(true);
                }
            }

            return Task.FromResult(false);
        }
    }

    public Task<bool> TryEnqueueInboundEventAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerEventKey,
        string payloadJson,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            foreach ((InboundEventRecord existing, _) in _inboundEvents)
            {
                if (existing.OrganizationId == organizationId
                    && existing.ChannelAccountId == channelAccountId
                    && string.Equals(existing.ProviderEventKey, providerEventKey, StringComparison.Ordinal))
                {
                    return Task.FromResult(false);
                }
            }

            Guid eventId = Guid.CreateVersion7();
            _inboundReceivedAt[eventId] = _time.GetUtcNow();
            ChannelKind kind = _accounts.TryGetValue((organizationId, channelAccountId), out ChannelAccountRecord? account)
                ? account.Kind
                : default;
            _inboundEvents.Add((
                new InboundEventRecord
                {
                    OrganizationId = organizationId,
                    Id = eventId,
                    ChannelAccountId = channelAccountId,
                    ChannelKind = kind,
                    ProviderEventKey = providerEventKey,
                    PayloadJson = payloadJson,
                },
                null));
            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<InboundEventRecord>> ClaimInboundEventsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<InboundEventRecord> claimed =
            [
                .. _inboundEvents
                    .Where(e => e.ProcessedAt is null && !_inboundDeadLetteredAt.ContainsKey(e.Event.Id) && e.Event.OrganizationId == organizationId
                        && !(AwaitsMedia(e.Event.PayloadJson) && _inboundReceivedAt[e.Event.Id] > _time.GetUtcNow() - IInboundMediaStore.MediaHold))
                    .OrderBy(e => _inboundReceivedAt[e.Event.Id])
                    .ThenBy(static e => e.Event.Id)
                    .Select(e => _accounts.TryGetValue((organizationId, e.Event.ChannelAccountId), out ChannelAccountRecord? account)
                        ? e.Event with { ChannelKind = account.Kind, AccountState = account.State }
                        : e.Event)
                    .Take(limit),
            ];
            return Task.FromResult(claimed);
        }
    }

    // Mirrors the SQL "awaiting media" predicate: an attachment still carries a source URL.
    private static bool AwaitsMedia(string payloadJson)
        => payloadJson.Contains("\"sourceUrl\"", StringComparison.Ordinal);

    public Task<IReadOnlyList<InboundEventRecord>> ClaimMediaEventsAsync(OrganizationId organizationId, Guid channelAccountId, int limit, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<InboundEventRecord> claimed =
            [
                .. _inboundEvents
                    .Where(e => e.ProcessedAt is null
                        && !_inboundDeadLetteredAt.ContainsKey(e.Event.Id)
                        && e.Event.OrganizationId == organizationId
                        && e.Event.ChannelAccountId == channelAccountId
                        && AwaitsMedia(e.Event.PayloadJson)
                        && _inboundReceivedAt[e.Event.Id] > _time.GetUtcNow() - IInboundMediaStore.MediaHold)
                    .OrderBy(e => _inboundReceivedAt[e.Event.Id])
                    .ThenBy(static e => e.Event.Id)
                    .Select(e => e.Event)
                    .Take(limit),
            ];
            return Task.FromResult(claimed);
        }
    }

    public Task<bool> CompleteMediaAsync(OrganizationId organizationId, Guid eventId, string rewrittenPayloadJson, string? errorCode, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            for (int i = 0; i < _inboundEvents.Count; i++)
            {
                (InboundEventRecord record, DateTimeOffset? processedAt) = _inboundEvents[i];
                if (record.OrganizationId == organizationId && record.Id == eventId && processedAt is null && !_inboundDeadLetteredAt.ContainsKey(eventId) && AwaitsMedia(record.PayloadJson))
                {
                    _inboundEvents[i] = (record with { PayloadJson = rewrittenPayloadJson, Attempts = 0 }, null);
                    return Task.FromResult(true);
                }
            }

            return Task.FromResult(false);
        }
    }

    public Task<bool> ReleaseMediaAsync(OrganizationId organizationId, Guid eventId, string errorCode, TimeSpan retryDelay, CancellationToken ct = default)
    {
        _ = ct;
        ArgumentOutOfRangeException.ThrowIfLessThan(retryDelay, TimeSpan.Zero);
        lock (_gate)
        {
            return Task.FromResult(!_inboundDeadLetteredAt.ContainsKey(eventId)
                && _inboundEvents.Any(e => e.Event.OrganizationId == organizationId && e.Event.Id == eventId && e.ProcessedAt is null && AwaitsMedia(e.Event.PayloadJson)));
        }
    }

    public Task MarkInboundEventProcessedAsync(OrganizationId organizationId, Guid eventId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            for (int i = 0; i < _inboundEvents.Count; i++)
            {
                if (_inboundEvents[i].Event.OrganizationId == organizationId && _inboundEvents[i].Event.Id == eventId)
                {
                    _inboundEvents[i] = (_inboundEvents[i].Event, _time.GetUtcNow());
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task<int> RedactProcessedInboundPayloadsAsync(OrganizationId organizationId, DateTimeOffset processedBefore, int limit, CancellationToken ct = default)
    {
        _ = ct;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        lock (_gate)
        {
            int redacted = 0;
            for (int i = 0; i < _inboundEvents.Count && redacted < limit; i++)
            {
                (InboundEventRecord record, DateTimeOffset? processedAt) = _inboundEvents[i];
                if (record.OrganizationId == organizationId
                    && processedAt is { } at
                    && at < processedBefore
                    && !string.Equals(record.PayloadJson, "{}", StringComparison.Ordinal))
                {
                    _inboundEvents[i] = (record with { PayloadJson = "{}" }, processedAt);
                    redacted++;
                }
            }

            return Task.FromResult(redacted);
        }
    }

    public Task ReleaseInboundEventAsync(OrganizationId organizationId, Guid eventId, string errorCode, TimeSpan retryDelay, CancellationToken ct = default)
        => this.MarkInboundEventProcessedAsync(organizationId, eventId, ct);

    public Task DeadLetterInboundEventAsync(OrganizationId organizationId, Guid eventId, string errorCode, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (_inboundEvents.Any(e => e.Event.OrganizationId == organizationId && e.Event.Id == eventId && e.ProcessedAt is null))
            {
                _ = _inboundDeadLetteredAt.TryAdd(eventId, _time.GetUtcNow());
            }
        }

        return Task.CompletedTask;
    }

    public Task<int> CountDeadLetteredInboundEventsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            return Task.FromResult(_inboundEvents.Count(e =>
                e.Event.OrganizationId == organizationId && e.ProcessedAt is null && _inboundDeadLetteredAt.ContainsKey(e.Event.Id)));
        }
    }

    // No legal hold here: this double holds no organization.
    public Task<int> RedactDeadLetteredInboundPayloadsAsync(OrganizationId organizationId, DateTimeOffset deadLetteredBefore, int limit, CancellationToken ct = default)
    {
        _ = ct;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        lock (_gate)
        {
            int redacted = 0;
            for (int i = 0; i < _inboundEvents.Count && redacted < limit; i++)
            {
                (InboundEventRecord record, DateTimeOffset? processedAt) = _inboundEvents[i];
                if (record.OrganizationId == organizationId
                    && processedAt is null
                    && _inboundDeadLetteredAt.TryGetValue(record.Id, out DateTimeOffset at)
                    && at < deadLetteredBefore
                    && !string.Equals(record.PayloadJson, "{}", StringComparison.Ordinal))
                {
                    _inboundEvents[i] = (record with { PayloadJson = "{}" }, processedAt);
                    redacted++;
                }
            }

            return Task.FromResult(redacted);
        }
    }

    /// <summary>The friend events applied, in order. What they change is SQL, proven against PostgreSQL.</summary>
    public List<InboundFriendEventInput> FriendEvents { get; } = [];

    /// <inheritdoc />
    public Task<ApplyInboundResult> ApplyFriendEventAsync(OrganizationId organizationId, InboundFriendEventInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        lock (_gate)
        {
            this.FriendEvents.Add(input);
        }

        return Task.FromResult(new ApplyInboundResult(false, Guid.Empty, 0, Guid.Empty, InboundPlacement.Appended, false, default));
    }

    public Task<ApplyInboundResult> ApplyInboundMessageAsync(OrganizationId organizationId, InboundMessageInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        // Read before the lock: the routing double takes its own and calls back into this one.
        bool autoRouted = this.Routing?.GetSettingsAsync(organizationId, input.ChannelAccountId, ct).GetAwaiter().GetResult().Mode
            is RoutingMode.RoundRobin or RoutingMode.LoadBalanced;
        lock (_gate)
        {
            ConversationRecord? conversation = _conversations.Values.FirstOrDefault(c =>
                c.OrganizationId == organizationId
                && c.ChannelAccountId == input.ChannelAccountId
                && string.Equals(c.ProviderThreadId, input.ProviderThreadId, StringComparison.Ordinal));
            bool hasName = !string.IsNullOrWhiteSpace(input.DisplayName);
            (OrganizationId, Guid, string) identityKey = (organizationId, input.ChannelAccountId, input.ProviderUserId);
            if (!_identities.TryGetValue(identityKey, out (Guid ContactId, string Name) identity))
            {
                // The thread id stands in for a customer's name on the first insert only; a group without a title stays unnamed.
                string firstName = input.Kind == ChannelConversationKind.Direct && !hasName ? input.ProviderThreadId : input.DisplayName;
                identity = (conversation?.ContactId ?? Guid.CreateVersion7(), firstName);
                _identities[identityKey] = identity;
                _ = _contactNames.TryAdd((organizationId, identity.ContactId), firstName);
            }

            if (conversation is null)
            {
                conversation = new ConversationRecord
                {
                    OrganizationId = organizationId,
                    Id = Guid.CreateVersion7(),
                    ChannelAccountId = input.ChannelAccountId,
                    ContactId = identity.ContactId,
                    ProviderThreadId = input.ProviderThreadId,
                    State = ConversationState.Open,
                    CreatedAt = input.SentAt,
                    UpdatedAt = input.SentAt,
                    Kind = input.Kind,
                };
                _conversations[(organizationId, conversation.Id)] = conversation;
                _messages[(organizationId, conversation.Id)] = [];
            }

            if (conversation.Kind != input.Kind)
            {
                throw new InvalidOperationException("conversation_kind_mismatch");
            }

            List<ChannelMessageRecord> list = _messages[(organizationId, conversation.Id)];
            ChannelMessageRecord? duplicate = list.FirstOrDefault(m =>
                string.Equals(m.ProviderMessageId, input.ProviderMessageId, StringComparison.Ordinal));
            if (duplicate is not null)
            {
                return Task.FromResult(new ApplyInboundResult(false, conversation.Id, duplicate.Seq, duplicate.Id, InboundPlacement.Appended, false, input.Kind, input.IsSelf));
            }

            Guid? quotedId = string.IsNullOrEmpty(input.QuotedProviderMessageId)
                ? null
                : list.FirstOrDefault(m =>
                    m.Direction != MessageDirection.InternalNote
                    && string.Equals(m.ProviderMessageId, input.QuotedProviderMessageId, StringComparison.Ordinal))?.Id;

            ChannelMessageRecord? firstStored = list.OrderBy(m => m.Seq).FirstOrDefault();
            InboundPlacementDecision placement = InboundPlacementPolicy.Decide(
                input.SentAt,
                conversation.LastSeq > 0 && firstStored is not null ? new StoredEdge(firstStored.Seq, firstStored.CreatedAt) : null);
            long seq = InboundPlacementPolicy.Allocate(placement, conversation.LastSeq);
            ChannelMessageRecord message = new()
            {
                QuotedMessageId = quotedId,
                OrganizationId = organizationId,
                ConversationId = conversation.Id,
                Seq = seq,
                Id = Guid.CreateVersion7(),
                Direction = input.IsSelf ? MessageDirection.Outbound : MessageDirection.Inbound,
                ProviderMessageId = input.ProviderMessageId,
                Body = input.Body,
                DeliveryState = input.IsSelf ? DeliveryState.Sent : DeliveryState.None,
                CreatedAt = input.SentAt,
                SenderProviderUserId = input.SenderProviderUserId,
                SenderDisplayName = input.SenderDisplayName,
            };
            list.Add(message);
            if (placement.Placement == InboundPlacement.Prepended)
            {
                if (!input.IsSelf && (conversation.LastInboundAt is null || conversation.LastInboundAt < input.SentAt))
                {
                    _conversations[(organizationId, conversation.Id)] = conversation with { LastInboundAt = input.SentAt };
                }

                return Task.FromResult(new ApplyInboundResult(true, conversation.Id, seq, message.Id, InboundPlacement.Prepended, false, input.Kind, input.IsSelf));
            }

            string previousName = _contactNames.GetValueOrDefault((organizationId, conversation.ContactId), string.Empty);
            if (input.Kind == ChannelConversationKind.Group && hasName)
            {
                _contactNames[(organizationId, conversation.ContactId)] = input.DisplayName;
            }
            else if (input.Kind == ChannelConversationKind.Direct && !input.IsSelf && hasName)
            {
                _identities[identityKey] = (identity.ContactId, input.DisplayName);
                this.RenameContactFromCustomer(organizationId, conversation.ContactId, input.DisplayName);
            }

            // As the SQL does: a customer's message reopens, and clears a resolved conversation that routing distributes.
            bool resolved = !input.IsSelf && conversation.State == ConversationState.Resolved;
            IReadOnlyList<Guid>? cleared = resolved && autoRouted && conversation.AssigneeMemberIds.Count > 0 ? conversation.AssigneeMemberIds : null;
            _conversations[(organizationId, conversation.Id)] = conversation with
            {
                State = input.IsSelf ? conversation.State : ConversationState.Open,
                AssigneeMemberIds = cleared is null ? conversation.AssigneeMemberIds : [],
                PreviousAssigneeMemberIds = resolved && conversation.AssigneeMemberIds.Count > 0 ? conversation.AssigneeMemberIds : conversation.PreviousAssigneeMemberIds,
                GroupMemberCount = input.Kind == ChannelConversationKind.Group && input.GroupMemberCount > 0 ? input.GroupMemberCount : conversation.GroupMemberCount,
                LastSeq = seq,
                LastMessageAt = input.SentAt,
                LastInboundAt = input.IsSelf ? conversation.LastInboundAt : input.SentAt,
                WaitingSince = input.IsSelf ? null : conversation.WaitingSince ?? input.SentAt,
            };
            bool contactChanged = seq > 1
                && !string.Equals(previousName, _contactNames.GetValueOrDefault((organizationId, conversation.ContactId), string.Empty), StringComparison.Ordinal);
            if (input.Kind == ChannelConversationKind.Direct && !input.IsSelf && VietnamesePhoneDetector.TryDetect(input.Body, out string phone))
            {
                (OrganizationId, Guid) key = (organizationId, conversation.ContactId);
                bool known = _contactPhones.TryGetValue(key, out (string Phone, bool AgentSet) current);
                if (!(known && current.AgentSet) && !(known && string.Equals(current.Phone, phone, StringComparison.Ordinal)))
                {
                    _contactPhones[key] = (phone, false);
                    contactChanged = true;
                }
            }

            return Task.FromResult(new ApplyInboundResult(true, conversation.Id, seq, message.Id, InboundPlacement.Appended, contactChanged, input.Kind, input.IsSelf, cleared));
        }
    }

    /// <summary>Gets the contact's phone, or <see langword="null"/> when none was detected or set.</summary>
    public string? PhoneOf(OrganizationId organizationId, Guid contactId)
    {
        lock (_gate)
        {
            return _contactPhones.TryGetValue((organizationId, contactId), out (string Phone, bool AgentSet) found) ? found.Phone : null;
        }
    }

    /// <summary>Records the agent-typed name of a contact, which wins over the provider's; <see langword="null"/> clears it.</summary>
    public void SetContactNameOverride(OrganizationId organizationId, Guid contactId, string? name)
    {
        lock (_gate)
        {
            if (name is null)
            {
                // As the SQL does: without a provider name, the typed one stays on show.
                if (_contactNameOverrides.Remove((organizationId, contactId), out string? typed)
                    && _contactNames.GetValueOrDefault((organizationId, contactId), string.Empty).Length == 0)
                {
                    _keptNames[(organizationId, contactId)] = typed;
                }
            }
            else
            {
                _contactNameOverrides[(organizationId, contactId)] = name;
            }
        }
    }

    /// <summary>Moves the conversations and identities of a merged contact to the survivor, which keeps its name.</summary>
    public void MoveContact(OrganizationId organizationId, Guid sourceContactId, Guid survivorContactId)
    {
        lock (_gate)
        {
            foreach (ConversationRecord conversation in _conversations.Values
                .Where(c => c.OrganizationId == organizationId && c.ContactId == sourceContactId).ToList())
            {
                _conversations[(organizationId, conversation.Id)] = conversation with { ContactId = survivorContactId };
            }

            foreach (((OrganizationId, Guid, string) key, (Guid contactId, string name)) in _identities.ToList())
            {
                if (key.Item1 == organizationId && contactId == sourceContactId)
                {
                    _identities[key] = (survivorContactId, name);
                }
            }
        }
    }

    // Caller holds _gate. A contact with one identity follows its provider; a merged one keeps its name unless that name is
    // only the thread id of one of its identities.
    private void RenameContactFromCustomer(OrganizationId organizationId, Guid contactId, string name)
    {
        string current = _contactNames.GetValueOrDefault((organizationId, contactId), string.Empty);
        List<string> providerUserIds =
        [
            .. _identities
                .Where(i => i.Key.OrganizationId == organizationId && i.Value.ContactId == contactId)
                .Select(static i => i.Key.ProviderUserId),
        ];
        if (current.Length == 0 || providerUserIds.Count <= 1 || providerUserIds.Contains(current, StringComparer.Ordinal))
        {
            _contactNames[(organizationId, contactId)] = name;
        }
    }

    /// <summary>Test hook: records an agent-entered phone so detection must not override it.</summary>
    public void SetAgentPhone(OrganizationId organizationId, Guid contactId, string phone)
    {
        lock (_gate)
        {
            _contactPhones[(organizationId, contactId)] = (phone, true);
        }
    }

    public Task<AppendOutboundResult?> AppendOutboundMessageAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        ChannelAttachment? attachment,
        Guid? quotedMessageId,
        bool splitCaption,
        IReadOnlyList<ChannelMention> mentions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(mentions);
        return Task.FromResult(this.Append(organizationId, conversationId, clientMessageId, senderMemberId, body, MessageDirection.Outbound, attachment, quotedMessageId, splitCaption, mentions));
    }

    /// <summary>Gets the mentions stored with a message (empty when it has none); only newly created messages store mentions.</summary>
    /// <param name="messageId">The message identifier.</param>
    /// <returns>The mentions in ordinal order.</returns>
    public IReadOnlyList<ChannelMention> MentionsOf(Guid messageId)
    {
        lock (_gate)
        {
            return _mentions.TryGetValue(messageId, out IReadOnlyList<ChannelMention>? stored) ? stored : [];
        }
    }

    public Task<AppendOutboundResult?> FindByClientMessageIdAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            ChannelMessageRecord? stored = _messages.TryGetValue((organizationId, conversationId), out List<ChannelMessageRecord>? list)
                ? list.FirstOrDefault(m => m.ClientMessageId == clientMessageId)
                : null;
            return Task.FromResult<AppendOutboundResult?>(stored is null ? null : new AppendOutboundResult(false, stored.Seq, stored.Id, null));
        }
    }

    public Task<AppendOutboundResult?> AppendInternalNoteAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Task.FromResult(this.Append(organizationId, conversationId, clientMessageId, senderMemberId, body, MessageDirection.InternalNote, null, null, false, []));
    }

    public Task<IReadOnlyList<OutboundJobRecord>> ClaimOutboundJobsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        OutboundTakeBack takeBack,
        int limit,
        CancellationToken ct = default)
    {
        // Taking back stale claims is connector-only: this double has no claim leases.
        _ = takeBack;
        lock (_gate)
        {
            DateTimeOffset now = _time.GetUtcNow();
            bool active = _accounts.TryGetValue((organizationId, channelAccountId), out ChannelAccountRecord? account) && account.State == ChannelAccountState.Active;

            // Same rules as ClaimOutboundJobs: (message seq, part) orders a conversation, and on an active account a job that is
            // claimed, waits for a retry or is a text part behind its attachment holds the later ones.
            Dictionary<Guid, (bool Held, DateTimeOffset TurnAt, long Seq)> ranked = [];
            foreach (IGrouping<Guid, OutboundJobRecord> conversation in _jobs
                .Where(j => j.OrganizationId == organizationId && j.ChannelAccountId == channelAccountId && j.Kind == OutboundJobKind.Send
                    && j.State is OutboundJobState.Pending or OutboundJobState.Sending)
                .GroupBy(static j => j.ConversationId))
            {
                bool held = false;
                DateTimeOffset turnAt = DateTimeOffset.MinValue;
                foreach (OutboundJobRecord job in conversation.OrderBy(this.SeqOf).ThenBy(j => this.PartOf(j.Id)))
                {
                    held |= job.State == OutboundJobState.Sending || job.DueAt > now || this.AwaitsAttachment(job, attachmentSettled: false);
                    turnAt = job.DueAt > turnAt ? job.DueAt : turnAt;
                    ranked[job.Id] = (held, turnAt, this.SeqOf(job));
                }
            }

            List<OutboundJobRecord> ready =
            [
                .. _jobs
                    .Where(j => j.OrganizationId == organizationId && j.ChannelAccountId == channelAccountId && j.State == OutboundJobState.Pending && j.DueAt <= now
                        && !this.AwaitsAttachment(j, attachmentSettled: true) && !(active && ranked.TryGetValue(j.Id, out (bool Held, DateTimeOffset TurnAt, long Seq) r) && r.Held))
                    .OrderBy(j => ranked.TryGetValue(j.Id, out (bool Held, DateTimeOffset TurnAt, long Seq) r) ? r.TurnAt : j.DueAt)
                    .ThenBy(static j => j.ConversationId)
                    .ThenBy(this.SeqOf)
                    .ThenBy(j => this.PartOf(j.Id))
                    .ThenBy(static j => j.Id)
                    .Take(limit),
            ];

            List<OutboundJobRecord> claimed = [];
            foreach (OutboundJobRecord job in ready)
            {
                OutboundJobRecord updated = job with { State = OutboundJobState.Sending, Attempts = job.Attempts + 1 };
                _jobs[_jobs.IndexOf(job)] = updated;
                _ = _sendStarted.Remove(job.Id);
                claimed.Add(updated);
            }

            return Task.FromResult<IReadOnlyList<OutboundJobRecord>>(claimed);
        }
    }

    private long SeqOf(OutboundJobRecord job)
        => _messages.TryGetValue((job.OrganizationId, job.ConversationId), out List<ChannelMessageRecord>? list)
            ? list.Find(m => m.Id == job.MessageId)?.Seq ?? 0
            : 0;

    // A text part whose attachment is not sent yet; with attachmentSettled false only an attachment still in the queue counts.
    private bool AwaitsAttachment(OutboundJobRecord job, bool attachmentSettled)
        => this.PartOf(job.Id) == OutboundPart.Text
            && _jobs.Any(p => p.MessageId == job.MessageId && p.Kind == OutboundJobKind.Send && this.PartOf(p.Id) == OutboundPart.Attachment
                && (attachmentSettled ? p.State != OutboundJobState.Sent : p.State is OutboundJobState.Pending or OutboundJobState.Sending));

    public Task<OutboundDispatch?> GetOutboundDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    /// <summary>Seeds a committed media object (<c>ChatAttachment</c> or <c>OmniMedia</c>).</summary>
    public void SeedMediaObject(StorageObjectRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_gate)
        {
            _mediaObjects[(record.OrganizationId, record.Id.Value)] = record;
        }
    }

    public Task<StorageObjectRecord?> GetMediaObjectAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(
                _mediaObjects.TryGetValue((organizationId, objectId), out StorageObjectRecord? record)
                && record.Status == StorageObjectStatus.Committed
                && record.Purpose is StorageObjectPurpose.ChatAttachment or StorageObjectPurpose.OmniMedia
                    ? record
                    : null);
        }
    }

    public Task InsertOmniMediaObjectAsync(OrganizationId organizationId, StorageObjectRecord record, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task CompleteReactionJobAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<QuoteDispatch?> GetQuoteDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<IReadOnlyList<ChannelMention>> GetOutboundMentionsAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<ReactionDispatch?> GetReactionDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<bool> MarkRecalledByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        DateTimeOffset at,
        CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<bool> SetReactionAsync(OrganizationId organizationId, Guid messageId, Reaction reaction, bool byCustomer, CancellationToken ct = default)
        => Task.FromResult(this.Mutate(
            organizationId,
            messageId,
            m => (byCustomer ? m.CustomerReaction : m.AgentReaction) == reaction
                ? null
                : byCustomer ? m with { CustomerReaction = reaction } : m with { AgentReaction = reaction }));

    public Task<RecallByProviderIdResult> SetReactionByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        Reaction reaction,
        bool byCustomer,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            foreach (KeyValuePair<(OrganizationId OrganizationId, Guid ConversationId), List<ChannelMessageRecord>> pair in _messages)
            {
                if (pair.Key.OrganizationId != organizationId
                    || !_conversations.TryGetValue(pair.Key, out ConversationRecord? conv)
                    || conv.ChannelAccountId != channelAccountId
                    || !string.Equals(conv.ProviderThreadId, providerThreadId, StringComparison.Ordinal))
                {
                    continue;
                }

                for (int i = 0; i < pair.Value.Count; i++)
                {
                    ChannelMessageRecord m = pair.Value[i];
                    if (m.Direction == MessageDirection.InternalNote
                        || (!string.Equals(m.ProviderMessageId, providerMessageId, StringComparison.Ordinal)
                            && !string.Equals(m.ProviderCliMessageId, providerMessageId, StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    if ((byCustomer ? m.CustomerReaction : m.AgentReaction) == reaction)
                    {
                        return Task.FromResult(RecallByProviderIdResult.AlreadyRecalled);
                    }

                    pair.Value[i] = byCustomer ? m with { CustomerReaction = reaction } : m with { AgentReaction = reaction };
                    return Task.FromResult(RecallByProviderIdResult.Marked);
                }
            }

            return Task.FromResult(RecallByProviderIdResult.NotFound);
        }
    }

    public Task PublishLiveSignalAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        int signalKind,
        string summaryCode,
        long timestampUnixMs,
        CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<string?> GetLatestInboundProviderMessageIdAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterSeq,
        long upToSeq,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            string? id = _messages.TryGetValue((organizationId, conversationId), out List<ChannelMessageRecord>? list)
                ? list
                    .Where(m => m.Direction == MessageDirection.Inbound && m.ProviderMessageId is not null && m.Seq > afterSeq && m.Seq <= upToSeq)
                    .OrderByDescending(static m => m.Seq)
                    .Select(static m => m.ProviderMessageId)
                    .FirstOrDefault()
                : null;
            return Task.FromResult(id);
        }
    }

    public Task<EnqueueReactionResult?> EnqueueReactionAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        MemberId requestedByMemberId,
        Reaction reaction,
        DateTimeOffset now,
        CancellationToken ct = default)
        => Task.FromResult(this.EnqueueAction(organizationId, conversationId, messageId, reaction, now));

    /// <summary>Seeds a fully specified message and advances the conversation head.</summary>
    public ChannelMessageRecord SeedMessage(ChannelMessageRecord message)
    {
        ArgumentNullException.ThrowIfNull(message);
        lock (_gate)
        {
            ConversationRecord conversation = _conversations[(message.OrganizationId, message.ConversationId)];
            ChannelMessageRecord stored = message with { Seq = conversation.LastSeq + 1 };
            _messages[(message.OrganizationId, message.ConversationId)].Add(stored);
            _conversations[(message.OrganizationId, message.ConversationId)] = conversation with { LastSeq = stored.Seq, LastMessageAt = stored.CreatedAt };
            return stored;
        }
    }

    public Task<ContactAvatarState?> GetContactAvatarStateAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<bool> SetContactAvatarAsync(OrganizationId organizationId, Guid contactId, Guid objectId, string sourceHash, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<bool> SetContactProfileNameAsync(OrganizationId organizationId, Guid contactId, string displayName, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<OutboundAttachment?> GetOutboundAttachmentAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<IReadOnlyList<MediaReference>> ListMediaReferencesAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<MediaReference> rows =
            [
                .. _messages
                    .Where(kv => kv.Key.OrganizationId == organizationId)
                    .Where(kv => kv.Value.Any(m => m.AttachmentObjectId == objectId))
                    .Select(kv => _conversations[(organizationId, kv.Key.ConversationId)])
                    .Select(c => new MediaReference(c.ChannelAccountId, c.AssigneeMemberIds)),
            ];
            return Task.FromResult(rows);
        }
    }

    public Task CompleteOutboundJobAsync(OrganizationId organizationId, Guid jobId, string providerMessageId, string providerCliMessageId = "", CancellationToken ct = default)
    {
        lock (_gate)
        {
            int index = _jobs.FindIndex(j => j.OrganizationId == organizationId && j.Id == jobId && j.Kind == OutboundJobKind.Send);
            if (index < 0)
            {
                return Task.CompletedTask;
            }

            OutboundJobRecord job = _jobs[index] with { State = OutboundJobState.Sent, ProviderMessageId = providerMessageId };
            _jobs[index] = job;
            OutboundPart part = this.PartOf(jobId);
            bool allSent = _jobs.All(j => j.MessageId != job.MessageId || j.Kind != OutboundJobKind.Send || j.State == OutboundJobState.Sent);
            this.UpdateMessage(organizationId, job.MessageId, m => m with
            {
                // The text part never overwrites the provider ids of the file that reaction jobs target.
                ProviderMessageId = part == OutboundPart.Text ? m.ProviderMessageId : providerMessageId,
                ProviderCliMessageId = part == OutboundPart.Text || providerCliMessageId.Length == 0 ? m.ProviderCliMessageId : providerCliMessageId,
                DeliveryState = part == OutboundPart.Attachment || !allSent ? m.DeliveryState : DeliveryState.Sent,
                FailureReason = part == OutboundPart.Attachment || !allSent ? m.FailureReason : DeliveryFailureReason.None,
            });
            return Task.CompletedTask;
        }
    }

    public Task FailOutboundJobAsync(OrganizationId organizationId, Guid jobId, string errorMessage, DateTimeOffset? retryAt, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.FailOutboundJobLocked(organizationId, jobId, errorMessage, retryAt);
            return Task.CompletedTask;
        }
    }

    public Task DeferOutboundJobAsync(OrganizationId organizationId, Guid jobId, string errorMessage, DateTimeOffset retryAt, CancellationToken ct = default)
    {
        lock (_gate)
        {
            int index = _jobs.FindIndex(j => j.OrganizationId == organizationId && j.Id == jobId && j.State == OutboundJobState.Sending);
            if (index >= 0)
            {
                OutboundJobRecord job = _jobs[index];
                _jobs[index] = job with { State = OutboundJobState.Pending, DueAt = retryAt, Attempts = Math.Max(job.Attempts - 1, 0) };
                _ = _sendStarted.Remove(jobId);
            }

            return Task.CompletedTask;
        }
    }

    public Task FailOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, string errorMessage, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(jobIds);
        lock (_gate)
        {
            foreach (Guid jobId in jobIds)
            {
                this.FailOutboundJobLocked(organizationId, jobId, errorMessage, null);
            }

            return Task.CompletedTask;
        }
    }

    private void FailOutboundJobLocked(OrganizationId organizationId, Guid jobId, string errorMessage, DateTimeOffset? retryAt)
    {
        int index = _jobs.FindIndex(j => j.OrganizationId == organizationId && j.Id == jobId && j.State == OutboundJobState.Sending);
        if (index < 0)
        {
            return;
        }

        OutboundJobRecord job = _jobs[index];
        bool permanent = retryAt is null;
        _jobs[index] = job with { State = permanent ? OutboundJobState.Failed : OutboundJobState.Pending, DueAt = retryAt ?? job.DueAt };
        _ = _sendStarted.Remove(jobId);
        if (permanent && job.Kind == OutboundJobKind.Send)
        {
            bool anySendPartSent = _jobs.Exists(j => j.OrganizationId == organizationId && j.MessageId == job.MessageId && j.Kind == OutboundJobKind.Send && j.State == OutboundJobState.Sent);
            this.UpdateMessage(organizationId, job.MessageId, m => m.DeliveryState == DeliveryState.Sent ? m : m with
            {
                DeliveryState = anySendPartSent ? DeliveryState.PartiallySent : DeliveryState.Failed,
                FailureReason = OutboundFailureReasons.Of(errorMessage),
            });
            if (this.PartOf(jobId) == OutboundPart.Attachment)
            {
                for (int i = 0; i < _jobs.Count; i++)
                {
                    OutboundJobRecord text = _jobs[i];
                    if (text.MessageId == job.MessageId && text.Kind == OutboundJobKind.Send && text.State == OutboundJobState.Pending && this.PartOf(text.Id) == OutboundPart.Text)
                    {
                        _jobs[i] = text with { State = OutboundJobState.Failed };
                    }
                }
            }
        }
    }

    public Task<bool> MarkOutboundSendStartedAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            bool claimed = _jobs.Any(j => j.OrganizationId == organizationId && j.Id == jobId && j.State == OutboundJobState.Sending);
            return Task.FromResult(claimed && _sendStarted.Add(jobId));
        }
    }

    public Task ReleaseUnstartedOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task<IReadOnlyList<ConversationRecord>> ListConversationsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<ConversationRecord> rows =
            [
                .. _conversations.Values
                    .Where(c => c.OrganizationId == organizationId)
                    .OrderByDescending(static c => c.LastMessageAt)
                    .Take(limit),
            ];
            return Task.FromResult(rows);
        }
    }

    public Task<ConversationRecord?> GetConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _ = _conversations.TryGetValue((organizationId, conversationId), out ConversationRecord? conversation);
            return Task.FromResult(conversation is null ? null : conversation with { LastModSeq = this.LastModSeq(organizationId, conversationId) });
        }
    }

    public async Task<RoutedConversation?> GetRoutedConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        ConversationRecord? conversation = await this.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null)
        {
            return null;
        }

        RoutingSettings settings = this.Routing is null
            ? RoutingSettings.CreateDefault(conversation.ChannelAccountId)
            : await this.Routing.GetSettingsAsync(organizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        return new RoutedConversation(conversation, settings.Visibility, settings.Mode, settings.AutoAssignFirstReplier);
    }

    public Task<ChannelMessageRecord?> GetMessageAsync(OrganizationId organizationId, Guid messageId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            ChannelMessageRecord? message = _messages
                .Where(kv => kv.Key.OrganizationId == organizationId)
                .SelectMany(static kv => kv.Value)
                .FirstOrDefault(m => m.Id == messageId);
            return Task.FromResult(message is null ? null : this.Stamp(message));
        }
    }

    public Task<IReadOnlyList<ChannelMessageRecord>> GetChangedMessagesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterModSeq,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<ChannelMessageRecord> rows = _messages.TryGetValue((organizationId, conversationId), out List<ChannelMessageRecord>? list)
                ? [.. list.Select(this.Stamp).Where(m => m.ModSeq > afterModSeq).OrderBy(static m => m.ModSeq).Take(limit)]
                : [];
            return Task.FromResult(rows);
        }
    }

    public Task<IReadOnlyList<ChannelMessageRecord>> GetOlderMessagesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long beforeSeq,
        int limit,
        CancellationToken ct)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<ChannelMessageRecord> rows = _messages.TryGetValue((organizationId, conversationId), out List<ChannelMessageRecord>? list)
                ? [.. list.Where(m => m.Seq < beforeSeq).OrderByDescending(static m => m.Seq).Take(limit).OrderBy(static m => m.Seq).Select(this.Stamp)]
                : [];
            return Task.FromResult(rows);
        }
    }

    public Task<ProviderMessageAnchor?> GetOldestProviderMessageAnchorAsync(
        OrganizationId organizationId,
        Guid conversationId,
        CancellationToken ct)
    {
        _ = ct;
        lock (_gate)
        {
            ChannelMessageRecord? row = _messages.TryGetValue((organizationId, conversationId), out List<ChannelMessageRecord>? list)
                ? list.Where(static m => m.ProviderMessageId is not null && m.Direction != MessageDirection.InternalNote)
                    .OrderBy(static m => m.Seq)
                    .FirstOrDefault()
                : null;
            return Task.FromResult<ProviderMessageAnchor?>(row is null ? null : new ProviderMessageAnchor(row.ProviderMessageId!, row.CreatedAt));
        }
    }

    public Task<IReadOnlyList<ConversationSummary>> ListConversationsForMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        int limit,
        bool applyVisibility = false,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<ConversationSummary> rows =
            [
                .. _conversations.Values
                    .Where(c => c.OrganizationId == organizationId)
                    .Where(c => !applyVisibility || this.IsVisible(c, memberId))
                    .OrderByDescending(static c => c.LastMessageAt)
                    .Take(limit)
                    .Select(c => this.Summarize(c, memberId)),
            ];
            return Task.FromResult(rows);
        }
    }

    public Task<ConversationSummary?> GetConversationSummaryAsync(
        OrganizationId organizationId,
        MemberId memberId,
        Guid conversationId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            ConversationSummary? summary = _conversations.TryGetValue((organizationId, conversationId), out ConversationRecord? conversation)
                ? this.Summarize(conversation, memberId)
                : null;
            return Task.FromResult(summary);
        }
    }

    public Task<long?> MarkConversationReadAsync(
        OrganizationId organizationId,
        Guid conversationId,
        MemberId memberId,
        long upToSeq,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_conversations.TryGetValue((organizationId, conversationId), out ConversationRecord? conversation))
            {
                return Task.FromResult<long?>(null);
            }

            long clamped = Math.Max(0, Math.Min(upToSeq, conversation.LastSeq));
            (OrganizationId, Guid, MemberId) key = (organizationId, conversationId, memberId);
            long stored = _reads.TryGetValue(key, out long current) ? Math.Max(current, clamped) : clamped;
            _reads[key] = stored;
            return Task.FromResult<long?>(stored);
        }
    }

    /// <summary>The acting member the last <see cref="SetConversationAssigneesAsync"/> call was given.</summary>
    public MemberId? LastAssigningMemberId { get; private set; }

    public Task<IReadOnlyList<Guid>?> SetConversationAssigneesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        MemberId actingMemberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            this.LastAssigningMemberId = actingMemberId;
            if (!_conversations.TryGetValue((organizationId, conversationId), out ConversationRecord? conversation))
            {
                return Task.FromResult<IReadOnlyList<Guid>?>(null);
            }

            _conversations[(organizationId, conversationId)] = conversation with
            {
                AssigneeMemberIds = [.. assigneeMemberIds],
                PreviousAssigneeMemberIds = conversation.AssigneeMemberIds.Count > 0 ? conversation.AssigneeMemberIds : conversation.PreviousAssigneeMemberIds,
            };
            return Task.FromResult<IReadOnlyList<Guid>?>([.. conversation.AssigneeMemberIds]);
        }
    }

    public Task<ChannelMessageRecord?> GetMessageBySeqAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long seq,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            ChannelMessageRecord? message = _messages.TryGetValue((organizationId, conversationId), out List<ChannelMessageRecord>? list)
                ? list.FirstOrDefault(m => m.Seq == seq)
                : null;
            return Task.FromResult(message);
        }
    }

    public Task<ConnectorCommandRecord> CreateConnectorCommandAsync(ConnectorCommandRecord command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        _ = ct;
        lock (_gate)
        {
            _commands[(command.OrganizationId, command.Id)] = command;
            return Task.FromResult(command);
        }
    }

    public Task<ConnectorCommandRecord> CreateAuditedConnectorCommandAsync(ConnectorCommandRecord command, AuditLogEntry audit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(audit);
        _ = ct;
        lock (_gate)
        {
            _commands[(command.OrganizationId, command.Id)] = command;
            _audits.Add(new RecordedAudit(command.OrganizationId, audit.ActorMemberId!.Value, audit.Action, audit.TargetId, audit.DetailJson ?? string.Empty));
            return Task.FromResult(command);
        }
    }

    public Task<ConnectorCommandClaim> ClaimConnectorCommandsAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        int limit,
        TimeSpan expireGrace,
        CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task ReleaseConnectorCommandAsync(OrganizationId organizationId, Guid commandId, CancellationToken ct = default)
        => throw new NotSupportedException("Connector-only operation.");

    public Task UpdateConnectorCommandAsync(
        OrganizationId organizationId,
        Guid commandId,
        ConnectorCommandState state,
        string resultJson,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (_commands.TryGetValue((organizationId, commandId), out ConnectorCommandRecord? command))
            {
                _commands[(organizationId, commandId)] = command with { State = state, PayloadJson = resultJson };
            }
        }

        return Task.CompletedTask;
    }

    public Task<ConnectorCommandRecord?> GetConnectorCommandAsync(OrganizationId organizationId, Guid commandId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _ = _commands.TryGetValue((organizationId, commandId), out ConnectorCommandRecord? command);
            return Task.FromResult(command);
        }
    }

    private long LastModSeq(OrganizationId organizationId, Guid conversationId)
        => _messages.TryGetValue((organizationId, conversationId), out List<ChannelMessageRecord>? list) && list.Count > 0
            ? list.Select(this.Stamp).Max(static m => m.ModSeq)
            : 0;

    private ChannelMessageRecord Stamp(ChannelMessageRecord message)
    {
        (OrganizationId, Guid) key = (message.OrganizationId, message.Id);
        if (_stamped.TryGetValue(key, out ChannelMessageRecord? seen) && message with { ModSeq = seen.ModSeq } == seen)
        {
            return seen;
        }

        long next = _modSeqs.GetValueOrDefault(message.OrganizationId, 1) + 1;
        _modSeqs[message.OrganizationId] = next;
        return _stamped[key] = message with { ModSeq = next };
    }

    // Caller holds _gate. The typed name, else the provider's, else a cleared typed one that had no provider name behind it.
    private string ShownName(OrganizationId organizationId, Guid contactId)
    {
        if (_contactNameOverrides.TryGetValue((organizationId, contactId), out string? typed))
        {
            return typed;
        }

        string provider = _contactNames.GetValueOrDefault((organizationId, contactId), string.Empty);
        return provider.Length > 0 ? provider : _keptNames.GetValueOrDefault((organizationId, contactId), string.Empty);
    }

    private ConversationSummary Summarize(ConversationRecord conversation, MemberId memberId)
    {
        List<ChannelMessageRecord> messages = _messages.TryGetValue((conversation.OrganizationId, conversation.Id), out List<ChannelMessageRecord>? list)
            ? list
            : [];
        long lastRead = _reads.TryGetValue((conversation.OrganizationId, conversation.Id, memberId), out long read) ? read : 0;
        ChannelMessageRecord? last = messages.Where(static m => m.Direction != MessageDirection.InternalNote).OrderByDescending(static m => m.Seq).FirstOrDefault();
        return new ConversationSummary
        {
            Conversation = conversation with { LastModSeq = this.LastModSeq(conversation.OrganizationId, conversation.Id) },
            ContactDisplayName = this.ShownName(conversation.OrganizationId, conversation.ContactId),
            LastReadSeq = lastRead,
            // As the SQL does: a group event (empty member) has no read state, and a member's count is capped at 100.
            UnreadCount = memberId.IsEmpty ? 0 : Math.Min(100, messages.Count(m => m.Direction == MessageDirection.Inbound && m.Seq > lastRead)),
            LastMessagePreview = last is null || last.RecalledAt is not null ? string.Empty : last.Body[..Math.Min(120, last.Body.Length)],
            ChannelKind = _accounts.TryGetValue((conversation.OrganizationId, conversation.ChannelAccountId), out ChannelAccountRecord? account) ? account.Kind : default,
        };
    }

    internal IReadOnlyList<ConversationRecord> SnapshotConversations(OrganizationId organizationId)
    {
        lock (_gate)
        {
            return [.. _conversations.Values.Where(c => c.OrganizationId == organizationId)];
        }
    }

    internal T WithLock<T>(Func<Dictionary<(OrganizationId OrganizationId, Guid Id), ConversationRecord>, T> action)
    {
        lock (_gate)
        {
            return action(_conversations);
        }
    }

    private bool IsVisible(ConversationRecord conversation, MemberId memberId)
    {
        VisibilityMode mode = this.Routing?.VisibilityOf(conversation.OrganizationId, conversation.ChannelAccountId) ?? VisibilityMode.All;
        return VisibilityPolicy.CanSee(mode, false, conversation.AssigneeMemberIds, memberId.Value);
    }

    private bool Mutate(OrganizationId organizationId, Guid messageId, Func<ChannelMessageRecord, ChannelMessageRecord?> change)
    {
        lock (_gate)
        {
            foreach (((OrganizationId organization, Guid conversationId), List<ChannelMessageRecord> list) in _messages)
            {
                if (organization != organizationId)
                {
                    continue;
                }

                int index = list.FindIndex(m => m.Id == messageId);
                if (index < 0)
                {
                    continue;
                }

                if (list[index].Direction == MessageDirection.InternalNote || change(list[index]) is not { } updated)
                {
                    return false;
                }

                list[index] = updated;
                return true;
            }

            return false;
        }
    }

    private EnqueueReactionResult? EnqueueAction(
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        Reaction reaction,
        DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_conversations.TryGetValue((organizationId, conversationId), out ConversationRecord? conversation)
                || !_messages.TryGetValue((organizationId, conversationId), out List<ChannelMessageRecord>? list)
                || list.FirstOrDefault(m => m.Id == messageId) is not { } message)
            {
                return null;
            }

            if (message.Direction == MessageDirection.InternalNote)
            {
                throw new InvalidOperationException("check_violation: message cannot be the target of this job kind.");
            }

            Guid jobId = Guid.CreateVersion7();
            _jobs.Add(new OutboundJobRecord
            {
                OrganizationId = organizationId,
                Id = jobId,
                ChannelAccountId = conversation.ChannelAccountId,
                ConversationId = conversationId,
                MessageId = messageId,
                State = OutboundJobState.Pending,
                DueAt = now,
                Kind = OutboundJobKind.React,
                Reaction = reaction,
            });
            return new EnqueueReactionResult(true, jobId);
        }
    }

    private AppendOutboundResult? Append(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        MessageDirection direction,
        ChannelAttachment? attachment,
        Guid? quotedMessageId,
        bool splitCaption,
        IReadOnlyList<ChannelMention> mentions)
    {
        lock (_gate)
        {
            if (!_conversations.TryGetValue((organizationId, conversationId), out ConversationRecord? conversation))
            {
                return null;
            }

            List<ChannelMessageRecord> list = _messages[(organizationId, conversationId)];
            ChannelMessageRecord? existing = list.FirstOrDefault(m => m.ClientMessageId == clientMessageId);
            if (existing is not null)
            {
                Guid? existingJob = _jobs.FirstOrDefault(j => j.MessageId == existing.Id && j.Kind == OutboundJobKind.Send)?.Id;
                return new AppendOutboundResult(false, existing.Seq, existing.Id, existingJob);
            }

            long seq = conversation.LastSeq + 1;
            DateTimeOffset now = _time.GetUtcNow();
            ChannelMessageRecord message = new()
            {
                OrganizationId = organizationId,
                ConversationId = conversationId,
                Seq = seq,
                Id = Guid.CreateVersion7(),
                Direction = direction,
                ClientMessageId = clientMessageId,
                SenderMemberId = senderMemberId.Value,
                Body = body,
                AttachmentObjectId = attachment?.ObjectId,
                AttachmentFileName = attachment?.FileName ?? string.Empty,
                AttachmentContentType = attachment?.ContentType ?? string.Empty,
                AttachmentSizeBytes = attachment?.SizeBytes ?? 0,
                DeliveryState = direction == MessageDirection.Outbound ? DeliveryState.Pending : DeliveryState.None,
                CreatedAt = now,
                QuotedMessageId = quotedMessageId,
            };
            list.Add(message);
            if (mentions.Count > 0)
            {
                _mentions[message.Id] = [.. mentions];
            }

            _conversations[(organizationId, conversationId)] = conversation with
            {
                LastSeq = seq,
                LastMessageAt = now,
                WaitingSince = direction == MessageDirection.Outbound ? null : conversation.WaitingSince,
            };

            Guid? jobId = null;
            if (direction == MessageDirection.Outbound)
            {
                // Same rule as the PostgreSQL store: a split caption is an attachment job followed by a text job of one message.
                bool split = splitCaption && attachment is not null && body.Length > 0;
                jobId = this.AddSendJob(organizationId, conversation, message.Id, now, split ? OutboundPart.Attachment : OutboundPart.Whole);
                if (split)
                {
                    _ = this.AddSendJob(organizationId, conversation, message.Id, now, OutboundPart.Text);
                }
            }

            return new AppendOutboundResult(true, seq, message.Id, jobId);
        }
    }

    private Guid AddSendJob(OrganizationId organizationId, ConversationRecord conversation, Guid messageId, DateTimeOffset now, OutboundPart part)
    {
        Guid id = Guid.CreateVersion7();
        _jobs.Add(new OutboundJobRecord
        {
            OrganizationId = organizationId,
            Id = id,
            ChannelAccountId = conversation.ChannelAccountId,
            ConversationId = conversation.Id,
            MessageId = messageId,
            State = OutboundJobState.Pending,
            DueAt = now,
        });
        if (part != OutboundPart.Whole)
        {
            _jobParts[id] = part;
        }

        return id;
    }

    private OutboundPart PartOf(Guid jobId) => _jobParts.TryGetValue(jobId, out OutboundPart part) ? part : OutboundPart.Whole;

    private void UpdateMessage(OrganizationId organizationId, Guid messageId, Func<ChannelMessageRecord, ChannelMessageRecord> change)
    {
        foreach (List<ChannelMessageRecord> list in _messages.Where(kv => kv.Key.OrganizationId == organizationId).Select(static kv => kv.Value))
        {
            int at = list.FindIndex(m => m.Id == messageId);
            if (at >= 0)
            {
                list[at] = change(list[at]);
                return;
            }
        }
    }
}
