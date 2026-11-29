using System.Text.Json;

using Hexalith.ChatBot.UI.Hosting.Confidential;
using Hexalith.FrontComposer.Shell.Services.Auth;

using Microsoft.IdentityModel.JsonWebTokens;

namespace Hexalith.ChatBot.UI.E2E.Tests.Confidential;

internal sealed class ConfidentialMountFixture(FrontComposerAccessTokenProvider tokens, ConfidentialIssuer issuer, ConfidentialMountControl control)
    : IConfidentialProjectMountAuthority
{
    public async Task<ConfidentialProjectMount?> VerifyAsync(ConfidentialProjectSession session, CancellationToken cancellationToken)
    {
        string? bearer = await tokens.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(bearer))
        {
            return null;
        }

        JsonElement user = await issuer.IntrospectAsync(bearer, cancellationToken).ConfigureAwait(false);
        if (!user.GetProperty("active").GetBoolean())
        {
            control.Observe("revoked", session);
            return null;
        }

        string fault = control.Fault;
        JsonWebToken workload = await issuer.AuthenticateWorkloadAsync(
            fault == "workload" ? "other-qualification" : "chatbot-qualification",
            fault == "audience" ? "other-host" : "chatbot-host",
            cancellationToken).ConfigureAwait(false);
        ConfidentialProjectSession verifiedSession = new(
            user.GetProperty("eventstore:tenant").GetString()!,
            user.GetProperty("sub").GetString()!,
            user.GetProperty("sid").GetString()!,
            ConfidentialProjectRegistration.Surface);
        verifiedSession = fault switch
        {
            "tenant" => verifiedSession with { Tenant = "another-tenant" },
            "actor" => verifiedSession with { OriginalActor = "another-actor" },
            "session" => verifiedSession with { InteractiveSession = "another-session" },
            "surface" => verifiedSession with { Surface = "another-surface" },
            _ => verifiedSession,
        };
        control.Observe(fault, session);
        return new(
            verifiedSession,
            fault == "registration" ? "other-registration" : ConfidentialMountControl.Pin,
            workload.Azp,
            workload.Audiences.Single(),
            fault != "noninteractive" && user.GetProperty("azp").GetString() == "hexalith-chatbot-probe",
            user.GetProperty("projects_actor_class").GetString() == "project-user");
    }
}
