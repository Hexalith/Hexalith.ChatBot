using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Returns a scripted, possibly absent or undeclared, approval disposition.</summary>
/// <param name="result">The scripted disposition.</param>
/// <param name="onEvaluate">Optional fixture action executed before the disposition is returned.</param>
internal sealed class ScriptedApprovalGate(ChatBotApprovalResult? result, Action<CancellationToken>? onEvaluate = null) : IApprovalGate
{
    /// <summary>Gets the number of approval evaluations attempted.</summary>
    public int Calls { get; private set; }

    /// <inheritdoc />
    public ValueTask<ChatBotApprovalResult> EvaluateAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        Calls++;
        onEvaluate?.Invoke(cancellationToken);
        return ValueTask.FromResult(result!);
    }
}
