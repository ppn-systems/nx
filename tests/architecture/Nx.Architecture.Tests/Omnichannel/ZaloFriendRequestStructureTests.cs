// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>Zalo find-by-phone and friend requests stay manual and one at a time: no sweeps, no bulk parameters.</summary>
public sealed partial class ZaloFriendRequestStructureTests
{
    private static readonly string[] s_sweepApis =
    [
        "GetAllFriendsAsync", "GetSentFriendRequestsAsync", "GetFriendRecommendationsAsync", "GetFriendRequestStatusAsync",
    ];

    // Answering a received request (D16): the calls live in the session seam and the friend answer handler only, and only
    // an agent's command reaches that handler.
    private static readonly string[] s_answerCalls = ["AcceptFriendRequestAsync", "RejectFriendRequestAsync"];

    private static readonly string[] s_answerCallSites = ["Api/ZaloSessionApi.cs", "Commands/ZaloFriendAnswerCommandHandler.cs"];

    [Fact]
    public void ConnectorSources_NeverCallSweepOrInboxApis()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Connector.Zalo");
        foreach (string path in RepositoryLayout.SourceFiles(dir))
        {
            string text = File.ReadAllText(path);
            foreach (string api in s_sweepApis)
            {
                Assert.DoesNotContain(api, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void AnswersToFriendRequests_AreStartedByAnAgentsCommandOnly()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Connector.Zalo");
        int sites = 0;
        foreach (string path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(dir, path).Replace('\\', '/');
            string text = File.ReadAllText(path);
            if (s_answerCalls.Any(call => text.Contains(call, StringComparison.Ordinal)))
            {
                Assert.Contains(relative, s_answerCallSites);
                sites++;
            }

            // Outside the two call sites above, neither the provider call nor the handler's answer is started by anything but
            // the command router: no inbound, runtime or timer code.
            if (relative != "Commands/ZaloCommandRouter.cs" && !s_answerCallSites.Contains(relative))
            {
                Assert.False(AnswerStart().IsMatch(text), relative + " starts an answer to a friend request");
            }
        }

        Assert.Equal(s_answerCallSites.Length, sites);

        // Nothing on the server queues an answer but the service of the agent's packet.
        string server = Path.Combine(RepositoryLayout.Root, "server");
        foreach (string path in Directory.EnumerateFiles(server, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(server, path).Replace('\\', '/');
            if (File.ReadAllText(path).Contains(".ReserveAsync(", StringComparison.Ordinal) && relative.Contains("Friend", StringComparison.Ordinal))
            {
                Assert.Equal("Nx.Application/Omnichannel/Friends/ChannelFriendInviteService.cs", relative);
            }
        }
    }

    [GeneratedRegex(@"\.\s*(?:AcceptFriendRequestAsync|RejectFriendRequestAsync|AcceptAsync|DeclineAsync)\s*\(")]
    private static partial Regex AnswerStart();

    // A block that could not be recorded is known only to the instance that found it, so both friend handlers share one.
    [Fact]
    public void ZaloConnector_MakesOneInstanceOfTheFriendTurns()
    {
        int instances = RepositoryLayout.SourceFiles("satellites/Nx.Connector.Zalo").Sum(path => FriendTurnsCreation().Count(File.ReadAllText(path)));

        Assert.Equal(1, instances);
    }

    [GeneratedRegex(@"\bnew\s+ZaloFriendTurns\b|\bZaloFriendTurns\??\s+\w+(?:\s*\{[^}]*\})?\s*=\s*new\b")]
    private static partial Regex FriendTurnsCreation();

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
            foreach (string path in RepositoryLayout.SourceFiles(root))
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
