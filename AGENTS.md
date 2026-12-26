# AI Assistant Instructions

This is a location-independent baseline. Its normalized text is intentionally
shared by Codex, Claude, and GitHub Copilot entry points in the superproject
and its root-declared submodules. It contains shared safeguards only; repository
documentation and configuration remain authoritative for repository-specific
rules.

## Required Hexalith LLM Baseline

Before working in a Hexalith repository, locate, read, and follow
`hexalith-llm-instructions.md`.

- If the current repository contains that file at its root, read that copy.
- Otherwise, use `git rev-parse --show-superproject-working-tree` to locate an
  enclosing superproject. When it returns no path, use the current repository
  root as the workspace. Then read
  `<workspace>/references/Hexalith.AI.Tools/hexalith-llm-instructions.md`.
- Before using that workspace copy, confirm its root `.gitmodules` declares
  `references/Hexalith.AI.Tools` as a root submodule.
- Do not initialize or update a nested submodule to locate this file. If no
  permitted location exists, stop and report the missing baseline as a blocker.

## Working in a Repository

- Work from the repository that owns the change.
- Before changing code, configuration, data, or documentation, inspect the
  relevant tracked repository guidance and configuration, including build files,
  `.editorconfig`, `.gitattributes`, tests, and architecture documentation.
- Preserve user changes. Do not revert, overwrite, clean, stage, commit, push,
  branch, or update dependencies unless the task explicitly requires it.
- Validate changes with the narrowest relevant checks and report any blocker
  with the exact command and result.

## Agent Skills

- A repository-local agent skill is a `SKILL.md` manifest and its supporting
  files.
- Never discover, load, or execute an agent skill located in a repository's
  `references/` directory. This restriction does not prevent reading ordinary
  source files or documentation in that directory when the task requires it.
- If a requested skill is available only from `references/`, explain that it is
  unavailable and use an allowed alternative.

## Git and Submodules

- Before Git work, inspect the current repository's branch, working tree,
  remotes, and recent history.
- Use Conventional Commits whenever a commit is requested. Never bypass commit
  validation.
- In an umbrella workspace, initialize or update only dependencies declared by
  the top-level workspace `.gitmodules` file.
- Never initialize or update a submodule's nested submodules unless the user
  explicitly requests that nested work. Never use recursive or remote submodule
  updates by default.
- If nested submodules were initialized accidentally, deinitialize them before
  continuing.

## Shared Entry Points

- Keep the universal baseline above `<!-- bmad:context -->` aligned between
  `AGENTS.md` and `.github/copilot-instructions.md` when intentionally updating
  this shared baseline; `CLAUDE.md` imports `@AGENTS.md`.

<!-- bmad:context -->
<!-- Verified 2026-12-26 against 1058a09e. Managed by bmad-project-context; edits inside this block are replaced on refresh. Keep anything you want preserved outside the markers. -->

## Hexalith.ChatBot

