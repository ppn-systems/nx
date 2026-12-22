// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Zalo find-by-phone and friend requests stay manual and one at a time: no sweeps, no bulk parameters.</summary>
public sealed partial class ZaloFriendRequestStructureTests
{
    private static readonly string[] s_sweepApis =
    [
        "GetAllFriendsAsync", "GetSentFriendRequestsAsync", "GetFriendRecommendationsAsync", "GetFriendRequestStatusAsync",
        "AcceptFriendRequestAsync", "RejectFriendRequestAsync",
    ];

    [Fact]
    public void ConnectorSources_NeverCallSweepOrInboxApis()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Connector.Zalo");
        foreach (string path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(path);
            foreach (string api in s_sweepApis)
            {
                Assert.DoesNotContain(api, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void FriendRequestServiceAndPackets_TakeOneTargetAtATime()
    {
        MethodInfo[] methods = typeof(IChannelFriendRequestService).GetMethods();
        foreach (MethodInfo method in methods)
        {
            foreach (ParameterInfo p in method.GetParameters())
            {
                Assert.False(IsCollection(p.ParameterType), method.Name + "." + p.Name);
                Assert.False(p.ParameterType == typeof(string) && p.Name is not ("phone" or "greeting"), method.Name + "." + p.Name);
            }
        }

        foreach (Type packet in new[] { typeof(FindChannelFriendByPhone), typeof(SendChannelFriendRequest), typeof(UndoChannelFriendRequest), typeof(GetChannelFriendRequest) })
        {
            Assert.DoesNotContain(packet.GetProperties(), p => IsCollection(p.PropertyType));
        }

        Assert.DoesNotContain(typeof(UndoChannelFriendRequest).GetProperties(), p => p.PropertyType == typeof(string));
    }

    [Fact]
    public void ServerAndSatelliteSources_NeverPassAPhoneToALogger()
    {
        int loggerCalls = 0;
        foreach (string root in new[] { "server", "satellites" })
        {
            foreach (string path in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, root), "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(path);
                loggerCalls += LoggerCall().Count(text);
                Assert.False(LoggerCallWithPhone().IsMatch(text), RepositoryLayout.Relative(path) + " passes a phone to a logger");
            }
        }

        Assert.True(loggerCalls > 0, "the logger call matcher found nothing");
    }

    [GeneratedRegex(@"\b_?\w*[Ll]og(?:ger)?\s*\.\s*\w+\s*\(")]
    private static partial Regex LoggerCall();

    [GeneratedRegex(@"\b_?\w*[Ll]og(?:ger)?\s*\.\s*\w+\s*\([^;]*\b\w*[Pp]hone(?:Number|Digits)?\b")]
    private static partial Regex LoggerCallWithPhone();

    private static bool IsCollection(Type type)
        => type != typeof(string) && (type.IsArray || type.GetInterfaces().Any(i => i == typeof(System.Collections.IEnumerable)));
}
