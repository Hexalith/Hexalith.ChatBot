namespace Hexalith.ChatBot.Server.Gateway.Stages;

/// <summary>A bounded, non-mutating refusal before EventStore submission.</summary>
/// <param name="reason">Closed denial code.</param>
internal sealed class AssociationCommitRefusedException(string reason) : Exception(reason)
{
    /// <summary>Gets the catalog reason safe to map at the gateway.</summary>
    internal string Reason { get; } = reason;
}
