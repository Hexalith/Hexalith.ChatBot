using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association.Scoring;

using Shouldly;

using Generated = Hexalith.Projects.Client.Generated;

namespace Hexalith.ChatBot.Server.Tests.Adapters.Projects;

public sealed class ProjectsProjectDirectoryTests
{
    private const string Tenant = "tenant-a";

    [Fact]
    public async Task AuthorizesActiveExplicitProjectAsCandidateWithSignals()
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: _ => ActiveProject("project-1", "Acme Roadmap")));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request([Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-1")]), TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeTrue();
        ProjectAssociationCandidateEvidence candidate = result.Candidates.ShouldHaveSingleItem();
        candidate.ProjectId.ShouldBe("project-1");
        candidate.DisplayName.ShouldBe("Acme Roadmap");
        candidate.Signals.ShouldHaveSingleItem().SignalClass.ShouldBe(AssociationSignalClass.ExplicitProjectIdentifier);
        result.Exclusions.ShouldBeEmpty();
    }

    [Fact]
    public async Task DiscardsUnknownExplicitProjectWithoutAnExclusion()
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: _ => throw ApiException(404)));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request([Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-gone")]), TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeTrue();
        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldBeEmpty();
    }

    [Fact]
    public async Task ExcludesArchivedProject()
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: _ => new Generated.Project
            {
                ProjectId = "project-archived",
                Name = "Old",
                LifecycleState = Generated.ProjectLifecycleState.Archived,
                Freshness = Trusted(),
            }));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request([Signal(AssociationSignalClass.MailboxRoutingRule, "project-archived")]), TestContext.Current.CancellationToken);

        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldHaveSingleItem().State.ShouldBe(AssociationExclusionState.Archived);
    }

    [Fact]
    public async Task ExcludesStaleProjection()
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: _ => new Generated.Project
            {
                ProjectId = "project-stale",
                Name = "Pending",
                LifecycleState = Generated.ProjectLifecycleState.Active,
                Freshness = new Generated.FreshnessMetadata { Stale = true, TrustState = Generated.ProjectionTrustState.Stale },
            }));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request([Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-stale")]), TestContext.Current.CancellationToken);

        result.Candidates.ShouldBeEmpty();
        AssociationExclusion exclusion = result.Exclusions.ShouldHaveSingleItem();
        exclusion.State.ShouldBe(AssociationExclusionState.Stale);
        exclusion.ReasonCode.ShouldBe(AssociationReasonCode.AuthorizationEvidenceUnavailable);
    }

    [Fact]
    public async Task SuppressesUnauthorizedProjectWithoutLeakingName()
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: _ => throw ApiException(403)));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request([Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-unauthorized")]), TestContext.Current.CancellationToken);

        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldBeEmpty();

        string serialized = System.Text.Json.JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("project-unauthorized", Case.Sensitive);
    }

    [Fact]
    public async Task ExcludesCrossTenantProjectWithoutQueryingProjects()
    {
        var client = new FakeProjectsClient(getProject: _ => throw new ShouldAssertException("Projects must not be queried for a foreign-tenant id"));
        var directory = new ProjectsProjectDirectory(client);

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request([Signal(AssociationSignalClass.ExplicitProjectIdentifier, "tenant-b:project-9")]), TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeTrue();
        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldBeEmpty();
    }

    [Fact]
    public async Task ResolvesConversationThreadSignalToAuthorizedCandidate()
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            resolve: _ => new Generated.ProjectResolution
            {
                Result = Generated.ResolutionResult.SingleCandidate,
                Candidates = [Candidate("project-thread", "Thread Project")],
                Excluded = [],
            }));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request(
                [Signal(AssociationSignalClass.ConversationThreadIdentifier, "project-thread")],
                conversationId: "conversation-7"), TestContext.Current.CancellationToken);

        ProjectAssociationCandidateEvidence candidate = result.Candidates.ShouldHaveSingleItem();
        candidate.ProjectId.ShouldBe("project-thread");
        candidate.DisplayName.ShouldBe("Thread Project");
        candidate.Signals.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreservesOwnerAmbiguityAfterKeepingOnlyExactAuthorizedRows(bool nominatedThread)
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: _ => ActiveProject("project-1", "Roadmap"),
            resolve: _ => new Generated.ProjectResolution
            {
                Result = Generated.ResolutionResult.MultipleCandidates,
                Candidates = [Candidate("project-1", "Roadmap"), Candidate("unrequested-project", "Hidden Name")],
                Excluded = [Exclusion("tenant-b:foreign-project", Generated.ResolutionExclusionReferenceState.Unauthorized)],
            }));
        AssociationSignalClass signalClass = nominatedThread
            ? AssociationSignalClass.ConversationThreadIdentifier : AssociationSignalClass.MailboxRoutingRule;
        ProjectDirectoryAssociationRequest request = Request([Signal(signalClass, "project-1")]) with
        {
            CheckConversationAmbiguity = true,
        };

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(request, TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeTrue();
        result.ConversationAmbiguous.ShouldBeTrue();
        result.OwnerConversationAmbiguous.ShouldBe(true);
        result.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-1");
        result.Exclusions.ShouldBeEmpty();
        string serialized = System.Text.Json.JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("unrequested-project", Case.Sensitive);
        serialized.ShouldNotContain("Hidden Name", Case.Sensitive);
        serialized.ShouldNotContain("foreign-project", Case.Sensitive);
    }

    [Fact]
    public async Task RuleOnlyLookupDetectsConversationReassignmentWithoutReturningTheOtherProject()
    {
        string linked = "project-1";
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: key => ActiveProject(key, "Roadmap"),
            resolve: _ => new Generated.ProjectResolution
            {
                Result = Generated.ResolutionResult.SingleCandidate,
                Candidates = [Candidate(linked, "Private name")],
            }));
        var request = Request([Signal(AssociationSignalClass.MailboxRoutingRule, "project-1")]) with
        {
            CheckConversationAmbiguity = true,
        };
        var first = await directory.FindAuthorizedCandidatesAsync(request, TestContext.Current.CancellationToken);
        first.ConversationAmbiguous.ShouldBeFalse();

        linked = "project-2";
        var second = await directory.FindAuthorizedCandidatesAsync(request, TestContext.Current.CancellationToken);
        second.ConversationAmbiguous.ShouldBeTrue();
        second.OwnerConversationAmbiguous.ShouldBe(false);
        second.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-1");
        string serialized = System.Text.Json.JsonSerializer.Serialize(second);
        serialized.ShouldNotContain(linked);
        serialized.ShouldNotContain("Private name");
    }

    [Fact]
    public async Task SurfacesAmbiguousConversationExclusion()
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            resolve: _ => new Generated.ProjectResolution
            {
                Result = Generated.ResolutionResult.NoMatch,
                Candidates = [],
                Excluded = [Exclusion("project-thread", Generated.ResolutionExclusionReferenceState.Ambiguous)],
            }));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request(
                [Signal(AssociationSignalClass.ConversationThreadIdentifier, "project-thread")],
                conversationId: "conversation-7"), TestContext.Current.CancellationToken);

        result.Candidates.ShouldBeEmpty();
        AssociationExclusion exclusion = result.Exclusions.ShouldHaveSingleItem();
        exclusion.State.ShouldBe(AssociationExclusionState.Ambiguous);
        exclusion.ReasonCode.ShouldBe(AssociationReasonCode.MultipleAuthorizedCandidates);
    }

    [Fact]
    public async Task FailsClosedWhenProjectsTransportUnavailable()
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: _ => throw ApiException(503)));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request([Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-1")]), TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeFalse();
        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReturnsAvailableWithoutCandidatesWhenNoProjectIsClaimed()
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient());

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            new ProjectDirectoryAssociationRequest(Tenant, string.Empty, null, [], "corr-1"), TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeTrue();
        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldBeEmpty();
    }

    [Fact]
    public async Task DropsMismatchedDirectResponsesAndUnrequestedConversationRows()
    {
        var client = new FakeProjectsClient(
            getProject: _ => ActiveProject("project-other", "Other Project"),
            resolve: _ => new Generated.ProjectResolution
            {
                Candidates = [Candidate("project-other", "Other Project"), Candidate("tenant-b:project-2", "Foreign Project")],
                Excluded = [Exclusion("project-other", Generated.ResolutionExclusionReferenceState.Unauthorized)],
            });
        var directory = new ProjectsProjectDirectory(client);

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(Request(
            [
                Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-1"),
                Signal(AssociationSignalClass.ConversationThreadIdentifier, "project-2"),
            ]), TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeTrue();
        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldBeEmpty();
    }

    [Fact]
    public async Task DoesNotTreatDirectAuthorizationAsConversationEvidence()
    {
        var client = new FakeProjectsClient(
            getProject: _ => ActiveProject("project-1", "Roadmap"),
            resolve: _ => new Generated.ProjectResolution
            {
                Candidates = [Candidate("project-other", "Other Project")],
            });
        var directory = new ProjectsProjectDirectory(client);

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(Request(
            [
                Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-1"),
                Signal(AssociationSignalClass.ConversationThreadIdentifier, "project-1"),
            ]), TestContext.Current.CancellationToken);

        result.Candidates.ShouldHaveSingleItem().Signals.ShouldHaveSingleItem()
            .SignalClass.ShouldBe(AssociationSignalClass.ExplicitProjectIdentifier);
    }

    [Fact]
    public async Task MetadataOnlyConversationMatchDoesNotAuthorizeThreadEvidence()
    {
        Generated.ResolutionCandidate metadataMatch = Candidate("project-1", "Roadmap");
        metadataMatch.ReasonCodes = [Generated.ReasonCodes.MetadataMatched];
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            resolve: _ => new Generated.ProjectResolution { Result = Generated.ResolutionResult.SingleCandidate, Candidates = [metadataMatch] }));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(Request(
            [Signal(AssociationSignalClass.ConversationThreadIdentifier, "project-1")]),
            TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeTrue();
        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoMatchTreatsOnlyAnExactConversationLinkedRowAsAConflict(bool exactMatch)
    {
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            resolve: _ => new Generated.ProjectResolution
            {
                Result = Generated.ResolutionResult.NoMatch,
                Candidates = exactMatch
                    ? [Candidate("project-1", "Roadmap"), Candidate("tenant-b:project-2", "Foreign")]
                    : [Candidate("project-other", "Unrequested"), Candidate("tenant-b:project-2", "Foreign")],
            }));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(Request(
            [Signal(AssociationSignalClass.ConversationThreadIdentifier, "project-1")]),
            TestContext.Current.CancellationToken);

        result.Candidates.ShouldBeEmpty();
        if (exactMatch)
        {
            AssociationExclusion conflict = result.Exclusions.ShouldHaveSingleItem();
            conflict.State.ShouldBe(AssociationExclusionState.Conflict);
            conflict.ProjectId.ShouldBe("project-1");
        }
        else
        {
            result.Exclusions.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task ExactActiveProjectWithUnavailableFreshnessReturnsOnlyGenericUnavailability()
    {
        Generated.Project unavailable = ActiveProject("project-2", "Unavailable Project");
        unavailable.Freshness.TrustState = Generated.ProjectionTrustState.Unavailable;
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: key => key == unavailable.ProjectId ? unavailable : ActiveProject(key, "Roadmap")));

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(Request(
            [
                Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-1"),
                Signal(AssociationSignalClass.MailboxRoutingRule, unavailable.ProjectId) with { RequiredForAutoAssociation = false },
            ]), TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeFalse();
        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldBeEmpty();
    }

    [Fact]
    public async Task CallerCancellationDuringProjectsLookupPropagates()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: _ =>
            {
                caller.Cancel();
                throw new OperationCanceledException(caller.Token);
            }));

        await Should.ThrowAsync<OperationCanceledException>(() => directory.FindAuthorizedCandidatesAsync(
            Request([Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-1")]), caller.Token).AsTask());
    }

    [Fact]
    public async Task UnavailableDirectoryDiscardsUnverifiedReferences()
    {
        var directory = new UnavailableProjectDirectory();
        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(
            Request([Signal(AssociationSignalClass.ExplicitProjectIdentifier, "project-1")]), TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeFalse();
        result.Candidates.ShouldBeEmpty();
        result.Exclusions.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("null-list")]
    [InlineData("multiple")]
    [InlineData("blank-project")]
    public async Task MalformedSingleCandidateSetsOwnerConversationAmbiguous(string shape)
    {
        Generated.ProjectResolution resolution = shape switch
        {
            "empty" => new() { Result = Generated.ResolutionResult.SingleCandidate, Candidates = [] },
            "null-list" => new() { Result = Generated.ResolutionResult.SingleCandidate, Candidates = null! },
            "multiple" => new()
            {
                Result = Generated.ResolutionResult.SingleCandidate,
                Candidates = [Candidate("project-1", "One"), Candidate("project-2", "Two")],
            },
            _ => new()
            {
                Result = Generated.ResolutionResult.SingleCandidate,
                Candidates = [Candidate("   ", "Blank")],
            },
        };
        var directory = new ProjectsProjectDirectory(new FakeProjectsClient(
            getProject: key => ActiveProject(key, "Roadmap"),
            resolve: _ => resolution));
        var request = Request([Signal(AssociationSignalClass.MailboxRoutingRule, "project-1")]) with
        {
            CheckConversationAmbiguity = true,
        };

        ProjectDirectoryAssociationResult result = await directory.FindAuthorizedCandidatesAsync(request, TestContext.Current.CancellationToken);

        result.IsAvailable.ShouldBeTrue();
        result.OwnerConversationAmbiguous.ShouldBe(true);
        result.ConversationAmbiguous.ShouldBeTrue();
    }

    private static ProjectDirectoryAssociationRequest Request(
        IReadOnlyList<AssociationDeterministicSignal> signals,
        string conversationId = "conversation-default")
        => new(Tenant, conversationId, null, signals, "corr-1");

    private static AssociationDeterministicSignal Signal(AssociationSignalClass signalClass, string projectId)
        => new(signalClass, projectId, $"mailbox:{projectId}", $"fingerprint:{projectId}", 0.9, RequiredForAutoAssociation: true);

    private static Generated.Project ActiveProject(string projectId, string name)
        => new()
        {
            ProjectId = projectId,
            Name = name,
            LifecycleState = Generated.ProjectLifecycleState.Active,
            Freshness = Trusted(),
        };

    private static Generated.FreshnessMetadata Trusted()
        => new() { Stale = false, TrustState = Generated.ProjectionTrustState.Trusted };

    private static Generated.ResolutionCandidate Candidate(string projectId, string displayName)
        => new()
        {
            ProjectId = projectId,
            DisplayName = displayName,
            ReasonCodes = [Generated.ReasonCodes.ConversationLinked],
            Rank = 1,
            Score = 100,
        };

    private static Generated.ResolutionExclusion Exclusion(string projectId, Generated.ResolutionExclusionReferenceState state)
        => new()
        {
            ProjectId = projectId,
            ReferenceState = state,
        };

    private static Generated.HexalithProjectsApiException ApiException(int statusCode)
        => new("projects-error", statusCode, response: string.Empty, headers: null!, innerException: null!);

    private sealed class FakeProjectsClient(
        Func<string, Generated.Project>? getProject = null,
        Func<string, Generated.ProjectResolution>? resolve = null)
        : Generated.Client(new HttpClient { BaseAddress = new Uri("https://projects.invalid") })
    {
        public override Task<Generated.Project> GetProjectAsync(
            string? projectId,
            string? x_Correlation_Id,
            Generated.ReadConsistencyClass? x_Hexalith_Freshness,
            bool? inspectDescriptiveMetadata,
            CancellationToken cancellationToken)
        {
            inspectDescriptiveMetadata.ShouldBe(true);
            return getProject is null
                ? throw new InvalidOperationException("GetProjectAsync was not expected.")
                : Task.FromResult(getProject(projectId ?? throw new ArgumentNullException(nameof(projectId))));
        }

        public override Task<Generated.ProjectResolution> ResolveProjectFromConversationAsync(
            string conversationId,
            bool? includeArchived,
            string x_Correlation_Id,
            Generated.ReadConsistencyClass? x_Hexalith_Freshness,
            CancellationToken cancellationToken)
            => resolve is null
                ? throw new InvalidOperationException("ResolveProjectFromConversationAsync was not expected.")
                : Task.FromResult(resolve(conversationId));
    }
}
