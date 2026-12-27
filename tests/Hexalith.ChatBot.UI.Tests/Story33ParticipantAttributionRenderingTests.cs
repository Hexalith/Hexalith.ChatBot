using System.Globalization;
using System.Net;

using Hexalith.ChatBot.UI.Components.Governed;
using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.Services;
using Hexalith.ChatBot.UI.State.ProjectConversation;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

using Shouldly;

namespace Hexalith.ChatBot.UI.Tests;

/// <summary>
/// Story 3.3 independent UI rendering, off-surface redaction parity, and negative-isolation tests for the
/// participant attribution concern of FR22 (AC1, AC2, AC3, AC4, AC5, AC6, AC7).
/// Executes strictly against participant-concern fixtures (plus a negative isolation check against the other 6 FR22 concerns).
/// </summary>
public sealed class Story33ParticipantAttributionRenderingTests
{
    private const string ResolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string PartyId = "tenant-alpha:parties:party-001";
    private static readonly string SlotId = new('A', 64);
    private static readonly string Fingerprint = new('B', 64);
    private static readonly DateTimeOffset ObservedAtUtc = new(2026, 6, 15, 9, 35, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("en", "HumanUser", "ui", false, ChatBotActorCategory.HumanUser, "HU", "UI/API", null)]
    [InlineData("en", "ExternalParticipant", "mailbox", true, ChatBotActorCategory.ExternalParty, "EP", "Mailbox", "External — no Project authority")]
    [InlineData("en", "Mailbox", "mailbox", false, ChatBotActorCategory.MailboxEvent, "ME", "Mailbox", null)]
    [InlineData("en", "ServiceClient", "service", false, ChatBotActorCategory.ServiceClient, "SC", "Service client", "Service client — no Project authority")]
    [InlineData("en", "BackgroundWorker", "worker", false, ChatBotActorCategory.BackgroundWorker, "BW", "Worker", null)]
    [InlineData("en", "UiApi", "ui-api", false, ChatBotActorCategory.HumanUser, "HU", "UI/API", null)]
    [InlineData("en", "Cli", "cli", false, ChatBotActorCategory.Cli, "CL", "CLI", null)]
    [InlineData("en", "Mcp", "mcp", false, ChatBotActorCategory.Mcp, "MP", "MCP", null)]
    [InlineData("en", "AiActor", "ai", false, ChatBotActorCategory.AiActor, "AI", "AI actor", "AI actor — no Project authority")]
    [InlineData("en", "SystemProcess", "system", false, ChatBotActorCategory.BackgroundWorker, "BW", "System process", null)]
    [InlineData("fr", "ExternalParticipant", "mailbox", true, ChatBotActorCategory.ExternalParty, "EP", "Boîte aux lettres", "Externe — sans autorité Projet")]
    [InlineData("fr", "ServiceClient", "service", false, ChatBotActorCategory.ServiceClient, "SC", "Client de service", "Client de service — sans autorité Projet")]
    [InlineData("fr", "AiActor", "ai", false, ChatBotActorCategory.AiActor, "AI", "Acteur IA", "Acteur IA — sans autorité Projet")]
    [InlineData("fr", "SystemProcess", "system", false, ChatBotActorCategory.BackgroundWorker, "BW", "Processus système", null)]
    public async Task SharedActorBadgeShouldRenderVisibleIconClassOriginAndNonAuthoritativePostureAcrossAllTenClasses(
        string language,
        string actorKind,
        string originToken,
        bool isExternal,
        ChatBotActorCategory expectedCategory,
        string expectedIcon,
        string expectedOriginText,
        string? expectedPostureText)
    {
        ChatBotActorCategory resolvedCategory = ChatBotActorAttribution.ResolveCategory(actorKind, originToken, isExternal);
        resolvedCategory.ShouldBe(expectedCategory);

        string resolvedOriginToken = ChatBotActorAttribution.ResolveOriginToken(actorKind, originToken, originToken, "m365-mailbox-intake");
        string? resolvedPostureToken = ChatBotActorAttribution.ResolveAuthorityPostureToken(actorKind, resolvedCategory, null, isExternal);

        using ServiceProvider provider = BuildUiServices(language);
        ChatBotUiTextLocalizer uiText = provider.GetRequiredService<ChatBotUiTextLocalizer>();
        string originLabel = uiText.ActorOriginText(resolvedOriginToken);
        string? postureLabel = resolvedPostureToken is null ? null : uiText.ActorAuthorityPostureText(resolvedPostureToken);

        string html = await RenderComponentAsync<ChatBotActorBadge>(
            provider,
            new Dictionary<string, object?>
            {
                [nameof(ChatBotActorBadge.Category)] = resolvedCategory,
                [nameof(ChatBotActorBadge.DisplayLabel)] = "Attributed entry",
                [nameof(ChatBotActorBadge.OriginLabel)] = originLabel,
                [nameof(ChatBotActorBadge.AuthorityPostureLabel)] = postureLabel,
            });

        html.ShouldContain($"data-chatbot-actor-category=\"{expectedCategory}\"");
        html.ShouldContain(expectedIcon);
        html.ShouldContain(expectedOriginText);
        if (expectedPostureText is not null)
        {
            html.ShouldContain(expectedPostureText);
            html.ShouldContain("chatbot-actor-badge__posture");
        }
        else
        {
            html.ShouldNotContain("chatbot-actor-badge__posture");
        }
    }

