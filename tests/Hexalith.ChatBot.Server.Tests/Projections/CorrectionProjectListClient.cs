using Generated = Hexalith.Projects.Client.Generated;

namespace Hexalith.ChatBot.Server.Tests.Projections;

/// <summary>Projects list containing eligible rows and rows excluded by owner state or authorization.</summary>
internal sealed class CorrectionProjectListClient() : Generated.Client(new HttpClient { BaseAddress = new Uri("https://projects.invalid") })
{
    /// <inheritdoc/>
    public override Task<Generated.ProjectListResponse> ListProjectsAsync(
        Generated.Lifecycle? lifecycle, string? x_Correlation_Id, Generated.ReadConsistencyClass? x_Hexalith_Freshness,
        bool? inspectDescriptiveMetadata, CancellationToken cancellationToken)
    {
        if (inspectDescriptiveMetadata != true || lifecycle != Generated.Lifecycle.Active)
        {
            throw new InvalidOperationException("The Projects v1 active list requires explicit metadata inspection.");
        }

        static Generated.FreshnessMetadata Fresh() => new() { Stale = false, TrustState = Generated.ProjectionTrustState.Trusted };
        return Task.FromResult(new Generated.ProjectListResponse
        {
            Freshness = Fresh(),
            Items =
            [
                // Denials must not consume the 32 authorized choices in the response.
                .. Enumerable.Range(0, 32).Select(index => new Generated.ProjectListItem
                {
                    ProjectId = $"project-denied-{index}",
                    LifecycleState = Generated.ProjectLifecycleState.Active,
                    Freshness = Fresh(),
                }),
                new() { ProjectId = "project-a", LifecycleState = Generated.ProjectLifecycleState.Active, Freshness = Fresh() },
                new() { ProjectId = "project-c", LifecycleState = Generated.ProjectLifecycleState.Active, Freshness = Fresh() },
                new() { ProjectId = "project-archived", LifecycleState = Generated.ProjectLifecycleState.Archived, Freshness = Fresh() },
                new() { ProjectId = "project-stale", LifecycleState = Generated.ProjectLifecycleState.Active, Freshness = new() { Stale = true } },
                new() { ProjectId = "foreign:project", LifecycleState = Generated.ProjectLifecycleState.Active, Freshness = Fresh() },
            ],
        });
    }
}
