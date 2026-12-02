# Conversation import privacy

Import starts from an explicitly selected file. Parsing, preview, filtering, duplicate detection and committing run locally. HTML scripts, external resources and archive entry paths never execute or determine a destination on disk. Archive reads and extracted text are bounded. Source text remains untrusted in previews and AI requests.

Staging can contain unrelated or sensitive conversation text before selection. Up to eight active stages can be retained under the configured TechForge data root with a 96 MiB serialized limit per stage. Images and retained generic originals use generated file names. Stages survive app exit and remain until explicitly removed. Remove stages through the import workspace when review or pending image transfers are finished. The original source file remains in its selected location. Copied evidence in committed cases or references follows the corresponding local record's retention.

Optional AI analysis requires configured external-processing consent and explicit review of the redacted, editable outgoing selection. Each request is capped at 80 selected messages and at the smaller of 18,000 characters or the configured context limit. Payloads contain selected text and roles. Images, original files and unselected conversation bodies stay local. Review the final outgoing text for residual sensitive information before approval.

Analysis uses the configured memory provider and model with applicable catalog, free-only and unit-price checks. TechForge records the attempt and available usage locally and does not automatically retry inference. The returned structure is validated against the reviewed source indices. Proposed ranges and metadata remain suggestions until the operator explicitly makes import decisions. Continuing a case with AI follows the normal case review, consent and provider rules.

See [workflow and authorized-device checks](CONVERSATION_IMPORT.md).
