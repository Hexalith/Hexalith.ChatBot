namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>Safe metadata linking a reported outcome to the association event history.</summary>
/// <param name="Revision">Revision of the committed attempt.</param>
/// <param name="StartedAtUtc">Activity start time.</param>
/// <param name="CompletedAtUtc">Activity outcome time.</param>
/// <param name="OldSourceVersion">Version the activity consumed.</param>
/// <param name="NewSourceVersion">Resulting version, unchanged for a disposition or failure.</param>
/// <param name="Outcome">Success, failure or explicit disposition code.</param>
public sealed record AssociationCorrectionAttempt(
    long Revision,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    long OldSourceVersion,
    long NewSourceVersion,
    string Outcome);
