// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the responsibilities of the message send pipeline.</summary>
public sealed class MessageSendPipelineStructureTests
{
    private static string ReadChat(string file)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat", file));

    [Fact]
    public void RoomMessagingService_DelegatesAttachmentResolution()
    {
        string service = ReadChat("RoomMessagingService.cs");
        string resolver = ReadChat("MessageAttachmentResolver.cs");

        Assert.Contains("ResolveAsync(", service, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "CloneCommittedObjectAsync(", "IsObjectReferencedByMessageAsync(", "AttachmentForwardPolicy" })
        {
            Assert.DoesNotContain(forbidden, service, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("IRoomTimelineStore", resolver, StringComparison.Ordinal);
        Assert.DoesNotContain("IChatRealtimeNotifier", resolver, StringComparison.Ordinal);
    }
}
