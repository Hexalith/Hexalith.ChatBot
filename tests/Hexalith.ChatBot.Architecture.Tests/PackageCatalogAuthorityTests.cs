using System.Text.Json;
using System.Xml.Linq;

using Hexalith.ChatBot.Tests;

using Shouldly;

namespace Hexalith.ChatBot.Architecture.Tests;

/// <summary>Exercises evaluated catalog authority and standalone package selection.</summary>
public static class PackageCatalogAuthorityTests
{
    /// <summary>Independently built Release owners must resolve Contracts from the AppHost's SDK cohort.</summary>
    [Fact]
    public static void IndependentlyBuiltReleaseOwnersShouldSelectAppHostEventStoreContracts()
    {
        const string ContractsPackage = "Hexalith.EventStore.Contracts";
        string root = RepositoryRoot();
        using JsonDocument appHost = PackageCatalogTestHelper.EvaluateIndependentReleaseProject(
            Path.Combine(root, "src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj"), forcePackageMode: true);
        JsonElement hostContracts = PackageVersion(appHost, ContractsPackage);
        string? sdkVersion = PackageVersion(appHost, "Hexalith.EventStore.Aspire").GetProperty("Version").GetString();
        sdkVersion.ShouldNotBeNullOrWhiteSpace();
        hostContracts.GetProperty("Version").GetString().ShouldBe(sdkVersion);

        string[] ownerProjectNames =
        [
            "Hexalith.Tenants",
            "Hexalith.Parties",
            "Hexalith.Projects.Server",
            "Hexalith.ChatBot.Server",
        ];
        foreach (string ownerName in ownerProjectNames)
        {
            string ownerPath = ProjectReferences(appHost).Single(reference => reference.GetProperty("Filename").GetString() == ownerName)
                .GetProperty("FullPath").GetString()!;
            using JsonDocument owner = PackageCatalogTestHelper.EvaluateIndependentReleaseProject(ownerPath);
            JsonElement properties = owner.RootElement.GetProperty("Properties");
            foreach (string property in new[] { "UseHexalithProjectReferences", "HexalithEventStoreFromSource" })
            {
                string.Equals(properties.GetProperty(property).GetString(), "true", StringComparison.OrdinalIgnoreCase)
                    .ShouldBeFalse($"{ownerName} must not enable {property} in its independent Release build.");
            }

            JsonElement contracts = PackageVersion(owner, ContractsPackage);
            contracts.GetProperty("Version").GetString().ShouldBe(sdkVersion,
                $"{ownerName} must not fall back to a different EventStore SDK during independent owner preparation.");
            contracts.GetProperty("DefiningProjectFullPath").GetString()
                .ShouldBe(hostContracts.GetProperty("DefiningProjectFullPath").GetString());
            ProjectReferences(owner).Select(static reference => reference.GetProperty("Filename").GetString())
                .ShouldNotContain(name => name != null && name.StartsWith("Hexalith.EventStore.", StringComparison.Ordinal),
                    $"{ownerName} must not reference an EventStore SDK project in Release package mode.");
        }

        static JsonElement.ArrayEnumerator ProjectReferences(JsonDocument project)
            => project.RootElement.GetProperty("Items").GetProperty("ProjectReference").EnumerateArray();

        static JsonElement PackageVersion(JsonDocument project, string id)
            => project.RootElement.GetProperty("Items").GetProperty("PackageVersion").EnumerateArray()
                .Single(item => item.GetProperty("Identity").GetString() == id);
    }

