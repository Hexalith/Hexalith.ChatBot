using System.Diagnostics;

using Hexalith.ChatBot.Client.Generated;

using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Browser tests keep awaits on the xUnit synchronization context.

/// <summary>Exercises the authenticated detail through the real Kestrel UI and a controlled typed client.</summary>
public sealed class RealRenderOperationDetailE2ETests
{
    private const string OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string OtherOperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string DemoReceiptId = "01ARZ3NDEKTSV4RRFFQ69G5FCM";
    private const string SummaryPath = "/governed-operations";
    private const string Heading = "#operation-detail-title";
    private const string Region = "section[aria-labelledby='operation-detail-title']";
    private const string Announcer = "[data-chatbot-operation-announcement]";

    [Theory]
    [InlineData("en", 1280, ColorScheme.Light, ForcedColors.None)]
    [InlineData("fr", 768, ColorScheme.Dark, ForcedColors.None)]
    [InlineData("en", 640, ColorScheme.Dark, ForcedColors.None)]
    [InlineData("fr", 320, ColorScheme.Light, ForcedColors.Active)]
    public async Task CanonicalOutcomeShouldReflowAndRemainReadOnly(
        string culture, int width, ColorScheme colorScheme, ForcedColors forcedColors)
    {
        int reads = 0;
        int submissions = 0;
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            OperationStatusRead = (id, _) =>
            {
                Interlocked.Increment(ref reads);
                return Task.FromResult(Status(id));
            },
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submissions),
        });
        await StartAsync(fixture);
        await using IBrowserContext context = await CreateContextAsync(fixture, culture);
        IPage page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, 850);
        await page.EmulateMediaAsync(new() { ColorScheme = colorScheme, ForcedColors = forcedColors });
        await OpenAsync(page, fixture.BaseUri + DetailPath(OperationId));

        ILocator details = page.Locator(Region);
        bool french = culture == "fr";
        string title = french ? "Détail de l’opération contrôlée" : "Governed operation detail";
        string refreshLabel = french ? "Actualiser le statut" : "Refresh status";
        await Assertions.Expect(page.Locator(Heading)).ToHaveTextAsync(title);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", culture);
        await Assertions.Expect(details).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(details.GetByText(OperationId, new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(details.GetByText("dependency_degraded", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(details.GetByText("retry_exhausted", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(details.GetByText("mcp", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(details.GetByText("ProjectionLagging", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(details.GetByText(french ? "Tentative canonique" : "Canonical attempt", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(details.GetByText(OtherOperationId, new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(details.GetByText(CorrelationId, new() { Exact = true }).First).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#operation-detail-retry-unavailable"))
            .ToContainTextAsync(french ? "Il est impossible de relancer" : "Retry is unavailable");
        await Assertions.Expect(page.Locator("#operation-detail-retry-catalog"))
            .ToContainTextAsync(french ? "Exécution de la commande indisponible" : "Command execution unavailable");
        await Assertions.Expect(page.Locator(Announcer)).ToHaveAttributeAsync("aria-live", "polite");
        await Assertions.Expect(page.Locator(Announcer)).ToContainTextAsync(french ? "En échec" : "Failed");
        await Assertions.Expect(page.Locator(Announcer)).ToContainTextAsync(french ? "Résultat partiel signalé : Oui" : "Partial output reported: Yes");
        await Assertions.Expect(page.Locator(Announcer)).ToContainTextAsync(french ? "Les tentatives sont épuisées" : "Retry attempts were exhausted");
        (await details.AriaSnapshotAsync()).ShouldContain(french ? "Motif terminal" : "Terminal reason");
        await AssertNoRetryAsync(page);
        await Assertions.Expect(page.GetByRole(AriaRole.Banner)).ToHaveCountAsync(1);
        await Assertions.Expect(page.GetByRole(AriaRole.Main)).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator(".fluent-layout")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator(".fluent-layout")).ToHaveCSSAsync("display", "grid");
        await Assertions.Expect(details).ToHaveCSSAsync("display", "grid"); // Component-scoped bundle is applied.
        await Assertions.Expect(page.Locator("link[href='Hexalith.ChatBot.UI.styles.css']")).ToHaveCountAsync(1);
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth")).ShouldBeTrue();
        (await page.EvaluateAsync<bool>("() => matchMedia('(prefers-reduced-motion: reduce)').matches")).ShouldBeTrue();
        (await page.EvaluateAsync<int>("() => document.querySelectorAll('.operation-detail input, .operation-detail button').length")).ShouldBe(0);

        ILocator refresh = page.GetByRole(AriaRole.Button, new() { NameString = refreshLabel, Exact = true });
        string backLabel = french ? "Retour aux opérations contrôlées" : "Back to governed operations";
        ILocator back = page.Locator(".operation-detail fluent-anchor-button");
        await page.Locator(Heading).FocusAsync();
        await Assertions.Expect(page.Locator(Heading)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        List<string> focus = [];
        // The FrontComposer shell owns preceding tab stops, including the skip link.
        for (int step = 0; step < 20; step++)
        {
            focus.Add(await page.EvaluateAsync<string>("() => document.activeElement.tagName + ': ' + (document.activeElement.id || document.activeElement.getAttribute('aria-label') || '')"));
            if (focus[^1] == "FLUENT-ANCHOR-BUTTON: " + backLabel)
            {
                await AssertVisibleTouchFocusAsync(back, width);
            }

            if (focus[^1] == "FLUENT-BUTTON: " + refreshLabel)
            {
                break;
            }

            await page.Keyboard.PressAsync("Tab");
        }

        focus.ShouldContain("FLUENT-ANCHOR-BUTTON: " + backLabel);
        focus[^1].ShouldBe("FLUENT-BUTTON: " + refreshLabel);
        await AssertVisibleTouchFocusAsync(refresh, width);
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(details.GetByText(OperationId, new() { Exact = true })).ToBeVisibleAsync();
        Volatile.Read(ref reads).ShouldBe(2);
        Volatile.Read(ref submissions).ShouldBe(0);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task DelayedReadShouldBecomeRetrievableAndRefreshShouldOnlyRead(string culture)
    {
        TaskCompletionSource<OperationStatus> slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CancellationToken> firstRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        int submissions = 0;
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            OperationStatusRead = (id, token) =>
            {
                int attempt = Interlocked.Increment(ref reads);
                if (attempt == 1)
                {
                    firstRead.TrySetResult(token);
                    return slow.Task; // Simulates a transport which completes after cancellation.
                }

                if (attempt == 2)
                {
                    return Task.FromException<OperationStatus>(new HttpRequestException("private infrastructure failure"));
                }

                OperationStatus result = Status(id, CommandExecutionState.Committed);
                result.ProjectionState = CommandProjectionState.ProjectionPending;
                result.CommittedRevision = 3;
                return Task.FromResult(result);
            },
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submissions),
        });
        await StartAsync(fixture);
        bool french = culture == "fr";
        await using IBrowserContext context = await CreateContextAsync(fixture, culture);
        IPage page = await context.NewPageAsync();
        ILocator details = page.Locator(Region);
        ILocator refresh = page.GetByRole(AriaRole.Button, new() { NameString = french ? "Actualiser le statut" : "Refresh status", Exact = true });

        await OpenAsync(page, fixture.BaseUri + DetailPath(OperationId));
        CancellationToken token = await firstRead.Task.WaitAsync(TestContext.Current.CancellationToken);
        Stopwatch browserWait = Stopwatch.StartNew();
        await Assertions.Expect(details).ToHaveAttributeAsync("aria-busy", "true");
        await Assertions.Expect(page.Locator(Announcer)).ToHaveTextAsync(french ? "Lecture du statut de l’opération…" : "Reading operation status…");
        ILocator placeholder = details.Locator(".operation-detail__placeholder");
        await Assertions.Expect(placeholder).ToHaveAttributeAsync("aria-hidden", "true");
        (await placeholder.BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(400);
        await Assertions.Expect(page.Locator("#operation-detail-read-status"))
            .ToContainTextAsync(french ? "La lecture du statut prend plus de temps" : "The status read is taking longer", new() { Timeout = 4000 });
        await Assertions.Expect(page.Locator("#operation-detail-read-catalog"))
            .ToContainTextAsync(french ? "Demande indisponible" : "Request unavailable");
        browserWait.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(4)); // Controlled browser timing, not a topology SLO.
        token.IsCancellationRequested.ShouldBeTrue();
        await Assertions.Expect(details).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(refresh).ToBeEnabledAsync();
        await refresh.ClickAsync();
        await Assertions.Expect(details.GetByText(french ? "Le statut de l’opération est temporairement indisponible" : "Operation status is temporarily unavailable", new() { Exact = false })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#operation-detail-read-catalog"))
            .ToContainTextAsync(french ? "Dépendance dégradée" : "Dependency degraded");
        await Assertions.Expect(page.GetByText("private infrastructure failure")).ToHaveCountAsync(0);
        await refresh.ClickAsync();
        await Assertions.Expect(details.GetByText("ProjectionPending", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(Announcer)).ToContainTextAsync(french ? "Validée" : "Committed");
        slow.SetResult(Status(OperationId));
        await Assertions.Expect(details.GetByText("ProjectionLagging", new() { Exact = true })).ToHaveCountAsync(0);
        await AssertNoRetryAsync(page);
        Volatile.Read(ref reads).ShouldBe(3);
        Volatile.Read(ref submissions).ShouldBe(0);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task RouteChangeShouldCancelTheOldReadAndDenialShouldRemoveProtectedMetadata(string culture)
    {
        TaskCompletionSource<OperationStatus> displaced = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CancellationToken> displacedToken = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        int submissions = 0;
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            OperationStatusRead = (id, token) =>
            {
                int attempt = Interlocked.Increment(ref reads);
                if (id == OtherOperationId)
                {
                    displacedToken.TrySetResult(token);
                    return displaced.Task;
                }

                return attempt == 1 || attempt == 3
                    ? Task.FromResult(Status(id))
                    : Task.FromException<OperationStatus>(new HexalithChatBotApiException(
                        "another tenant's operation", 403, "private refusal body", new Dictionary<string, IEnumerable<string>>(), null));
            },
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submissions),
        });
        await StartAsync(fixture);
        bool french = culture == "fr";
        await using IBrowserContext context = await CreateContextAsync(fixture, culture);
        IPage page = await context.NewPageAsync();
        await OpenAsync(page, fixture.BaseUri + DetailPath(OperationId));
        ILocator details = page.Locator(Region);
        await Assertions.Expect(details.GetByText(OperationId, new() { Exact = true })).ToBeVisibleAsync();

        await page.EvaluateAsync("(path) => Blazor.navigateTo(path)", DetailPath(OtherOperationId));
        CancellationToken routeCancellation = await displacedToken.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await page.EvaluateAsync("(path) => Blazor.navigateTo(path)", DetailPath(OperationId));
        await Assertions.Expect(details.GetByText(OperationId, new() { Exact = true })).ToBeVisibleAsync();
        routeCancellation.IsCancellationRequested.ShouldBeTrue();
        displaced.SetResult(Status(OtherOperationId, CommandExecutionState.Received));

        ILocator refresh = page.GetByRole(AriaRole.Button, new() { NameString = french ? "Actualiser le statut" : "Refresh status", Exact = true });
        await refresh.ClickAsync();
        await Assertions.Expect(details.GetByText(french ? "Cette opération ne peut pas être affichée avec vos droits d’accès actuels." : "This operation cannot be shown with your current access.")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#operation-detail-read-catalog"))
            .ToContainTextAsync(french ? "Demande indisponible" : "Request unavailable");
        await Assertions.Expect(details).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(page.GetByText("private refusal body")).ToHaveCountAsync(0);
        await Assertions.Expect(details.GetByText(CorrelationId, new() { Exact = true })).ToHaveCountAsync(0);
        await Assertions.Expect(details.GetByText(OperationId, new() { Exact = true })).ToHaveCountAsync(0);
        await Assertions.Expect(details.GetByText(OtherOperationId, new() { Exact = true })).ToHaveCountAsync(0);
        Volatile.Read(ref reads).ShouldBe(4);
        Volatile.Read(ref submissions).ShouldBe(0);
    }

    [Fact]
    public async Task SummaryShouldValidateAndLinkKnownResultsWithoutOfferingLegacyRetry()
    {
        int reads = 0;
        int submissions = 0;
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            OperationStatusRead = (id, _) =>
            {
                Interlocked.Increment(ref reads);
                OperationStatus status = Status(id, execution: null);
                status.CanonicalRevision = null;
                status.ProjectionState = null;
                status.Origin = null;
                status.HasPartialOutputs = null;
                status.RetryEligible = true;
                status.SafeNextActions = [ChatBotMessageNextAction.RetryLater];
                status.CompletionStatus = OperationCompletionStatus.Completed;
                return Task.FromResult(status);
            },
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submissions),
        });
        await StartAsync(fixture);
        await using IBrowserContext context = await CreateContextAsync(fixture, "en");
        IPage page = await context.NewPageAsync();
        await OpenAsync(page, fixture.BaseUri + SummaryPath);

        ILocator lookupField = page.Locator("fluent-text-input[aria-describedby^='operation-lookup-help']");
        ILocator input = lookupField.GetByRole(AriaRole.Textbox);
        ILocator open = page.GetByRole(AriaRole.Button, new() { NameString = "Open operation", Exact = true });
        await Assertions.Expect(page.Locator("#operation-lookup-help")).ToBeVisibleAsync();
        await open.ClickAsync();
        await Assertions.Expect(page.Locator("#operation-lookup-error")).ToBeVisibleAsync();
        await Assertions.Expect(lookupField).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(lookupField).ToHaveAttributeAsync("aria-describedby", "operation-lookup-help operation-lookup-error");
        ILocator lookup = page.GetByRole(AriaRole.Group, new() { NameString = "Find an operation", Exact = true });
        await Assertions.Expect(lookup.GetByRole(AriaRole.Textbox)).ToHaveCountAsync(1);
        (await lookup.GetAttributeAsync("aria-describedby")).ShouldBe("operation-lookup-help operation-lookup-error");
        // The pinned Fluent component does not forward the custom validation attributes
        // into the shadow input. Verify the independently named, focused error.
        await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { NameString = "Enter a valid 26-character operation ID (ULID)." }))
            .ToBeFocusedAsync();
        await input.FillAsync("invalid");
        await input.PressAsync("Enter");
        await Assertions.Expect(input).ToHaveValueAsync("invalid");
        Volatile.Read(ref reads).ShouldBe(0);
        await input.FillAsync(OperationId);
        await Assertions.Expect(lookupField).Not.ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(input).ToHaveAccessibleNameAsync("Operation ID");
        await Assertions.Expect(lookup).ToHaveAttributeAsync("aria-describedby", "operation-lookup-help");
        await input.PressAsync("Enter");
        await Assertions.Expect(page.Locator(Region).GetByText(OperationId, new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(Announcer)).ToContainTextAsync("Canonical execution state unavailable");
        await AssertNoRetryAsync(page);
        await Assertions.Expect(page.GetByText("Retry later", new() { Exact = true })).ToHaveCountAsync(0);
        Volatile.Read(ref submissions).ShouldBe(0);

        await OpenAsync(page, fixture.BaseUri + SummaryPath + "/invalid-operation");
        await Assertions.Expect(page.Locator(Region).GetByText("Enter a valid 26-character operation ID", new() { Exact = false })).ToBeVisibleAsync();
        Volatile.Read(ref reads).ShouldBe(1);
        await OpenAsync(page, fixture.BaseUri + SummaryPath);
        await page.GetByRole(AriaRole.Button, new() { NameString = "Record governed note", Exact = true }).ClickAsync();
        ILocator view = page.Locator("fluent-anchor-button").Filter(new() { HasText = "View operation detail" });
        await Assertions.Expect(view).ToHaveAttributeAsync("href", DetailPath(DemoReceiptId));
        await view.ClickAsync();
        await Assertions.Expect(page.Locator(Region).GetByText(DemoReceiptId, new() { Exact = true }).First).ToBeVisibleAsync();
        await AssertNoRetryAsync(page);
        Volatile.Read(ref submissions).ShouldBe(1);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task ProjectionOnlyRefreshShouldAnnounceNewProjectionWithoutChangingExecutionOrSubmitting(string culture)
    {
        TaskCompletionSource<OperationStatus> projectionRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        int submissions = 0;
        OperationStatus pending = Status(OperationId, CommandExecutionState.Committed);
        pending.ProjectionState = CommandProjectionState.ProjectionPending;
        pending.CommittedRevision = 3;
        pending.ReasonCode = ChatBotMessageCode.Command_accepted;
        pending.TerminalReason = ChatBotMessageCode.Command_accepted;
        OperationStatus projected = Status(OperationId, CommandExecutionState.Committed);
        projected.ProjectionState = CommandProjectionState.Projected;
        projected.CommittedRevision = pending.CommittedRevision;
        projected.ReasonCode = pending.ReasonCode;
        projected.TerminalReason = pending.TerminalReason;
        projected.CompletionStatus = OperationCompletionStatus.Completed; // Canonical rendering ignores this compatibility field.
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            OperationStatusRead = (_, _) => Interlocked.Increment(ref reads) == 1
                ? Task.FromResult(pending)
                : projectionRead.Task,
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submissions),
        });
        await StartAsync(fixture);
        await using IBrowserContext context = await CreateContextAsync(fixture, culture);
        IPage page = await context.NewPageAsync();
        bool french = culture == "fr";
        ILocator refresh = page.GetByRole(AriaRole.Button, new() { NameString = french ? "Actualiser le statut" : "Refresh status", Exact = true });
        ILocator details = page.Locator(Region);
        ILocator announcement = page.Locator(Announcer);
        await OpenAsync(page, fixture.BaseUri + DetailPath(OperationId));
        string reason = french ? "La commande a été acceptée pour traitement." : "The command was accepted for processing.";
        await Assertions.Expect(announcement).ToContainTextAsync(french ? "Projection en attente" : "Projection pending");
        await Assertions.Expect(announcement).ToContainTextAsync(reason);
        await refresh.PressAsync("Enter");
        // Check the busy render atomically while the request is still in flight.
        await page.WaitForFunctionAsync(
            """
            () => {
              const status = document.querySelector('.operation-detail__status[aria-busy="true"]');
              return status?.querySelector('.operation-detail__placeholder[aria-hidden="true"]')
                && !status.querySelector('code')
                && document.activeElement?.matches('.operation-detail fluent-button');
            }
            """,
            null, new() { Timeout = 3000 });
        projectionRead.SetResult(projected);
        await Assertions.Expect(details.GetByText("Projected", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(announcement).ToContainTextAsync(french ? "Projection mise à jour" : "Projection updated");
        await Assertions.Expect(announcement).Not.ToContainTextAsync(french ? "Projection en attente" : "Projection pending");
        await Assertions.Expect(announcement).ToContainTextAsync(reason);
        await Assertions.Expect(page.Locator(".operation-detail fluent-button:focus-within")).ToBeVisibleAsync();
        await AssertNoRetryAsync(page);
        Volatile.Read(ref reads).ShouldBe(2);
        Volatile.Read(ref submissions).ShouldBe(0);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task LegacyCompletionShouldStaySeparateFromCanonicalExecution(string culture)
    {
        int submissions = 0;
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            OperationStatusRead = (id, _) => Task.FromResult(new OperationStatus
            {
                OperationId = id,
                CommandId = id,
                CorrelationId = CorrelationId,
                CompletionStatus = OperationCompletionStatus.Completed,
                RetryCount = 1,
                MaxAttempts = 2,
                RetryEligible = true,
                SafeNextActions = [ChatBotMessageNextAction.RetryLater],
            }),
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submissions),
        });
        await StartAsync(fixture);
        await using IBrowserContext context = await CreateContextAsync(fixture, culture);
        IPage page = await context.NewPageAsync();
        bool french = culture == "fr";
        await OpenAsync(page, fixture.BaseUri + DetailPath(OperationId));
        ILocator announcement = page.Locator(Announcer);
        await Assertions.Expect(announcement).ToContainTextAsync(french ? "État canonique de l’exécution indisponible" : "Canonical execution state unavailable");
        await Assertions.Expect(announcement).ToContainTextAsync(french ? "Statut d’achèvement historique : Terminée" : "Legacy completion status: Completed");
        ILocator details = page.Locator(Region);
        await Assertions.Expect(details.GetByText(french ? "Terminée" : "Completed", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(details.GetByText(french ? "Réessayer plus tard quand la dépendance gouvernée récupère." : "Retry later when the governed dependency recovers.", new() { Exact = true })).ToHaveCountAsync(0);
        await AssertNoRetryAsync(page);
        Volatile.Read(ref submissions).ShouldBe(0);
    }

    private static async Task AssertVisibleTouchFocusAsync(ILocator control, int width)
    {
        LocatorBoundingBoxResult box = (await control.BoundingBoxAsync()).ShouldNotBeNull();
        box.Width.ShouldBeGreaterThanOrEqualTo(44);
        box.Height.ShouldBeGreaterThanOrEqualTo(44);
        box.X.ShouldBeGreaterThanOrEqualTo(0);
        box.Y.ShouldBeGreaterThanOrEqualTo(0);
        box.X.ShouldBeLessThan(width);
        box.Y.ShouldBeLessThan(850);
        (await control.EvaluateAsync<bool>(
            """
            element => [element, element.shadowRoot?.activeElement].filter(Boolean).some(target => {
              const style = getComputedStyle(target);
              return target.matches(':focus-visible') && ((style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) > 0) || style.boxShadow !== 'none');
            })
            """)).ShouldBeTrue("the keyboard-focused target has a visible outline or focus shadow");
    }

    private static async Task StartAsync(RealRenderFixture fixture)
    {
        await fixture.InitializeAsync();
        Assert.SkipWhen(!fixture.BrowserAvailable, RealRenderFixture.NoBrowserSkipReason);
    }

    private static async Task<IBrowserContext> CreateContextAsync(RealRenderFixture fixture, string culture)
    {
        IBrowserContext context = await fixture.NewContextAsync();
        await context.AddCookiesAsync([new Cookie { Name = ".AspNetCore.Culture", Value = $"c={culture}|uic={culture}", Url = fixture.BaseUri }]);
        return context;
    }

    private static async Task OpenAsync(IPage page, string uri) => (await page.GotoAsync(uri)).ShouldNotBeNull().Ok.ShouldBeTrue();

    private static async Task AssertNoRetryAsync(IPage page)
    {
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { NameString = "Retry", Exact = true })).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { NameString = "Relancer", Exact = true })).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".operation-detail fluent-button")).ToHaveCountAsync(1);
    }

    private static string DetailPath(string operationId) => $"{SummaryPath}/{operationId}";

    private static OperationStatus Status(string operationId, CommandExecutionState? execution = CommandExecutionState.Failed)
        => new()
        {
            OperationId = operationId,
            CommandId = DemoReceiptId,
            CorrelationId = CorrelationId,
            CanonicalRevision = 3,
            ExecutionState = execution,
            ProjectionState = CommandProjectionState.ProjectionLagging,
            Origin = SurfaceOrigin.Mcp,
            ReasonCode = ChatBotMessageCode.Dependency_degraded,
            TerminalReason = ChatBotMessageCode.Retry_exhausted,
            RetryCount = 2,
            MaxAttempts = 3,
            RetryEligible = false,
            HasPartialOutputs = true,
            SafeNextActions = [ChatBotMessageNextAction.Escalate],
            PriorOutcome = new()
            {
                OperationId = OtherOperationId, CommandId = DemoReceiptId, CorrelationId = CorrelationId,
                LifecycleState = LifecycleState.Proposed, ReasonCode = ChatBotMessageCode.Command_accepted,
            },
        };
}
