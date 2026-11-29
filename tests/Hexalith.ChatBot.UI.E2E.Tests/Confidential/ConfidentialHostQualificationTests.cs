using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

using Hexalith.ChatBot.UI.Hosting.Confidential;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests.Confidential;

/// <summary>Exercises the ordinary ChatBot Blazor Server entry point with a disposable authenticated realm.</summary>
public sealed class ConfidentialHostQualificationTests(ITestOutputHelper output)
{
    private const string Path = "/association-selection";
    private const string Marker = "Confidential host probe mounted";
    private const string HeadingId = "association-selection-title";
    private static readonly string[] Faults = ["registration", "noninteractive", "workload", "audience", "tenant", "actor", "session", "surface"];

    /// <summary>Verifies live mount, binding refusals, rollback and issuer-side session revocation.</summary>
    [Fact(Explicit = true)]
    public async Task AuthenticatedMountAndLiveRefusalsAsync()
    {
        CancellationToken stopping = TestContext.Current.CancellationToken;
        using JsonDocument settings = JsonDocument.Parse(await File.ReadAllTextAsync(
            Environment.GetEnvironmentVariable("CHATBOT_CONFIDENTIAL_FIXTURE")!, stopping).ConfigureAwait(true));
        JsonElement fixture = settings.RootElement;
        using ConfidentialIssuer issuer = new(new Uri(fixture.GetProperty("authority").GetString()!),
            fixture.GetProperty("password").GetString()!, fixture.GetProperty("workloadSecret").GetString()!, fixture.GetProperty("adminSecret").GetString()!);
        ConfidentialMountControl control = new();
        ConfidentialProbeAuthority probe = new();
        ConcurrentQueue<string> outgoing = new();
        DirectoryInfo keyDirectory = Directory.CreateTempSubdirectory("chatbot-probe-keys-");
        using ConfidentialUiHost registered = Configure(keyDirectory, issuer, control, probe, outgoing, true);
        using HttpClient app = new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = registered.Address };
        IConfiguration configuration = registered.Services.GetRequiredService<IConfiguration>();
        configuration[ConfidentialMountControl.PinKey] = ConfidentialMountControl.Pin;

        using HttpRequestMessage noninteractive = new(HttpMethod.Get, Path);
        noninteractive.Headers.Authorization = new("Bearer", (await issuer.AuthenticateWorkloadAsync(
            "chatbot-qualification", "chatbot-host", stopping).ConfigureAwait(true)).EncodedToken);
        using HttpResponseMessage challenged = await app.SendAsync(noninteractive, stopping).ConfigureAwait(true);
        challenged.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        probe.Observations.ShouldBeEmpty();
        output.WriteLine("authenticated workload credential alone: interactive sign-in required");

        using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(true);
        IBrowser browser = await playwright.Chromium.LaunchAsync(new()
        {
            ExecutablePath = RealRenderFixture.ResolveChromeExecutable(),
            Headless = true,
            Args = [$"--ignore-certificate-errors-spki-list={fixture.GetProperty("browserSpki").GetString()}"],
        }).ConfigureAwait(true);
        await using var browserCleanup = browser.ConfigureAwait(true);
        IBrowserContext userContext = await browser.NewContextAsync().ConfigureAwait(true);
        await using var userContextCleanup = userContext.ConfigureAwait(true);
        IPage page = await userContext.NewPageAsync().ConfigureAwait(true);
        page.SetDefaultTimeout(15_000);
        ILocator marker = page.GetByText(Marker, new() { Exact = true });
        ILocator heading = page.Locator("#" + HeadingId);