    /// <summary>Preserves an imported version and supplies the published fallback only for an absent exact identity.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void TimesheetsWrapperShouldPreserveImportedWorksContractOrSupplyStandaloneFallback(bool includeContract)
    {
        string temporaryRoot = Directory.CreateTempSubdirectory("hexalith-timesheets-catalog-").FullName;
        try
        {
            string catalogPath = Path.Combine(temporaryRoot, "catalog.props");
            XElement packages = new("ItemGroup",
                new XElement("PackageVersion",
                    new XAttribute("Include", "Hexalith.Works.Contracts.Tools"),
                    new XAttribute("Version", "9.9.9")));
            if (includeContract)
            {
                packages.Add(new XElement("PackageVersion",
                    new XAttribute("Include", "Hexalith.Works.Contracts"),
                    new XAttribute("Version", "9.9.9")));
            }

            new XDocument(new XElement("Project",
                new XElement("PropertyGroup", new XElement("HexalithVersionsLoaded", "true")),
                packages)).Save(catalogPath);

            string wrapperPath = Path.Combine(RepositoryRoot(), "references", "Hexalith.Timesheets", "Directory.Packages.props");
            using JsonDocument evaluation = PackageCatalogTestHelper.EvaluateWrapper(wrapperPath,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["UseHexalithProjectReferences"] = "false",
                    ["Hexalith1BuildPackageProps"] = catalogPath,
                });
            JsonElement[] contracts = evaluation.RootElement.GetProperty("Items").GetProperty("PackageVersion")
                .EnumerateArray()
                .Where(static item => item.GetProperty("Identity").GetString() == "Hexalith.Works.Contracts")
                .ToArray();

            contracts.Length.ShouldBe(1);
            contracts[0].GetProperty("Version").GetString().ShouldBe(includeContract ? "9.9.9" : "2.0.0");
            contracts[0].GetProperty("DefiningProjectFullPath").GetString()
                .ShouldBe(includeContract ? catalogPath : wrapperPath);
        }
        finally
        {
            Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    /// <summary>Accepts inert compatibility items while rejecting effective catalog mutations.</summary>
    [Theory]
    [InlineData("inactive-fallback", null)]
    [InlineData("duplicate", "duplicate ID 'Hexalith.Works.Contracts'")]
    [InlineData("update", "changes 'Hexalith.Works.Contracts'")]
    [InlineData("release-update", "changes 'Hexalith.Works.Contracts'")]
    [InlineData("remove", "omits catalog ID 'Hexalith.Works.Contracts'")]
    [InlineData("foreign", "outside")]
    public static void SiblingAuthorityShouldDistinguishInactiveFallbackFromEffectiveCatalogMutation(string mutation, string? expectedFailure)
    {
        string temporaryRoot = Directory.CreateTempSubdirectory("hexalith-sibling-catalog-").FullName;
        try
        {
            XElement item = mutation switch
            {
                "inactive-fallback" => new XElement("PackageVersion",
                    new XAttribute("Include", "Hexalith.Works.Contracts"),
                    new XAttribute("Version", "9.9.9"),
                    new XAttribute("Condition", "'@(PackageVersion->WithMetadataValue('Identity', 'Hexalith.Works.Contracts'))' == ''")),
                "duplicate" => new XElement("PackageVersion",
                    new XAttribute("Include", "Hexalith.Works.Contracts"),
                    new XAttribute("Version", "1.0.2")),
                "update" => new XElement("PackageVersion",
                    new XAttribute("Update", "Hexalith.Works.Contracts"),
                    new XAttribute("Version", "9.9.9")),
                "release-update" => new XElement("PackageVersion",
                    new XAttribute("Update", "Hexalith.Works.Contracts"),
                    new XAttribute("Version", "9.9.9"),
                    new XAttribute("Condition", "'$(Configuration)' == 'Release'")),
                "remove" => new XElement("PackageVersion", new XAttribute("Remove", "Hexalith.Works.Contracts")),
                "foreign" => new XElement("PackageVersion",
                    new XAttribute("Include", "Hexalith.ChatBot.Foreign"),
                    new XAttribute("Version", "9.9.9")),
                _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
            };
            string wrapperPath = Path.Combine(temporaryRoot, "Directory.Packages.props");
            new XDocument(new XElement("Project",
                new XElement("Import", new XAttribute("Project", "$(Hexalith1BuildPackageProps)")),
                new XElement("ItemGroup", item))).Save(wrapperPath);

            if (expectedFailure is null)
            {
                PackageCatalogTestHelper.AssertSiblingAuthority(wrapperPath);
            }
            else
            {
                string message = Should.Throw<InvalidOperationException>(() => PackageCatalogTestHelper.AssertSiblingAuthority(wrapperPath)).Message;
                message.ShouldContain(expectedFailure);
                if (mutation is "duplicate" or "foreign")
                {
                    message.ShouldContain(wrapperPath);
                }
            }
        }
        finally
        {
            Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Hexalith.ChatBot.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Could not locate the ChatBot repository root.");
    }
}
