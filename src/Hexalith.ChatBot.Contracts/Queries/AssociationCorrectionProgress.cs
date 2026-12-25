using System.Text.Json.Serialization;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>Metadata for one correction, bound to the routing status operation and correlation.</summary>
/// <param name="SourceVersion">Revision that froze the correction, independent of later progress.</param>
/// <param name="StartedAtUtc">Start of the propagation deadline.</param>
/// <param name="Items">All obligations in the committed order, including outstanding work.</param>
/// <param name="Incidents">Deadline breaches, retained after completion.</param>
/// <param name="CompletedAtUtc">Time of the completion event, if observed.</param>
public sealed record AssociationCorrectionProgress(
    long SourceVersion,
    DateTimeOffset StartedAtUtc,
    IReadOnlyList<AssociationCorrectionItem> Items,
    IReadOnlyList<AssociationCorrectionIncident> Incidents,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? CompletedAtUtc = null);
