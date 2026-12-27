using Hexalith.EventStore.ServiceDefaults.Authentication;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hexalith.ChatBot.Server.Tests.TrustedAuthority;

/// <summary>
/// Supplies an in-process workload transport while preserving all SDK operation policies.
/// </summary>
internal static class SdkRouteFixtureAuthorization
{
    /// <summary>The test-only transport scheme for the SDK routes.</summary>
    public const string SchemeName = "ChatBotSdkRouteFixture";

    /// <summary>Supplies actual loaded finite receiver inputs before the production SDK maps its receiver.</summary>
    public static IWebHostBuilder ConfigureFiniteReceiver(this IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        HttpRouteCatalogFixtureFiles files = new();
        files.Configure(builder);
        builder.ConfigureServices(services => services.AddSingleton(_ => files));
        return builder;
    }

    public static void AllowCanonicalRouteHandlers(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        HttpRouteCatalogFixture.Configure(services);
        services.TryAddTransient<SdkRouteFixtureAuthenticationHandler>();
        _ = services.AddOptions<AuthenticationSchemeOptions>(SchemeName);
        _ = services.PostConfigure<AuthenticationOptions>(options =>
        {
            options.SchemeMap[EventStoreWorkloadAuthenticationDefaults.WorkloadScheme].HandlerType =
                typeof(SdkRouteFixtureAuthenticationHandler);
        });
    }
}
