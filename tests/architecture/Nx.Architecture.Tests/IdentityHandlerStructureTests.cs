// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps the identity handler layer split into narrow handler classes that depend only on the interface
/// they call, and keeps the deleted forwarding composites and forwarder methods deleted.
/// </summary>
public sealed class IdentityHandlerStructureTests
{
    // Measured after prompt 197 (lines counted as '\n'); lower these when you extract more, never raise them.
    // Measured sum 1,706 = the 1,665 pre-split lines plus 41 lines of the new class's usings, summary, attribute and constructor boilerplate.
    private static readonly Dictionary<string, int> s_fileLines = new(StringComparer.Ordinal)
    {
        ["AuditLogHandlers.cs"] = 93,
        ["DataSubjectHandlers.cs"] = 190,
        ["IdentityHandlers.cs"] = 345,
        ["MemberAccountHandlers.cs"] = 290,
        ["MemberAdminHandlers.cs"] = 193,
        ["OrganizationRbacHandlers.cs"] = 190,
        ["OrganizationSettingsHandlers.cs"] = 93,
        ["OrganizationUnitHandlers.cs"] = 209,
        ["PrivacyNoticeHandlers.cs"] = 103,
    };

    private static string HandlersFolder
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers", "Identity");

    [Fact]
    public void IdentityHandlers_EachFileStaysWithinMeasuredBudget()
    {
        List<string> violations = [];
        string[] onDisk = [.. Directory.GetFiles(HandlersFolder, "*.cs")
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        foreach (string name in s_fileLines.Keys.Except(onDisk, StringComparer.Ordinal))
        {
            violations.Add($"{name}: pinned file is missing.");
        }

        int total = 0;
        foreach (string name in onDisk)
        {
            if (!s_fileLines.TryGetValue(name, out int cap))
            {
                violations.Add($"{name}: not a pinned identity handler file.");
                continue;
            }

            int lines = File.ReadAllText(Path.Combine(HandlersFolder, name)).Count(static c => c == '\n');
            total += lines;
            if (lines > cap)
            {
                violations.Add($"{name}: {lines} lines exceeds the pinned {cap}.");
            }
        }

        if (total > s_fileLines.Values.Sum())
        {
            violations.Add($"Total {total} exceeds the pinned sum {s_fileLines.Values.Sum()}.");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void IdentityHandlers_ConstructorsTakeOnlyNarrowInterfaces()
    {
        Assembly handlers = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Handlers").Assembly;
        Type[] handlerTypes =
        [
            .. handlers.GetTypes().Where(static t =>
                t.IsPublic
                && t.Namespace == "Nx.Handlers.Identity"
                && t.CustomAttributes.Any(static a => a.AttributeType.Name == "PacketHandlerAttribute")),
        ];

        Assert.Equal(s_fileLines.Count, handlerTypes.Length);

        List<string> violations = [];
        foreach (Type type in handlerTypes)
        {
            ConstructorInfo[] constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (ConstructorInfo constructor in constructors)
            {
                ParameterInfo[] parameters = constructor.GetParameters();
                if (parameters.Length > 4)
                {
                    violations.Add($"{type.Name}: constructor takes {parameters.Length} parameters (max 4).");
                }

                int identityServices = parameters.Count(static p => p.ParameterType.Namespace == "Nx.Abstractions.Identity");
                if (identityServices > 1)
                {
                    violations.Add($"{type.Name}: constructor takes {identityServices} Nx.Abstractions.Identity services (max 1).");
                }
            }
        }

        Type memberAccount = handlerTypes.Single(static t => t.Name == "MemberAccountHandlers");
        ConstructorInfo[] memberConstructors = memberAccount.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        ConstructorInfo memberConstructor = Assert.Single(memberConstructors);
        string[] memberParameters = [.. memberConstructor.GetParameters().Select(static p => p.ParameterType.Name)];
        Assert.Equal(["IMemberAccountService", "ConnectionRegistry"], memberParameters);

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void IdentityInterfaces_AreNotComposites()
    {
        Assembly abstractions = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Abstractions").Assembly;
        List<string> violations = [];
        foreach (Type type in abstractions.GetTypes().Where(static t => t.IsInterface && t.Namespace == "Nx.Abstractions.Identity"))
        {
            if (type.GetInterfaces().Length != 0)
            {
                violations.Add($"{type.Name}: composite interface with {type.GetInterfaces().Length} base interfaces.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void IdentityForwarders_AreDeleted()
    {
        Assembly application = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Application").Assembly;
        Type sessions = application.GetType("Nx.Application.Identity.IdentitySessionService", throwOnError: true)!;
        Type rbac = application.GetType("Nx.Application.Identity.OrganizationRbacService", throwOnError: true)!;

        string[] sessionForwarders =
        [
            "ProvisionMemberAsync",
            "ChangeOwnPasswordAsync",
            "ListOrganizationMembersAsync",
            "GetMemberProfileAsync",
            "UpdateOwnProfileAsync",
        ];
        string[] rbacForwarders =
        [
            "ResolveEffectivePermissionsAsync",
            "RefreshMemberPermissionsAsync",
            "RefreshMembersPermissionsAsync",
            "RefreshPermissionsIfExpiredAsync",
        ];

        foreach (string name in sessionForwarders)
        {
            Assert.Null(sessions.GetMethod(name, BindingFlags.Instance | BindingFlags.Public));
        }

        foreach (string name in rbacForwarders)
        {
            Assert.Null(rbac.GetMethod(name, BindingFlags.Instance | BindingFlags.Public));
        }
    }
}
