using System.Text.Json;

using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>
/// Non-production owner model. A same-directory replacement publishes all prepared records at once.
/// This demonstrates the invariant only, not the EventStore transaction, ACLs, crash durability or A13.
/// </summary>
internal sealed class SyntheticAtomicMutationFixture(DirectoryInfo directory, Func<DateTimeOffset> utcNow,
    Func<string, string, string, bool>? currentAuthority = null) : IChatBotAttemptSink
{
    internal const string CommandName = "synthetic-atomic-conformance-only";
    internal const string Genesis = "genesis";
    internal const string Committed = "committed";
    internal const string AuditUnavailable = "audit_unavailable";
    internal const string OutcomeUnavailable = "outcome-unavailable";
    internal const string Conflict = "atomic-conflict";

    private string CommittedPath => Path.Combine(directory.FullName, "committed.json");

    private string AttemptsPath => Path.Combine(directory.FullName, "attempts");

    /// <summary>Reads separately acknowledged attempts after reopening the fixture.</summary>
    internal ChatBotAttemptRecord[] ReadAttempts()
        => Directory.Exists(AttemptsPath)
            ? Directory.EnumerateFiles(AttemptsPath, "*.json").Order(StringComparer.Ordinal)
                .Select(ReadAttempt).ToArray()
            : [];

    private static ChatBotAttemptRecord ReadAttempt(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        try
        {
            ChatBotAttemptRecord? attempt = JsonSerializer.Deserialize<ChatBotAttemptRecord>(bytes);
            // Only admit exact writer output. Extra fields, duplicates and alternate
            // encodings must not disappear during deserialization and normalization.
            if (attempt is not null && bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(attempt)))
            {
                return attempt;
            }
        }
        catch (JsonException)
        {
            // Parser diagnostics may include names or values from the ledger.
        }

        throw new InvalidDataException("Synthetic attempt ledger record rejected.");
    }

    /// <inheritdoc />
    public ValueTask<bool> RecordAsync(ChatBotAttemptRecord attempt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(AttemptsPath);
        string staged = Path.Combine(AttemptsPath, Path.GetRandomFileName());
        try
        {
            using (FileStream stream = new(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, attempt);
                stream.Flush(flushToDisk: true);
            }
            File.Move(staged, staged + ".json");
            return ValueTask.FromResult(true);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    /// <summary>Reads a verified terminal receipt without entering the write fence, authorizing both scopes.</summary>
    internal SyntheticAtomicTerminalOutcome Resolve(SyntheticAtomicMutation attempt)
    {
        if (!IsComplete(attempt) || !IsAuthorized(attempt, attempt.Resource)) { return Refuse(attempt, OutcomeUnavailable); }
        try
        {
            return Resolve(ReadCommitted(), attempt) ?? Refuse(attempt, OutcomeUnavailable);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return Refuse(attempt, OutcomeUnavailable);
        }
    }

    private SyntheticAtomicTerminalOutcome? Resolve(SyntheticAtomicSnapshot snapshot, SyntheticAtomicMutation requested)
    {
        SyntheticAtomicEnvelope[] priorReceipts = snapshot.Audits.Where(audit => audit.Admitted.Tenant == requested.Tenant &&
            audit.Admitted.Operation == requested.Operation).Take(2).ToArray();
        if (priorReceipts.Length > 1) { return Refuse(requested, AuditUnavailable); }
        if (priorReceipts is [var prior])
        {
            if (prior.Admitted.Actor != requested.Actor || !IsAuthorized(requested, prior.Admitted.Resource)) { return Refuse(requested, OutcomeUnavailable); }
            if (!VerifyReceipt(snapshot, prior)) { return Refuse(requested, AuditUnavailable); }
            return prior.Admitted == requested with { Correlation = prior.Admitted.Correlation } ? prior.Outcome : Refuse(requested, Conflict);
        }

        // A missing envelope is not authoritative absence when any component in the tenant has no owner receipt.
        if (HasOrphanedComponents(snapshot, requested.Tenant))
        {
            return Refuse(requested, AuditUnavailable);
        }

        if (requested.DecisionSlot is not null)
        {
            SyntheticAtomicEnvelope[] dispositions = snapshot.Audits.Where(audit => audit.Admitted.Tenant == requested.Tenant &&
                audit.Admitted.DecisionSlot == requested.DecisionSlot).Take(2).ToArray();
            if (dispositions.Length > 1) { return Refuse(requested, AuditUnavailable); }
            if (dispositions is [var disposition])
            {
                if (!IsAuthorized(requested, disposition.Admitted.Resource)) { return Refuse(requested, OutcomeUnavailable); }
                return VerifyReceipt(snapshot, disposition) ? disposition.Outcome : Refuse(requested, AuditUnavailable);
            }
        }

        return null;
    }

    private static bool HasOrphanedComponents(SyntheticAtomicSnapshot snapshot, string tenant)
    {
        HashSet<string> operations = snapshot.Audits.Where(audit => audit.Admitted.Tenant == tenant)
            .Select(audit => audit.Admitted.Operation).ToHashSet(StringComparer.Ordinal);
        string prefix = tenant + "/";
        return snapshot.Events.Any(item => item.Tenant == tenant && !snapshot.Audits.Any(audit =>
                audit.Admitted.Tenant == tenant && audit.Admitted.Operation == item.Operation && audit.Admitted.Resource == item.Resource)) ||
            snapshot.Outcomes.Any(item => item.Tenant == tenant && !operations.Contains(item.Operation)) ||
            snapshot.Policies.Keys.Concat(snapshot.Approvals.Keys).Any(key =>
                key.StartsWith(prefix, StringComparison.Ordinal) && !operations.Contains(key[prefix.Length..]));
    }

    private static bool VerifyReceipt(SyntheticAtomicSnapshot snapshot, SyntheticAtomicEnvelope receipt)
    {
        SyntheticAtomicMutation mutation = receipt.Admitted;
        string key = $"{mutation.Tenant}/{mutation.Operation}";
        SyntheticAtomicTerminalOutcome[] outcomes = snapshot.Outcomes.Where(outcome => outcome.Tenant == mutation.Tenant &&
            outcome.Operation == mutation.Operation).Take(2).ToArray();
        SyntheticAtomicEvent[] events = snapshot.Events.Where(evt => evt.Tenant == mutation.Tenant &&
            evt.Operation == mutation.Operation).Take(2).ToArray();
        return receipt.HasValidDigest() &&
            receipt.Outcome.Code == Committed && receipt.Outcome.Sequence == receipt.Sequence &&
            outcomes is [var committed] && committed == receipt.Outcome &&
            events is [var effected] && effected == new SyntheticAtomicEvent(mutation.Tenant, mutation.Resource,
                mutation.Operation, mutation.From, mutation.To, receipt.Sequence, receipt.Predecessor) &&
            snapshot.Policies.TryGetValue(key, out string? policy) && policy == mutation.Policy &&
            snapshot.Approvals.TryGetValue(key, out SyntheticAtomicEvidence? approval) && approval == mutation.Approval;
    }

    private bool IsAuthorized(SyntheticAtomicMutation mutation, string resource)
        => currentAuthority?.Invoke(mutation.Tenant, mutation.Actor, resource) ?? true;

    private string StagedPath => Path.Combine(directory.FullName, "uncommitted.json");

    /// <summary>Reads all committed collections through the single visibility point, never the staging file.</summary>
    internal SyntheticAtomicSnapshot ReadCommitted()
    {
        try
        {
            using FileStream stream = new(CommittedPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            SyntheticAtomicSnapshot? snapshot = JsonSerializer.Deserialize<SyntheticAtomicSnapshot>(stream);
            return snapshot is { Events: not null, Outcomes: not null, Policies: not null, Approvals: not null, Audits: not null }
                && snapshot.Events.All(e => e is not null)
                && snapshot.Outcomes.All(outcome => outcome is not null)
                && snapshot.Audits.All(audit => audit is { Admitted: not null, Outcome: not null })
                ? snapshot
                : throw new InvalidDataException("Incomplete fixture state.");
        }
        catch (FileNotFoundException)
        {
            return new([], [], new(StringComparer.Ordinal), new(StringComparer.Ordinal), []);
        }
    }

    /// <summary>Rebuilds a consumer checkpoint from committed records for the exact tenant and resource.</summary>
    internal SyntheticAtomicEvent[] ReadAfter(string tenant, string resource, long checkpoint)
        => ReadCommitted().Events.Where(e => e.Tenant == tenant && e.Resource == resource && e.Sequence > checkpoint).ToArray();

    /// <summary>Attempts to commit one mutation. Fault observation occurs before the visibility point.</summary>
    internal SyntheticAtomicTerminalOutcome Commit(
        SyntheticAtomicMutation mutation,
        SyntheticAtomicFault fault = SyntheticAtomicFault.None,
        Action? observeStaged = null,
        Action? observeContention = null)
    {
        // Separate fixture instances and concurrent first/ETag writers contend for the same owner fence.
        using Mutex fence = new(false, "chatbot-atomic-conformance-" + directory.Name);
        bool acquired = false;
        try
        {
            try
            {
                acquired = fence.WaitOne(0);
                if (!acquired)
                {
                    observeContention?.Invoke();
                    acquired = fence.WaitOne(TimeSpan.FromSeconds(10));
                }
            }
            catch (AbandonedMutexException)
            {
                // An interrupted owner may leave a staging file, which is not read as committed state.
                acquired = true;
            }

            return acquired ? CommitFenced(mutation, fault, observeStaged) : Refuse(mutation, AuditUnavailable);
        }
        finally
        {
            if (acquired)
            {
                fence.ReleaseMutex();
            }
        }
    }

    private SyntheticAtomicTerminalOutcome CommitFenced(SyntheticAtomicMutation mutation, SyntheticAtomicFault fault, Action? observeStaged)
    {
        if (!IsComplete(mutation))
        {
            return Refuse(mutation, AuditUnavailable);
        }
        if (!IsAuthorized(mutation, mutation.Resource))
        {
            return Refuse(mutation, OutcomeUnavailable);
        }

        SyntheticAtomicSnapshot snapshot;
        try
        {
            snapshot = ReadCommitted();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return Refuse(mutation, AuditUnavailable);
        }

        SyntheticAtomicTerminalOutcome? prior = Resolve(snapshot, mutation);
        if (prior is not null) { return prior; }

        if (snapshot.Outcomes.Any(outcome => outcome.Tenant == mutation.Tenant && outcome.IdempotencyKey == mutation.IdempotencyKey))
        {
            return Refuse(mutation, Conflict);
        }

        SyntheticAtomicEvent? tail = snapshot.Events.LastOrDefault(e => e.Tenant == mutation.Tenant && e.Resource == mutation.Resource);
        SyntheticAtomicEnvelope? auditTail = snapshot.Audits.LastOrDefault(audit => audit.Admitted.Tenant == mutation.Tenant &&
            audit.Admitted.Resource == mutation.Resource);
        if ((tail is null) != (auditTail is null) || (tail is not null && auditTail is not null &&
            (tail.Sequence != auditTail.Sequence || tail.Operation != auditTail.Admitted.Operation ||
            tail.Predecessor != auditTail.Predecessor || !auditTail.HasValidDigest())))
        {
            return Refuse(mutation, AuditUnavailable);
        }

        long revision = tail?.Sequence ?? 0;
        string predecessor = auditTail?.Digest ?? Genesis;
        if (mutation.ExpectedRevision != revision || mutation.ExpectedPredecessor != predecessor || mutation.From != (tail?.To ?? "initial"))
        {
            return Refuse(mutation, Conflict);
        }

        DateTimeOffset now = utcNow();
        if (now == default || now.Offset != TimeSpan.Zero)
        {
            return Refuse(mutation, AuditUnavailable);
        }

        long sequence = revision + 1;
        string key = $"{mutation.Tenant}/{mutation.Operation}";
        try
        {
            RequireComponent(SyntheticAtomicFault.Event, fault);
            SyntheticAtomicEvent evt = new(mutation.Tenant, mutation.Resource, mutation.Operation, mutation.From, mutation.To, sequence, predecessor);
            RequireComponent(SyntheticAtomicFault.Outcome, fault);
            SyntheticAtomicTerminalOutcome outcome = new(mutation.Tenant, mutation.Operation, mutation.IdempotencyKey, mutation.Correlation, Committed, sequence, now);
            RequireComponent(SyntheticAtomicFault.Policy, fault);
            snapshot.Policies.Add(key, mutation.Policy);
            RequireComponent(SyntheticAtomicFault.Approval, fault);
            snapshot.Approvals.Add(key, mutation.Approval!);
            RequireComponent(SyntheticAtomicFault.Audit, fault);
            SyntheticAtomicEnvelope envelope = SyntheticAtomicEnvelope.Seal(mutation, sequence, predecessor, now, outcome);

            // Writer changes above exist only in the draft snapshot. Readers can observe the old
            // committed image while the entire new image is staged, but may never consume the draft.
            SyntheticAtomicSnapshot draft = snapshot with
            {
                Events = [.. snapshot.Events, evt],
                Outcomes = [.. snapshot.Outcomes, outcome],
                Audits = [.. snapshot.Audits, envelope],
            };
            using (FileStream staging = new(StagedPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(staging, draft);
                staging.Flush(flushToDisk: true);
            }

            observeStaged?.Invoke();
            RequireComponent(SyntheticAtomicFault.InterruptedCommit, fault);
            File.Move(StagedPath, CommittedPath, overwrite: true);
            return fault == SyntheticAtomicFault.LostAcknowledgement ? Refuse(mutation, OutcomeUnavailable) : outcome;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Refuse(mutation, AuditUnavailable);
        }
    }

    private static void RequireComponent(SyntheticAtomicFault component, SyntheticAtomicFault fault)
    {
        if (component == fault)
        {
            throw new IOException("Synthetic transaction interruption.");
        }
    }

    private static SyntheticAtomicTerminalOutcome Refuse(SyntheticAtomicMutation mutation, string reason)
        => new(SafePart(mutation.Tenant), SafePart(mutation.Operation), SafePart(mutation.IdempotencyKey), SafePart(mutation.Correlation), reason);

    private static string SafePart(string? value) => Safe(value) ? value! : "unavailable";

    private static bool IsComplete(SyntheticAtomicMutation mutation)
        => Safe(mutation.Tenant) && Safe(mutation.Actor) && mutation.ActorType is "human" or "system" &&
            mutation.Origin is "api" or "workflow" && mutation.Command == CommandName && Safe(mutation.Resource) &&
            mutation.Decision == "allow" && Safe(mutation.Reason) && Safe(mutation.Correlation) && Safe(mutation.Policy) &&
            IsExplicit(mutation.Approval, "no-independent-approval-required") && IsExplicit(mutation.Source, "no-external-source") &&
            Safe(mutation.Operation) && mutation.Operation != Genesis && Safe(mutation.From) && Safe(mutation.To) &&
            mutation.From != mutation.To && mutation.Redaction == "metadata_only" && mutation.ExpectedRevision >= 0 &&
            Safe(mutation.ExpectedPredecessor) && Safe(mutation.IdempotencyKey) &&
            (mutation.DecisionSlot is null || mutation.ActorType == "human" && Safe(mutation.DecisionSlot));

    private static bool IsExplicit(SyntheticAtomicEvidence? evidence, string notApplicableReason)
        => evidence is not null && (evidence.NotApplicableReason is null
            ? Safe(evidence.Reference)
            : evidence.Reference is null && evidence.NotApplicableReason == notApplicableReason);

    private static bool Safe(string? value)
        => value is { Length: > 0 and <= 128 } && value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ':');
}