    [Theory]
    [InlineData("en", "Internal participant", "Sender", "Mailbox", "Authorized owner display", "Fresh")]
    [InlineData("fr", "Participant interne", "Expéditeur", "Boîte aux lettres", "Affichage propriétaire autorisé", "Fraîche")]
    public async Task ResolvedParticipantItemShouldRenderAttributionRoleVersionOriginFreshnessAndStablePartyId(
        string language,
        string expectedDisplayKind,
        string expectedRole,
        string expectedOrigin,
        string expectedDisplayState,
        string expectedFreshness)
    {
        ProjectConversationItemModel item = ParticipantItem(
            displayKind: "InternalParticipant",
            status: "Resolved",
            actorLabel: "Alice Example",
            partyId: PartyId,
            sourceRole: "sender",
            origin: "mailbox",
            resolutionVersion: "owner-revision-17",
            displayState: "available",
            freshness: "fresh",
            authorityPosture: "resolved-party");

        string html = await RenderComponentAsync<ChatBotParticipantConversationItem>(
            language,
            new Dictionary<string, object?>
            {
                [nameof(ChatBotParticipantConversationItem.Item)] = item,
                [nameof(ChatBotParticipantConversationItem.IdScope)] = "story33",
            });

        html.ShouldContain("data-chatbot-conversation-item-kind=\"Participant\"");
        html.ShouldContain("data-chatbot-participant-display-state=\"available\"");
        html.ShouldContain("data-chatbot-participant-freshness=\"fresh\"");
        html.ShouldContain(expectedDisplayKind);
        html.ShouldContain("Alice Example");
        html.ShouldContain(expectedRole);
        html.ShouldContain(expectedOrigin);
        html.ShouldContain(expectedDisplayState);
        html.ShouldContain(expectedFreshness);
        html.ShouldContain("owner-revision-17");
        html.ShouldContain(PartyId);
        html.ShouldContain("data-chatbot-off-surface-kind=\"EvidenceCopy\"");
        html.ShouldNotContain("data-chatbot-participant-authority-blocked=\"true\"");
    }

