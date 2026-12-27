using System.Security.Claims;
using System.Text.Encodings.Web;

using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexalith.ChatBot.Server.Tests.TrustedAuthority;

/// <summary>
/// Test transport for handler-level tests. Inherits <see cref="JwtBearerHandler"/> so EventStore's startup
/// <see cref="JwtHostInventory"/> still inspects the real <c>EventStoreWorkload</c> options contract, while the
/// original actor and relay identities remain unchanged so absent, contradictory and wrong-operation relay evidence
/// still reaches the denial controls.
/// </summary>
/// <param name="options">The bearer scheme options.</param>
/// <param name="logger">The logger factory.</param>
/// <param name="encoder">The URL encoder.</param>
internal sealed class SdkRouteFixtureAuthenticationHandler(
    IOptionsMonitor<JwtBearerOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : JwtBearerHandler(options, logger, encoder)
{
    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!EventStoreDomainServiceRoutes.TryGet(Request.Path.Value, out var route) || route is null)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        // Keep the synthetic channel distinct from EventStoreWorkload, the sole trusted relay identity.
        var transport = new ClaimsIdentity(SdkRouteFixtureAuthorization.SchemeName);
        transport.AddClaim(new Claim(EventStoreWorkloadAuthenticationDefaults.OperationClaimType, route.Operation));
        if (!Context.User.HasClaim(claim => claim.Type == EventStoreWorkloadAuthenticationDefaults.WorkloadClaimType))
        {
            transport.AddClaim(new Claim(EventStoreWorkloadAuthenticationDefaults.WorkloadClaimType, "fixture-transport"));
        }
        if (!Context.User.Identities.Any(identity => identity.AuthenticationType == EventStoreWorkloadAuthenticationDefaults.WorkloadScheme))
        {
            transport.AddClaim(new Claim("eventstore:surface", "service"));
        }
        ClaimsPrincipal principal = new([.. Context.User.Identities, transport]);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
