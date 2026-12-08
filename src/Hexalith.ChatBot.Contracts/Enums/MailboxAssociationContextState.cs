using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>Freshness of a mailbox intake's derived association context.</summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<MailboxAssociationContextState>))]
public enum MailboxAssociationContextState
{
    /// <summary>The projection matches the verified source version.</summary>
    [EnumMember(Value = "current")]
    Current,

    /// <summary>The source is verified, but no projection exists.</summary>
    [EnumMember(Value = "missing")]
    Missing,

    /// <summary>The projection does not match the verified source version or current contract.</summary>
    [EnumMember(Value = "stale")]
    Stale,

    /// <summary>The projection is being rebuilt.</summary>
    [EnumMember(Value = "rebuilding")]
    Rebuilding,

    /// <summary>Current context cannot be proven.</summary>
    [EnumMember(Value = "unavailable")]
    Unavailable,
}