    [Theory]
    [InlineData("en", "Unresolved", "Unresolved participant", "Actions requiring resolved authority remain unavailable")]
    [InlineData("fr", "Non résolu", "Participant non résolu", "Les actions nécessitant une autorité résolue restent indisponibles")]
    public async Task UnresolvedParticipantShouldShowSafeStateReviewStatusAndDisabledAuthorityActionWithExplanation(
        string language,
        string expectedStatus,
        string expectedLabel,
        string expectedExplanation)
    {
        const string unverifiedParty = "UNVERIFIED-PARTY-SECRET";
        ProjectConversationItemModel item = ParticipantItem(
            displayKind: "UnresolvedParticipant",
            status: "Unresolved",
            actorLabel: "GUESSED-NAME-MUST-NOT-SHOW",
            partyId: unverifiedParty,
            sourceRole: "recipient",
            origin: "mailbox",
            resolutionVersion: "participant-resolution.kernel.v1@v4",
            displayState: "unavailable",
            freshness: "stale",
            authorityPosture: "unresolved-no-authority",
            unavailableReason: "unresolved-participant",
            blockedReason: "DirectoryDegraded",
            reviewActions: ["Link", "Reject", "Quarantine"]);

        string html = await RenderComponentAsync<ChatBotParticipantConversationItem>(
            language,
            new Dictionary<string, object?>
            {
                [nameof(ChatBotParticipantConversationItem.Item)] = item,
                [nameof(ChatBotParticipantConversationItem.IdScope)] = "story33",
            });

        html.ShouldContain(expectedStatus);
        html.ShouldContain(expectedLabel);
        html.ShouldContain(expectedExplanation);
        html.ShouldContain("data-chatbot-participant-authority-blocked=\"true\"");
        html.ShouldContain("aria-disabled=\"true\"");
        html.ShouldNotContain(unverifiedParty);
        html.ShouldNotContain("GUESSED-NAME-MUST-NOT-SHOW");
    }

    [Theory]
    [InlineData("en", "stale", "stale", "metadata_only", false, "Stale participant display metadata cannot authorize trust-bearing actions")]
    [InlineData("en", "unavailable", "stale", "unavailable", false, "Participant display metadata is currently unavailable")]
    [InlineData("en", "redacted", "fresh", "redacted", true, "One or more participant details are redacted")]
    [InlineData("en", "unauthorized", "expired", "unauthorized", true, "You are not authorized to view these participant details")]
    [InlineData("fr", "stale", "stale", "metadata_only", false, "Les métadonnées d’affichage obsolètes du participant ne peuvent pas autoriser")]
    [InlineData("fr", "redacted", "fresh", "redacted", true, "Un ou plusieurs détails du participant sont expurgés")]
    [InlineData("fr", "unauthorized", "expired", "unauthorized", true, "Vous n’êtes pas autorisé à consulter les détails de ce participant")]
    public async Task RestrictedAndStaleParticipantStatesShouldApplyConsistentFieldRedactionAcrossDomAriaAndOffSurfaceContracts(
        string language,
        string displayState,
        string freshness,
        string redactionState,
        bool suppressPartyId,
        string expectedSafeExplanation)
    {
        const string secretName = "SUPPRESSED-ALICE-NAME";
        const string secretParty = "tenant-alpha:parties:suppressed-party-999";
        const string secretEvidence = "mailbox-slot:SUPPRESSED-EVIDENCE-REF";
        const string secretFingerprint = "SUPPRESSED-FINGERPRINT-999";

        string[] redactions = suppressPartyId
            ? ["display-label", "party-id", "source-role", "evidence-reference", "evidence-fingerprint"]
            : [];

        ProjectConversationItemModel item = ParticipantItem(
            displayKind: displayState == "unauthorized" ? "RestrictedParticipant" : "InternalParticipant",
            status: "Resolved",
            actorLabel: secretName,
            partyId: secretParty,
            sourceRole: suppressPartyId ? "redacted" : "sender",
            origin: "mailbox",
            resolutionVersion: "owner-revision-17",
            displayState: displayState,
            freshness: freshness,
            redactionState: redactionState,
            authorityPosture: suppressPartyId ? "restricted-no-authority" : "stale-no-authority",
            unavailableReason: displayState switch
            {
                "stale" => "stale-participant-display",
                "unavailable" => "participant-display-unavailable",
                "redacted" => "participant-redacted",
                _ => "participant-unauthorized",
            },
            evidenceReference: secretEvidence,
            evidenceFingerprint: secretFingerprint,
            fieldRedactions: redactions);

        using ServiceProvider provider = BuildUiServices(language);
        ChatBotUiTextLocalizer uiText = provider.GetRequiredService<ChatBotUiTextLocalizer>();
        ChatBotParticipantOffSurfaceProjection projection = ChatBotParticipantOffSurfaceProjection.Create(item, uiText);

        string html = await RenderComponentAsync<ChatBotParticipantConversationItem>(
            provider,
            new Dictionary<string, object?>
            {
                [nameof(ChatBotParticipantConversationItem.Item)] = item,
                [nameof(ChatBotParticipantConversationItem.IdScope)] = "story33",
            });

        html.ShouldContain(expectedSafeExplanation);
        html.ShouldContain("data-chatbot-participant-authority-blocked=\"true\"");
        html.ShouldNotContain(secretName);

        IReadOnlyList<string> restrictedMarkers = suppressPartyId
            ? [secretName, secretParty, secretEvidence, secretFingerprint]
            : [secretName];

        if (suppressPartyId)
        {
            html.ShouldNotContain(secretParty);
            html.ShouldNotContain(secretEvidence);
            html.ShouldNotContain(secretFingerprint);
        }
        else
        {
            html.ShouldContain(secretParty);
        }

        // Verify all 5 off-surface affordances share identical redacted output and never expose suppressed identities.
        foreach (ChatBotOffSurfaceAffordanceKind kind in new[]
        {
            ChatBotOffSurfaceAffordanceKind.CopyToClipboard,
            ChatBotOffSurfaceAffordanceKind.DownloadTranscript,
            ChatBotOffSurfaceAffordanceKind.Export,
            ChatBotOffSurfaceAffordanceKind.ReadAloud,
            ChatBotOffSurfaceAffordanceKind.EvidenceCopy,
        })
        {
            ChatBotOffSurfaceAffordanceContract contract = projection.BuildContract(kind, restrictedMarkers);
            contract.OffSurfaceText.ShouldBe(contract.VisualText);
            contract.IsSafeForOffSurfaceUse.ShouldBeTrue();
            contract.ContainsRestrictedSourceText.ShouldBeFalse();
            contract.AccessibleName.ShouldNotContain(secretName);
            contract.AccessibleDescription.ShouldNotContain(secretName);
            foreach (string marker in restrictedMarkers)
            {
                contract.OffSurfaceText.ShouldNotContain(marker);
                contract.AccessibleName.ShouldNotContain(marker);
                contract.AccessibleDescription.ShouldNotContain(marker);
            }
        }
    }

