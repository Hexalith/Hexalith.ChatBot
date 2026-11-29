using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Hexalith.ChatBot.UI.E2E.Tests.Confidential;

internal sealed class ConfidentialIssuer(Uri authority, string password, string workloadSecret, string adminSecret) : IDisposable
{
    private const string BindingType = "https://hexalith.com/security/workload-binding/v1";
    private readonly HttpClient _http = new() { BaseAddress = authority, Timeout = TimeSpan.FromSeconds(5) };

    internal string Issuer => authority.AbsoluteUri.TrimEnd('/');

    internal string Password => password;

    internal async Task<JsonElement> IntrospectAsync(string token, CancellationToken cancellationToken)
        => await PostAsync("protocol/openid-connect/token/introspect", new()
        {
            ["token"] = token,
            ["client_id"] = "chatbot-qualification",
            ["client_secret"] = workloadSecret,
        }, cancellationToken).ConfigureAwait(false);

    internal async Task<JsonWebToken> AuthenticateWorkloadAsync(string workload, string audience, CancellationToken cancellationToken)
    {
        const string operation = "chatbot:probe-mount";
        JsonElement issued = await PostAsync("protocol/openid-connect/token", new()
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = workload,
            ["client_secret"] = workloadSecret,
            ["scope"] = $"eventstore-audience.{audience} eventstore-operation.chatbot.probe-mount",
            ["authorization_details"] = JsonSerializer.Serialize(new[] { new { type = BindingType, audience, operation, bindings = new { } } }),
        }, cancellationToken).ConfigureAwait(false);
        string jwks = await _http.GetStringAsync("protocol/openid-connect/certs", cancellationToken).ConfigureAwait(false);
        TokenValidationResult verified = await new JsonWebTokenHandler().ValidateTokenAsync(issued.GetProperty("access_token").GetString(), new()
        {
            ValidIssuer = Issuer,
            IssuerSigningKeys = new JsonWebKeySet(jwks).GetSigningKeys(),
            ValidateIssuerSigningKey = true,
            ValidateAudience = false, // The ChatBot mount compares the signed audience with its registered audience.
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.Zero,
        }).ConfigureAwait(false);
        if (!verified.IsValid || verified.SecurityToken is not JsonWebToken assertion
            || assertion.GetClaim("eventstore:operation").Value != operation)
        {
            throw new InvalidOperationException("The fixture rejected the Platform-signed workload proof.");
        }

        return assertion;
    }

    internal async Task RevokeAsync(string sessionId, CancellationToken cancellationToken)
    {
        Uri master = new(authority, "../master/protocol/openid-connect/token");
        JsonElement admin = await PostAsync(master.AbsoluteUri, new()
        {
            ["grant_type"] = "password",
            ["client_id"] = "admin-cli",
            ["username"] = "probe-admin",
            ["password"] = adminSecret,
        }, cancellationToken).ConfigureAwait(false);
        using HttpRequestMessage delete = new(HttpMethod.Delete, new Uri(authority, $"../../admin/realms/chatbot-probe/sessions/{Uri.EscapeDataString(sessionId)}"));
        delete.Headers.Authorization = new("Bearer", admin.GetProperty("access_token").GetString());
        using HttpResponseMessage response = await _http.SendAsync(delete, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public void Dispose() => _http.Dispose();

    private async Task<JsonElement> PostAsync(string path, Dictionary<string, string> fields, CancellationToken cancellationToken)
    {
        using FormUrlEncodedContent content = new(fields);
        using HttpResponseMessage response = await _http.PostAsync(path, content, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
