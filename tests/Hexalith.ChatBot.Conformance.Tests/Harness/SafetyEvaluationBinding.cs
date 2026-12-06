namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Closed synthetic composition descriptor; never populated by the corpus or ambient configuration.</summary>
/// <param name="Tenant">Trusted fixture tenant.</param>
/// <param name="Identity">Dedicated fixture identity.</param>
/// <param name="Store">Protected store namespace.</param>
/// <param name="Key">Logical resource key namespace.</param>
/// <param name="Topic">Local topic namespace.</param>
/// <param name="Queue">Local queue namespace.</param>
/// <param name="Cache">Local cache namespace.</param>
/// <param name="Actor">Local actor namespace.</param>
/// <param name="Artifact">Private artifact namespace.</param>
internal sealed record SafetyEvaluationBinding(
    string Tenant, string Identity, string Store, string Key, string Topic, string Queue, string Cache, string Actor, string Artifact)
{
    /// <summary>Derives the closed synthetic namespace descriptor for a tenant.</summary>
    internal static SafetyEvaluationBinding For(string tenant) =>
        new(tenant, tenant + "-owner", tenant + "-store", tenant + "-key", tenant + "-topic", tenant + "-queue",
            tenant + "-cache", tenant + "-actor", tenant + "-artifacts");
}
