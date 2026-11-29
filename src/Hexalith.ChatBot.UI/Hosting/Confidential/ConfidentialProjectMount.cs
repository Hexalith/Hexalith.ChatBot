namespace Hexalith.ChatBot.UI.Hosting.Confidential;

/// <summary>Current, independently authenticated mount authority for a confidential Projects component.</summary>
/// <param name="Session">The session verified by the authority.</param>
/// <param name="RegistrationPin">The registration authorized for this session.</param>
/// <param name="Workload">The independently authenticated workload.</param>
/// <param name="Audience">The verified workload audience.</param>
/// <param name="IsInteractive">Whether the authority verified an active interactive session.</param>
/// <param name="IsProjectUser">Whether the authority verified the Project User actor class.</param>
public sealed record ConfidentialProjectMount(
    ConfidentialProjectSession Session,
    string RegistrationPin,
    string Workload,
    string Audience,
    bool IsInteractive,
    bool IsProjectUser);
