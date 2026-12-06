[CmdletBinding()]
param(
    [string]$DotnetPath = 'dotnet',
    [string]$OutputRoot = (Join-Path $PSScriptRoot '../artifacts/checkpoint-hardware-tests')
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$deliveryRoot = [IO.Path]::GetFullPath($OutputRoot)
if ((Test-Path -LiteralPath $deliveryRoot) -and (Get-ChildItem -LiteralPath $deliveryRoot -Force | Select-Object -First 1)) {
    throw 'Choose a new or empty delivery directory. Existing files are never deleted or overwritten.'
}
New-Item -ItemType Directory -Path $deliveryRoot -Force | Out-Null
function Invoke-Dotnet {
    param([string[]]$Arguments)
    & $DotnetPath @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed with exit code $LASTEXITCODE" }
}

# Sequential publication avoids shared-reference output races. No application or listener is started.
foreach ($application in @(@{ Project = 'TechForge.App'; Folder = 'Hub' }, @{ Project = 'TechForge.Workbench'; Folder = 'Workbench-USB' })) {
    $destination = Join-Path $deliveryRoot $application.Folder
    Invoke-Dotnet -Arguments @('publish', (Join-Path $repositoryRoot "src/$($application.Project)"), '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', $destination)
    $licenses = Join-Path $destination 'ThirdParty'
    New-Item -ItemType Directory -Path $licenses | Out-Null
    foreach ($license in @('LHM-0.9.6-LICENSE', 'LHM-0.9.6-THIRD-PARTY-NOTICES.txt', 'upstream/DiskSpd-LICENSE.txt', 'upstream/CrystalDiskInfo-LICENSE.txt')) {
        Copy-Item -LiteralPath (Join-Path $repositoryRoot "docs/diagnostics-v2/$license") -Destination $licenses
    }
    if ($application.Folder -eq 'Hub') {
        foreach ($notice in @('PdfPig-0.1.16-LICENSE.txt', 'PdfPig-0.1.16-NOTICES.txt', 'PdfPig-SOURCE.md')) {
            Copy-Item -LiteralPath (Join-Path $repositoryRoot "docs/diagnostics-v2/upstream/$notice") -Destination $licenses
        }
    }
}
$worker = Join-Path $deliveryRoot 'Workbench-USB/DiagnosticWorker/TechForge.Diagnostics.Worker.exe'
if (!(Test-Path -LiteralPath $worker)) { throw 'The portable distribution is missing its verification worker.' }

$catalogSource = Join-Path $repositoryRoot 'catalog/devices'
$catalogOutput = Join-Path $deliveryRoot 'Catalogo'
New-Item -ItemType Directory -Path $catalogOutput | Out-Null
$validationRoot = Join-Path $repositoryRoot ('artifacts/catalog-package-' + [Guid]::NewGuid().ToString('N'))
Invoke-Dotnet -Arguments @('build', (Join-Path $repositoryRoot 'tools/TechForge.Catalog.Cli'), '-c', 'Release', '-v', 'quiet')
$catalogStatus = Invoke-Dotnet -Arguments @((Join-Path $repositoryRoot 'tools/TechForge.Catalog.Cli/bin/Release/net10.0/TechForge.Catalog.Cli.dll'), 'validate', '--source', $catalogSource, '--cache', $validationRoot)
($catalogStatus -join [Environment]::NewLine) | Set-Content -LiteralPath (Join-Path $catalogOutput 'coverage.json') -Encoding utf8
Copy-Item -LiteralPath (Join-Path $validationRoot 'ReferenceCatalog/device-reference-index.sqlite') -Destination (Join-Path $catalogOutput 'TechForge-device-catalog.sqlite')
foreach ($name in @('devices.jsonl', 'sources.jsonl')) {
    $writer = [IO.StreamWriter]::new((Join-Path $catalogOutput $name), $false, [Text.UTF8Encoding]::new($false))
    try {
        foreach ($file in (Get-ChildItem -LiteralPath $catalogSource -Recurse -File -Filter $name | Sort-Object FullName)) {
            foreach ($line in [IO.File]::ReadLines($file.FullName)) { if (![string]::IsNullOrWhiteSpace($line)) { $writer.WriteLine($line) } }
        }
    }
    finally { $writer.Dispose() }
}
Copy-Item -LiteralPath (Join-Path $repositoryRoot 'docs/HARDWARE_VERIFICATION.md') -Destination (Join-Path $deliveryRoot 'HARDWARE_VERIFICATION.md')
Copy-Item -LiteralPath (Join-Path $repositoryRoot 'docs/HARDWARE_CHECKPOINT_20261206.md') -Destination (Join-Path $deliveryRoot 'CHECKPOINT.md')
Copy-Item -LiteralPath (Join-Path $repositoryRoot 'docs/LOCAL_QUICKSTART.md') -Destination (Join-Path $deliveryRoot 'QUICKSTART_LOCALE.md')
@'
TECHFORGE - CHECKPOINT DI SVILUPPO, NON CERTIFICAZIONE HARDWARE

Hub/TechForge.App.exe: applicazione principale sul computer del laboratorio.
Workbench-USB/TechForge.Workbench.exe: copiare TUTTA la cartella sulla USB, incluso DiagnosticWorker.
Il runtime Windows x64 e incluso. Nessun servizio o listener parte automaticamente.
I dati predefiniti sono in Data accanto all'eseguibile; per l'archivio esistente configura esplicitamente lo stesso percorso prima dell'avvio.
Il Workbench richiede associazione e approvazione sul medesimo Hub.
Per provare entrambe le app sullo stesso PC: QUICKSTART_LOCALE.md, HTTPS locale e fiducia del certificato configurata manualmente.
Il telefono usa /capture/ su quel Hub; LAN richiede HTTPS e certificato attendibile esplicitamente configurati.

Verifiche: suite RAM configurabile, memoria virtuale o pagine fisiche AWE, CPU a risultati noti,
monitoraggio continuo affiancabile alla suite, SMART e verifiche Windows gia disponibili.
AWE richiede un diritto Windows gia assegnato: nessun driver, modifica di policy o fallback automatico.
Zero differenze non certifica la salute. RAM occupata da Windows, GPU/VRAM e prove fisiche complete restano fuori copertura.
Le prove possono generare calore e un PC instabile puo bloccarsi; partire con budget prudenti.

Catalogo: riferimenti pubblici incompleti con provenienza; non migliaia di layout verificati.
Solo due schemi semplificati sono revisionati. I documenti originali non sono redistribuiti.
Nessun dato cliente, archivio del laboratorio o credenziale e incluso.
'@ | Set-Content -LiteralPath (Join-Path $deliveryRoot 'LEGGIMI.txt') -Encoding utf8
$manifest = @(Get-ChildItem -LiteralPath $deliveryRoot -Recurse -File | Sort-Object FullName | ForEach-Object {
    [ordered]@{ path = [IO.Path]::GetRelativePath($deliveryRoot, $_.FullName).Replace('\', '/'); bytes = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
ConvertTo-Json -InputObject $manifest -Depth 4 | Set-Content -LiteralPath (Join-Path $deliveryRoot 'SHA256.json') -Encoding utf8
Write-Output "Delivery: $deliveryRoot"
