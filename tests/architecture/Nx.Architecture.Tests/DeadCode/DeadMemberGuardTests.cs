// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests.DeadCode;

/// <summary>Fails on a property that production never reads and on an enum member that production never names. A test is not a user.</summary>
public sealed class DeadMemberGuardTests
{
    [Fact]
    public void NoProductionProperty_IsNeverRead()
    {
        // An assembly that was not built here would leave its properties and its reads out.
        Assert.Equal(
            RepositoryLayout.Projects.Count(static p => !RepositoryLayout.NonReferencedProjects.Contains(p.ProjectName)),
            RepositoryLayout.Assemblies.Count);

        IReadOnlyList<string> unread = PropertyReadScanner.FindUnread(ProductionTypes(), DeadMemberAllowList.Properties, DeadMemberAllowList.AllowsByRule);

        Assert.True(unread.Count == 0, $"Properties production never reads ({unread.Count}); delete them or name each in DeadMemberAllowList with a reason:\n" + string.Join('\n', unread));
    }

    [Fact]
    public void NoProductionEnumMember_IsNeverNamed()
    {
        IReadOnlyList<string> unnamed = EnumMemberScanner.FindUnnamed(ProductionEnums(), ProductionSources(), DeadMemberAllowList.EnumMembers);

        Assert.True(unnamed.Count == 0, $"Enum members production never names ({unnamed.Count}); delete them or name each in DeadMemberAllowList with a reason:\n" + string.Join('\n', unnamed));
    }

    [Fact]
    public void AllowList_HoldsNoEntryThatIsNoLongerNeeded()
    {
        Dictionary<string, string> none = [];
        HashSet<string> unread = new(PropertyReadScanner.FindUnread(ProductionTypes(), none, DeadMemberAllowList.AllowsByRule), StringComparer.Ordinal);
        HashSet<string> unnamed = new(EnumMemberScanner.FindUnnamed(ProductionEnums(), ProductionSources(), none), StringComparer.Ordinal);

        Assert.DoesNotContain(DeadMemberAllowList.Properties.Keys, key => !Names(unread, key));
        Assert.DoesNotContain(DeadMemberAllowList.EnumMembers.Keys, key => !Names(unnamed, key));
    }

    [Fact]
    public void AShortKey_CoversTheOneTypeOfThatName_AndIsRefusedForTwo()
    {
        Dictionary<string, string> none = [];
        Dictionary<string, string> allow = new(StringComparer.Ordinal) { ["Twin.Unread"] = "reason" };
        Type[] one = [typeof(First.Twin)];
        Type[] two = [typeof(First.Twin), typeof(Second.Twin)];

        _ = Assert.Single(PropertyReadScanner.FindUnread(one, none));
        Assert.Empty(PropertyReadScanner.FindUnread(one, allow));

        ArgumentException refused = Assert.Throws<ArgumentException>(() => PropertyReadScanner.FindUnread(two, allow));
        Assert.Contains("write the full name", refused.Message, StringComparison.Ordinal);

        string full = typeof(First.Twin).FullName!.Replace('+', '.') + ".Unread";
        Dictionary<string, string> byFullName = new(StringComparer.Ordinal) { [full] = "reason" };
        Assert.Equal([typeof(Second.Twin).FullName!.Replace('+', '.') + ".Unread"], PropertyReadScanner.FindUnread(two, byFullName));
    }

    [Fact]
    public void PropertyScanner_FlagsAPlantedProperty_AndNotOneThatIsRead()
    {
        Type[] planted = [typeof(Planted), typeof(PlantedReader), typeof(PlantedRecord), typeof(PlantedPair), typeof(IPlanted), typeof(PlantedImplementation)];
        string prefix = typeof(DeadMemberGuardTests).FullName + ".";
        Dictionary<string, string> none = [];

        Assert.Equal(4, PlantedReader.Run());
        Assert.Equal(
            [prefix + "Planted.WrittenOnly", prefix + "PlantedRecord.Unread"],
            PropertyReadScanner.FindUnread(planted, none));

        Dictionary<string, string> allow = new(StringComparer.Ordinal) { [prefix + "Planted.WrittenOnly"] = "reason" };
        Assert.Equal([prefix + "PlantedRecord.Unread"], PropertyReadScanner.FindUnread(planted, allow));

        Dictionary<string, string> blank = new(StringComparer.Ordinal) { [prefix + "Planted.WrittenOnly"] = " " };
        _ = Assert.Throws<ArgumentException>(() => PropertyReadScanner.FindUnread(planted, blank));
    }

