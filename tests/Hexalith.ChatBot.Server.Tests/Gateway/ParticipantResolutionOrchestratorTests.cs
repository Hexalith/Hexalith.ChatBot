using System.Text.Json;

using CommandSubmissionRequest = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequest;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Adapters.Parties;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Projections;

using Shouldly;

using ParticipantCommand = Hexalith.ChatBot.Contracts.Commands.ResolveMailboxMessageParticipants;
using BlockedReason = Hexalith.ChatBot.Contracts.Enums.ParticipantResolutionBlockedReason;
using PartyState = Hexalith.ChatBot.Contracts.Enums.MailboxPartyResolutionState;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

public sealed class ParticipantResolutionOrchestratorTests
{
    private const string ResolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string Correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string Mailbox = "controlled-mailbox";
    private static readonly ParticipantCommand _command = new(ResolutionId, IntakeId, Mailbox, [], [], [], "untrusted-version");

    [Theory]
    [InlineData("current", 2, 1, 1)]
    [InlineData("foreign-proof", 2, 0, 2)]
    [InlineData("stale-proof", 2, 0, 2)]
    [InlineData("wrong-request", 2, 0, 2)]
    [InlineData("missing-policy", 0, 0, 2)]
    public async Task ResolvesOnlyCurrentExactBindingFromImmutableSource(string mode, int lookups, int resolved, int unresolved)
    {
        TrustedAuthorityClock clock = new();
        SyntheticOwnerAuthorityProvider owner = new(clock)
        {
            Allows = request => request.Owner != "Tenants" || mode != "missing-policy",
        };
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        var context = await ContextAsync(authorizer, _command);
        var directory = new BindingFixture(lookup =>
        {
            if (lookup.AddressEvidence == "recipient@example.test")
            {
                return ParticipantDirectoryResolution.FromUnresolved(lookup, BlockedReason.AmbiguousMatch);
            }

            return ParticipantDirectoryResolution.FromBinding(new(
                mode == "foreign-proof" ? "tenant-beta" : lookup.TenantId,
                lookup.SourceParticipantId, mode == "wrong-request" ? "foreign-request" : lookup.RequestFingerprint,
                "owner-binding", "party-known", "owner-version-91", PartyState.ResolvedInternal, true, true,
                mode == "stale-proof" ? clock.UtcNow.AddSeconds(-1) : clock.UtcNow, clock.UtcNow.AddSeconds(25)));
        });
        int captureReads = 0;
        var orchestrator = new ParticipantResolutionOrchestrator(directory,
            new(new MailboxAssociationProjectionTestSource([Capture(clock.UtcNow)], () => captureReads++)), authorizer, clock);

        ParticipantCommand result = await orchestrator.ResolveAsync(_command, context, TestContext.Current.CancellationToken);
        captureReads.ShouldBe(1);
        directory.Reads.Count.ShouldBe(lookups);
        if (lookups > 0) { directory.Reads.Select(lookup => lookup.AddressEvidence).ShouldBe(["sender@example.test", "recipient@example.test"]); }
        result.ResolvedParticipants.Count.ShouldBe(resolved);
        result.UnresolvedParticipants.Count.ShouldBe(unresolved);
        if (resolved > 0) { result.ResolvedParticipants[0].PartyOwnerVersion.ShouldBe("owner-version-91"); }
        result.SourceParticipants.Select(slot => slot.SourceParticipantId).Distinct(StringComparer.Ordinal).Count().ShouldBe(2);
        JsonSerializer.Serialize(result).ShouldNotContain("example.test");
        JsonSerializer.Serialize(result).ShouldNotContain("Owner Name");
    }

    [Fact]
    public async Task RechecksAnEarlierBindingWhenALaterLookupAdvancesTheClock()
    {
        TrustedAuthorityClock clock = new();
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, new SyntheticOwnerAuthorityProvider(clock));
        var context = await ContextAsync(authorizer, _command);
        var directory = new BindingFixture(lookup =>
        {
            if (lookup.AddressEvidence == "sender@example.test")
            {
                return Proof(lookup, clock.UtcNow, clock.UtcNow.AddSeconds(1));
            }

            clock.UtcNow = clock.UtcNow.AddSeconds(2);
            return Proof(lookup, clock.UtcNow, clock.UtcNow.AddSeconds(15));
        });
        var orchestrator = new ParticipantResolutionOrchestrator(directory,
            new(new MailboxAssociationProjectionTestSource([Capture(clock.UtcNow)])), authorizer, clock);

