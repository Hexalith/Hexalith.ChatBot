namespace Hexalith.ChatBot.Server.Association;

/// <summary>Positive evidence of a complete owner enumeration, including an explicit empty result.</summary>
/// <param name="Kind">The family enumerated.</param>
/// <param name="Count">Number of affected resources or effects reported.</param>
/// <param name="AuthorityDigest">Digest of the owner's scoped enumeration and acknowledgement mapping.</param>
public sealed record CorrectionImpactCoverage(string Kind, int Count, string AuthorityDigest);
