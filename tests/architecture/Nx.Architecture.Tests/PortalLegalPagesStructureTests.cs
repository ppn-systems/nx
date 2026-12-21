// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>The static legal pages are rendered and validated at deploy, documented, and need no HTTP callback endpoint.</summary>
public sealed class PortalLegalPagesStructureTests
{
    private static readonly string[] s_variables =
    [
        "ADMIN_LEGAL_OPERATOR_NAME", "ADMIN_LEGAL_OPERATOR_ADDRESS", "ADMIN_LEGAL_CONTACT_EMAIL", "ADMIN_LEGAL_EFFECTIVE_DATE", "ADMIN_LEGAL_BACKUP_RETENTION",
    ];

    [Fact]
    public void DeployAdminWorkflow_RendersAndValidatesLegalPages()
    {
        string workflow = Read(".github/workflows/deploy-admin.yml");

        foreach (string variable in s_variables)
        {
            Assert.Contains(variable, workflow, StringComparison.Ordinal);
        }

        int render = workflow.IndexOf("render-legal-pages.sh", StringComparison.Ordinal);
        int deletion = workflow.IndexOf("-name '*.br'", StringComparison.Ordinal);
        int validate = workflow.IndexOf("- name: Validate output", StringComparison.Ordinal);
        Assert.True(render >= 0 && deletion > render, "the render step must run before the *.br/*.gz deletion");
        Assert.True(validate > render, "Validate output must run after the render step");

        string validation = workflow[validate..workflow.IndexOf("- name: Deploy to Cloudflare Pages", StringComparison.Ordinal)];
        Assert.Contains("'{{'", validation, StringComparison.Ordinal);
        Assert.Contains("<script", validation, StringComparison.Ordinal);
        Assert.Contains("privacy/index.html", validation, StringComparison.Ordinal);
        Assert.Contains("data-deletion/index.html", validation, StringComparison.Ordinal);
    }

    [Fact]
    public void SecretsDoc_ListsEveryLegalVariable_InBothEnvironments()
    {
        string secrets = Read("docs/deploy/secrets-and-variables.md");
        string portal = Read("docs/deploy/admin-portal.md");

        foreach (string variable in s_variables)
        {
            Assert.True(CountOf(secrets, variable) >= 2, variable + " must be listed for staging and production");
            Assert.True(CountOf(portal, variable) >= 1, variable + " must be documented in admin-portal.md");
        }

        Assert.DoesNotContain("ADMIN_LEGAL_", Read("deploy/.env.example"), StringComparison.Ordinal);
    }

    [Fact]
    public void NoDataDeletionCallbackEndpoint()
    {
        string[] markers = ["data_deletion", "data-deletion", "deauthorize", "/deletion"];
        foreach (string folder in new[] { "satellites/Nx.Sidecar", "server" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, folder), "*.cs", SearchOption.AllDirectories))
            {
                string relative = RepositoryLayout.Relative(file);
                if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                string? hit = markers.FirstOrDefault(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));
                Assert.True(hit is null, relative + " mentions " + hit);
            }
        }
    }

    [Fact]
    public void AdminPortalSkill_DocumentsLegalPages()
    {
        string skill = Read(".agents/skills/admin-portal/SKILL.md");

        Assert.Contains("/privacy/", skill, StringComparison.Ordinal);
        Assert.Contains("/data-deletion/", skill, StringComparison.Ordinal);
        Assert.Contains("render-legal-pages.sh", skill, StringComparison.Ordinal);
        Assert.Contains("sign-off", skill, StringComparison.Ordinal);
    }

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    private static int CountOf(string text, string value)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
