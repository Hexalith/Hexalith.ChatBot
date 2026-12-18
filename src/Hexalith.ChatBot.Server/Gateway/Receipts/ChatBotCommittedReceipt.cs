using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Server.Authorization;

namespace Hexalith.ChatBot.Server.Gateway.Receipts;

/// <summary>The terminal evidence from one verified, atomic owner commit, not a coarse admission receipt.</summary>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="ActorId">Bound actor.</param>
/// <param name="CommandType">Closed command discriminator.</param>
/// <param name="AuthorityScope">Exact authorized owner scopes of the original request.</param>
/// <param name="Fingerprint">Digest of the original normalized input, authority versions, policy/approval input, and concurrency.</param>
/// <param name="Revision">Committed owner revision, held for authoritative status and not the legacy HTTP submission contract.</param>
/// <param name="Outcome">Immutable metadata-only committed outcome returned by the reader.</param>
/// <param name="ScoringScopeDigest">Scope binding from the committed scoring event, required for association replay.</param>
/// <param name="DecisionSlotId">Stable round identity on an association decision receipt.</param>
internal sealed record ChatBotCommittedReceipt(
    string TenantId,
    string ActorId,
    string CommandType,
    IReadOnlyList<ChatBotOwnerAuthorityRequest> AuthorityScope,
    string Fingerprint,
    long Revision,
    CommandSubmissionResponse Outcome,
    string? ScoringScopeDigest = null,
    string? DecisionSlotId = null);
