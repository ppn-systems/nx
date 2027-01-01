// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// A notification reaches its listener only when both spell the channel alike, and nothing else tells when they do not.
/// Listeners take the names from <see cref="NotificationChannels"/>; this holds the senders, <c>pg_notify</c> in the
/// SQL of the processes and in the migration scripts, to the same list.
/// </summary>
public sealed partial class NotificationChannelGuardTests
{
    private static readonly Dictionary<string, string> s_members = typeof(NotificationChannels)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(static field => field.IsLiteral)
        .ToDictionary(static field => field.Name, static field => (string)field.GetRawConstantValue()!, StringComparer.Ordinal);

    [Fact]
    public void EveryNotifiedName_IsAMember_AndEveryMemberIsNotified()
    {
        HashSet<string> notified = new(StringComparer.Ordinal);
        List<string> wrong = [];
        foreach (string file in RepositoryLayout.SourceFiles("server", "satellites").Concat(RepositoryLayout.Files("*.sql", "server", "satellites")))
        {
            bool csharp = file.EndsWith(".cs", StringComparison.Ordinal);
            foreach (string sent in Sent(File.ReadAllText(file)))
            {
                string? name = Name(sent, csharp);
                if (name is not null && s_members.ContainsValue(name))
                {
                    _ = notified.Add(name);
                }
                else
                {
                    wrong.Add($"{RepositoryLayout.Relative(file)}: pg_notify({sent}, ...)");
                }
            }
        }

        Assert.True(
            wrong.Count == 0,
            "A pg_notify names no channel of NotificationChannels. In C# write '{NotificationChannels.Member}'; in a migration " +
            "script write the member's value as a literal. A new channel gets a member.\n" + string.Join('\n', wrong));
        string[] silent = [.. s_members.Where(member => !notified.Contains(member.Value)).Select(static member => member.Key)];
        Assert.True(silent.Length == 0, "Nothing notifies these members of NotificationChannels: " + string.Join(", ", silent));
    }

    [Theory]
    [InlineData("PERFORM pg_notify('nx_push', NEW.id::text);", "'nx_push'")]
    [InlineData("PERFORM pg_notify(\n    'nx_omni_media',\n    NEW.id::text);", "'nx_omni_media'")]
    [InlineData("SELECT PG_NOTIFY ( $1, $2)", "$1")]
    [InlineData("SELECT pg_notify('{NotificationChannels.Poll}', id::text)", "'{NotificationChannels.Poll}'")]
    public void TheReader_FindsTheChannel_HoweverTheCallStands(string text, string first)
        => Assert.Equal([first], Sent(text));

    [Theory]
    [InlineData("'{NotificationChannels.Poll}'", true, NotificationChannels.Poll)]
    [InlineData("'nx_omni_poll'", false, NotificationChannels.Poll)]
    [InlineData("'nx_omni_poll'", true, null)]
    [InlineData("'{NotificationChannels.Nothing}'", true, null)]
    [InlineData("$1", false, null)]
    public void TheReader_TakesAMemberInCSharp_AndALiteralInAScript(string sent, bool csharp, string? name)
        => Assert.Equal(name, Name(sent, csharp));

    private static IEnumerable<string> Sent(string text)
        => CallPattern().Matches(text).Select(static call => call.Groups["first"].Value.Trim());

    // The channel a first argument names, null when it cannot be told. C# names the member, so the word is not written twice.
    private static string? Name(string sent, bool csharp)
    {
        if (csharp)
        {
            Match interpolated = InterpolatedPattern().Match(sent);
            return interpolated.Success ? s_members.GetValueOrDefault(interpolated.Groups["member"].Value) : null;
        }

        Match literal = LiteralPattern().Match(sent);
        return literal.Success ? literal.Groups["name"].Value : null;
    }

    [GeneratedRegex(@"pg_notify\s*\(\s*(?<first>[^,]*),", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CallPattern();

    [GeneratedRegex(@"^'(?<name>[a-z0-9_]+)'$", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralPattern();

    [GeneratedRegex(@"^'\{NotificationChannels\.(?<member>\w+)\}'$", RegexOptions.CultureInvariant)]
    private static partial Regex InterpolatedPattern();
}
