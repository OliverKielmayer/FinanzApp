<#
.SYNOPSIS
    Holt den Laborbestand frisch aus dem Betrieb.

.DESCRIPTION
    Das Labor ist eine Kopie, kein zweiter Betrieb. Nach einer Weile steht darin, was man
    hineinprobiert hat - und das ist gut so, bis man wieder von vorn ansehen will, wie sich
    eine Regel am echten Bestand verhaelt. Dann setzt dieses Skript es zurueck.

    Die Datenbank wird mit VACUUM INTO geholt, nicht mit Copy-Item: Eine Dateikopie einer
    laufenden SQLite-Datenbank kann mitten in einem Schreibvorgang entstehen und ist dann
    in sich widerspruechlich. VACUUM INTO liefert einen stimmigen Stand, auch waehrend der
    Betrieb schreibt.

    Die Belege kommen mit robocopy /MIR. Beim ersten Mal sind das rund 2 GB; danach nur
    noch, was sich geaendert hat.

    Die Richtung ist fest verdrahtet: Betrieb -> Labor, nie umgekehrt. Ein Schalter dafuer
    waere der eine Schalter, den irgendwann jemand falsch herum stellt.

.PARAMETER NurDatenbank
    Nur die Datenbank holen, die Belege stehen lassen. Dauert Sekunden statt Minuten und
    reicht fuer alles, was keine Datei anfasst.

.PARAMETER Betrieb
    Der Datenordner des Betriebs. Standard: C:\FinanzApp\daten

.PARAMETER Labor
    Der Datenordner des Labors. Standard: C:\FinanzApp\labor\daten

.EXAMPLE
    .\werkzeuge\labor-auffrischen.ps1 -NurDatenbank
#>
[CmdletBinding()]
param(
    [switch] $NurDatenbank,
    [string] $Betrieb = 'C:\FinanzApp\daten',
    [string] $Labor   = 'C:\FinanzApp\labor\daten'
)

$ErrorActionPreference = 'Stop'

# Dieselben zwei Ordner waeren kein Auffrischen, sondern ein Loeschen.
if ((Resolve-Path $Betrieb).Path -eq (Resolve-Path $Labor -ErrorAction SilentlyContinue).Path) {
    throw "Betrieb und Labor zeigen auf denselben Ordner. Nichts getan."
}
if (-not (Test-Path (Join-Path $Betrieb 'finanzapp.db'))) {
    throw "Im Betriebsordner liegt keine finanzapp.db: $Betrieb"
}

Write-Output "Betrieb: $Betrieb"
Write-Output "Labor:   $Labor"
Write-Output ""

# Das Labor muss stehen, solange die Datenbank unter ihm ausgetauscht wird.
$lief = (docker compose -p finanzapp-labor -f docker-compose.labor.yml ps -q labor)
if ($lief) {
    Write-Output "Labor anhalten ..."
    docker compose -p finanzapp-labor -f docker-compose.labor.yml stop labor | Out-Null
}

New-Item -ItemType Directory -Force $Labor | Out-Null

Write-Output "Datenbank holen (VACUUM INTO) ..."
foreach ($e in '', '-wal', '-shm') {
    $f = (Join-Path $Labor "finanzapp.db$e")
    if (Test-Path $f) { Remove-Item $f -Force }
}
$quelle = (Join-Path $Betrieb 'finanzapp.db') -replace '\\', '/'
$ziel   = (Join-Path $Labor   'finanzapp.db') -replace '\\', '/'
$py = @"
import sqlite3
d = sqlite3.connect('file:$quelle?mode=ro', uri=True)
d.execute("VACUUM INTO '$ziel'")
d.close()

# VACUUM INTO legt eine FRISCHE Datenbank an - mit Standardwerten, nicht mit denen der
# Quelle. Der Betrieb laeuft im WAL-Modus, die Kopie kaeme ohne diese Zeilen im
# Rollback-Modus heraus, und dort sperrt jeder Leser den Schreiber aus. Im Labor sah das
# am 18.12.2026 so aus: Die Seite blieb auf Schritt eins stehen, und im Protokoll stand
# 'database is locked'. Gefunden hat das keine Pruefung, sondern der erste Versuch,
# wirklich damit zu arbeiten.
k = sqlite3.connect('$ziel')
k.execute('PRAGMA journal_mode = WAL')
modus = k.execute('PRAGMA journal_mode').fetchone()[0]
k.close()

if modus != 'wal':
    raise SystemExit('Die Kopie steht im Modus %s statt wal.' % modus)
"@
$py | python -I -
if ($LASTEXITCODE -ne 0) { throw "Die Datenbankkopie ist nicht zustande gekommen." }
Write-Output ("   {0:N1} MB, journal_mode = wal" -f ((Get-Item $ziel).Length / 1MB))

if ($NurDatenbank) {
    Write-Output "Belege uebersprungen (-NurDatenbank)."
} else {
    Write-Output "Belege abgleichen (robocopy /MIR) ..."
    $null = robocopy (Join-Path $Betrieb 'Dokumente') (Join-Path $Labor 'Dokumente') /MIR /NFL /NDL /NJH /NJS /R:1 /W:1 /MT:8
    # robocopy meldet 0-7 als Erfolg; ab 8 ist etwas schiefgegangen.
    if ($LASTEXITCODE -ge 8) { throw "robocopy meldet Code $LASTEXITCODE" }
    Write-Output "   fertig (Code $LASTEXITCODE)"
}

# Die Sitzungsschluessel bleiben die des Labors: sonst waere nach jedem Auffrischen jede
# Anmeldung im Betrieb ungueltig, weil beide denselben Schluesselbund traegen.
Write-Output ""
if ($lief) {
    Write-Output "Labor wieder starten ..."
    docker compose -p finanzapp-labor -f docker-compose.labor.yml --env-file .env.labor up -d | Out-Null
}
Write-Output "Labor aufgefrischt."
