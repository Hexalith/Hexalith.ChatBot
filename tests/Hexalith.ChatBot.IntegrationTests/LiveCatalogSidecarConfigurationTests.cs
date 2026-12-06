using System.Text.Json.Nodes;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests;

/// <summary>Verifies the configuration written for sidecars in the live catalog fixture.</summary>
public sealed class LiveCatalogSidecarConfigurationTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("spec: {}\n", false)]
    [InlineData("spec:\n  tracing:\n    samplingRate: '1'\n  mtls:\n    enabled: false\n", true)]
    public void AppliesIsolatedDiscoveryAndMutualTlsWithOrWithoutExistingSpec(string spec, bool expectTracing)
    {
        const string header = "apiVersion: dapr.io/v1alpha1\nkind: Configuration\nmetadata:\n  name: test-sidecar\n";
        JsonObject config = LiveCatalogFixture.PrepareSidecarConfiguration(header + spec, "isolated-discovery.db");

        config["metadata"]!["name"]!.GetValue<string>().ShouldBe("test-sidecar");
        JsonNode configuredSpec = config["spec"].ShouldNotBeNull();
        configuredSpec["mtls"]!["enabled"]!.GetValue<bool>().ShouldBeTrue();
        JsonNode discovery = configuredSpec["nameResolution"].ShouldNotBeNull();
        discovery["component"]!.GetValue<string>().ShouldBe("sqlite");
        discovery["version"]!.GetValue<string>().ShouldBe("v1");
        JsonNode resolver = discovery["configuration"].ShouldNotBeNull();
        resolver["connectionString"]!.GetValue<string>().ShouldBe("isolated-discovery.db");
        resolver["busyTimeout"]!.GetValue<string>().ShouldBe("5s");
        resolver["timeout"]!.GetValue<string>().ShouldBe("8s");
        resolver["updateInterval"]!.GetValue<string>().ShouldBe("12s");
        if (expectTracing)
        {
            configuredSpec["tracing"]!["samplingRate"]!.GetValue<string>().ShouldBe("1");
        }
    }

    [Theory]
    [InlineData("[]", "The selected sidecar configuration must be an object.")]
    [InlineData("spec: []", "The selected sidecar configuration spec must be an object.")]
    [InlineData("spec: null", "The selected sidecar configuration spec must be an object.")]
    public void RejectsNonObjectConfigurationShapes(string yaml, string diagnostic)
        => Should.Throw<InvalidOperationException>(() => LiveCatalogFixture.PrepareSidecarConfiguration(yaml, "unused.db"))
            .Message.ShouldBe(diagnostic);
}
