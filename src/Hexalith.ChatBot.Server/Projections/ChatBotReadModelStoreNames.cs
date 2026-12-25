namespace Hexalith.ChatBot.Server.Projections;

internal static class ChatBotReadModelStoreNames
{
    public const string StateStoreName = "chatbot-statestore";

    /// <summary>The dedicated Dapr state store backing hosted correction-propagation workflows.</summary>
    public const string WorkflowStateStoreName = "chatbot-workflow-statestore";
}
