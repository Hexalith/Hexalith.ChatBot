namespace Hexalith.ChatBot.UI.Hosting.Confidential;

/// <summary>Server context for the confidential Projects surface.</summary>
/// <param name="Tenant">FrontComposer's verified Tenant.</param>
/// <param name="OriginalActor">The original subject from the authenticated interactive identity.</param>
/// <param name="InteractiveSession">The identity provider's interactive session identifier.</param>
/// <param name="Surface">The server-owned surface identifier.</param>
public sealed record ConfidentialProjectSession(string Tenant, string OriginalActor, string InteractiveSession, string Surface);
