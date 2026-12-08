using System.Collections.Concurrent;

using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Tests.Authentication;
using Hexalith.ChatBot.Tests.TrustedAuthority;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Projections;

/// <summary>Proves the real Kestrel hub's bounded wire contract and tenant membership.</summary>
public sealed class MailboxAssociationChangeHubE2ETests
{
    [Fact]
    public async Task ShouldSendOnlyBoundedTenantGroupedMetadata()
    {
        const string tenant = "tenant-alpha";
        const string otherTenant = "tenant-beta";
        const string correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken()
            .WithWebHostBuilder(builder =>
            {
                ChatBotSignedBearerFixture.Configure(builder);
                _ = builder.UseSetting("ChatBot:ProjectionChangeNotifications:Enabled", "true");
            });
        factory.UseKestrel(0);
        using HttpClient client = factory.CreateClient();
        await using HubConnection owner = Connect(client.BaseAddress!, tenant);
        await using HubConnection other = Connect(client.BaseAddress!, otherTenant);
        ConcurrentQueue<string> otherSignals = new();
        TaskCompletionSource<Dictionary<string, string>> ownerSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource otherSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable ownerRegistration = owner.On<string, string, string?, Dictionary<string, string>>(
            MailboxAssociationProjectionChange.DetailMethod, (type, tenantId, scope, metadata) =>
            {
                if (type == MailboxAssociationProjectionChange.ProjectionType && tenantId == tenant && scope is null)
                {
                    _ = ownerSignal.TrySetResult(metadata);
                }
            });
        using IDisposable otherRegistration = other.On<string, string, string?, Dictionary<string, string>>(
            MailboxAssociationProjectionChange.DetailMethod, (_, tenantId, _, metadata) =>
            {
                otherSignals.Enqueue(tenantId);
                if (tenantId == otherTenant && metadata.Count == 1 && metadata["sourceVersion"] == "8")
                {
                    _ = otherSignal.TrySetResult();
                }
            });

        await owner.StartAsync(cancellationToken);
        await other.StartAsync(cancellationToken);
        HubException denial = await Should.ThrowAsync<HubException>(() => other.InvokeAsync(
            "JoinGroup", MailboxAssociationProjectionChange.ProjectionType, tenant, cancellationToken));
        denial.Message.ShouldContain("tenant-forbidden");
        await owner.InvokeAsync("JoinGroup", MailboxAssociationProjectionChange.ProjectionType, tenant, cancellationToken);
        await other.InvokeAsync("JoinGroup", MailboxAssociationProjectionChange.ProjectionType, otherTenant, cancellationToken);

        IMailboxAssociationChangePublisher publisher = factory.Services.GetRequiredService<IMailboxAssociationChangePublisher>();
        await publisher.PublishChangedAsync(tenant, 7, correlation, cancellationToken);
        await publisher.PublishChangedAsync(otherTenant, 8, "private-message-input@example.test", cancellationToken);
        Dictionary<string, string> payload = await ownerSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
        payload.Count.ShouldBe(2);
        payload["sourceVersion"].ShouldBe("7");
        payload["correlationId"].ShouldBe(correlation);
        await otherSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
        otherSignals.ShouldBe([otherTenant]);
    }

    private static HubConnection Connect(Uri baseAddress, string tenantId)
        => new HubConnectionBuilder().WithUrl(
            new Uri(baseAddress, MailboxAssociationProjectionChange.HubPath),
            options => options.AccessTokenProvider = () => Task.FromResult<string?>(ChatBotSignedBearerFixture.CreateToken(tenantId)))
            .Build();
}
