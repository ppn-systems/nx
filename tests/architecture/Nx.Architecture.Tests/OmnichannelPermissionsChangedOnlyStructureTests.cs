// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that the omnichannel permissions event is raised only when the granted set differs.</summary>
public sealed class OmnichannelPermissionsChangedOnlyStructureTests
{
    private static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    [Fact]
    public void OnMemberPermissionsPush_RaisesOnlyWhenGrantsDiffer()
    {
        string source = Source("app", "Nx.Shell", "Services", "SocketWorkspaceSession.ChannelGuards.cs");
        string body = Body(source, "private void OnMemberPermissionsPush(");

        int compare = body.IndexOf("HasSameGrantsAs(", StringComparison.Ordinal);
        int raise = body.IndexOf("OmnichannelPermissionsChanged?.Invoke(", StringComparison.Ordinal);
        Assert.True(compare >= 0, "HasSameGrantsAs( missing");
        Assert.True(raise >= 0, "raise missing");
        Assert.True(compare < raise);
    }

    [Fact]
    public void IOmnichannelWorkspaceSession_EventIsAbstract()
    {
        string port = Source("ui", "Nx.UI.Core", "Abstractions", "IOmnichannelWorkspaceSession.cs");
        const string Member = "event Action<OmnichannelPermissionSet>? OmnichannelPermissionsChanged;";
        int index = port.IndexOf(Member, StringComparison.Ordinal);
        Assert.True(index >= 0);
        string tail = port[(index + Member.Length)..];
        Assert.DoesNotContain("OmnichannelPermissionsChanged =>", port, StringComparison.Ordinal);
        Assert.DoesNotContain("OmnichannelPermissionsChanged {", port, StringComparison.Ordinal);
        Assert.NotNull(tail);
    }

    [Fact]
    public void OnLifecycleAuthenticated_StillReplacesAccountBeforePushingPermissions()
    {
        string source = Source("app", "Nx.Shell", "Services", "SocketWorkspaceSession.Connection.cs");
        string body = Body(source, "private void OnLifecycleAuthenticated(");

        int account = body.IndexOf("this.Account = this.Account with", StringComparison.Ordinal);
        int push = body.IndexOf("this.OnMemberPermissionsPush(", StringComparison.Ordinal);
        Assert.True(account >= 0);
        Assert.True(push >= 0);
        Assert.True(account < push);
    }

    private static string Body(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        int next = source.IndexOf("\n    private ", start + signature.Length, StringComparison.Ordinal);
        int nextPublic = source.IndexOf("\n    public ", start + signature.Length, StringComparison.Ordinal);
        int end = new[] { next, nextPublic, source.Length }.Where(i => i >= 0).Min();
        return source[start..end];
    }
}
