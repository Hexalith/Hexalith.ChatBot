using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Closed seven-state failure and recovery classification across mailbox intake, participant resolution,
/// association evaluation, projection, and correction workflows (Story 2.13).
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<RecoveryFailureClassificationState>))]
public enum RecoveryFailureClassificationState
{
    /// <summary>Operation has been accepted or scheduled and awaits durable completion.</summary>
    [EnumMember(Value = "pending")]
    Pending,

    /// <summary>Authorized human review is required before progression.</summary>
    [EnumMember(Value = "review")]
    Review,

    /// <summary>A bounded retryable fault occurred within the declared Retry Profile ceiling.</summary>
    [EnumMember(Value = "retryable")]
    Retryable,

    /// <summary>Processing failed after exhausting retries or hitting a typed failure requiring manual recovery.</summary>
    [EnumMember(Value = "failed")]
    Failed,

    /// <summary>Work or source is isolated in quarantine/dead-letter pending authorized release or recovery.</summary>
    [EnumMember(Value = "quarantined")]
    Quarantined,

    /// <summary>Item was intentionally skipped due to duplicate suppression or an explicit out-of-scope rule.</summary>
    [EnumMember(Value = "skipped")]
    Skipped,

    /// <summary>Operation reached a non-retryable terminal state that cannot be reopened in place.</summary>
    [EnumMember(Value = "terminal")]
    Terminal,
}
