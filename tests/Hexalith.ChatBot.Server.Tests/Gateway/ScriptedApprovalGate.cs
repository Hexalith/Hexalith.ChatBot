using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Returns a scripted, possibly absent or undeclared, approval disposition.</summary>
/// <param name="result">The scripted disposition.</param>
internal sealed class ScriptedApprovalGate(ChatBotApprovalResult? result) : IApprovalGate
{
    /// <summary>Gets the number of approval evaluations attempted.</summary>
    public int Calls { get; private set; }

    /// <inheritdoc />
    public ValueTask<ChatBotApprovalResult> EvaluateAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        Calls++;
        return ValueTask.FromResult(result!);
    }
}