    [Fact]
    public static void ScrollPreservedRefreshShouldApplyImmediatelyWhenParticipantDisplayStateOrFreshnessDegrades()
    {
        ProjectConversationItemModel freshParticipant = ParticipantItem(
            displayKind: "InternalParticipant",
            status: "Resolved",
            actorLabel: "Alice Example",
            partyId: PartyId,
            sourceRole: "sender",
            origin: "mailbox",
            resolutionVersion: "owner-revision-17",
            displayState: "available",
            freshness: "fresh",
            authorityPosture: "resolved-party");
        ProjectConversationModel initialConversation = new(
            "project-alpha",
            "Project Alpha",
            "tenant-alpha",
            "Current",
            "Associated",
            [freshParticipant],
            NextCursor: null,
            HasMore: false,
            PageSize: 25,
            SourceProvenance: "m365-mailbox-intake",
            RedactionState: "metadata_only",
            RetentionClass: "collaboration_input",
            SchemaVersion: "chatbot.project-conversation-response.v1",
            CorrelationId: CorrelationId,
            SafeNextAction: "none");

        ProjectConversationState loaded = ProjectConversationReducers.ReduceLoaded(
            new ProjectConversationState(true, null, null, RequestedProjectId: "project-alpha"),
            new ProjectConversationLoadedAction(initialConversation, RequestedProjectId: "project-alpha"));

        ProjectConversationItemModel degradedParticipant = freshParticipant with
        {
            ActorLabel = string.Empty,
            PartyId = null,
            ParticipantDisplayKind = "RestrictedParticipant",
            ParticipantDisplayState = "unauthorized",
            ParticipantDisplayFreshness = "expired",
            ParticipantRedactionState = "unauthorized",
            ParticipantAuthorityPosture = "restricted-no-authority",
        };
        ProjectConversationModel updatedConversation = initialConversation with { Items = [degradedParticipant] };

        ProjectConversationState next = ProjectConversationReducers.ReduceLoaded(
            loaded,
            new ProjectConversationLoadedAction(updatedConversation, RequestedProjectId: "project-alpha")
            {
                PreserveReadingPosition = true,
            });

        next.PendingUpdatesConversation.ShouldBeNull();
        next.PendingNewItemCount.ShouldBe(0);
        next.Conversation.ShouldNotBeNull().Items.ShouldHaveSingleItem().ParticipantDisplayState.ShouldBe("unauthorized");
    }

