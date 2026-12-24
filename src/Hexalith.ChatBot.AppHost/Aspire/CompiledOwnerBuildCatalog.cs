using System.Reflection;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace Hexalith.ChatBot.AppHost.Aspire;

/// <summary>Shares the AppHost's package-mode catalog with independently built Development owners.</summary>
internal static class CompiledOwnerBuildCatalog
{
    /// <summary>Binds the ordinary Aspire launch so preparation and startup build with the same package inputs.</summary>
    internal static void Bind(string appHostDirectory, params IResourceBuilder<ProjectResource>[] owners)
    {
        AssemblyMetadataAttribute? package = typeof(CompiledOwnerBuildCatalog).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == "ChatBot.EventStorePackageVersion");
        if (package is null)
        {
            return; // A source-mode AppHost keeps its source launch model.
        }

        string catalog = Path.GetFullPath(Path.Combine(appHostDirectory,
            "../../references/Hexalith.Builds/Props/Directory.Packages.props"));
        if (string.IsNullOrWhiteSpace(package.Value) || !File.Exists(catalog))
        {
            throw new InvalidOperationException("The compiled owners require the package-mode AppHost's EventStore version and Builds catalog.");
        }

        // EventStore builds each owner independently of ProjectReference.AdditionalProperties.
        // Let Builds select the SDK from the same catalog. Passing HexalithEventStoreVersion
        // explicitly loses catalog provenance and Tenants rejects the resulting SDK.
        Dictionary<string, string> inputs = new(StringComparer.Ordinal)
        {
            ["UseHexalithProjectReferences"] = "false",
            ["CentralPackageTransitivePinningEnabled"] = "true",
            ["Hexalith1BuildPackageProps"] = catalog,
            ["Hexalith2BuildPackageProps"] = catalog,
        };
#pragma warning disable ASPIREEXTENSION001
        foreach (IResourceBuilder<ProjectResource> owner in owners)
        {
            var launch = (ProjectLaunchConfiguration)owner.Resource.CreateLaunchConfigurationAsync(ExecutableLaunchMode.NoDebug)
                .GetAwaiter().GetResult();
            launch.BuildEnvironment = new Dictionary<string, string>(launch.BuildEnvironment ?? [], StringComparer.Ordinal);
            foreach ((string name, string value) in inputs)
            {
                launch.BuildEnvironment[name] = value;
                // Aspire's dotnet run inherits the resource environment, not BuildEnvironment.
                owner.WithEnvironment(name, value);
            }

            owner.WithDebugSupport(_ => Task.FromResult(launch), "project");
        }
#pragma warning restore ASPIREEXTENSION001
    }
}
