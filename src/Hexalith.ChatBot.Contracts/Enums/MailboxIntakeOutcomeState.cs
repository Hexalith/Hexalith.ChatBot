using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Closed outcome state classification for governed mailbox message intake.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<MailboxIntakeOutcomeState>))]
public enum MailboxIntakeOutcomeState
{
    /// <summary>The immutable mailbox source record was captured without inferring any Project association.</summary>
    [EnumMember(Value = "captured")]
    Captured,

    /// <summary>A transient prerequisite or dependency outage prevented capture; safe bounded retry is permitted.</summary>
    [EnumMember(Value = "retryable")]
    Retryable,

    /// <summary>Governance, authenticity, or consent prerequisites require authorized human review before continuation.</summary>
    [EnumMember(Value = "review")]
    Review,

    /// <summary>The mailbox source or content is quarantined and isolated from downstream processing.</summary>
    [EnumMember(Value = "quarantined")]
    Quarantined,

    /// <summary>A non-retryable contract, conflict, policy, or authorization failure blocked capture terminally.</summary>
    [EnumMember(Value = "terminal")]
    Terminal,
}
