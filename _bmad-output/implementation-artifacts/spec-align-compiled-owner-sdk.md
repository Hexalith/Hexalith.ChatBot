---
title: 'Prevent Release compiled-owner SDK catalog drift'
type: 'bugfix'
created: '2026-12-03'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** A separately built Parties owner previously resolved EventStore Contracts 5.6.0 while the AppHost used 5.7.1. The current pins already align at 5.8.0, but the existing architecture checks inject the caller's catalog and cannot catch this standalone fallback.

**Approach:** Add a focused Release package-mode regression for the real AppHost and its four selected owner projects, evaluated independently of caller catalog overrides. Run the four requested live scenarios with zero skips to distinguish SDK identity from downstream failures. Preserve the existing package and gitlink alignment, native owner verification, and authentication and admission guards.

</frozen-after-approval>

## Implementation Notes

- The historical live rejection is recorded in `.artifacts/release-sync/topology.log`. Evaluating the `8bea6232363aaf2392ce13ca26ed610a1f787bda` catalog and Parties wrapper reproduced the divergent selections (AppHost 5.7.1, standalone Parties 5.6.0). Passing the umbrella catalog selected 5.7.1 for Parties as well. Parties adopted 5.8.0 in `b10d902a2709ee3887a3871491755d4a60d56863`.
- Current ChatBot baseline `2ef77ccd7f267e316472e07374198e374c5a6f4d` pins Builds `539c36c9a61521e68af466ba45ebf83cdb318d62`, EventStore `1aa9ad045eca71649e63a7cacc0e21759cb9ce2c`, Tenants `a49508b7c4f26bbeeef9be39f2a82ccc78142c00`, Parties `a793892cc34b068d74b60aebd597e1a98a3cb77b`, and Projects `a27d80de5c62afbecbdddac3cda22ce8a78cd73c`. Both the umbrella and independent owner builds select 5.8.0. Successful preparation receipts recorded identical Contracts SHA-256 `ea153c477b7e8115349227b7e13cdd32921c517d9e5261e05910b6869b23307d`.
- The existing AppHost runs the pinned native EventStore gateway, which includes the pre-dispatch refusal added at `7b5721a6aebed48510d34940e1d268984effe7ca`. The published 5.8.0 SDK predates that gateway change. The regression does not change the gateway build graph or the packaged SDK loaded by the compiled-owner verifier.

## Verification

The four named xUnit methods each executed once with zero skips. The disposable baseline used SDK 11.0.100, Release, `-p:UseHexalithProjectReferences=false`, Docker, Dapr 1.19.1, and Playwright Chromium available. Root-declared dependencies were checked out at their gitlinks without initializing any nested dependencies. Each runner was invoked using `.github/scripts/run-xunit-v4.sh` with `XUNIT_REQUIRE_ZERO_SKIPS=1`, `HEXALITH_CHATBOT_TIER3=1`, `HEXALITH_CHATBOT_TIER3_REQUIRED=1`, and the exact `-method` filter.

| Method | Result after compiled-owner preparation |
|---|---|
| `DirectOwnerIngressShouldRefuseWithoutWritingInRealDaprTopology` | Passed. |
| `GovernedCommandsShouldFailClosedWithoutAtomicParticipationInRealDaprTopology` | Failed after proving direct owner refusal. Memories tenant provisioning received HTTP 503 on `memories-tenants/register-tenant` and the workflow reached `FAILED`. The existing deferred-work record identifies the missing bound-workload route-catalog headers. This is separate from A13. |
| `AuthenticatedProductionClientShouldFailClosedWithoutPersistingAcrossRequiredChromeMatrix` | Failed before Chromium launch with `403 authorization_denied` on the first real `GrantChatBotAuthority` seed for `RecordGovernedNote`. Even after authorization is established, this seed requires a committed ChatBot authority grant, which is not supported while A13 is open. The observed 403 is not evidence that the A13 gate was reached. |
| `CorrectionPropagationWorkflowRuntimeShouldBeHealthyInRealDaprTopology` | Passed. |

The job removed its scope-labeled Docker containers and disposable workspace. Pre-existing or unrelated containers were untouched.

The Release package-mode architecture build succeeded with zero warnings and errors. All nine `PackageCatalogAuthorityTests` passed. Changing only the Parties standalone fallback from 5.8.0 to 5.6.0 in a disposable copy caused the new test to fail at the intended version comparison. No restore or build used the mutated fallback.

## Review Triage Log

- Transitive restore coverage: this is an evaluated catalog-selection regression, not a byte-level or transitive graph substitute. The unchanged live SDK verifier provides that evidence by inspecting actual owner output closures.
- Native Release defaults and inherited catalog state: the test no longer forces the owner's package mode and removes the relevant ambient catalog overrides and load marker. It checks package-mode selection and the same catalog source.
- Owner selection: the test takes the named projects from the evaluated AppHost project references. The unchanged live test still verifies the actual selected resources.
- Run evidence: the exact scenarios, no-skip results, and downstream blockers are recorded above.
