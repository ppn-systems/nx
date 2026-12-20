// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Pins the design of Zalo group-sender data-subject requests: every statement is scoped by organization, channel account and
/// group conversation, anonymisation never rewrites bodies, audit calls never take the provider id, and the token comes from
/// the Nalix CSPRNG rather than from the id.
/// </summary>
public sealed partial class GroupSenderDataSubjectStructureTests
{
    private const string SqlTypeName = "Nx.Infrastructure.Persistence.DataSubjects.DataSubjectSql";

    [GeneratedRegex("provider|trimmed|pseudonym|confirmation|displayName", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProviderLike();

    [Fact]
    public void GroupSenderSql_IsOrganizationAccountAndGroupScoped_AndNeverRewritesBodies()
    {
        Type sql = RepositoryLayout.Assemblies.Single(static pair => pair.Project.AssemblyName == "Nx.Infrastructure").Assembly.GetType(SqlTypeName, throwOnError: true)!;
        Dictionary<string, string> statements = sql
            .GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
            .Where(static f => f.IsLiteral && f.FieldType == typeof(string) && f.Name.StartsWith("GroupSender", StringComparison.Ordinal))
            .ToDictionary(static f => f.Name, static f => (string)f.GetRawConstantValue()!, StringComparer.Ordinal);

        Assert.True(statements.Count > 0, "No GroupSender* SQL constants found; the test would be vacuous.");
        foreach (string required in new[] { "GroupSenderExists", "GroupSenderListMessages", "GroupSenderAnonymiseBatch" })
        {
            Assert.True(statements.ContainsKey(required), required + " is missing.");
        }

        foreach ((string name, string text) in statements)
        {
            Assert.Contains("m.organization_id = $1", text, StringComparison.Ordinal);
            Assert.Contains("c.organization_id = $1", text, StringComparison.Ordinal);
            Assert.Contains("c.kind = 1", text, StringComparison.Ordinal);
            Assert.Contains("c.channel_account_id = $2", text, StringComparison.Ordinal);
            Assert.Contains("m.sender_provider_user_id = $3", text, StringComparison.Ordinal);
            Assert.DoesNotContain("display_name =", text.Replace("sender_display_name = NULL", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }

        string anonymise = statements["GroupSenderAnonymiseBatch"];
        foreach (string forbidden in new[] { "body", "attachment_", "DELETE", "recalled_at" })
        {
            Assert.DoesNotContain(forbidden, anonymise, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("SET sender_provider_user_id = $4", anonymise, StringComparison.Ordinal);
    }

    [Fact]
    public void GroupSenderAuditCalls_NeverTakeProviderIdNameTokenOrConfirmation()
    {
        string service = Read("server/Nx.Application/Identity/DataSubjectService.cs");
        string runner = Read("server/Nx.Application/Identity/DataSubjectErasureRunner.cs");
        string writer = Read("server/Nx.Application/Identity/GroupSenderExportWriter.cs");

        string create = MethodBody(service, "CreateGroupSenderAsync");
        string run = MethodBody(runner, "RunGroupSenderAsync");

        int checkedCalls = 0;
        foreach (string body in new[] { create, run })
        {
            foreach (string call in CallArguments(body, "AuditDetail.").Concat(CallArguments(body, "AuditLogEntry.Create(")))
            {
                checkedCalls++;
                Assert.False(ProviderLike().IsMatch(call), "A group-sender audit call references the provider id, name, token or confirmation: " + call);
            }
        }

        Assert.True(checkedCalls >= 4, "Expected the audit calls of both group-sender methods to be inspected.");
        Assert.DoesNotContain("AuditDetail.", writer, StringComparison.Ordinal);
        Assert.DoesNotContain("AuditLogEntry.Create(", writer, StringComparison.Ordinal);
    }

    [Fact]
    public void AuditDetail_NeverDeclaresAProviderIdParameter()
    {
        Type detail = RepositoryLayout.Assemblies.Single(static pair => pair.Project.AssemblyName == "Nx.Application").Assembly
            .GetType("Nx.Application.Identity.AuditDetail", throwOnError: true)!;

        string[] offending = [.. detail
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .SelectMany(static m => m.GetParameters())
            .Where(static p => p.ParameterType == typeof(string) && p.Name!.Contains("provider", StringComparison.OrdinalIgnoreCase))
            .Select(static p => p.Name!)];

        Assert.Empty(offending);
    }

    [Fact]
    public void GroupSenderPseudonym_IsRandomNalixCsprng_NotDerivedFromTheIdAndNeverSystemCryptography()
    {
        string source = Read("server/Nx.Application/Identity/GroupSenderPseudonym.cs");

        Assert.DoesNotContain("System.Security.Cryptography", source, StringComparison.Ordinal);
        Assert.Contains("Csprng.Fill(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Keccak256", source, StringComparison.Ordinal);
        Assert.DoesNotContain("providerUserId", source, StringComparison.Ordinal);
        Assert.DoesNotContain("OrganizationId", source, StringComparison.Ordinal);
    }

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string MethodBody(string source, string methodName)
    {
        int declaration = source.IndexOf(" " + methodName + "(", StringComparison.Ordinal);
        Assert.True(declaration >= 0, methodName + " is missing.");
        int open = source.IndexOf('{', declaration);
        int depth = 0;
        for (int i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}' && --depth == 0)
            {
                return source[open..(i + 1)];
            }
        }

        throw new InvalidOperationException("Unbalanced braces in " + methodName + ".");
    }

    private static IEnumerable<string> CallArguments(string body, string marker)
    {
        int index = 0;
        while ((index = body.IndexOf(marker, index, StringComparison.Ordinal)) >= 0)
        {
            int open = marker.EndsWith('(') ? index + marker.Length - 1 : body.IndexOf('(', index);
            int depth = 0;
            int end = open;
            for (; end < body.Length; end++)
            {
                if (body[end] == '(')
                {
                    depth++;
                }
                else if (body[end] == ')' && --depth == 0)
                {
                    break;
                }
            }

            yield return body[open..(end + 1)];
            index = end;
        }
    }
}