    [Theory]
    [InlineData(typeof(Domain.Identity.Audit.AuditLogEntry), "OrganizationId", true)]
    [InlineData(typeof(Domain.Identity.Audit.AuditLogEntry), "ActorMemberId", false)]
    [InlineData(typeof(PlantedRecord), "OrganizationId", false)]
    [InlineData(typeof(Domain.Identifiers.RoleId), "IsEmpty", true)]
    [InlineData(typeof(Domain.Identifiers.RoleId), "Value", false)]
    [InlineData(typeof(Abstractions.Context.RequestContext), "DeviceId", true)]
    [InlineData(typeof(Socket.Omnichannel.Customers.DealWriteOutcome), "IsOk", true)]
    [InlineData(typeof(Socket.Identity.Compliance.AuditLogPage), "IsOk", true)]
    [InlineData(typeof(Socket.Omnichannel.Customers.DealWriteOutcome), "Status", false)]
    [InlineData(typeof(Socket.Identity.PagedTotal), "IsOk", false)]
    [InlineData(typeof(Abstractions.Omnichannel.BulkTagOutcome), "IsOk", false)]
    [InlineData(typeof(Domain.Push.PushDeviceRecord), "CreatedAt", true)]
    [InlineData(typeof(Domain.Push.PushDeviceRecord), "UpdatedAt", true)]
    [InlineData(typeof(Domain.Push.PushDeviceRecord), "InvalidatedAt", false)]
    [InlineData(typeof(Domain.Identity.Audit.AuditLogEntry), "CreatedAt", false)]
    public void AllowList_RulesCoverOnlyWhatTheyName(Type type, string property, bool allowed)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(property);

        Assert.Equal(allowed, DeadMemberAllowList.AllowsByRule(type, property));
    }

    [Fact]
    public void EnumScanner_FlagsAPlantedMember_AndNotOneThatIsNamed()
    {
        string full = typeof(PlantedKind).FullName!.Replace('+', '.');
        string[] sources = ["x = PlantedKind.Named; y = Some.PlantedKind.Qualified.ToString();", "/// <see cref=\"PlantedKind.Planted\"/>"];
        Dictionary<string, string> none = [];

        Assert.Equal([full + ".Planted"], EnumMemberScanner.FindUnnamed([typeof(PlantedKind)], sources, none));

        Dictionary<string, string> allow = new(StringComparer.Ordinal) { [full + ".Planted"] = "reason" };
        Assert.Empty(EnumMemberScanner.FindUnnamed([typeof(PlantedKind)], sources, allow));

        Dictionary<string, string> shortKey = new(StringComparer.Ordinal) { ["PlantedKind.Planted"] = "reason" };
        Assert.Empty(EnumMemberScanner.FindUnnamed([typeof(PlantedKind)], sources, shortKey));

        Dictionary<string, string> blank = new(StringComparer.Ordinal) { [full + ".Planted"] = " " };
        _ = Assert.Throws<ArgumentException>(() => EnumMemberScanner.FindUnnamed([typeof(PlantedKind)], sources, blank));
    }

    private static bool Names(HashSet<string> found, string key)
        => found.Contains(key) || found.Any(name => name.EndsWith("." + key, StringComparison.Ordinal));

    // Every production project but those RepositoryLayout cannot reference: the Sidecar and the mobile heads.
    private static List<Type> ProductionTypes() => [.. RepositoryLayout.Assemblies.SelectMany(static a => a.Assembly.GetTypes())];

    private static List<Type> ProductionEnums() =>
    [
        .. ProductionTypes().Where(static t => t.IsEnum && !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false) && t.Namespace?.StartsWith("Nx.", StringComparison.Ordinal) == true),
    ];

    private static IEnumerable<string> ProductionSources()
        => RepositoryLayout.Layers
            .Select(static layer => Path.Combine(RepositoryLayout.Root, layer))
            .Where(Directory.Exists)
            .SelectMany(static directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            .Where(static file => Path.GetExtension(file) is ".cs" or ".razor" or ".axaml")
            .Where(static file => !RepositoryLayout.Relative(file).Split('/').Any(static part => part is "bin" or "obj"))
            .Select(File.ReadAllText);

    private enum PlantedKind
    {
        Named,
        Qualified,
        Planted,
    }

    private interface IPlanted
    {
        int ThroughInterface { get; }
    }

    private static class First
    {
        public static class Twin
        {
            public static int Unread { get; set; }
        }
    }

    private static class Second
    {
        public static class Twin
        {
            public static int Unread { get; set; }
        }
    }

    private sealed class Planted
    {
        public int Read { get; set; }

        public int WrittenOnly { get; set; }
    }

    private sealed class PlantedImplementation : IPlanted
    {
        public int ThroughInterface { get; set; }
    }

    private sealed record PlantedRecord(int Used, int Unread);

    private sealed record PlantedPair(int First, int Second);

    private static class PlantedReader
    {
        public static int Run() => Use(new Planted(), new PlantedRecord(1, 2), new PlantedImplementation());

        public static int Use(Planted planted, PlantedRecord record, IPlanted through)
        {
            planted.WrittenOnly = 1;
            (int first, _) = new PlantedPair(3, 4);
            return planted.Read + record.Used + through.ThroughInterface + first;
        }
    }
}