        ParticipantCommand result = await orchestrator.ResolveAsync(_command, context, TestContext.Current.CancellationToken);

        result.UnresolvedParticipants.ShouldHaveSingleItem().SourceParticipantId.ShouldBe(result.SourceParticipants[0].SourceParticipantId);
        result.UnresolvedParticipants[0].Reason.ShouldBe(BlockedReason.DirectoryDegraded);
        result.ResolvedParticipants.ShouldHaveSingleItem().SourceParticipantId.ShouldBe(result.SourceParticipants[1].SourceParticipantId);
        result.Observation!.ObservedAt.ShouldBe(clock.UtcNow);
    }

    [Theory]
    [InlineData("party")]
    [InlineData("type")]
    [InlineData("version")]
    [InlineData("none")]
    public async Task DuplicateAddressesMustAgreeOnCurrentIdentityTypeAndVersion(string conflict)
    {
        TrustedAuthorityClock clock = new();
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, new SyntheticOwnerAuthorityProvider(clock));
        var context = await ContextAsync(authorizer, _command);
        int call = 0;
        var directory = new BindingFixture(lookup =>
        {
            if (++call == 1) { return Proof(lookup, clock.UtcNow, clock.UtcNow.AddSeconds(15)); }

            return Proof(lookup, clock.UtcNow, clock.UtcNow.AddSeconds(15),
                party: conflict == "party" ? "another-party" : "known-party",
                type: conflict == "type" ? PartyState.ResolvedExternal : PartyState.ResolvedInternal,
                version: conflict == "version" ? "another-version" : "known-version");
        });
        var orchestrator = new ParticipantResolutionOrchestrator(directory,
            new(new MailboxAssociationProjectionTestSource([Capture(clock.UtcNow, "sender@EXAMPLE.TEST")])), authorizer, clock);

        ParticipantCommand result = await orchestrator.ResolveAsync(_command, context, TestContext.Current.CancellationToken);

        call.ShouldBe(2);
        if (conflict == "none")
        {
            result.UnresolvedParticipants.ShouldBeEmpty();
            result.ResolvedParticipants.Count.ShouldBe(2);
            result.ResolvedParticipants.Select(static item => item.SourceParticipantId).Distinct(StringComparer.Ordinal).Count().ShouldBe(2);
        }
        else
        {
            result.ResolvedParticipants.ShouldBeEmpty();
            result.UnresolvedParticipants.Count.ShouldBe(2);
            result.UnresolvedParticipants.ShouldAllBe(static item => item.Reason == BlockedReason.DirectoryDegraded);
        }
    }

    [Fact]
    public async Task ResumeRejectsAProofThatExpiresAtTheFinalDecision()
    {
        TrustedAuthorityClock clock = new();
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, new SyntheticOwnerAuthorityProvider(clock));
        CancellationToken token = TestContext.Current.CancellationToken;
        var source = new MailboxAssociationSourceReader(new MailboxAssociationProjectionTestSource([Capture(clock.UtcNow)]));
        var seed = new ParticipantResolutionOrchestrator(new UnavailableParticipantDirectory(), source, authorizer, clock);
        var initial = await seed.ResolveAsync(_command, await ContextAsync(authorizer, _command), token);
        var command = new ResumeParticipantResolutionReview(ResolutionId, IntakeId, Mailbox, ResolutionId,
            initial.SourceParticipants[0].SourceParticipantId, "01ARZ3NDEKTSV4RRFFQ69G5FAZ", 3);
        var context = await ContextAsync(authorizer, command);
        var decisionClock = new FinalDecisionClock(clock.UtcNow);
        var directory = new BindingFixture(lookup =>
        {
            decisionClock.AdvanceAfterObservation();
            return Proof(lookup, clock.UtcNow, clock.UtcNow.AddSeconds(1));
        });

        var orchestrator = new ParticipantResolutionOrchestrator(directory, source, authorizer, decisionClock);
        await Should.ThrowAsync<CommandDispatchValidationException>(() => orchestrator.ResumeAsync(command, context, token).AsTask());
        directory.Reads.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ForgedSlotsAndMailboxMismatchNeverReachTheDirectory()
    {
        TrustedAuthorityClock clock = new();
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, new SyntheticOwnerAuthorityProvider(clock));
        var context = await ContextAsync(authorizer, _command);
        var directory = new BindingFixture(_ => throw new InvalidOperationException("The directory must not be used."));
        int captureReads = 0;
        var orchestrator = new ParticipantResolutionOrchestrator(directory,
            new(new MailboxAssociationProjectionTestSource([Capture(clock.UtcNow)], () => captureReads++)), authorizer, clock);
        CancellationToken token = TestContext.Current.CancellationToken;

        await Should.ThrowAsync<CommandDispatchValidationException>(() => orchestrator.ResolveAsync(_command with
        {
            SourceParticipants = [new("forged-slot", "sender", "forged-ref", "forged-fingerprint", "attacker@example.test")],
        }, context, token).AsTask());
        captureReads.ShouldBe(0);
        await Should.ThrowAsync<CommandDispatchValidationException>(() => orchestrator.ResolveAsync(
            _command with { SourceMailboxId = "foreign-mailbox" }, context, token).AsTask());
        captureReads.ShouldBe(1);
        directory.Reads.ShouldBeEmpty();
    }

    private static async Task<ChatBotGatewayContext> ContextAsync(ChatBotRequestAuthorizer authorizer, IChatBotCommand command)
    {
        var trusted = TrustedAuthorityFixture.Context();
        string operation = command.GetType().Name;
        var authority = (await authorizer.AuthorizeAsync(trusted, operation, false, command,
            TestContext.Current.CancellationToken).ConfigureAwait(true)).Principal.ShouldNotBeNull();
        return new(new(trusted.Principal, new CommandSubmissionRequest
        {
            CommandType = operation,
            CommandId = Correlation,
            Command = command,
        }, Correlation, null), new(trusted.SubjectId, authority, trusted.ActorClass, RequestContext: trusted), new(trusted.TenantId!));
    }

    private static ParticipantDirectoryResolution Proof(ParticipantDirectoryLookup lookup, DateTimeOffset observed, DateTimeOffset expires,
        string party = "known-party", PartyState type = PartyState.ResolvedInternal, string version = "known-version")
        => ParticipantDirectoryResolution.FromBinding(new(lookup.TenantId, lookup.SourceParticipantId, lookup.RequestFingerprint,
            "owner-binding", party, version, type, true, true, observed, expires));

    private static ProjectionEventDto Capture(DateTimeOffset now, string recipient = "recipient@example.test")
    {
        var record = new MailboxMessageIntakeCaptured(IntakeId, "provider-message", "<source@example.test>", "conversation", null, Mailbox,
            new("sender@example.test", "Owner Name"), [new(recipient, "Other Owner Name", "to")], now, null, null, [], null,
            "m365-mailbox-intake", "m365-mailbox-intake", "capture-v2", "metadata_only", "collaboration_input", 2,
            ExternalSender: new(false, PartyState.ResolvedInternal, "untrusted-captured-assertion", ["capture-evidence"]),
            DataClassContract: new(Hexalith.ChatBot.Contracts.Commands.MailboxSourceDataClassContract.CurrentContractVersion,
                DataClassInventoryCatalog.Published.Version, "approved-current", "approval", ComplianceRetentionClassIds.SourceEmailMetadata, null, null,
                ComplianceRetentionClassIds.SourceEmailMetadata, 180, false, null, DataClassRedactionSensitivities.Restricted,
                DataClassDeletionBehaviors.KeyShred, DataClassExportEligibilities.RedactedExport, "surviving-metadata"));
        return new(typeof(MailboxMessageIntakeCaptured).FullName!, JsonSerializer.SerializeToUtf8Bytes(record), "json", 1, now, Correlation, Correlation);
    }

    private sealed class FinalDecisionClock(DateTimeOffset now) : Hexalith.ChatBot.Server.Audit.ISystemClock
    {
        private int _readsUntilAdvance = int.MaxValue;
        public DateTimeOffset UtcNow => _readsUntilAdvance-- > 0 ? now : now.AddSeconds(2);
        public void AdvanceAfterObservation() => _readsUntilAdvance = 1;
    }

    private sealed class BindingFixture(Func<ParticipantDirectoryLookup, ParticipantDirectoryResolution> resolve) : IParticipantDirectory
    {
        public List<ParticipantDirectoryLookup> Reads { get; } = [];

        public ValueTask<ParticipantDirectoryResolution> ResolveEmailEvidenceAsync(ParticipantDirectoryLookup lookup, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Reads.Add(lookup);
            return ValueTask.FromResult(resolve(lookup));
        }
    }
}
