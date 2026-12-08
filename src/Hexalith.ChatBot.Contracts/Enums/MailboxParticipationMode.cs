using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Closed participation strictness modes for a governed mailbox source. MVP admits only
/// <see cref="Strict"/> and <see cref="Paranoid"/>; permissive mode is prohibited.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<MailboxParticipationMode>))]
public enum MailboxParticipationMode
{
    /// <summary>Anomalous or unresolved inbound identity enters AuthenticityReviewRequired.</summary>
    [EnumMember(Value = "strict")]
    Strict,

    /// <summary>Anomalous or unresolved inbound identity enters terminal AuthenticityBlocked.</summary>
    [EnumMember(Value = "paranoid")]
    Paranoid,
}