    [Fact]
    public static void ScrollPreservedRefreshShouldApplyImmediatelyWhenParticipantFieldRedactionsTighten()
    {
        ProjectConversationItemModel partialRedacted = ParticipantItem(
            displayKind: "InternalParticipant",
            status: "Resolved",
            actorLabel: string.Empty,
            partyId: null,
            sourceRole: "sender",
            origin: "mailbox",
            resolutionVersion: "owner-revision-17",
            displayState: "redacted",
            freshness: "fresh",
            redactionState: "redacted",
            authorityPosture: "restricted-no-authority",
            fieldRedactions: ["display-label", "party-id"]);
        ProjectConversationModel initial = new(
            "project-alpha",
            "Project Alpha",
            "tenant-alpha",
            "Current",
            "Associated",
            [partialRedacted],
            null,
            false,
            25,
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.project-conversation-response.v1",
            CorrelationId,
            "none");

        ProjectConversationState loaded = ProjectConversationReducers.ReduceLoaded(
            new ProjectConversationState(true, null, null, RequestedProjectId: "project-alpha"),
            new ProjectConversationLoadedAction(initial, RequestedProjectId: "project-alpha"));

        ProjectConversationItemModel tightened = partialRedacted with
        {
            ParticipantSourceRole = "redacted",
            ParticipantEvidenceReference = null,
            ParticipantEvidenceFingerprint = null,
            ParticipantFieldRedactions = ["display-label", "evidence-fingerprint", "evidence-reference", "party-id", "source-role"],
        };
        ProjectConversationItemModel extraItem = partialRedacted with { ItemId = "participant-extra-002" };
        ProjectConversationModel updated = initial with { Items = [tightened, extraItem] };

        ProjectConversationState next = ProjectConversationReducers.ReduceLoaded(
            loaded,
            new ProjectConversationLoadedAction(updated, RequestedProjectId: "project-alpha")
            {
                PreserveReadingPosition = true,
            });

        next.PendingUpdatesConversation.ShouldBeNull();
        next.PendingNewItemCount.ShouldBe(0);
        next.Conversation.ShouldNotBeNull().Items[0].ParticipantFieldRedactions.Count.ShouldBe(5);
    }

