using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Receipts;
using Hexalith.ChatBot.Tests.TrustedAuthority;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

public sealed class ChatBotReceiptFingerprintTests
{
    [Fact]
    public void ContractDeclaredPolicyAndApprovalAlterTheFingerprintInAnUnchangedScope()
    {
        ProposeAIAction proposal = Proposal();
        ChatBotReceiptFingerprint.Create(Context(nameof(ProposeAIAction), proposal))
            .ShouldNotBe(ChatBotReceiptFingerprint.Create(Context(nameof(ProposeAIAction), proposal with { PolicySnapshotId = "policy-v2" })));
        DecideOutboundApproval decision = new("approval-one", "draft-001", "project-001",
            ApprovalDecisionKind.Approve, "decision-001", 7, "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        ChatBotReceiptFingerprint.Create(Context(nameof(DecideOutboundApproval), decision))
            .ShouldNotBe(ChatBotReceiptFingerprint.Create(Context(nameof(DecideOutboundApproval), decision with { ApprovalId = "approval-two" })));
    }

    [Fact]
    public void StructuredAuthoritySeparatesDelimiterCollisionsInEvidenceIdentityAndVersion()
    {
        ProposeAIAction proposal = Proposal();
        ChatBotReceiptFingerprint.Create(Context(nameof(ProposeAIAction), proposal, "owner:evidence", "v1"))
            .ShouldNotBe(ChatBotReceiptFingerprint.Create(Context(nameof(ProposeAIAction), proposal, "owner", "evidence:v1")));
    }

    [Fact]
    public void OrdinalDictionaryKeysKeepDistinctCaseAndUnicodeWithoutDependingOnOrder()
    {
        ProposeAIAction proposal = Proposal() with
        {
            ProposalInputMetadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Source"] = "primary",
                ["source"] = "other",
                ["\u00e9"] = "composed",
                ["e\u0301"] = "decomposed",
            },
        };
        string digest = ChatBotReceiptFingerprint.Create(Context(nameof(ProposeAIAction), proposal));
        digest.ShouldBe(ChatBotReceiptFingerprint.Create(Context(nameof(ProposeAIAction), proposal with
        {
            ProposalInputMetadata = proposal.ProposalInputMetadata.Reverse().ToDictionary(StringComparer.Ordinal),
        })));
        digest.ShouldNotBe(ChatBotReceiptFingerprint.Create(Context(nameof(ProposeAIAction), proposal with
        {
            ProposalInputMetadata = new Dictionary<string, string>(proposal.ProposalInputMetadata, StringComparer.Ordinal) { ["source"] = "changed" },
        })));
    }

    [Theory]
    [InlineData(nameof(ProposeAIAction), """{"projectId":"project-001","ProjectId":"alternate"}""")]
    [InlineData(nameof(ProposeAIAction), """{"proposalInputMetadata":{"source":"first","source":"second"}}""")]
    [InlineData(nameof(DecideOutboundApproval), """{"approvedContent":{"subject":"first","Subject":"second"}}""")]
    public void DuplicateContractMembersOrExactDictionaryKeysCannotReplay(string operation, string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        Should.Throw<JsonException>(() => ChatBotReceiptFingerprint.Create(Context(operation, document.RootElement)));
    }

    private static ChatBotGatewayContext Context(string command, object payload, string evidenceId = "scope", string version = "v1")
    {
        var actor = TrustedAuthorityFixture.Context();
        ChatBotOwnerAuthorityRequest request = new("ChatBot", actor.SubjectId, actor.TenantId!,
            "project-001", command, "operation", "human", actor.Origin, true);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        ChatBotOwnerAuthorityEvidence evidence = new(request, evidenceId, version, now, now, now.AddMinutes(1), true, false);
        var principal = new ChatBotAuthorityPrincipal(actor, null, ["project-001"], validatedEvidence: [(evidence, now)]);
        var submission = new ChatBotCommandSubmission(actor.Principal, new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CommandType = command,
            Command = payload,
            Concurrency = new() { ExpectedRevision = 7 },
        }, "01ARZ3NDEKTSV4RRFFQ69G5FAW", null);
        return new(submission, new(actor.SubjectId, principal, "human", null, actor), new(actor.TenantId!),
            AuthorityEvidenceReferences: [$"ChatBot:{evidenceId}:{version}"]);
    }

    private static ProposeAIAction Proposal()
        => new("project-001", "intent-001", "message-001", "actor-alpha", "Project.AppendConversationMessage",
            "append", 7, [], [], [], "policy-v1", "01ARZ3NDEKTSV4RRFFQ69G5FAW", "transition-001");
}
