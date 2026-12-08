using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.EventStore.Contracts.Identity;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>
/// Exact one-tenant binding supplied by a trusted composition with native provider isolation.
/// The product host intentionally installs none until an independently approved A6 binding is available.
/// Disposable validation composes bindings explicitly and does not produce product gate authority.
/// </summary>
internal sealed class MailboxAssociationProjectionBinding
{
    /// <summary>Creates a binding with tenant-derived component and topic names.</summary>
    public MailboxAssociationProjectionBinding(string tenantId, string storeName)
    {
        var tenant = new AggregateIdentity(tenantId, Domain, "binding");
        if (tenant.TenantId != tenantId || tenantId == "system" || storeName != $"mailbox-association-{tenantId}")
        {
            throw new ArgumentException("The mailbox association partition must be tenant native and exact.", nameof(storeName));
        }

        TenantId = tenantId;
        StoreName = storeName;
        Topic = tenant.PubSubTopic;
    }

    /// <summary>The owning source domain.</summary>
    public const string Domain = "chatbot";

    /// <summary>The single admitted tenant.</summary>
    public string TenantId { get; }

    /// <summary>The isolated EventStore read-model component, distinct from legacy shared components.</summary>
    public string StoreName { get; }

    /// <summary>The exact tenant-qualified EventStore topic.</summary>
    public string Topic { get; }

    /// <summary>The isolated pub/sub component for this subscription.</summary>
    public string PubSubName => $"mailbox-association-pubsub-{TenantId}";

    /// <summary>Validates an exact, case-sensitive mailbox intake stream identity.</summary>
    public static bool IsIntakeId(string? value)
        => MailboxMessageIntakeId.TryParse(value, out MailboxMessageIntakeId id) && id.Value == value;

    /// <summary>Constructs the key of a derived point row within the exact native component.</summary>
    public string Key(string intakeId) => $"{TenantId}:{Domain}:{intakeId}:mailbox-association-context:v1";
}
