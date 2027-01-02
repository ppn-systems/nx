// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>
/// A session has all its ports: <c>IWorkspaceSession</c> and <c>ISocketSession</c> inherit them or hand them out as a
/// property, so the client never asks a session, or a port of one, what it is. A port that only some sessions would have is a feature that silently is not there in the others,
/// and its other branch is run by tests alone. A new port is handed out; a question that is real (a right, a platform, the
/// local data closed, no connection) is a member of the port.
/// </summary>
public sealed class SessionPortCastGuardTests
{
    private static readonly string[] s_sessions =
    [
        "Nx.UI.Core.Workspace.Abstractions.IWorkspaceSession",
        "Nx.Socket.Connection.Abstractions.ISocketSession",
    ];

    // Files that may ask, each with the reason. There is none.
    private static readonly Dictionary<string, string> s_allowed = new(StringComparer.Ordinal);

    [Fact]
    public void NoInterfaceOfASessionIsAskedFor()
    {
        string[] ports = Ports();
        Regex asks = Asks(ports);

        string[] found =
        [
            .. RepositoryLayout.SourceFiles("ui", "app")
                .Where(file => !s_allowed.ContainsKey(RepositoryLayout.Relative(file)))
                .SelectMany(file => asks.Matches(WithoutComments(File.ReadAllText(file)))
                    .Select(match => $"{RepositoryLayout.Relative(file)}: {match.Value.Trim()}")),
        ];

        Assert.True(
            found.Length == 0,
            "A session has this interface already: use its member, or hand the port out from the session's interface.\n"
            + string.Join('\n', found));
    }

    [Theory]
    [InlineData("if (session is ILocalDataWorkspaceSession data)")]
    [InlineData("if (_session is not IPushRegistrationWorkspaceSession push)")]
    [InlineData("bool open = session is ILocalDataWorkspaceSession { IsLocalDataOpen: true };")]
    [InlineData("_access = session as ICustomerAccessWorkspaceSession;")]
    [InlineData("_access = session as Nx.UI.Core.Omnichannel.Abstractions.ICustomerAccessWorkspaceSession;")]
    [InlineData("var data = (ILocalDataWorkspaceSession)session;")]
    [InlineData("return ((ICustomerExportSource)_session).RequestCustomerExportAsync(id);")]
    [InlineData("case ISessionConnectionWorkspaceSession connection:")]
    [InlineData("return session switch { IConnectionCheckWorkspaceSession check => 1, _ => 0 };")]
    [InlineData("if (scope is { Session: IRateLimitWorkspaceSession })")]
    [InlineData("sessions.OfType<IMemberNameWorkspaceSession>()")]
    [InlineData("if (socket is IRateLimitSignal signal)")]
    [InlineData("if (session.Announcements is IAnnouncementWorkspaceSession own)")]
    [InlineData("_oversee = session.Oversee as IOverseeWorkspaceSession;")]
    public void AQuestionIsFound(string line)
        => Assert.Matches(Asks(Ports()), line);

    [Theory]
    [InlineData("IWorkspaceSession session = this.Workspace.Session;")]
    [InlineData("public AttachmentFetch(IWorkspaceSession session, IRateLimitWorkspaceSession limits)")]
    [InlineData("Type port = typeof(ILocalDataWorkspaceSession);")]
    [InlineData("public sealed partial class SocketWorkspaceSession : IWorkspaceSession")]
    [InlineData("if (_gateway is not ISessionRestoreGateway restore)")]
    public void AUseOfAPortIsNoQuestion(string line)
        => Assert.DoesNotMatch(Asks(Ports()), line);

    private static string[] Ports()
    {
        Type[] types = [.. RepositoryLayout.Assemblies.SelectMany(static a => a.Assembly.GetExportedTypes())];
        return
        [
            .. s_sessions
                .Select(name => types.Single(type => type.FullName == name))
                .SelectMany(static session => session.GetInterfaces().Append(session))
                .SelectMany(static port => port.GetProperties()
                    .Select(static handedOut => handedOut.PropertyType)
                    .Where(static type => type.IsInterface)
                    .Prepend(port))
                .Where(static port => port.Namespace?.StartsWith("Nx.", StringComparison.Ordinal) == true)
                .Select(static port => port.Name)
                .Distinct(StringComparer.Ordinal),
        ];
    }

    // The forms C# has to ask a value for a type: is, as, case, a cast, a pattern of a switch or a property, and a filter.
    private static Regex Asks(string[] ports)
    {
        string port = $@"(?:global::)?(?:\w+\.)*(?:{string.Join('|', ports)})\b";
        return new Regex(
            $@"\b(?:is|as|case|or|and)\s+(?:not\s+)?{port}"
            + $@"|(?<![\w>\]])\(\s*{port}\s*\??\)\s*(?=[\w(])"
            + $@"|\{{\s*[\w.]+\s*:\s*{port}"
            + $@"|[{{,]\s*{port}(?:\s+\w+)?\s*=>"
            + $@"|\b(?:OfType|Cast)<\s*{port}\s*>",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5));
    }

    private static string WithoutComments(string source)
        => Regex.Replace(source, "//.*$", string.Empty, RegexOptions.Multiline, TimeSpan.FromSeconds(5));
}
