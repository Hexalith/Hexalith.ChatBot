using Hexalith.EventStore.Client.Subscriptions;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>A refused SDK callback that made no projection change and can safely release its delivery marker.</summary>
internal sealed class MailboxAssociationDeliveryRefusedException()
    : InvalidOperationException("mailbox-association-delivery-refused"), IEventStoreNoEffectDeliveryException;
