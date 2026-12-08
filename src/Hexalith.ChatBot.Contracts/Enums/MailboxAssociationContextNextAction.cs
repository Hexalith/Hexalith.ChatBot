using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>Permitted, non-mutating guidance for mailbox association context status.</summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<MailboxAssociationContextNextAction>))]
public enum MailboxAssociationContextNextAction
{
    /// <summary>No recovery action is necessary.</summary>
    [EnumMember(Value = "none")]
    None,

    /// <summary>Wait for the projection to converge.</summary>
    [EnumMember(Value = "wait-for-projection")]
    WaitForProjection,

    /// <summary>Retry the status read.</summary>
    [EnumMember(Value = "retry-status")]
    RetryStatus,

    /// <summary>Contact an authorized operator.</summary>
    [EnumMember(Value = "contact-operator")]
    ContactOperator,
}
