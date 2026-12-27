namespace Hexalith.ChatBot.UI.State.ProjectConversation;

/// <summary>Closed set of server-owned authorization and authentication denial codes for S1 conversation reads.</summary>
internal static class ProjectConversationAuthorizationErrors
{
    private static readonly HashSet<string> DenialCodes = new(StringComparer.Ordinal)
    {
        "authentication_denied",
        "tenant_missing",
        "tenant_mismatch",
        "authorization_denied",
        "unauthorized_participant",
        "threshold_policy_unauthorized",
        "notification_routing_unauthorized",
        "escalation_policy_unauthorized",
        "association_correction_target_unauthorized",
    };

    /// <summary>Returns <see langword="true"/> when <paramref name="errorCode"/> represents an authorization or authentication denial.</summary>
    /// <param name="errorCode">The normalized catalog failure code.</param>
    /// <returns><see langword="true"/> when private conversation state must be cleared immediately.</returns>
    public static bool IsAuthorizationDenial(string? errorCode)
        => errorCode is not null && DenialCodes.Contains(errorCode);
}
