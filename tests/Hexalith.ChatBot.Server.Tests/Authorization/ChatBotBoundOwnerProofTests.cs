using System.Security.Cryptography;
using System.Text.Json;

using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Streams;

using Microsoft.Extensions.Configuration;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Authorization;

public sealed class ChatBotBoundOwnerProofTests
{
    [Fact]
    public void Issued_owner_query_proof_verifies_against_eventstore_contract()
    {
        using RSA key = RSA.Create(2048);
        string privateKey = Convert.ToBase64String(key.ExportPkcs8PrivateKey());
        string publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:BoundStreamRead:PrivateKey"] = privateKey,
        }).Build();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var source = new ChatBotStreamReadProofSource(configuration, new FixedClock(now));
        var request = new BoundOwnerQueryRequest(new SubmitQueryRequest("system", "tenants", "tenant-alpha",
            "Hexalith.Tenants.Contracts.Queries.ResolveTenantOwnerAuthority",
            Payload: JsonSerializer.SerializeToElement(new
            {
                tenantId = "tenant-alpha",
                principalId = "actor-alpha",
                operation = "GrantChatBotAuthority",
                actorClass = "human",
                origin = "Api",
            })), "actor-alpha");
        string? proof = source.Issue(request);

        proof.ShouldNotBeNull();
        BoundOwnerQueryProof.Verify(request, proof, "chatbot", publicKey, now).ShouldBeTrue();

        var stream = new StreamReadRequest(request.Query.Tenant, request.Query.Domain, request.Query.AggregateId);
        string? streamProof = source.Issue(stream);
        streamProof.ShouldNotBeNull();
        BoundStreamReadProof.Verify(streamProof, stream, "chatbot", publicKey, now).ShouldBeTrue();
        BoundOwnerQueryProof.Verify(request, streamProof, "chatbot", publicKey, now).ShouldBeFalse();
        BoundStreamReadProof.Verify(proof, stream, "chatbot", publicKey, now).ShouldBeFalse();
        source.Issue(stream with { Domain = "other" }).ShouldBeNull();
        source.Issue(request with { Query = request.Query with { Domain = "other" } }).ShouldBeNull();
    }

    private sealed record FixedClock(DateTimeOffset UtcNow) : ISystemClock;
}
