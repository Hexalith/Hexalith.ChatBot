using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hexalith.ChatBot.Server.Authentication;

/// <summary>
/// JWT bearer authentication for the ChatBot adapter surface. Tokens validate only when the hosting topology
/// supplies <c>Authentication:JwtBearer:Authority</c> (OIDC discovery, e.g. the Aspire Keycloak realm) or a
/// symmetric <c>SigningKey</c> (dev). The bearer scheme is registered either way, because the EventStore
/// conforming-host inventory refuses to start a host whose ChatBot boundary policy names an unregistered scheme;
/// without configuration it explicitly disables the optional receiver through
/// <see cref="Hexalith.EventStore.ServiceDefaults.Authentication.JwtBearerAuthenticationContract"/> so it
/// authenticates nothing and every ChatBot route returns the typed authentication denial.
/// </summary>
/// <remarks>
/// Tenant authority comes ONLY from the authenticated token: the gateway binds <c>tenantId</c> from the
/// <c>eventstore:tenant</c>/<c>tenant</c> claim, never from the request body/route/query. Inbound claims are NOT
/// remapped to Microsoft URIs (<c>MapInboundClaims = false</c>) so <c>sub</c> and <c>eventstore:tenant</c> reach
/// the gateway with their original names.
/// </remarks>
internal static class ChatBotJwtAuthentication
{
    public static bool IsConfigured(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.IsNullOrWhiteSpace(configuration["Authentication:JwtBearer:Authority"])
            || !string.IsNullOrWhiteSpace(configuration["Authentication:JwtBearer:SigningKey"]);
    }

    public static IServiceCollection AddChatBotJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        _ = services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();
        _ = services.AddSingleton<IConfigureOptions<JwtBearerOptions>, ConfigureChatBotJwtBearerOptions>();
        return services;
    }
}
