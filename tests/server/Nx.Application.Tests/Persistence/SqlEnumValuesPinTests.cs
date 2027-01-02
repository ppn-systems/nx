// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Application.Tests.Persistence;

/// <summary>
/// Pins every <c>SqlEnumValues</c> fragment to the numeric value of the C# enum member it names, so a SQL constant
/// written as <c>m.status = {MemberStatusActive}</c> can never drift from <c>MemberStatus.Active</c>.
/// </summary>
public sealed class SqlEnumValuesPinTests
{
    // Every fragment currently declared; a smaller number means fields were dropped or not discovered.
    private const int MinimumFragments = 45;

    [Fact]
    public void EveryFragment_NamesAnEnumMemberAndEqualsItsNumericValue()
    {
        List<Type> enums = CandidateEnums();
        List<FieldInfo> fields = [.. typeof(SqlEnumValues)
            .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(static f => f.FieldType == typeof(string) && f.IsLiteral)];

        List<string> problems = [];
        foreach (FieldInfo field in fields)
        {
            string? problem = Resolve(enums, field.Name, (string)field.GetRawConstantValue()!);
            if (problem is not null)
            {
                problems.Add(problem);
            }
        }

        Assert.True(fields.Count >= MinimumFragments, $"Only {fields.Count} fragments checked.");
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public void Resolve_ReportsMismatch_ForWrongValue()
    {
        List<Type> enums = CandidateEnums();

        Assert.NotNull(Resolve(enums, "MemberStatusActive", "1"));
        Assert.Null(Resolve(enums, "MemberStatusActive", "2"));
        Assert.Null(Resolve(enums, "MemberStatusInvited", "1"));
        Assert.NotNull(Resolve(enums, "NoSuchEnumMember", "1"));
    }

    [Fact]
    public void RoomInvitationStatus_MatchesSchemaContract()
    {
        Assert.Equal(1, (short)RoomInvitationStatus.Pending);
        Assert.Equal(2, (short)RoomInvitationStatus.Accepted);
        Assert.Equal(3, (short)RoomInvitationStatus.Rejected);
        Assert.Equal(4, (short)RoomInvitationStatus.Cancelled);

        Assert.Equal(0, (short)ContactPhoneSource.None);
        Assert.Equal(1, (short)ContactPhoneSource.Detected);
        Assert.Equal(2, (short)ContactPhoneSource.Agent);
    }

    private static List<Type> CandidateEnums()
    {
        Assembly[] assemblies =
        [
            typeof(MemberStatus).Assembly,
            typeof(RoomKind).Assembly,
            typeof(StorageObjectPurpose).Assembly,
            typeof(ConversationState).Assembly,
            typeof(MessageDirection).Assembly,
            typeof(RoomInvitationStatus).Assembly,
        ];

        return [.. assemblies.Distinct().SelectMany(static a => a.GetTypes()).Where(static t => t.IsEnum && t.IsPublic)];
    }

    /// <summary>
    /// Resolves <paramref name="name"/> to the enum member it names (longest enum-name prefix wins) and returns a
    /// description of the problem, or <see langword="null"/> when the value equals the member's numeric value.
    /// </summary>
    internal static string? Resolve(IReadOnlyList<Type> enums, string name, string value)
    {
        List<(Type Enum, string Member)> matches = [];
        foreach (Type e in enums)
        {
            if (!name.StartsWith(e.Name, StringComparison.Ordinal) || name.Length == e.Name.Length)
            {
                continue;
            }

            string member = name[e.Name.Length..];
            if (Enum.GetNames(e).Contains(member, StringComparer.Ordinal))
            {
                matches.Add((e, member));
            }
        }

        if (matches.Count == 0)
        {
            return $"{name}: no enum member matches";
        }

        int longest = matches.Max(static m => m.Enum.Name.Length);
        List<(Type Enum, string Member)> best = [.. matches.Where(m => m.Enum.Name.Length == longest)];
        if (best.Count != 1)
        {
            return $"{name}: ambiguous enum match";
        }

        string expected = Convert.ToInt64(Enum.Parse(best[0].Enum, best[0].Member), CultureInfo.InvariantCulture)
            .ToString(CultureInfo.InvariantCulture);
        return string.Equals(expected, value, StringComparison.Ordinal)
            ? null
            : $"{name}: value '{value}' but {best[0].Enum.Name}.{best[0].Member} is {expected}";
    }
}
