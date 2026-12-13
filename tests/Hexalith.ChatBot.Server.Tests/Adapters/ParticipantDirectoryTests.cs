using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Adapters.Parties;
using Hexalith.Parties.Client.Abstractions;

using Hexalith.Parties.Contracts.Models;
using Hexalith.Parties.Contracts.ValueObjects;
using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Adapters;

public sealed class ParticipantDirectoryTests
{
    [Fact]
    public async Task PinnedSearchAndDetailAreNeverConsultedForUniqueEmailProof()
    {
        var parties = new RecordingPartiesQueryClient();
        var lookup = new ParticipantDirectoryLookup("tenant-alpha", "source-slot", "Sender@example.test", "source-evidence", "slot-fingerprint");
        var result = await new PartiesParticipantDirectory(parties).ResolveEmailEvidenceAsync(lookup, TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ParticipantResolutionStatus.Unresolved);
        result.Resolved.ShouldBeNull();
        result.BindingProof.ShouldBeNull();
        result.Unresolved!.Reason.ShouldBe(ParticipantResolutionBlockedReason.DirectoryDegraded);
        result.Unresolved.AllowedReviewActions.ShouldNotContain(ParticipantReviewAction.CreatePending);
        (parties.SearchCount + parties.GetCount).ShouldBe(0);
    }

    [Theory]
    [InlineData("Given Family <person@example.test>")]
    [InlineData("person@example.test,other@example.test")]
    [InlineData("not-an-address")]
    [InlineData("person@example.test\r\nX-Test: injected")]
    public async Task InvalidOrUnsafeEvidenceIsContainedWithoutOwnerIo(string address)
    {
        var parties = new RecordingPartiesQueryClient();
        var result = await new PartiesParticipantDirectory(parties).ResolveEmailEvidenceAsync(
            new("tenant-alpha", "source-slot", address, "source-evidence", "slot-fingerprint"), TestContext.Current.CancellationToken);

        result.Unresolved!.Reason.ShouldBe(ParticipantResolutionBlockedReason.InvalidEvidence);
        result.Unresolved.EvidenceReference.ShouldBe("source-evidence");
        (parties.SearchCount + parties.GetCount).ShouldBe(0);
    }
    private static PagedResult<PartySearchResult> Page(
        IReadOnlyList<PartySearchResult> items,
        ProjectionFreshnessStatus status = ProjectionFreshnessStatus.Current,
        int? totalCount = null)
        => new()
        {
            Items = items,
            Page = 1,
            PageSize = 2,
            TotalCount = totalCount ?? items.Count,
            TotalPages = 1,
            Freshness = ProjectionFreshnessMetadata.Create(status),
        };

    private static PartySearchResult Search(string partyId)
        => new()
        {
            Party = new PartyIndexEntry
            {
                Id = partyId,
                Type = PartyType.Person,
                DisplayName = "Redacted",
                IsActive = true,
            },
            Matches = [],
        };

    private static PartyDetail Detail(string partyId)
        => new()
        {
            Id = partyId,
            Type = PartyType.Person,
            DisplayName = "Redacted",
            SortName = "Redacted",
            IsActive = true,
        };

    private sealed class RecordingPartiesQueryClient : IPartiesQueryClient
    {
        public string? LastQuery { get; private set; }

        public int SearchCount { get; private set; }

        public int GetCount { get; private set; }

        public PagedResult<PartySearchResult> SearchResult { get; init; } = Page([]);

        public PartyDetail Detail { get; init; } = Detail("tenant-alpha:parties:party-001");

        public Exception? SearchException { get; init; }

        public Task<PartyDetail> GetPartyAsync(
            string partyId,
            CancellationToken ct,
            Func<HttpRequestMessage, CancellationToken, ValueTask>? requestCustomizer = null)
        {
            GetCount++;
            return Task.FromResult(Detail);
        }

        public Task<PagedResult<PartyIndexEntry>> ListPartiesAsync(
            int page,
            int pageSize,
            PartyType? type,
            bool? active,
            DateTimeOffset? createdAfter,
            DateTimeOffset? createdBefore,
            DateTimeOffset? modifiedAfter,
            DateTimeOffset? modifiedBefore,
            CancellationToken ct)
            => throw new NotSupportedException();

        public Task<PagedResult<PartySearchResult>> SearchPartiesAsync(
            string query,
            int page,
            int pageSize,
            CancellationToken ct,
            string? mode = null,
            string? caseId = null,
            Func<HttpRequestMessage, CancellationToken, ValueTask>? requestCustomizer = null,
            PartyType? type = null,
            bool? active = null)
        {
            SearchCount++;
            LastQuery = query;
            if (SearchException is not null)
            {
                return Task.FromException<PagedResult<PartySearchResult>>(SearchException);
            }

            return Task.FromResult(SearchResult);
        }
    }
}
