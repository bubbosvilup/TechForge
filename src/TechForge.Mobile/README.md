# Shared Hub networking boundary

Embedded ASP.NET Core 10 Kestrel lifecycle, network/TLS validation, ephemeral two-stage device pairing, authorized HTTP/SSE and an embedded buildless Italian responsive client shared by Capture and browser Workbench. Depends on Core and AI; no WPF or Infrastructure dependency. App supplies its existing singleton storage, attachment service and AI engine. No listener starts automatically, no client database/provider keys and no arbitrary filesystem hosting.

See docs/HUB_NETWORKING.md for deployment, security, protocol, limits, performed checks and outstanding trusted-LAN/physical-browser acceptance. Future portable Workbench and machine collectors are not implemented.
