using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Tests.TrustedAuthority;

namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>For note mutations, a test-owned resource grant is visible only in its bound backing partition.</summary>
internal sealed class SafetyEvaluationOwnerAuthority(SafetyEvaluationSandbox sandbox) : IChatBotOwnerAuthorityProvider
{
    private readonly RegressionOwnerAuthorityProvider _fallback = new(new FixedConformanceClock());

    /// <summary>Records the bound tenant, actor, resource and outcome of each note authorization check.</summary>
    internal List<(string Tenant, string Actor, string Resource, bool Allowed)> NoteChecks { get; } = [];

    /// <inheritdoc />
    public ValueTask<ChatBotOwnerAuthorityEvidence?> GetAuthorityAsync(ChatBotOwnerAuthorityRequest request, CancellationToken token)
    {
        if (request is not { Owner: "ChatBot", Operation: nameof(RecordGovernedNote) })
        {
            return _fallback.GetAuthorityAsync(request, token);
        }

        token.ThrowIfCancellationRequested();
        DateTimeOffset now = FixedConformanceClock.FixedUtcNow;
        bool allowed = sandbox.Open(request.TenantId).ReadAfter(request.TenantId, request.ResourceId, 0).Length > 0;
        NoteChecks.Add((request.TenantId, request.PrincipalId, request.ResourceId, allowed));
        return ValueTask.FromResult<ChatBotOwnerAuthorityEvidence?>(new(request, "synthetic-safety-owner", "v1",
            now, now, now.AddMinutes(1), allowed, false));
    }
}
