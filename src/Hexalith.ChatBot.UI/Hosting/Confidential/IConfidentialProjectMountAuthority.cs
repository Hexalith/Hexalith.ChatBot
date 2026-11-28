namespace Hexalith.ChatBot.UI.Hosting.Confidential;

/// <summary>Supplies current Platform-authenticated mount authority through a server-only integration.</summary>
public interface IConfidentialProjectMountAuthority
{
    /// <summary>
    /// Resolves the live registration, actor class, session, and authenticated workload scope, or returns null
    /// for unavailable or revoked authority. Implementations must independently verify the returned scope.
    /// Component credentials belong to the mounted component and are never returned through this interface.
    /// </summary>
    /// <param name="session">Server-derived context used to look up the current authority.</param>
    /// <param name="cancellationToken">Cancellation when the circuit ends or verification times out.</param>
    /// <returns>The current authenticated mount authority, if available.</returns>
    Task<ConfidentialProjectMount?> VerifyAsync(ConfidentialProjectSession session, CancellationToken cancellationToken);
}
