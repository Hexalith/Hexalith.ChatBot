namespace Hexalith.ChatBot.Server.Queries;

/// <summary>Requests status for one authorized intake without accepting a tenant or provider locator.</summary>
internal sealed record MailboxAssociationContextQuery(string IntakeId, string? TaskId = null);