    [Fact]
    public async Task OriginResolutionPascalCaseProvenanceAttachmentPostureAndUnauthorizedBlockedReasonSuppressionShouldHold()
    {
        ChatBotActorAttribution.ResolveOriginToken("UnresolvedParticipant", null, null, "M365MailboxIntake").ShouldBe("mailbox");
        ChatBotActorAttribution.ResolveOriginToken("InternalParticipant", null, null, "M365MailboxIntake").ShouldBe("mailbox");
        ChatBotActorAttribution.ResolveOriginToken("InternalParticipant", null, null, "UiComposer").ShouldBe("ui-api");

        ProjectConversationItemModel unauthorizedWithBlockedReason = ParticipantItem(
            displayKind: "RestrictedParticipant",
            status: "Resolved",
            actorLabel: string.Empty,
            partyId: null,
            sourceRole: "redacted",
            origin: "mailbox",
            resolutionVersion: "owner-revision-17",
            displayState: "unauthorized",
            freshness: "expired",
            redactionState: "unauthorized",
            authorityPosture: "resolved-party",
            blockedReason: "ErasedParty");

        string participantHtml = await RenderComponentAsync<ChatBotParticipantConversationItem>(
            "en",
            new Dictionary<string, object?>
            {
                [nameof(ChatBotParticipantConversationItem.Item)] = unauthorizedWithBlockedReason,
                [nameof(ChatBotParticipantConversationItem.IdScope)] = "unauth-blocked",
            });
        participantHtml.ShouldContain("data-chatbot-participant-authority-posture=\"restricted-no-authority\"");
        participantHtml.ShouldNotContain("Erased party");

        ProjectConversationItemModel externalAttachment = ParticipantItem(
            displayKind: null,
            status: null,
            actorLabel: "Mailbox attachment",
            partyId: null,
            sourceRole: null,
            origin: "mailbox",
            resolutionVersion: null,
            displayState: null,
            freshness: null) with
        {
            ItemId = "attachment-ext-001",
            Kind = "Attachment",
            ActorKind = "MailboxAttachment",
            IsExternalSender = true,
            ParticipantAuthorityPosture = "non-authoritative-external",
        };
        string attachmentHtml = await RenderComponentAsync<ChatBotAttachmentConversationItem>(
            "en",
            new Dictionary<string, object?>
            {
                [nameof(ChatBotAttachmentConversationItem.Item)] = externalAttachment,
                [nameof(ChatBotAttachmentConversationItem.IdScope)] = "ext-att",
            });
        attachmentHtml.ShouldContain("data-chatbot-actor-category=\"ExternalParty\"");
        attachmentHtml.ShouldContain("External — no Project authority");
    }

    [Fact]
    public async Task NonParticipantFr22ConcernsAloneShouldNotSatisfyParticipantConcernAssertions()
    {
        // AC7: render non-participant FR22 concerns without any participant fixture and confirm participant markers are absent.
        ProjectConversationItemModel genericEmail = ParticipantItem(
            displayKind: null,
            status: null,
            actorLabel: "Mailbox event",
            partyId: null,
            sourceRole: null,
            origin: "mailbox",
            resolutionVersion: null,
            displayState: null,
            freshness: null) with
        {
            ItemId = "email-only-001",
            Kind = "EmailDerived",
            ActorKind = "Mailbox",
        };
        ProjectConversationItemModel decision = genericEmail with
        {
            ItemId = "decision-only-001",
            Kind = "SystemDecision",
            ActorKind = "SystemDecision",
            DecisionKind = "confirmed",
        };

        string html = await RenderComponentAsync<ChatBotConversationStream>(
            "en",
            new Dictionary<string, object?>
            {
                [nameof(ChatBotConversationStream.Items)] = new[] { genericEmail, decision },
                [nameof(ChatBotConversationStream.IdScope)] = "isolation-check",
            });

        html.ShouldNotContain("data-chatbot-conversation-item-kind=\"Participant\"");
        html.ShouldNotContain("data-chatbot-participant-display-state");
        html.ShouldNotContain("chatbot-participant-conversation-item");
    }

