# Testing Guide (Hexalith.ChatBot)

Exact verification commands and test-authoring rules grounded in Epic 2 TEA audits.

## Running Tests
- **CI-equivalent Release package-mode build + 11 ordinary test lanes (from `.github/workflows/ci.yml`):**
  ```bash
  dotnet restore Hexalith.ChatBot.slnx -p:Configuration=Release -p:UseHexalithProjectReferences=false -m:1 /nr:false
  dotnet build Hexalith.ChatBot.slnx --no-restore --configuration Release -p:UseHexalithProjectReferences=false -m:1 /nr:false
  for p in AppHost Architecture Cli Client Conformance Contracts Mcp Server Testing UI Workers; do
    dotnet test --project "tests/Hexalith.ChatBot.$p.Tests/Hexalith.ChatBot.$p.Tests.csproj" --configuration Release --no-build --no-restore
  done
  ```
- **Targeted xUnit v3 filter (Microsoft.Testing.Platform):** invoke the compiled test executable directly with `-class` or `-method` (never project-level `dotnet test --filter`).
- **Real-browser UI E2E (zero skips):**
  ```bash
  XUNIT_REQUIRE_ZERO_SKIPS=1 tests/Hexalith.ChatBot.UI.E2E.Tests/bin/Release/net11.0/Hexalith.ChatBot.UI.E2E.Tests -maxThreads 4 </dev/null
  ```
- **Never run solution-level `dotnet test`**: it triggers `failSkips` live/recovery suites and the explicit `ConfidentialHostQualificationTests` test.

## Authoring Rules
1. **Real browser rendering only:** UI E2E tests must use `LiveChatBotUiHost` / `RealRenderFixture` + Chromium + axe-core. Never add `Page.SetContentAsync(...)`, `*WithoutBrowser*` fallbacks, or `catch (PlaywrightException)` (enforced by `TestHygieneArchitectureTests`).
2. **Deterministic time & readiness:** Use `TrustedAuthorityClock` / fake `TimeProvider` / frozen `ISystemClock` — never `new SystemClock()`, `DateTime.UtcNow`, or `DateTimeOffset.UtcNow` on expiry/SLO assertions. Poll observable readiness instead of bare `Task.Delay(...)`.
3. **Unconditional assertions:** Avoid unguarded `if` assertions in `[Theory]` (require `else` or an explicit expected `[InlineData]` column) and never branch assertions on SUT output. Assert specific codes/identities instead of bare `ShouldNotBeEmpty()`.
4. **Isolation & hygiene:** Never share mutable `static` state across `[Fact]`s. Keep each `[Fact]` focused on one scenario (share heavy hosts via class/collection fixtures), isolate live tenants by per-run `runId`, extract shared builders/`with { ... }` factories when constructing a payload >=3 times, prefer `GetByRole`/`GetByLabel`/`data-chatbot-stable-id`, use catalog constants (`RetryProfileCatalog`) over magic literals, keep one type per `.cs` file, and avoid growing new >1,000-line test files.
5. **Architecture/Conformance scans & traceability:** Every `Directory.EnumerateFiles`/`GetFiles` loop in `Architecture.Tests`/`Conformance.Tests` must assert `ShouldNotBeEmpty()`. Map each story AC explicitly to its `R<n>` IDs in `*-result.md` (avoid monolithic `--verify` rows), mark unexecuted scopes **`NOT VERIFIED`**, and emit `_bmad-output/test-artifacts/live-verification-results.json` from qualifying live runs.
