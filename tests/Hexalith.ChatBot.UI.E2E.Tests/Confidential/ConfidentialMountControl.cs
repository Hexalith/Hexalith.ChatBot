using System.Collections.Concurrent;

using Hexalith.ChatBot.UI.Hosting.Confidential;

namespace Hexalith.ChatBot.UI.E2E.Tests.Confidential;

internal sealed class ConfidentialMountControl
{
    internal static ConfidentialProjectRegistration Registration { get; } = new(
        "8.8-P3-H-inert-probe/v1", typeof(ConfidentialProbe), "chatbot-qualification", "chatbot-host");
    internal static string Pin => Registration.Pin;
    internal const string PinKey = "ChatBot:ConfidentialProjects:RegistrationPin";
    private readonly ConcurrentQueue<(string Fault, ConfidentialProjectSession Session)> _observations = new();
    private volatile string _fault = "none";

    internal string Fault { get => _fault; set => _fault = value; }

    internal IReadOnlyList<(string Fault, ConfidentialProjectSession Session)> Observations => _observations.ToArray();

    internal void Observe(string fault, ConfidentialProjectSession session) => _observations.Enqueue((fault, session));
}