        await LoginAsync(page, app.BaseAddress!, "project-user", issuer.Password).ConfigureAwait(true);
        await marker.WaitForAsync(new() { State = WaitForSelectorState.Visible }).ConfigureAwait(true);
        (await heading.IsVisibleAsync().ConfigureAwait(true)).ShouldBeTrue();
        string mountedTitle = await heading.InnerTextAsync().ConfigureAwait(true);
        await Assertions.Expect(page).ToHaveTitleAsync(mountedTitle).ConfigureAwait(true);
        ConfidentialProjectSession mounted = probe.Observations.Single();
        mounted.Tenant.ShouldBe("fixture-tenant");
        mounted.OriginalActor.ShouldBe("6cc63450-e376-4728-912a-404f883de433");
        mounted.InteractiveSession.ShouldNotBeNullOrWhiteSpace();
        mounted.Surface.ShouldBe(ConfidentialProjectRegistration.Surface);
        (await page.ContentAsync().ConfigureAwait(true)).ShouldNotContain(mounted.InteractiveSession);
        output.WriteLine($"Registration pin {ConfidentialMountControl.Pin}");
        output.WriteLine("registered Project User: interactive mount; expected Tenant, original actor, session, surface and workload audience; probe credential verified");

        IAPIRequestContext prerender = userContext.APIRequest;
        IAPIResponse prerendered = await prerender.GetAsync(new Uri(app.BaseAddress!, Path).AbsoluteUri).ConfigureAwait(true);
        prerendered.Status.ShouldBe(200);
        string prerenderedContent = await prerendered.TextAsync().ConfigureAwait(true);
        prerenderedContent.ShouldNotContain(Marker);
        prerenderedContent.ShouldNotContain(HeadingId);
        output.WriteLine("authenticated noninteractive prerender: refused before workload verification");

        foreach (string fault in Faults)
        {
            control.Fault = fault;
            await marker.WaitForAsync(new() { State = WaitForSelectorState.Detached }).ConfigureAwait(true);
            control.Observations.ShouldContain(observation => observation.Fault == fault && observation.Session == mounted);
            int expectedCount = probe.Observations.Count + 1;
            control.Fault = "none";
            await marker.WaitForAsync(new() { State = WaitForSelectorState.Visible }).ConfigureAwait(true);
            probe.Observations.Count.ShouldBe(expectedCount);
            output.WriteLine($"{fault}: authenticated live binding change unmounted the probe; exact binding reverified");
        }

        configuration[ConfidentialMountControl.PinKey] = "drifted-pin";
        await marker.WaitForAsync(new() { State = WaitForSelectorState.Detached }).ConfigureAwait(true);
        int beforeRollback = probe.Observations.Count;
        configuration[ConfidentialMountControl.PinKey] = null;
        _ = await page.RunAndWaitForWebSocketAsync(() => page.ReloadAsync(), new()
        {
            Predicate = socket => new Uri(socket.Url).AbsolutePath == "/_blazor",
        }).ConfigureAwait(true);
        await VerifyAbsentAsync(marker).ConfigureAwait(true);
        probe.Observations.Count.ShouldBe(beforeRollback);
        output.WriteLine("rollback: drifted pin unmounted; removing the approved pin kept the probe disabled on reload");
        configuration[ConfidentialMountControl.PinKey] = ConfidentialMountControl.Pin;
        await marker.WaitForAsync(new() { State = WaitForSelectorState.Visible }).ConfigureAwait(true);
        output.WriteLine("rollback recovery: exact approved pin recovered only after live re-verification");

        await issuer.RevokeAsync(mounted.InteractiveSession, stopping).ConfigureAwait(true);
        await marker.WaitForAsync(new() { State = WaitForSelectorState.Detached }).ConfigureAwait(true);
        (await heading.CountAsync().ConfigureAwait(true)).ShouldBe(0);
        await Assertions.Expect(page).Not.ToHaveTitleAsync(mountedTitle).ConfigureAwait(true);
        control.Observations.ShouldContain(observation => observation.Fault == "revoked" && observation.Session == mounted);
        output.WriteLine("issuer session revoked: authenticated circuit lost its mount");

        IBrowserContext tenantContext = await browser.NewContextAsync().ConfigureAwait(true);
        await using var tenantContextCleanup = tenantContext.ConfigureAwait(true);
        IPage tenantPage = await tenantContext.NewPageAsync().ConfigureAwait(true);
        await LoginAsync(tenantPage, app.BaseAddress!, "tenant-role", issuer.Password).ConfigureAwait(true);
        await WaitForObservationAsync(control, "fixture-tenant-role", stopping).ConfigureAwait(true);
        string tenantContent = await tenantPage.ContentAsync().ConfigureAwait(true);
        tenantContent.ShouldNotContain(Marker);
        tenantContent.ShouldNotContain(HeadingId);
        await Assertions.Expect(tenantPage).Not.ToHaveTitleAsync(mountedTitle).ConfigureAwait(true);
        output.WriteLine("Tenant-role identity: authenticated and refused");

