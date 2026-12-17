using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Authorization;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>A frozen proposal on one tenant's association policy stream.</summary>
/// <param name="Command">The normalized frozen submission.</param>
/// <param name="EffectiveValues">The full merged value set.</param>
/// <param name="InitiatorGrant">The current ChatBot grant captured on submission.</param>
/// <param name="InitiatorTenantGrant">The current Tenants grant captured on submission.</param>
/// <param name="InitiatorOrigin">The authenticated initiator surface.</param>
/// <param name="RuleScopeFingerprint">The exact digest of the owner-verified rule scope.</param>
/// <param name="ExpiresAtUtc">The frozen UTC expiry.</param>
/// <param name="RequiresCalibration">Whether the change requires a passing owner evaluation.</param>
internal sealed record AssociationPolicyProposal(
    SubmitTenantPolicyChange Command,
    TenantPolicyChangeSet EffectiveValues,
    ChatBotOwnerAuthorityEvidence InitiatorGrant,
    ChatBotOwnerAuthorityEvidence InitiatorTenantGrant,
    ChatBotSurfaceOrigin InitiatorOrigin,
    string RuleScopeFingerprint,
    DateTimeOffset ExpiresAtUtc,
    bool RequiresCalibration);
