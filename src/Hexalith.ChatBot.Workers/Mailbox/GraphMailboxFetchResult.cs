namespace Hexalith.ChatBot.Workers.Mailbox;

public sealed record GraphMailboxFetchResult(
    GraphMailboxFetchResultKind Kind,
    GraphMailboxMessage? Message,
    string ReasonCode,
    TimeSpan? RetryAfter = null)
{
    public static GraphMailboxFetchResult Found(GraphMailboxMessage message)
        => new(GraphMailboxFetchResultKind.Found, message, "found");

    public static GraphMailboxFetchResult RetryableFailure(string reasonCode, TimeSpan? retryAfter = null)
        => new(GraphMailboxFetchResultKind.RetryableFailure, null, reasonCode, retryAfter);

    public static GraphMailboxFetchResult PermissionRevoked()
        => new(GraphMailboxFetchResultKind.PermissionRevoked, null, "graph_permission_revoked");

    /// <summary>Creates a retryable result when Microsoft Graph throttles requests, honoring optional Retry-After.</summary>
    public static GraphMailboxFetchResult Throttled(TimeSpan? retryAfter = null)
        => RetryableFailure("graph_throttled", retryAfter);

    /// <summary>Creates a retryable result when the Graph token expired.</summary>
    public static GraphMailboxFetchResult TokenExpired()
        => RetryableFailure("graph_token_expired");

    /// <summary>Creates a retryable result when Graph returned partial access.</summary>
    public static GraphMailboxFetchResult PartialAccess()
        => RetryableFailure("graph_partial_access");

    /// <summary>Creates a retryable result when Graph delivery is delayed or replayed.</summary>
    public static GraphMailboxFetchResult DelayedDelivery()
        => RetryableFailure("graph_delayed_delivery");

    /// <summary>Creates a retryable result when the Graph subscription expired.</summary>
    public static GraphMailboxFetchResult SubscriptionExpired()
        => RetryableFailure("graph_subscription_expired");

    /// <summary>Creates a terminal permission-drift result when Graph permissions diverge from tenant policy.</summary>
    public static GraphMailboxFetchResult PermissionDrift()
        => new(GraphMailboxFetchResultKind.PermissionRevoked, null, "graph_permission_drift");

    /// <summary>Creates a retryable dependency-outage result.</summary>
    public static GraphMailboxFetchResult DependencyOutage()
        => RetryableFailure("dependency_degraded");

    /// <summary>Creates a retryable lease-expiry result.</summary>
    public static GraphMailboxFetchResult LeaseExpired()
        => RetryableFailure("workflow_lease_expired");

    /// <summary>Creates a poison-work result routed to tenant/mailbox-partitioned quarantine.</summary>
    public static GraphMailboxFetchResult PoisonWork()
        => RetryableFailure("workflow_poison_quarantined");
}
