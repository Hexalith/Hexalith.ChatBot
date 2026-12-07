---
type: migration
title: ChatBot TEA v7 migration plan
status: draft
created: 2026-12-07
---

# ChatBot TEA v7 migration plan

## Proposed configuration edit

Update the TEA table in `_bmad/config.toml`. Three enabled options use TOML booleans. TEA v7 declares them as strings. Five other keys have moved or retired. Neither custom TOML layer overrides these settings. The classic YAML supplies the same values for the settings it shares with TOML. The four healing settings already match the v7 defaults.

In the table, TOML means `_bmad/config.toml` under `[modules.tea]`, and YAML means `_bmad/tea/config.yaml`. The current value column shows TOML types. The defaults for CI and evaluations need no customization files.

| Key | Current value | Found in | Proposed change |
| --- | --- | --- | --- |
| `test_artifacts` | `"{project-root}/_bmad-output/test-artifacts"` | TOML and YAML | Keep the string |
| `tea_use_playwright_utils` | `true` | TOML and YAML | Write the TOML string `"true"` |
| `tea_use_pactjs_utils` | `true` | TOML and YAML | Write the TOML string `"true"` |
| `tea_pact_mcp` | `"mcp"` | TOML and YAML | Keep the string |
| `tea_browser_automation` | `"auto"` | TOML and YAML | Keep the string |
| `tea_execution_mode` | `"auto"` | TOML and YAML | Keep the string |
| `tea_capability_probe` | `true` | TOML and YAML | Write the TOML string `"true"` |
| `test_stack_type` | `"auto"` | TOML and YAML | Keep the string |
| `ci_platform` | `"auto"` | TOML and YAML | Remove from the TOML table. The framework already defaults to `auto`. |
| `test_framework` | `"auto"` | TOML and YAML | Keep the string |
| `risk_threshold` | `"p1"` | TOML and YAML | Remove from the TOML table |
| `test_design_output` | `"_bmad-output/test-artifacts/test-design"` | TOML and YAML | Remove from the TOML table |
| `test_review_output` | `"_bmad-output/test-artifacts/test-reviews"` | TOML and YAML | Remove from the TOML table |
| `trace_output` | `"_bmad-output/test-artifacts/traceability"` | TOML and YAML | Remove from the TOML table |
| `auto_validate` | `"true"` | TOML | Keep the string |
| `auto_heal_failures` | `"true"` | TOML | Keep the string |
| `max_healing_iterations` | `"3"` | TOML | Keep the string |
| `use_mcp_healing` | `"true"` | TOML | Keep the string |

## Story evidence

| Source | Disposition | Ticket and identity fields |
| --- | --- | --- |
| `_bmad-output/test-artifacts/nfr-assessment.md` | Unresolved for v7 adoption. Retain at the original path. | No exact successor. Preserve the existing frontmatter, citations and gate decision. |
| `_bmad-output/test-artifacts/12-14/m2-release-gate-tier3.trx` | Keep as local historical evidence. | Outside the TEA checkpoint patterns. |

The NFR report cites the predecessor story about live recovery fault-injection drivers and A10 recalibration. The approved Method record explicitly retains that story as historical evidence. The ticket lookup for current 12.15 returns “Qualify Exact-Candidate Recovery Without Evidence Substitution”. A shared number cannot justify assigning the earlier report to this ticket. There are zero proposed moves, destination conflicts or citation rewrites. [Approved mapping](../migration-v6-v7/migration-v6-v7.md) · [Historical evidence crosswalk](../initiative-chatbot/historical-story-evidence-crosswalk-2026-09-17.md)

## Method specs and optional cleanup

Keep `spec-Hexalith.ChatBot` and `spec-epic-12-recovery-provenance` in the initiative. Their filenames and memlogs now match the pre-release detector because the December 4 migration renamed their classic main documents. Its verified file map records both as whole-folder moves with their capability IDs and companion files preserved. Folding them into the initiative would reverse that decision. [Completed Method migration](../migration-v6-v7/migration-v6-v7.md)

The classic TEA files are `_bmad/tea/config.yaml`, `_bmad/tea/module-help.csv`, and `_bmad/tea/workflows/testarch/README.md`. Legacy skill entry points still load the YAML directly. Keep these files in this configuration change. Review those readers together with the 34 retired skills before a separate cleanup. The general BMad scan also reports 11 legacy paths and seven stale core or BMM configuration keys.

## Verification after approval

1. Resolve `modules.tea` using `uv run _bmad/scripts/resolve_config.py --project-root . --key modules.tea`. Compare the result against the 13 string defaults in the installed TEA module record and the values in the table above.
2. Check that the configuration diff touches only the three conversions and five key removals. Check that the historical assessment remains byte-identical to its backup and both specification folders retain their original contents.

The verified pre-plan copy of both files in the test artifacts directory is stored under `.tea-v7-migration-backup-20261207-1602/test-artifacts/` at the repository root. The backup is Git-ignored.
