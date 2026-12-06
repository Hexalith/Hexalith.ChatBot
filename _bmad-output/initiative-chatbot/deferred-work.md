- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-first-safe-governed-action-command-spine/tickets/story-establish-stable-operation-identity-and-concurrency-contracts-plan.md`
  summary: Reject out-of-catalog persisted audit statuses at the operation audit-history boundary.
  evidence: The Story 1.9 mapper passes the persisted string through to an OpenAPI closed enum and the generated client rejects unknown values. The Story 1.9 audit-history owner should exercise authorized SDK and HTTP reads with a decodable row containing an unknown audit status and prove the result is typed, redacted, and does not change the stored row.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-first-safe-governed-action-command-spine/tickets/story-complete-the-first-governed-ui-action-plan.md`
  summary: Verify Story 1.10's authorized operation route through the protected Server and measure healthy-dependency status p95.
  evidence: The source-mapped local AppHost never reached chatbot-ui readiness in the attempted baseline. The Kestrel/Chromium lane exercises the routed UI with a controlled typed client and cannot close this gap. Story 1.10 owns the browser/read evidence and remains open. Use the supported healthy Aspire/Dapr topology and authorized persisted operation evidence once Story 1.12 establishes the accepted owner path, and record the real typed read, correlation, and latency separately from the UI fallback.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-first-safe-governed-action-command-spine/tickets/story-complete-the-first-governed-ui-action-plan.md`
  summary: Forward the governed operation lookup's help and validation semantics to the native Fluent textbox when the component supports it.
  evidence: The pinned Fluent v5 text input leaves aria-invalid and aria-describedby on the host. Story 1.10 supplies a named accessible group and moves focus to the localized validation error. Follow up with FrontComposer/Fluent maintainers and verify the actual focusable textbox reports invalid state and both relevant descriptions, then clears the invalid/error association on correction.
