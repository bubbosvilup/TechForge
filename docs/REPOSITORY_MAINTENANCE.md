# Repository consolidation — 2026-12-06

The owner requested consolidation before further layout and dynamic device-diagram development. All local and fetched origin branch tips were checked for ancestry. They form one development line ending at `aa5b457c0efd2d7fae4bd66cc8e6c63f2d01201b` (notebook optimization). Consolidation onto `main` preserves every existing commit without squashing, force-pushing or recreating D06.1. Fully contained feature/integration branch references can then be removed. A verified full Git bundle was saved outside the checkout before consolidation.

## Maintenance changes

- The root solution already contains all projects and both test suites. Keep the smaller diagnostic solution as a useful focused entry point; do not sum its test results twice.
- Rename iteration-specific presentation tests and synthetic fixtures for their current responsibilities. Retain the assertions: firmware placeholders, memory grouping, unknown capacities, provenance and sensor retention still protect current behavior. No obsolete test was identified for deletion. Legacy protocol, schema and recovery tests remain intentional compatibility coverage.
- Normalize repository text to LF using `.gitattributes`. Preserve original third-party licensing files byte for byte and retain labelled synthetic previews and their acceptance records.
- Mark checkpoint manifests as historical and add current verification to the README. Earlier milestone failures remain part of the historical record rather than being silently rewritten.

## Verification

Normal NuGet restore with auditing enabled succeeded. The complete Debug build passed with zero warnings and zero errors. The complete solution passed 202 application and 247 diagnostic tests: **449 unique tests, zero skipped**. Tests use synthetic data, isolated roots and mocked inference. Neither real hardware collection nor native repair commands nor live AI was invoked.

Tracked paths were checked for data stores, credentials, private keys, certificates, temporary files and build binaries; none were found. A targeted credential-pattern scan found no matches. Relative Markdown documentation links resolve. Upstream licensing bytes are retained. The staged whitespace check passed. `git fsck --full --no-reflogs` found no corrupt or missing objects; existing dangling trees were left intact.

## Remaining acceptance

Passing tests do not establish production readiness. Physical device behavior, notebook-specific layouts, final visual acceptance, trusted LAN/TLS and live inference still require the documented acceptance procedures. Historical intermittent pairing and DPAPI failures remain relevant to physical acceptance; neither reproduced in this consolidation run. Windows Update, installation, repair and reboot adapters retain their existing blockers. See the [Alpha acceptance plan](ALPHA_ACCEPTANCE_PLAN.md).

This checkpoint performs repository maintenance only. It does not begin a new implementation milestone or change execution/authorization contracts.
