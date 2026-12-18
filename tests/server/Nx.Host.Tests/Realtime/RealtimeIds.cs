// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Host.Tests.Realtime;

/// <summary>Group-name literals duplicated on purpose: the tests lock the persisted formats independently of production code.</summary>
internal static class RealtimeIds
{
    public static string Organization(OrganizationId org) => "o:" + N(org.Value);

    public static string Omnichannel(OrganizationId org) => "omni:" + N(org.Value);

    public static string OmnichannelManager(OrganizationId org) => "omni-mgr:" + N(org.Value);

    public static string OmnichannelAccountManager(OrganizationId org) => "omni-acct-mgr:" + N(org.Value);

    public static string Member(OrganizationId org, MemberId member) => "m:" + N(org.Value) + ":" + N(member.Value);

    public static string Room(OrganizationId org, RoomId room) => "r:" + N(org.Value) + ":" + N(room.Value);

    public static OrganizationId NewOrg() => new(Guid.NewGuid());

    public static MemberId NewMember() => new(Guid.NewGuid());

    private static string N(Guid id) => id.ToString("N");
}
