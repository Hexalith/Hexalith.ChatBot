using System.Text.Json;

using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Streams;

namespace Hexalith.ChatBot.Tests.TrustedAuthority;

/// <summary>Fixture-side native proof for explicitly seeded captures, bound to one tenant.</summary>
internal sealed class MailboxCaptureAuthorityFixture(string tenant, params MailboxMessageIntakeCaptured[] captures) : IAuthoritativeEventStreamReader
{
    /// <inheritdoc />
    public Task<AuthoritativeStreamReadResult> ReadAsync(AggregateIdentity identity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MailboxMessageIntakeCaptured? captured = identity.TenantId == tenant && identity.Domain == "chatbot"
            ? Array.Find(captures, capture => capture.IntakeId == identity.AggregateId) : null;
        if (captured is null) { return Task.FromResult(new AuthoritativeStreamReadResult(null, "unverified")); }

        DateTimeOffset taken = captured.CapturedAtUtc ?? captured.ReceivedAtUtc;
        return Task.FromResult(new AuthoritativeStreamReadResult(
            new(identity, 1, taken, [new(1, typeof(MailboxMessageIntakeCaptured).FullName!, JsonSerializer.SerializeToUtf8Bytes(captured),
                "json", 1, "fixture-event", "fixture-correlation", null, taken, null)], "fixture"), null));
    }
}
