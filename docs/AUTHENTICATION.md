# Official ChatGPT subscription integration - findings 2026-11-30

## Decision and eligibility

ChatGPT subscription authorization is the primary future path. OpenRouter is the immediately available implementation; the OpenAI API-key adapter is optional and inactive by default. No separately billed OpenAI key is required. No OAuth registration, authorization attempt, license change, publication, commit or push was performed.

The [official quickstart](https://developers.openai.com/siwc/quickstart) describes eligible ChatGPT Plus/Pro users, all open-source partners and selected private clients; selected commercial partners have a limited trial. This is eligibility-dependent plan usage, not unlimited API access or a promise that every Plus account can authorize every client. Identity sign-in alone does not grant inference permission.

The [OSS overview](https://developers.openai.com/siwc/token-sharing-open-source) addresses open-source and locally hosted apps; paid or remotely hosted products are directed to the interest form. The docs do not provide a complete qualification/approval checklist for an unpublished, unlicensed private local application. Windows/WPF is not itself a stated exclusion.

| Owner question | Exact published requirement / current blocker |
| --- | --- |
| Must TechForge use a specific license? | The cited guides prescribe no SPDX identifier, named license or OSI-license list. This checkout has no LICENSE file, so an open-source release has not been established. A remote URL alone does not grant source rights. Owner selection of license/rights is unresolved; no license was added. |
| Must the repository be public or on GitHub? | These guides do not prescribe a public URL, GitHub hosting, public-repository verification or a publication-before-registration step. We cannot invent one or conclude that private eligibility is automatic. Remote visibility was not used as evidence of eligibility. No publication was performed. |
| Is TechForge already admitted as a private client? | No evidence of selection/admission or eligible issued grant is available. If retaining private distribution, obtain authoritative confirmation of that route; if selecting OSS distribution, the owner must resolve licensing/publication decisions first. |
| Is a pre-issued commercial client secret required for the documented OSS direct flow? | No. First registration uses the documented dynamic entrypoint and returns an account/workspace-bound issued client ID. This is a real registration and requires owner approval before TechForge attempts it. |
| Is the user's Plus subscription enough? | Eligible plan/account/workspace plus granted inference permission and available limits/credits must be verified by the real flow. None has been tested here. |

Absence of a published license/publication checklist is a documentation gap, not an exemption or evidence that TechForge qualifies. There is no justified claim that changing the license or making the repository public would by itself guarantee acceptance. The user has expressly withheld authorization for those actions.

## Required registration implementation after owner authorization

The [sign-in contract](https://developers.openai.com/siwc/token-sharing-open-source/sign-in) requires:

- System-browser authorization code flow; fresh PKCE S256 verifier/challenge, state and nonce per attempt.
- Stable opaque `ext_agent_host_id` persisted for each Hub, actual `agent_name_hint=TechForge` on first registration, and initial `client_id=dynamic_agent_client`.
- A listener on HTTP `127.0.0.1`, fixed callback scheme/host/path; only its port may vary. Each attempt must use the exact same URI in authorization and exchange.
- Identity scopes `openid profile email` plus `offline_access resource.invoke chatgpt.tokens.use.direct`; resource `https://api.openai.com/v1`.
- Callback state/error checks; retain the returned issued `client_id` for that validated account/workspace. Never exchange using the dynamic entrypoint ID. No secret or partner API key is required.
- ID-token JWKS/signature, issuer, audience, expiry and nonce validation; returning identity consistency and granted `chatgpt.tokens.use.direct` before inference.

This authorization/validation code is not yet implemented. No fake sign-in button, private endpoint, token harvesting or reuse of another application's grant is included.

## Account lifecycle and inference work still required

Implement separate protected records per verified account/issued registration, account switching, atomic rotating-refresh updates with serialized refresh, expiry handling and sign-out/revocation. Preserve the stable host identity. Keep everything on Hub; no personal subscription credentials on a customer-device client. [Accounts and sessions](https://developers.openai.com/siwc/token-sharing-open-source/profiles-and-sessions).

Use the OAuth account's `/v1/models` catalog (its `models`, `slug`, `display_name`, `visibility` contract differs from API-key discovery) and `/v1/responses`, with bearer access token, explicit context, `store:false`, `stream:true`. This integration uses public API endpoints, not ChatGPT backend-api routes. [Models and inference](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference).

A dedicated request policy is necessary: the current subscription preview rejects `max_output_tokens`, several sampling/state fields and unsupported hosted tools; it cannot safely be enabled by replacing an API key in the existing adapter. HTTP history must be reconstructed locally; no persistent previous_response_id assumption. Respect model/account input capability and completion semantics. [Preview limitations](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations).

Add approved Continue with ChatGPT branding, active-plan indication, first-use explanation and Manage usage links; limit errors must lead to usage management. Never substitute API billing when subscription capacity runs out. [UI/UX requirements](https://developers.openai.com/siwc/ui-ux-guidelines).

Remaining gates are therefore: owner distribution/eligibility decision or private-client confirmation; explicit approval to register; secure OAuth/account lifecycle implementation and tests; legitimate account consent/grant validation; and synthetic live acceptance of model catalog, streaming, vision and schema-memory behavior under the actual plan. All current application functionality remains usable with local storage and configured OpenRouter while these gates remain unresolved.


M09 command authorization uses the existing repair-session permit and local elevated Workbench token. It is independent of AI provider authentication. [Command authorization](COMMAND_EXECUTION_ENGINE.md#execution-and-authorization)
