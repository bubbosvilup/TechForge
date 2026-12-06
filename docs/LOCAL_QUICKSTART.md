# Same-PC hardware quick start

Hub's default HTTP development listener supports the local browser. Native Workbench requires HTTPS. Explicit loopback HTTPS now bridges these two apps without enabling LAN or bypassing certificate validation. It binds only 127.0.0.1, accepts only localhost/127.0.0.1 host names, requires the existing certificate checks and marks session cookies Secure. Default HTTP behavior is unchanged.

## One-time certificate trust

The operator must configure trust manually. TechForge neither creates nor trusts a certificate, edits the firewall, nor opens a listener at startup. On this development PC the existing .NET 10 SDK can be invoked in Windows PowerShell:

```powershell
& "$env:TEMP\techforge-dotnet-sdk\dotnet.exe" dev-certs https --trust
```

This explicitly trusts the ASP.NET Core development certificate for the current Windows user; review/accept its Windows confirmation yourself. If using a normal SDK installation, use `dotnet dev-certs https --trust`. Do not export the private key or use `--clean`. [Official command documentation](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-dev-certs).

The already present development certificate was inspected read-only and its chain was untrusted before operator setup. No trust-store modification was performed by this task. A missing/untrusted certificate is an explicit blocker, not a reason to bypass TLS.

## Start the two applications

1. Launch `Hub/TechForge.App.exe` from the hardware delivery. Its default archive is `Hub/Data`; select an existing archive explicitly before launch if needed. No previous lab archive is copied into the delivery.
2. Select **Nuova conversazione**, enter **PROVA - PC personale**, and select **Inizia conversazione**. Keep this case selected.
3. Open **Hub / dispositivi**. Set interface IP **127.0.0.1**, port **8787**, HTTPS name **localhost**. Leave **LAN HTTPS** and **Certificato nello store LocalMachine** unchecked. Check **HTTPS locale per Workbench sullo stesso PC**.
4. Click **Seleziona certificato localhost attendibile**. This only reads CurrentUser/Personal and validates the certificate; it does not change trust. Click **Avvia Hub**. The resulting endpoint must be **https://localhost:8787**.
5. Click **Associa PC alla lavorazione corrente**, then **Copia codice temporaneo**.
6. Launch `Workbench-USB/TechForge.Workbench.exe`. In **Associazione e accesso**, enter **https://localhost:8787**, paste the code, and click **Associa al caso**.
7. Return to Hub controls, scroll to the device list, and click **Approva questo dispositivo** for that Workbench. The native app should display the selected case and enable chat/local actions.

Keep both apps open. No AI key, paid inference, SDK installation for the binaries, LAN access or administrative elevation is required for these initial virtual-memory/CPU checks. Responses from AI require separate provider configuration; saving chat messages and running the local tests does not.

## First supervised checks

- Click **Rileva computer** and approve acquisition. Inspect CPU, memory/modules and storage; unknown or illustrative positions remain explicit.
- In **Monitoraggio**, click **Avvia monitoraggio** and approve it. It continues until stopped/disconnected/expired and can coexist with one configured RAM/CPU suite.
- In **Verifiche > Configura suite RAM**, begin with **256 MiB**, **1 pass**, **Standard**, **Memoria virtuale Windows**, **60 seconds** maximum and **0 seconds** retention. Confirm the plan and its separate exact-operation approval. Check progress and the resulting case evidence.
- Then try **Configura verifica CPU** with **1 worker / 15 seconds**. Check progress, continued chat/monitoring and independent stop controls.
- Check that the result reached Hub before disconnecting. A successful scoped check does not certify the component healthy. AWE, larger budgets and prolonged loads are subsequent supervised acceptance, not this startup check.

## Verification boundary

The complete Release solution passes **540/540** tests: 254 Core, 285 Diagnostics and one Workbench WPF integration suite. Seven new cases exercise explicit local HTTPS address/host limits, mutually exclusive LAN, certificate requirement, failure before listener startup and continued default HTTP operation. No certificate trust or firewall rule was installed by the tests. Positive system-trusted HTTPS pairing and actual hardware load in the user's selected case still require the manual operator steps above.