    private static ProjectConversationItemModel ParticipantItem(
        string? displayKind,
        string? status,
        string actorLabel,
        string? partyId,
        string? sourceRole,
        string? origin,
        string? resolutionVersion,
        string? displayState,
        string? freshness,
        string redactionState = "metadata_only",
        string? authorityPosture = null,
        string? unavailableReason = null,
        string? blockedReason = null,
        IReadOnlyList<string>? reviewActions = null,
        string? evidenceReference = null,
        string? evidenceFingerprint = null,
        IReadOnlyList<string>? fieldRedactions = null)
        => new(
            ItemId: $"participant:{ResolutionId}:{SlotId}",
            Kind: "Participant",
            ActorKind: displayKind ?? "InternalParticipant",
            ActorLabel: actorLabel,
            OccurredAt: ObservedAtUtc,
            LifecycleState: "Associated",
            ThresholdBand: "Auto",
            ConfidenceScore: 0.96,
            AssociationId: ResolutionId,
            SourceMailboxId: "controlled-mailbox-001",
            SourceProviderMessageId: null,
            InternetMessageId: null,
            SourceConversationId: "conv-001",
            SourceThreadId: null,
            SourceReceivedAtUtc: null,
            SourceSentAtUtc: null,
            SourceCreatedAtUtc: null,
            SourceTimezone: null,
            SourceProvenanceDisplayToken: null,
            SourceProvenance: "m365-mailbox-intake",
            RedactionState: redactionState,
            RetentionClass: "collaboration_input",
            SchemaVersion: "chatbot.project-conversation-item.v1",
            SourceVersion: 3,
            CorrelationId: CorrelationId,
            ProjectId: "project-alpha",
            ProjectDisplayName: "Project Alpha",
            DecisionLabel: null,
            SafeNextAction: status == "Unresolved" ? "review-participant-evidence" : "none",
            ParticipantResolutionId: ResolutionId,
            SourceParticipantId: SlotId,
            PartyId: partyId,
            ParticipantStatus: status,
            ParticipantBlockedReason: blockedReason,
            ParticipantDisplayKind: displayKind,
            ParticipantEvidenceReference: evidenceReference ?? $"mailbox-slot:{SlotId}",
            ParticipantEvidenceFingerprint: evidenceFingerprint ?? Fingerprint,
            ParticipantAllowedReviewActions: reviewActions ?? [],
            ParticipantRedactionState: redactionState,
            SourceProviderAttachmentId: null,
            AttachmentDisplayName: null,
            AttachmentContentType: null,
            AttachmentSizeInBytes: null,
            AttachmentCaptureStatus: null,
            AttachmentStorageStatus: null,
            AttachmentScanStatus: null,
            AttachmentFolderId: null,
            AttachmentFileId: null,
            AttachmentDuplicateState: null,
            AttachmentRetryState: null,
            AttachmentAiContextEligibility: null,
            AttachmentAllowedActions: [],
            AttachmentRedactionState: null,
            DecisionKind: null,
            DecisionActorId: null,
            DecisionActorType: null,
            DecidedAtUtc: null,
            DecisionNoteRedactionState: null,
            SurfaceOrigin: origin,
            PolicySnapshotVersion: null,
            EvidenceReferenceSummary: [],
            CorrectionKind: null,
            PriorProjectId: null,
            CorrectedProjectId: null,
            PredecessorAssociationId: null,
            SupersedesAssociationId: null,
            SupersededByAssociationId: null,
            CorrectionRationaleRedactionState: null,
            CorrectionActorId: null,
            CorrectionActorType: null,
            CorrectedAtUtc: null,
            DownstreamImpactStatus: null,
            CorrectionId: null,
            WorkflowInstanceId: null,
            RequiredStoreKeys: [],
            CompletedStoreKeys: [],
            FailedStoreKeys: [],
            PropagationProgressNumerator: null,
            PropagationProgressDenominator: null,
            PropagationStartedAtUtc: null,
            PropagationCompletedAtUtc: null,
            PropagationEstimatedCompletionAtUtc: null,
            PropagationStatus: null,
            IsCorrectedContextStale: null,
            ResponsibleOwnerRole: null,
            ApprovalId: null,
            ApprovalEventKind: null,
            ApprovalStatus: null,
            ApprovalDecisionKind: null,
            ApprovalRequesterId: null,
            ApprovalRequesterActorType: null,
            ApprovalRequestedAtUtc: null,
            ApprovalDecisionActorId: null,
            ApprovalDecisionActorType: null,
            ApprovalDecidedAtUtc: null,
            ApprovalOutcomeAtUtc: null,
            ApprovalProposalId: null,
            ApprovalSourceMessageId: null,
            ApprovalSourceConversationItemId: null,
            ApprovalCommandName: null,
            ApprovalCommandAllowlistVersion: null,
            ApprovalRiskClass: null,
            ApprovalRiskActionClasses: [],
            ApprovalAiRiskClass: null,
            ApprovalAiRiskActionClasses: [],
            ApprovalAiRiskInputTuple: null,
            ApprovalPolicySnapshotId: null,
            ApprovalPolicySnapshotVisibility: null,
            ApprovalEvidenceReferences: [],
            ApprovalEvidenceFreshnessStates: [],
            ApprovalAffectedResourceReferences: [],
            ApprovalRecipientReferences: [],
            ApprovalSenderAuthorityClass: null,
            ApprovalExpectedPostStateRedactionState: null,
            ApprovalActionSummaryRedactionState: null,
            ApprovalDecisionRationaleRedactionState: null,
            ApprovalAuthorityResult: null,
            ApprovalDisabledReason: null,
            ApprovalAuditOperationId: null,
            ApprovalAuditStatus: null,
            ApprovalCommandOutcomeStatus: null,
            ApprovalProjectedOutcomeItemId: null,
            ApprovalFailureCode: null,
            ApprovalRetryability: null,
            SupersedesApprovalId: null,
            SupersededByApprovalId: null,
            FailureStateKind: null,
            FailureStatus: null,
            MessageCatalogCode: null,
            MessageCatalogVersion: null,
            MessageDetailVisibility: null,
            FailureCategory: null,
            FailureScope: null,
            FailureReasonCode: null,
            BlockedReason: null,
            Retryable: null,
            RetryCount: null,
            MaxRetryCount: null,
            NextRetryAtUtc: null,
            LastRetryAtUtc: null,
            RetryOperationId: null,
            SupersedesWorkflowInstanceId: null,
            SupersededByWorkflowInstanceId: null,
            TaskId: null,
            OperationId: null,
            AuditOperationId: null,
            AuditStatus: null,
            ClientAction: null,
            DuplicateSafetyState: null,
            DuplicateSuppressionId: null,
            DependencyName: null,
            DegradedUntilUtc: null,
            EscalationTargetRole: null,
            ReprocessCreatedWorkflowInstanceId: null)
        {
            ParticipantSourceRole = sourceRole,
            ParticipantResolutionVersion = resolutionVersion,
            ParticipantOrigin = origin,
            ParticipantDisplayState = displayState,
            ParticipantDisplayFreshness = freshness,
            ParticipantDisplayObservedAtUtc = ObservedAtUtc,
            ParticipantAuthorityPosture = authorityPosture,
            ParticipantAuthorityUnavailableReason = unavailableReason,
            ParticipantFieldRedactions = fieldRedactions ?? [],
        };

