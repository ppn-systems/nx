// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that re-authentication replaces the account before the permissions event can be raised.</summary>
public sealed class OmnichannelPermissionsChangedOnlyStructureTests
{
    private static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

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
