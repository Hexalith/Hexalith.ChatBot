using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Streams;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Governance.Policy;

/// <summary>Exercises the verified-absence boundary and the historical policy compatibility path.</summary>
public sealed class AssociationPolicyResolverTests
{
    private const string Tenant = "synthetic-tenant";
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("unavailable")]
    [InlineData("not-found")]
    [InlineData("erased")]
    [InlineData("wrong-proof")]
    [InlineData("stale")]
    [InlineData("verified-absence")]
    public async Task DefaultPolicyRequiresCurrentNativeProofOfAbsence(string observation)
    {
        var identity = new AggregateIdentity(Tenant, "chatbot", TenantPolicySnapshotHistory.AssociationStreamId);
        NativeSourceProof proof = NativeSourceProofCodec.CreateSeed(identity, "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        var stream = new AuthoritativeEventStream(identity, 0, Now, [], "synthetic-observation") { NativeProof = proof };
        AuthoritativeStreamReadResult result = observation switch
        {
            "unavailable" => new(null, "source-unavailable"),
            "not-found" => new(null, "not-found"),
            "erased" => new(stream with { NativeProof = proof with { Erased = true } }, null),
            "wrong-proof" => new(stream with { NativeProof = proof with { TenantId = "other-tenant" } }, null),
            "stale" => new(stream with { ObservedAt = Now.AddMinutes(-2) }, null),
            _ => new(stream, null),
        };
        var clock = new FixedClock();
        var reader = new FixedReader(result);
        var resolver = new AssociationPolicyResolver(new NativeAssociationPolicySource(reader, clock), clock);

        EffectiveAssociationPolicy? resolved = await resolver.ResolveAsync(Tenant, TestContext.Current.CancellationToken);

        reader.Request.ShouldBe(identity);
        if (observation == "verified-absence")
        {
            resolved.ShouldBeSameAs(EffectiveAssociationPolicy.DefaultM0);
        }
        else
        {
            resolved.ShouldBeNull();
        }
    }

    [Fact]
    public async Task APreExistingSnapshotReplaysWithoutConferringScoringAuthority()
    {
        TenantPolicyChangeSet legacy = new([
            .. TenantPolicySchema.DefaultM0Values.Where(value => value.KnobId is not
                (TenantPolicyKnobIds.AssociationRequiredEvidence or TenantPolicyKnobIds.MailboxRoutingRules)),
            new(TenantPolicyKnobIds.MailboxRoutingRules, StringListValue: ["opaque-legacy-rule"]),
        ]);
        var snapshot = new ImmutableTenantPolicySnapshot(Tenant, "legacy-snapshot", 1, TenantPolicySchemaVersions.M0,
            Now, "policy-admin", "provenance", "redaction", "retention", "hold", "export", "backup", "encryption", legacy);
        var empty = new TenantPolicySnapshotHistory();
        empty.TryAppend(snapshot, out TenantPolicySnapshotHistory history, out _).ShouldBeTrue();
        history.TryAppend(snapshot, out TenantPolicySnapshotHistory replayed, out bool replay).ShouldBeTrue();
        replay.ShouldBeTrue();
        replayed.Snapshots.Single().Values.Values.Single(value => value.KnobId == TenantPolicyKnobIds.MailboxRoutingRules)
            .StringListValue.ShouldBe(["opaque-legacy-rule"]);
        replayed.Snapshots.Single().Values.Values.ShouldNotContain(value => value.KnobId == TenantPolicyKnobIds.AssociationRequiredEvidence);

        var resolver = new AssociationPolicyResolver(new HistoricalPolicySource(snapshot), new FixedClock());
        (await resolver.ResolveAsync(Tenant, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    private sealed class FixedClock : ISystemClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FixedReader(AuthoritativeStreamReadResult result) : IAuthoritativeEventStreamReader
    {
        internal AggregateIdentity? Request { get; private set; }

        public Task<AuthoritativeStreamReadResult> ReadAsync(AggregateIdentity identity, CancellationToken cancellationToken)
        {
            Request = identity;
            return Task.FromResult(result);
        }
    }

    private sealed class HistoricalPolicySource(ImmutableTenantPolicySnapshot snapshot) : IAssociationPolicySource
    {
        public ValueTask<AssociationPolicyResolution> ReadAsync(string tenantId, CancellationToken token)
            => ValueTask.FromResult(new AssociationPolicyResolution(true, snapshot));
    }
}
