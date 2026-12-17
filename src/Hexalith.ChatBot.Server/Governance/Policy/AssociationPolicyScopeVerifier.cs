using System.Collections.Immutable;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.EventStore.Client.Subscriptions;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Verifies current source selector bindings and exact Project grants for the proposed rules.</summary>
/// <param name="source">The owner seam for capture-proven rule scope.</param>
/// <param name="authority">The source of exact Project grants.</param>
/// <param name="clock">The clock for checking freshness and grant expiry.</param>
internal sealed class AssociationPolicyScopeVerifier(
    IAssociationPolicyRuleScopeSource source,
    IChatBotOwnerAuthorityProvider authority,
    ISystemClock clock)
{
    /// <summary>Returns a stable fingerprint of verified scope and its current validity bound.</summary>
    internal async ValueTask<(string Fingerprint, DateTimeOffset ExpiresAtUtc, ImmutableArray<AssociationPolicyApprovedRuleBinding> ApprovedBindings)?> VerifyAsync(
        string tenantId, IReadOnlyList<MailboxRoutingRule> rules, IReadOnlyList<ChatBotOwnerAuthorityRequest> actors,
        CancellationToken token)
    {
        Dictionary<(string Mailbox, string Context), string> targets = [];
        List<AssociationPolicyRuleScope> scopes = [];
        List<AssociationPolicyApprovedRuleBinding> approved = [];
        List<ChatBotOwnerAuthorityEvidence> grants = [];
        DateTimeOffset started = clock.UtcNow;

        foreach (MailboxRoutingRule rule in rules)
        {
            if (!AssociationScoringInput.IsTenantProject(rule.TargetRef, tenantId))
            {
                return null;
            }

            AssociationPolicyRuleScope? scope = await source.ReadAsync(tenantId, rule.Kind, rule.SourceContext, token).ConfigureAwait(false);
            if (scope is null || scope.TenantId != tenantId || scope.SelectorKind != rule.Kind || scope.Selector != rule.SourceContext ||
                !TenantPolicySchema.IsSafePolicyToken(scope.Version) || scope.Bindings is not { Count: > 0 and <= 64 } ||
                scope.Bindings.Any(binding => !Matches(binding, rule)))
            {
                return null;
            }

            AssociationPolicySourceBinding[] bindings = [.. scope.Bindings
                .OrderBy(static binding => binding.MailboxId, StringComparer.Ordinal)
                .ThenBy(static binding => binding.SourceContext, StringComparer.Ordinal)
                .ThenBy(static binding => binding.CaptureDigest, StringComparer.Ordinal)];
            foreach (AssociationPolicySourceBinding binding in bindings)
            {
                approved.Add(new(rule.RoutingRuleId, binding.MailboxId, binding.SourceContext));
                var key = (binding.MailboxId, binding.SourceContext);
                if (!targets.TryAdd(key, rule.TargetRef) && targets[key] != rule.TargetRef)
                {
                    return null;
                }
            }

            scopes.Add(scope with { Bindings = Array.AsReadOnly(bindings) });
        }

        foreach (string project in rules.Select(static rule => rule.TargetRef).Distinct(StringComparer.Ordinal))
        {
            foreach (ChatBotOwnerAuthorityRequest actor in actors)
            {
                ChatBotOwnerAuthorityRequest request = actor with { Owner = "Projects", Authority = "project", ResourceId = project };
                ChatBotOwnerAuthorityEvidence? grant = await authority.GetAuthorityAsync(request, token).ConfigureAwait(false);
                if (grant is null || !ChatBotRequestAuthorizer.IsValidEvidence(grant, request, started, clock.UtcNow))
                {
                    return null;
                }

                grants.Add(grant);
            }
        }

        DateTimeOffset now = clock.UtcNow;
        if (scopes.Any(scope => scope.ObservedAtUtc.Offset != TimeSpan.Zero || scope.ExpiresAtUtc.Offset != TimeSpan.Zero ||
                scope.ObservedAtUtc < started || scope.ObservedAtUtc > now || scope.ExpiresAtUtc <= now) ||
            grants.Any(grant => !ChatBotRequestAuthorizer.IsValidEvidence(grant, grant.Request, started, now)))
        {
            return null;
        }

        string fingerprint = EventStorePayloadFingerprint.Compute(JsonSerializer.SerializeToUtf8Bytes(
            scopes.Select(static scope => new { scope.SelectorKind, scope.Selector, scope.Version, scope.Bindings })));
        DateTimeOffset expires = scopes.Select(static scope => scope.ExpiresAtUtc)
            .Concat(grants.Select(grant => new[] { grant.ExpiresAt, grant.ObservedAt + ServiceClientGrantProjectionCache.NormalGrantStaleness,
                grant.RevocationCheckedAt + ServiceClientGrantProjectionCache.RevocationStaleness }.Min()))
            .DefaultIfEmpty(DateTimeOffset.MaxValue).Min();
        return (fingerprint, expires, [.. approved.Distinct()]);
    }

    private static bool Matches(AssociationPolicySourceBinding? binding, MailboxRoutingRule rule)
        => binding is not null && TenantPolicySchema.IsSafePolicyToken(binding.MailboxId) &&
            TenantPolicySchema.IsSafePolicyToken(binding.SourceContext) &&
            binding.CaptureDigest is { Length: 64 } && binding.CaptureDigest.All(char.IsAsciiHexDigit) &&
            (rule.Kind == MailboxRoutingRuleKind.MailboxSource ? binding.MailboxId : binding.SourceContext) == rule.SourceContext;
}
