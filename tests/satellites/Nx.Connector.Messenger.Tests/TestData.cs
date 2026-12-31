// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Collections.Generic;
using System.Net.Http;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Messenger.Configuration;
using Nx.Connector.Messenger.Tests.Graph;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Security;

namespace Nx.Connector.Messenger.Tests;

internal static class TestData
{
    public const string Token = "SECRET-TOKEN-VALUE";
    public const string PageId = "123";
    public const string Psid = "7104829365018274";

    /// <summary>A media gate wide enough that no test waits at it.</summary>
    public static SemaphoreSlim MediaGate { get; } = new(64);

    public static MessengerConnectorOptions Options(Dictionary<string, string>? extra = null)
    {
        Dictionary<string, string> values = new()
        {
            ["NX_POSTGRES_CONNECTION_STRING"] = "Host=unused",
        };
        if (extra is not null)
        {
            foreach (KeyValuePair<string, string> pair in extra)
            {
                values[pair.Key] = pair.Value;
            }
        }

        return MessengerConnectorOptions.Load(name => values.TryGetValue(name, out string? v) ? v : null);
    }

    internal static ChaChaPageTokenProtector Protector(byte seed = 1)
    {
        byte[] key = new byte[32];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(seed + i);
        }

        return ChaChaPageTokenProtector.TryCreate(Convert.ToBase64String(key), out ChaChaPageTokenProtector? protector)
            ? protector!
            : throw new InvalidOperationException("Test Page token key was rejected.");
    }

    internal static void SeedToken(IChannelAccountStore accounts, ChaChaPageTokenProtector protector, OrganizationId organization, Guid account, string token = Token)
        => _ = accounts.GetSessionMaterialAsync(organization, account, Arg.Any<System.Threading.CancellationToken>()).Returns(protector.Protect(organization, account, token));

    public static HttpClient Http(FakeGraphHandler handler)
        => new(handler) { BaseAddress = new Uri("https://graph.facebook.com/"), Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    public static ChannelAccountRecord Account(
        OrganizationId organization,
        Guid id,
        ChannelAccountState state = ChannelAccountState.Active,
        ChannelKind kind = ChannelKind.FacebookPage,
        string? uid = PageId)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            Kind = kind,
            DisplayName = "Page",
            ExternalAccountUid = uid,
            State = state,
            CreatedByMemberId = MemberId.NewVersion7(),
        };

    public static OutboundJobRecord Job(OrganizationId organization, Guid account, int attempts = 1, OutboundJobKind kind = OutboundJobKind.Send)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = attempts,
            Kind = kind,
        };

    public static OutboundDispatch Dispatch(OutboundJobRecord job, string body = "xin chào", string psid = Psid, Guid? attachment = null, Guid? quoted = null)
        => new(job.ChannelAccountId, job.MessageId, psid, body, attachment, quoted);
}

/// <summary>Captures formatted log lines so tests can assert no secret leaks into logs.</summary>
internal sealed class ListLogger : ILogger
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
        => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => this.Lines.Add(formatter(state, exception) + (exception is null ? string.Empty : " " + exception.Message));
}
