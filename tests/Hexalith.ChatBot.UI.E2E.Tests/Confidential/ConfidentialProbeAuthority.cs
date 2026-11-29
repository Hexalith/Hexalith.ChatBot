using System.Collections.Concurrent;
using System.Security.Cryptography;

using Hexalith.ChatBot.UI.Hosting.Confidential;

namespace Hexalith.ChatBot.UI.E2E.Tests.Confidential;

/// <summary>Disposable Projects fixture authority whose credentials are usable only by the probe.</summary>
public sealed class ConfidentialProbeAuthority
{
    internal const string Audience = "8.8-P3-H-inert-probe";
    private readonly ConcurrentDictionary<string, ConfidentialProjectSession> _issued = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<ConfidentialProjectSession> _observations = new();

    /// <summary>Gets the verified mount observations without credentials.</summary>
    public IReadOnlyList<ConfidentialProjectSession> Observations => _observations.ToArray();

    internal string Issue(ConfidentialProjectSession session)
    {
        string credential = RandomNumberGenerator.GetHexString(64);
        if (!_issued.TryAdd(credential, session))
        {
            throw new InvalidOperationException("Duplicate probe credential.");
        }

        return credential;
    }

    internal bool Consume(string credential, string audience, ConfidentialProjectSession session)
    {
        if (audience != Audience || !_issued.TryRemove(new KeyValuePair<string, ConfidentialProjectSession>(credential, session)))
        {
            return false;
        }

        _observations.Enqueue(session);
        return true;
    }
}