        using ConfidentialUiHost unregistered = Configure(keyDirectory, issuer, control, probe, outgoing, false);
        unregistered.Services.GetRequiredService<IConfiguration>()[ConfidentialMountControl.PinKey] = ConfidentialMountControl.Pin;
        IBrowserContext unregisteredContext = await browser.NewContextAsync().ConfigureAwait(true);
        await using var unregisteredContextCleanup = unregisteredContext.ConfigureAwait(true);
        IPage unregisteredPage = await unregisteredContext.NewPageAsync().ConfigureAwait(true);
        await LoginAsync(unregisteredPage, unregistered.Address, "project-user", issuer.Password).ConfigureAwait(true);
        await VerifyAbsentAsync(unregisteredPage.GetByText(Marker, new() { Exact = true })).ConfigureAwait(true);
        (await unregisteredPage.Locator("#" + HeadingId).CountAsync().ConfigureAwait(true)).ShouldBe(0);
        await Assertions.Expect(unregisteredPage).Not.ToHaveTitleAsync(mountedTitle).ConfigureAwait(true);
        probe.Observations.Count.ShouldBe(beforeRollback + 1);
        output.WriteLine("missing server registration with an approved pin: authenticated and refused");

        outgoing.ShouldBeEmpty();
        output.WriteLine("business network requests=0; Selection Evidence=0; Confirmation Artifacts=0; Durable Tasks=0; Project effects=0 in the isolated probe host");
    }

    private static ConfidentialUiHost Configure(DirectoryInfo keyDirectory, ConfidentialIssuer issuer,
        ConfidentialMountControl control, ConfidentialProbeAuthority probe, ConcurrentQueue<string> outgoing, bool register)
    {
        ConfidentialUiHost host = new(services =>
        {
            if (register)
            {
                services.AddSingleton(ConfidentialMountControl.Registration);
            }

            services.AddSingleton(issuer);
            services.AddSingleton(control);
            services.AddSingleton(probe);
            services.AddScoped<IConfidentialProjectMountAuthority, ConfidentialMountFixture>();
            services.ConfigureHttpClientDefaults(client => client.AddHttpMessageHandler(() => new ConfidentialEffectTrap(outgoing)));
        }, keyDirectory);
        host.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        return host;
    }

    private static async Task LoginAsync(IPage page, Uri appAddress, string username, string password)
    {
        const string untrusted = "?tenant=untrusted&actor=untrusted&sid=untrusted&surface=untrusted&workload=untrusted&audience=untrusted";
        string route = new Uri(appAddress, Path + untrusted).AbsoluteUri;
        await page.GotoAsync(route).ConfigureAwait(true);
        await page.Locator("#username").FillAsync(username).ConfigureAwait(true);
        await page.Locator("#password").FillAsync(password).ConfigureAwait(true);
        _ = await page.RunAndWaitForWebSocketAsync(() => page.Locator("#kc-login").ClickAsync(), new()
        {
            Predicate = socket => new Uri(socket.Url).AbsolutePath == "/_blazor",
        }).ConfigureAwait(true);
        await page.WaitForURLAsync(route).ConfigureAwait(true);
    }

    private static async Task VerifyAbsentAsync(ILocator marker)
        => _ = await Should.ThrowAsync<TimeoutException>(() => marker.WaitForAsync(new()
        {
            State = WaitForSelectorState.Visible,
            Timeout = 3_500,
        })).ConfigureAwait(true);

    private static async Task WaitForObservationAsync(ConfidentialMountControl control, string tenant, CancellationToken stopping)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(100));
        while (!control.Observations.Any(observation => observation.Session.Tenant == tenant))
        {
            _ = await timer.WaitForNextTickAsync(deadline.Token).ConfigureAwait(true);
        }
    }
}
