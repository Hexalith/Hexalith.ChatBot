using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.AspNetCore.Components;

namespace Hexalith.ChatBot.UI.Hosting.Confidential;

/// <summary>Server registration for the confidential Projects component mounted by ChatBot.</summary>
/// <param name="Revision">Owner-supplied revision of the registration.</param>
/// <param name="ComponentType">Server-rendered component supplied by the owner.</param>
/// <param name="Workload">Expected authenticated workload.</param>
/// <param name="Audience">Exact expected workload audience.</param>
public sealed record ConfidentialProjectRegistration(string Revision, Type ComponentType, string Workload, string Audience)
{
    /// <summary>Identifies the ChatBot confidential Projects surface in the mount contract.</summary>
    public const string Surface = "chatbot-confidential-projects";

    /// <summary>Identifies the host's versioned confidential Projects mounting and session contract.</summary>
    public const string Contract = "hexalith.chatbot.confidential-project-mount/v1";

    /// <summary>Gets the SHA-256 pin of the contract, exact component build, registration and workload binding.</summary>
    public string Pin => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        Contract,
        Surface,
        Revision,
        Component = ComponentType.AssemblyQualifiedName,
        Module = ComponentType.Module.ModuleVersionId,
        Workload,
        Audience,
    })));

    internal bool IsEnabled(string? approvedPin) => !string.IsNullOrWhiteSpace(approvedPin)
        && !string.IsNullOrWhiteSpace(Revision)
        && !string.IsNullOrWhiteSpace(Workload)
        && !string.IsNullOrWhiteSpace(Audience)
        && typeof(IComponent).IsAssignableFrom(ComponentType)
        && !ComponentType.IsAbstract
        && !ComponentType.ContainsGenericParameters
        && Pin == approvedPin;
}