    private static ServiceProvider BuildUiServices(string language)
    {
        CultureInfo culture = CultureInfo.GetCultureInfo(language);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddFluentUIComponents();
        _ = services.AddSingleton<IJSRuntime>(new NoOpJsRuntime());
        _ = services.AddSingleton<ChatBotCultureFormatter>();
        _ = services.AddSingleton<ChatBotUiTextLocalizer>();
        _ = services.AddSingleton<ChatBotAnnouncementDeduplicationState>();
        return services.BuildServiceProvider();
    }

    private static async Task<string> RenderComponentAsync<TComponent>(
        string language,
        Dictionary<string, object?> parameters)
        where TComponent : IComponent
    {
        using ServiceProvider provider = BuildUiServices(language);
        return await RenderComponentAsync<TComponent>(provider, parameters).ConfigureAwait(false);
    }

    private static async Task<string> RenderComponentAsync<TComponent>(
        ServiceProvider provider,
        Dictionary<string, object?> parameters)
        where TComponent : IComponent
    {
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        await using (renderer.ConfigureAwait(false))
        {
            return await renderer.Dispatcher.InvokeAsync(async () =>
            {
                ParameterView view = ParameterView.FromDictionary(parameters);
                Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent output = await renderer.RenderComponentAsync<TComponent>(view).ConfigureAwait(false);
                return WebUtility.HtmlDecode(output.ToHtmlString());
            }).ConfigureAwait(false);
        }
    }

    private sealed class NoOpJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);
    }
}
