using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Closed set of workflow families governed by Story 2.13 failure classification and Retry Profiles v1.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<RecoveryOperationFamily>))]
public enum RecoveryOperationFamily
{
    /// <summary>Mailbox intake capture and pre-association provider recovery.</summary>
    [EnumMember(Value = "mailbox-intake")]
    MailboxIntake,

    /// <summary>Participant identity resolution and quarantine review.</summary>
    [EnumMember(Value = "participant-resolution")]
    ParticipantResolution,

    /// <summary>Email-to-project association evaluation, review, skip, and reprocess.</summary>
    [EnumMember(Value = "association-evaluation")]
    AssociationEvaluation,

    /// <summary>Derived read-model and audit projection updates and rebuilds.</summary>
    [EnumMember(Value = "projection")]
    Projection,

    /// <summary>Association correction propagation and owner acknowledgements.</summary>
    [EnumMember(Value = "correction-propagation")]
    CorrectionPropagation,
}
