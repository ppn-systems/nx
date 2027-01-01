// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Inbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

internal static class TestData
{
    public const string CookieSentinel = "COOKIE-SENTINEL-d41d8cd9";
    public const string SecretSentinel = "SECRET-SENTINEL-98f00b20";

    public static byte[] NewKey()
    {
        byte[] key = new byte[32];
        Random.Shared.NextBytes(key);
        return key;
    }

    public static ZaloSessionMaterial Material(string uid = "uid-1", string secret = SecretSentinel)
        => new("[{\"name\":\"" + CookieSentinel + "\"}]", secret, "imei-1", uid, "agent", "vi");

    public static ZaloSession Session(ZaloSessionMaterial material)
        => new(material, material.Uid, [], new Dictionary<string, string[]>(), 30000, null);

    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);

    /// <summary>A connector command as the store hands it out.</summary>
    public static ConnectorCommandRecord Command(
        OrganizationId organization,
        Guid? account,
        ConnectorCommandKind kind,
        string json,
        DateTimeOffset expiresAt,
        ConnectorCommandState state = ConnectorCommandState.Running,
        MemberId? member = null)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = account,
            Kind = kind,
            State = state,
            RequestedByMemberId = member ?? MemberId.NewVersion7(),
            PayloadJson = json,
            ExpiresAt = expiresAt,
        };

    /// <summary>The state and JSON of the last result written to the command store.</summary>
    public static (ConnectorCommandState State, string Json) Written(IConnectorCommandStore commands)
    {
        object?[] args = commands.ReceivedCalls()
            .Last(static c => c.GetMethodInfo().Name == nameof(IConnectorCommandStore.UpdateConnectorCommandAsync))
            .GetArguments();
        return ((ConnectorCommandState)args[2]!, (string)args[3]!);
    }

    /// <summary>Yields until the condition holds; the limit only guards against a hung test.</summary>
    public static async Task WaitForAsync(Func<bool> condition, [CallerArgumentExpression(nameof(condition))] string? what = null)
    {
        // The loop ends itself: a limit around it would leave it running, and calling the condition, after the test failed.
        long started = Stopwatch.GetTimestamp();
        while (!condition())
        {
            if (Stopwatch.GetElapsedTime(started) > s_patience)
            {
                throw new TimeoutException($"Not within {s_patience.TotalSeconds} s: {what}");
            }

            await Task.Yield();
        }
    }

    /// <summary>A provider call that signals it began and then lasts until it is cancelled.</summary>
    public static async Task<ZaloSendResult> HangAsync(TaskCompletionSource began, CancellationToken ct)
    {
        _ = began.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        return new ZaloSendResult("never", "never");
    }

    /// <summary>A recall marker for tests that deliver no recall.</summary>
    public static ZaloRecallMarker Recalls()
        => new(Substitute.For<IChannelMessageStateStore>(), TimeProvider.System, NullLogger.Instance);

    public static ZaloMessageEvent Message(
        string msgId = "m-1",
        ZaloThreadType type = ZaloThreadType.User,
        object? content = null,
        string? rawJson = "RAW-JSON-SENTINEL",
        string uidFrom = "peer-1",
        string displayName = "Peer")
        => new(
            msgId,
            "cli-" + msgId,
            "webchat",
            uidFrom,
            "uid-1",
            displayName,
            "thread-1",
            type,
            "1700000000000",
            content ?? "xin chào",
            [new ZaloAttachment("https://example.invalid/a.jpg", "a.jpg", "chat.photo")],
            false,
            rawJson,
            [],
            false);

    public static ChannelAccountRecord Account(OrganizationId organization, Guid id, ChannelAccountState state = ChannelAccountState.Active, string? uid = "uid-1")
        => new()
        {
            OrganizationId = organization,
            Id = id,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo shop",
            ExternalAccountUid = uid,
            State = state,
            CreatedByMemberId = MemberId.NewVersion7(),
        };
}