Governed email-to-project orchestration module for the Hexalith platform on .NET 11 (`net11.0`, C# 14), DAPR, .NET Aspire, Blazor Fluent UI v5, and FrontComposer. The repository owns 9 `src/` projects and 19 `tests/` projects in `Hexalith.ChatBot.slnx`, with sibling Hexalith modules linked as root submodules under `references/`. Architecture decisions live in `docs/adrs/`, operational topology notes in `README.md`, v7 tickets and active deferrals in `_bmad-output/initiative-chatbot/` (`tickets/`, `deferred-work.md`), review judgment checks in `REVIEW.md`, and test-harness rules/commands in `TESTING.md`.

## Policy

- Keep `src/` infrastructure-agnostic behind DAPR and `Hexalith.EventStore` abstractions; never add direct vendor backing-store or cloud SDKs (Redis, SQL, Graph, Azure, OpenAI) outside local-only `src/Hexalith.ChatBot.AppHost/`.
- Reuse existing Hexalith modules (`EventStore`, `Memories`, `Projects`, `Tenants`, `Conversations`, `FrontComposer`, `McpCli`) instead of reimplementing their capabilities in ChatBot.
- Treat `src/Hexalith.ChatBot.Cli/` and `src/Hexalith.ChatBot.Mcp/` as frozen legacy compatibility adapters limited to safety and continuity fixes; route new operator or agent capabilities to `Hexalith.McpCli` and keep confidential human approvals in `src/Hexalith.ChatBot.UI/`.
- Never add production provisioning, credential rotation, or deployment manifests to `src/Hexalith.ChatBot.AppHost/` (`IsPublishable=false`, local dev umbrella only); put deployment configuration outside the AppHost.
- Keep story `done` transitions in a separate records-only commit approved explicitly by the maintainer and never commit TRX files or bulk diagnostics; follow `docs/story-evidence-integrity.md`.
- Use only Conventional Commits types in `commitlint.config.cjs` (`build`, `ci`, `docs`, `feat`, `fix`, `perf`, `refactor`, `revert`, `style`, `test`); never use `chore:`.
- Never bundle `references/*` submodule pointer bumps with `src/`/`tests/` product edits in the same commit (avoid `/pushall` when both are dirty); when bumping `references/Hexalith.Builds`, update catalog pin assertions in `tests/Hexalith.ChatBot.Architecture.Tests/ScaffoldArchitectureTests.cs` and `tests/PackageCatalogTestHelper.cs` in the same commit.

## Where things are

- Command admission spine and DomainService SDK host: `src/Hexalith.ChatBot.Server/Program.cs` and `src/Hexalith.ChatBot.Server/Gateway/`
- High-churn server orchestration seams: `Operations/GovernedOperationAggregate.cs`, `Gateway/Stages/AcceptedCommandDispatcher.cs`, `Audit/AuditEnvelopeFactory.cs`, `Projections/AssociationProjectionHandler.cs`
- OpenAPI contract (source of truth for HTTP routes and schemas): `src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml`
- Local Aspire/DAPR topology, secrets, and component names (`statestore`, `chatbot-statestore`, `chatbot-workflow-statestore`, `chatbot-pubsub`): read `README.md` before changing AppHost or DAPR configuration.
- Changing hosting, persistence, streaming, audit, or recovery behavior? Read the matching ADR in `docs/adrs/` first.
- Closing or reviewing a story? Read `docs/story-evidence-integrity.md` and `REVIEW.md`, and update **only** `_bmad-output/initiative-chatbot/deferred-work.md` (`_bmad-output/implementation-artifacts/deferred-work.md` is frozen v6 history).
- Architecture, catalog-pin, and UI conformance guards (9-src layout, layer boundaries, E2E stub guard, empty Fluent v5 and `FcPageLayout` allowlists): `tests/Hexalith.ChatBot.Architecture.Tests/`, `tests/PackageCatalogTestHelper.cs`, and `tests/Hexalith.ChatBot.UI.Tests/`

## Running and verifying

- Use .NET SDK `11.0.100` (`global.json`, `Microsoft.Testing.Platform`) and central versions in `references/Hexalith.Builds/Props/Directory.Packages.props`; never add inline `PackageReference` versions.
- Wrap local Debug builds in `python3 .github/scripts/with-source-mapping.py dotnet build <target> --configuration Debug -m:1` with clean `references/*` submodules (dirty submodules trigger `HXW004`; bare Debug builds fail `Hexalith.Conversations` source-mapping validation).
- Run CI-equivalent Release package-mode builds with `dotnet restore Hexalith.ChatBot.slnx -p:Configuration=Release -p:UseHexalithProjectReferences=false -m:1 /nr:false` followed by `dotnet build Hexalith.ChatBot.slnx --no-restore --configuration Release -p:UseHexalithProjectReferences=false -m:1 /nr:false`.
- Run tests per project (`dotnet test --project tests/<Project>/<Project>.csproj --configuration Release --no-build --no-restore`, or the 11-project CI loop in `TESTING.md`); never run solution-level `dotnet test`, which triggers `failSkips` live/recovery suites and the explicit `UI.E2E.Tests` qualification test.
- Configure `ChatBot:LiveRecoveryValidation:MailboxClientSecret` (>=32 ASCII chars) via AppHost user secrets before running `aspire run` (see `README.md` Local service credentials); AppHost fails closed without it.
- Do not run `python3 references/Hexalith.Builds/check.py` yet; it requires `.github/hexalith-ci.json`, which is absent until `Hexalith.CiCd` adoption.

## Conventions that differ from defaults

- Keep implementations simple and pragmatic inside existing seams instead of adding speculative abstractions or new projects; `ScaffoldArchitectureTests` locks the 9-project `src/` layout and bans Aspire/ServiceDefaults regrowth.
- Verify DAPR and .NET/Blazor/Fluent UI v5 APIs against `https://docs.dapr.io/`, `https://learn.microsoft.com/`, and pinned versions in `references/Hexalith.Builds/Props/Directory.Packages.props` instead of guessing component or method names.
- Keep `src/Hexalith.ChatBot.AppHost/` and `src/Hexalith.ChatBot.Cli/` / `src/Hexalith.ChatBot.Mcp/` isolated as explicit local-dev and legacy exceptions to the Hexalith domain-module baseline; never copy them as patterns for new features.
- Use `review: medium` (independent two-pass review) and compact `*-result.md` receipts (<=25 KB) on `risk: high` stories; do not pin `review: quick` on multi-subsystem stories.

## Known pitfalls

- Do not rely on ChatBot's domain-service admission hook alone while A13 is open; it can still append a rejection event, so separately composed EventStore ingress must set `EventStore__OwnerCommandRefusals__Domains__chatbot=canonical_execution_unavailable`.
- Never claim deferred or fail-closed seams (live Memories derived store, async AI generation lifecycle, M2 audit triggers, A13-blocked `chatbot` writes) are live without non-skipped live proof.
- Never hand-roll EventStore proof headers/signing or bare owner-query names: consume EventStore SDK `BoundStreamReadProof`/`BoundOwnerQueryProof` and qualify every `BoundOwnerQuery__AllowedQueries` entry as `<domain>:<queryType>` (any bare entry invalidates the allowlist).
- Verify UI changes against real Kestrel + Chromium (`LiveChatBotUiHost` asserting `.fluent-layout` `display:grid` with `Skipped: 0`), never static fixtures alone; keep `Hexalith.ChatBot.UI.styles.css` linked in `src/Hexalith.ChatBot.UI/Components/App.razor`.
- Set Blazor Server culture via the `.AspNetCore.Culture` cookie instead of `?culture=` query strings, which drop when the `_blazor` circuit connects.
- Remove the reused Keycloak container (`docker rm -f`) after realm or expiry changes when `KeycloakPersistent=true`, because persistent mode skips realm re-import and weakens the startup expiry gate.
- Do not invoke `references/Hexalith.EventStore`'s standalone `.slnx` from this workspace; its nested submodules are intentionally uninitialized.

<!-- /bmad:context -->
