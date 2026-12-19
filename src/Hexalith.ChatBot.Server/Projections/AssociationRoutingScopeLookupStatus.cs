namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Outcome of an authoritative association stream scope lookup.</summary>
internal enum AssociationRoutingScopeLookupStatus
{
    /// <summary>The stream could not be verified authoritatively, was erased, or contained invalid scope data.</summary>
    UnavailableOrCorrupt = 0,

    /// <summary>The stream was authoritatively verified to be an empty head-zero stream with valid native proof when present.</summary>
    VerifiedEmpty = 1,

    /// <summary>The stream exists authoritatively and yielded a bounded association routing scope.</summary>
    Scope = 2,
}
