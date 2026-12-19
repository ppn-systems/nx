// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net.Http;
using Microsoft.Extensions.Logging;
using Nx.Connector.Messenger.Configuration;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Connector.Messenger.Tests;

internal static class TestData
{
    public const string Token = "SECRET-TOKEN-VALUE";
    public const string PageId = "123";
    public const string Psid = "456";

    public static MessengerConnectorOptions Options(Dictionary<string, string>? extra = null)
    {
        Dictionary<string, string> values = new()
        {
            ["NX_POSTGRES_CONNECTION_STRING"] = "Host=unused",
            ["NX_MESSENGER_PAGE_TOKEN_" + PageId] = Token,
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

    public static HttpClient Http(FakeGraphHandler handler)
        => new(handler) { BaseAddress = new Uri("https://graph.facebook.com/"), Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    public static ChannelAccountRecord Account(
        OrganizationId org,
        Guid id,
        ChannelAccountState state = ChannelAccountState.Active,
        ChannelKind kind = ChannelKind.FacebookPage,
        string? uid = PageId)
        => new()
        {
            OrganizationId = org,
            Id = id,
            Kind = kind,
            DisplayName = "Page",
            ExternalAccountUid = uid,
            State = state,
            CreatedByMemberId = MemberId.NewVersion7(),
        };

    public static OutboundJobRecord Job(OrganizationId org, Guid account, int attempts = 1, OutboundJobKind kind = OutboundJobKind.Send)
        => new()
        {
            OrganizationId = org,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = attempts,
            Kind = kind,
        };

    public static OutboundDispatch Dispatch(OutboundJobRecord job, string body = "xin chào", string psid = Psid, Guid? attachment = null)
        => new(job.Id, job.ChannelAccountId, job.ConversationId, job.MessageId, psid, body, attachment);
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
