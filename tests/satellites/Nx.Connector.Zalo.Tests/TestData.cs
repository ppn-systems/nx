// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Inbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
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

    /// <summary>A recall marker for tests that deliver no recall.</summary>
    public static ZaloRecallMarker Recalls()
        => new(Substitute.For<IMessageStateStore>(), TimeProvider.System, NullLogger.Instance);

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
