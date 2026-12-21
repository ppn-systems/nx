// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the conversation marker client (prompt 325).</summary>
public sealed partial class ThreadMarkerClientStructureTests
{
    private const string PolicyFile = "ui/Nx.UI.Core/Channels/ThreadMarkerPolicy.cs";
    private const string ServiceFile = "app/Nx.Shell/Services/ConversationMarkerSessionService.cs";
    private const string ModelMapper = "app/Nx.Shell/Services/OmnichannelModelMapper.cs";
    private const string PushMapper = "app/Nx.Shell/Services/OmnichannelPushMapper.cs";

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void ClientPolicy_EqualsServerGate_ForEveryKindAndConversationKind()
    {
        foreach (bool isGroup in new[] { false, true })
        {
            foreach (ChannelKind channel in new[] { ChannelKind.ZaloPersonal, ChannelKind.FacebookPage, (ChannelKind)99 })
            {
                ConversationRoomItem room = new()
                {
                    RoomId = Guid.NewGuid(),
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    Title = "t",
                    ExternalChannel = channel,
                    IsGroup = isGroup,
                };
                bool server = ConversationMarkerPolicy.AcceptsConversation(
                    isGroup ? ChannelConversationKind.Group : ChannelConversationKind.Direct,
                    ChannelCapabilitiesTable.For(channel));
                Assert.Equal(server, ThreadMarkerPolicy.Offers(room));
            }
        }
    }

    [Fact]
    public void Policy_IsCapabilityDriven()
    {
        string text = Read(PolicyFile);
        Assert.Contains("ChannelCapabilitiesTable.For(", text, StringComparison.Ordinal);
        Assert.Contains(".ThreadMarkers", text, StringComparison.Ordinal);
        Assert.Contains(".Groups", text, StringComparison.Ordinal);
        Assert.False(NamesChannelKindMember(text));
    }

    [Fact]
    public void MarkerPackets_AreNamedOnlyByTheSocketClient()
    {
        foreach (string file in UiAndAppSources())
        {
            string relative = Path.GetRelativePath(RepositoryLayout.Root, file).Replace('\\', '/');
            string text = File.ReadAllText(file);
            bool allowed = string.Equals(relative, ServiceFile, StringComparison.Ordinal);
            Assert.False(NamesPacket(text, allowed), relative + " must not name the marker packets.");
        }
    }

    [Fact]
    public void MarkerSessionService_NamesNoPlatform_AndPersistsNothingElse()
    {
        string text = Read(ServiceFile);
        Assert.DoesNotContain("ChannelKind", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ILocalWorkspaceStore", text, StringComparison.Ordinal);
    }

    [Fact]
    public void MarkerState_IsMappedFromTheSnapshot_AndNotPreservedOverAPush()
    {
        string model = Read(ModelMapper);
        Assert.Contains(".Pinned", model, StringComparison.Ordinal);
        Assert.Contains(".MutedUntilUnixMs", model, StringComparison.Ordinal);
        Assert.Contains(".ManualUnread", model, StringComparison.Ordinal);
        Assert.Contains("IsMarkedUnread", model, StringComparison.Ordinal);
        Assert.False(PreservesOldMarkers(Read(PushMapper)));
    }

    [Fact]
    public void ManualUnreadMember_IsAbstractOnTheSessionInterface()
    {
        MethodInfo? member = typeof(IOmnichannelWorkspaceSession).GetMethod("SetOmnichannelManualUnreadAsync");
        Assert.NotNull(member);
        Assert.True(member.IsAbstract);
        foreach (string typeName in new[] { "Nx.UI.Showcase.ShowcaseWorkspaceSession", "Nx.Shell.Services.SocketWorkspaceSession" })
        {
            Type? type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(typeName, throwOnError: false))
                .FirstOrDefault(t => t is not null)
                ?? TryLoad(typeName);
            Assert.NotNull(type);
            Assert.NotNull(type.GetMethod("SetOmnichannelManualUnreadAsync", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        }
    }

    [Fact]
    public void Detectors_FlagKnownBadInput()
    {
        Assert.True(NamesChannelKindMember("if (k == ChannelKind.ZaloPersonal) { }"));
        Assert.False(NamesChannelKindMember("caps.ThreadMarkers"));
        Assert.True(NamesPacket("new SetConversationMarker()", false));
        Assert.True(NamesPacket("ConversationMarkerChangedEvent e;", true));
        Assert.False(NamesPacket("await socket.SetConversationMarkerAsync(id);", true));
        Assert.True(NamesPacket("await socket.SetConversationMarkerAsync(id);", false));
        Assert.True(PreservesOldMarkers("IsPinned = existing.IsPinned,"));
        Assert.True(PreservesOldMarkers("IsMuted = existing.IsMuted,"));
        Assert.False(PreservesOldMarkers("IsPinned = mapped.IsPinned,"));
    }

    private static Type? TryLoad(string typeName)
    {
        string assemblyName = typeName.StartsWith("Nx.UI.Showcase", StringComparison.Ordinal) ? "Nx.UI.Showcase" : "Nx.Shell";
        return Assembly.Load(assemblyName).GetType(typeName, throwOnError: false);
    }

    private static readonly string[] s_sourceRoots = ["ui", "app"];

    private static List<string> UiAndAppSources()
    {
        List<string> files = [];
        foreach (string root in s_sourceRoots)
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, root), "*.cs", SearchOption.AllDirectories))
            {
                if (!file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    files.Add(file);
                }
            }
        }

        return files;
    }

    private static bool NamesChannelKindMember(string text) => ChannelKindMemberRegex().IsMatch(text);

    private static bool NamesPacket(string text, bool methodNameAllowed)
        => ChangedEventRegex().IsMatch(text)
            || (methodNameAllowed ? PacketWordRegex().IsMatch(text) : PacketOrMethodRegex().IsMatch(text));

    private static bool PreservesOldMarkers(string text)
        => text.Contains("IsPinned = existing", StringComparison.Ordinal) || text.Contains("IsMuted = existing", StringComparison.Ordinal);

    [GeneratedRegex(@"ChannelKind\.\w+", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ChannelKindMemberRegex();

    [GeneratedRegex(@"\bConversationMarkerChangedEvent\b", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ChangedEventRegex();

    [GeneratedRegex(@"\bSetConversationMarker\b", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PacketWordRegex();

    [GeneratedRegex(@"\bSetConversationMarker(Async)?\b", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PacketOrMethodRegex();
}
