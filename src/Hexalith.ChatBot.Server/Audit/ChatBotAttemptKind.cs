namespace Hexalith.ChatBot.Server.Audit;

/// <summary>Closed categories recorded separately from all domain evidence.</summary>
internal enum ChatBotAttemptKind
{
    AuthorizationDenial,
    ServiceClientFailure,
    RestrictedReadDenied,
    RestrictedReadRequested,
    InvalidTransition,
    BlockedAi,
}
