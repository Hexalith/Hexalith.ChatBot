using System.Buffers.Binary;
using System.Diagnostics.Tracing;
using System.Security.Cryptography;
using System.Text;

using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Gateway;

namespace Hexalith.ChatBot.Server.Observability;

/// <summary>Local-only observation of the HTTP A6 policy persistence refusal in qualification runs.</summary>
[EventSource(Name = PolicyRefusalQualificationObservation.ProviderName)]
internal sealed class PolicyRefusalQualificationObservation() : EventSource
{
    /// <summary>The EventPipe provider to select on the local ChatBot process.</summary>
    internal const string ProviderName = "Hexalith-ChatBot-PolicyRefusalQualification";

    /// <summary>Defaults to off and is only honored in Development or Testing.</summary>
    internal const string EnabledConfigurationKey = "ChatBot:PolicyRefusalQualification:Enabled";

    /// <summary>The largest content length eligible for hashing. This is not an HTTP request limit.</summary>
    internal const int MaximumBodyBytes = 64 * 1024;

    /// <summary>Whether the current listener selection includes the Informational refusal event.</summary>
    [NonEvent]
    internal bool IsObservationEnabled() => IsEnabled(EventLevel.Informational, EventKeywords.None);

    /// <summary>Reports a completed policy-gate refusal if exact ingress bytes were available.</summary>
    [NonEvent]
    internal void Observe(ChatBotCommandSubmission submission, string tenantId, string actorId)
    {
        ArgumentNullException.ThrowIfNull(submission);
        if (submission.QualificationBodySha256 is not { } bodySha256 || !IsObservationEnabled())
        {
            return;
        }

        // The observer, including an in-process listener, must not affect the denial.
        try
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData("hexalith.chatbot.policy-refusal.v1"u8);
            AppendField(hash, submission.Request.CommandType);
            AppendField(hash, submission.Request.CommandId);
            AppendField(hash, tenantId);
            AppendField(hash, actorId);
            AppendField(hash, submission.CorrelationId);
            AppendField(hash, submission.TaskId);
            hash.AppendData(Convert.FromHexString(bodySha256));
            PolicyWriteRefused("v1:" + Convert.ToHexStringLower(hash.GetHashAndReset()), ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        }
        catch (Exception)
        {
            // An absent diagnostic is inconclusive, never an application failure.
        }
    }

    /// <summary>The only emitted event. It contains no request or actor metadata in the clear.</summary>
    [Event(1, Level = EventLevel.Informational)]
    private void PolicyWriteRefused(string fingerprint, string cause) => WriteEvent(1, fingerprint, cause);

    private static void AppendField(IncrementalHash hash, string? value)
    {
        byte[]? utf8 = value is null ? null : Encoding.UTF8.GetBytes(value);
        Span<byte> length = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(length, utf8?.Length ?? -1);
        hash.AppendData(length);
        if (utf8 is not null)
        {
            hash.AppendData(utf8);
        }
    }
}
