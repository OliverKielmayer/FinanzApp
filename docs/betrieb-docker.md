# Die FinanzApp in Docker

Diese Anleitung beschreibt eine Aufstellung im eigenen Heimnetz: Die Anwendung läuft in einem
Container, das Handy erreicht sie über den WireGuard-Tunnel der Fritzbox. Für die Entwicklung
auf dem eigenen Rechner siehe die [README](../README.md) — daran ändert sich nichts.

## Was läuft

```
Handy ──WireGuard──▶ Fritzbox ──▶ Rechner:5111 ──▶ finanzapp (8080)
                                                        │
Scanner ──▶ Scaneingang-Ordner ──▶ ordnerdienst ────────┘
```

| Container | Aufgabe | Daten |
| --- | --- | --- |
| `finanzapp` | API **und** Blazor-Client in einem Prozess | `/daten` — Datenbank und Belege |
| `ordnerdienst` | Belege aus dem überwachten Ordner und aus dem Postfach | `/scaneingang` |

Kein Datenbank-Container: SQLite ist eine Datei und liegt in `/daten`. Kein eigener
Web-Container: Die API liefert den Client selbst aus, beide teilen sich einen Ursprung.

## Voraussetzungen

- **Docker Desktop** mit Compose (`docker compose version`).
- Der Rechner muss **laufen und wach sein**, solange die App erreichbar sein soll. Ein Rechner
  im Energiesparmodus beantwortet keine Anfragen — das Handy bekommt dann eine
  Zeitüberschreitung und keinen Fehler, der sagt, woran es liegt.
- Docker Desktop startet nicht von selbst mit Windows. Wer die App auch nach einem Neustart
  erreichen will, schaltet das in dessen Einstellungen ein (*General → Start Docker Desktop
  when you sign in*). Die Container selbst stehen auf `restart: unless-stopped` und kommen
  dann von allein wieder hoch.

## 1. Einstellungen

```
cp .env.example .env
```

Dann `.env` ausfüllen. Was wohin gehört, steht in der Datei selbst. Zwingend sind:

| Eintrag | Bedeutung |
| --- | --- |
| `FINANZAPP_DATEN` | Ordner für Datenbank **und** Belege, wird nach `/daten` eingehängt |
| `FINANZAPP_SCANEINGANG` | der überwachte Scaneingang, wird nach `/scaneingang` eingehängt |
| `ORDNERDIENST_EMAIL`, `ORDNERDIENST_PASSWORT` | der Zugang, mit dem sich der Ordnerdienst anmeldet |
| `HTTP_UNVERSCHLUESSELT` | muss `true` sein, solange kein Reverse Proxy davorsteht — siehe unten |

`.env` steht in `.gitignore` und gehört nicht ins Repository. Sie trägt alle Zugänge dieser
Aufstellung und gehört gesichert, getrennt von der Datensicherung.

> **Production heißt: keine user-secrets.** Was heute in `dotnet user-secrets` steht, lädt der
> Container nicht. Die Registrierungsnummer der Deutschen Kreditwirtschaft, das Kennwort des
> Ordnerdienstes und das des Postfachs müssen in die `.env`, sonst fehlen sie wortlos.

## 2. Die Daten umziehen — vor dem ersten Start

**Das ist der Schritt, an dem es schiefgeht, wenn man ihn vergisst.** Findet die Anwendung eine
leere Datenbank, legt sie den Demo-Haushalt an — und es steht eine fremde Anwendung da, mit
fremden Zahlen. Rückgängig macht man das nur, indem man die Datei wieder wegwirft.

Vorher sicherstellen, dass **keine** FinanzApp läuft: weder `dotnet run`, noch Visual Studio,
noch ein Windows-Dienst. SQLite im Betrieb zu kopieren ergibt eine Datei, der man den Schaden
nicht ansieht.

```
Copy-Item src\FinanzApp.Api\finanzapp.db C:\FinanzApp\daten\
Copy-Item src\FinanzApp.Api\App_Data\Dokumente C:\FinanzApp\daten\ -Recurse
```

Danach liegen unter `FINANZAPP_DATEN`:

```
finanzapp.db
Dokumente\...
```

Beim ersten Start kommt ein dritter Eintrag dazu: `schluessel\`. Darin liegt der Schlüsselbund,
mit dem das Sitzungs-Cookie verschlüsselt wird. Er steht hier und nicht im Container, weil er
sonst bei jedem Neubau verloren ginge — und dann wäre jede offene Sitzung ungültig, ohne dass
jemand etwas geändert hätte. Verschlüsselt ist er nicht; wer den Ordner lesen kann, liest
ohnehin die Belege und die Datenbank.

Das Original bleibt liegen. Es ist ab jetzt ein Stand von gestern und kein Ersatz für eine
Sicherung — ab dem ersten Start des Containers wächst nur noch die Kopie.

## 3. Starten

```
docker compose up -d --build
```

Das erste Mal dauert einige Minuten: Basisabbilder, NuGet-Pakete, der WebAssembly-Client.

Nachsehen, ob es lief:

```
docker compose logs -f finanzapp
```

Erwartet wird `Now listening on: http://[::]:8080` und, weil `HTTP_UNVERSCHLUESSELT=true` steht,
eine Warnung zum ungeschützten Sitzungs-Cookie. Die Warnung ist Absicht — sie soll auffallen,
wenn der Schalter irgendwann stehen bleibt, obwohl inzwischen ein Zertifikat davorsteht.

Dann im Browser des Rechners: <http://localhost:5111>

## 4. Vom Handy aus

Die Adresse des Rechners im Heimnetz:

```
ipconfig
```

Gesucht ist die IPv4-Adresse des Netzwerkadapters, mit dem der Rechner an der Fritzbox hängt —
je nach Einrichtung der Fritzbox `192.168.178.x` oder `192.168.0.x`.

> **Ein Rechner hat meist mehrere Adressen, und nur eine trägt.** Neben WLAN und Kabel stehen
> dort die virtuellen Adapter von Docker und WSL (`172.x`) und, bei einer Dockingstation, deren
> eigener Netzwerkanschluss — der eine Adresse behält, auch wenn nichts daran hängt. Welche
> wirklich antwortet, sagt ein Versuch vom Rechner selbst:
>
> ```
> curl -m 5 -o NUL -w "%{http_code}" http://<adresse>:5111/
> ```
>
> `200` heißt: diese ist es. Eine Zeitüberschreitung heißt: die nächste probieren.

Am Handy den WireGuard-Tunnel einschalten, dann `http://<adresse>:5111` aufrufen.

> **Kommt nichts an, ist es fast immer die Windows-Firewall.** Sie lässt Anfragen aus dem Netz
> auf einen veröffentlichten Port nicht ohne Weiteres durch. Beim ersten Mal fragt sie in einem
> Dialog; wurde der weggeklickt, muss die Regel von Hand nach. Zweitverdächtig: Der Rechner
> schläft, oder der Tunnel leitet nur Internetverkehr und nicht das Heimnetz.

### Was über `http://` nicht geht

Browser sperren im ungesicherten Kontext mehr als nur das Cookie:

- **Kein Symbol auf dem Startbildschirm.** Der Service Worker meldet sich nicht an, damit gibt
  es die Anwendung nicht als App und nicht ohne Netz — nur als Lesezeichen.
- **Keine Kamera in der Seite.** Die Vorschau mit Auslöser bleibt zu und sagt das auch an. Einen
  Beleg zu fotografieren geht trotzdem: über den Dateiwähler, der am Telefon die Kamera-App
  anbietet. Ein Schritt mehr, dasselbe Ergebnis.

Beides kommt zurück, sobald ein Zertifikat davorsteht (siehe unten).

## 5. Was im Container fehlt: die Texterkennung

Die Erkennung liegt in Windows und wird über ein eigenes Programm angesprochen, das auf
`net10.0-windows` zielt. Im Linux-Container gibt es sie nicht.

**Was das heißt:** PDFs mit Textebene werden weiterhin gelesen — im echten Bestand sind das 135
von 172 Belegen. Eingescannte Bilder ohne Textebene werden abgelegt und als ungelesen gemeldet;
das sind 36. Bei ihnen bleiben die Felder im Anlege-Formular leer und müssen von Hand gefüllt
werden. Verloren geht nichts.

Nachrüsten lässt sich das mit Tesseract: Die API ruft ein Programm mit `<bildpfad> <sprache>`
auf und liest JSON von der Standardausgabe. Ein Ersatz muss nur diesen Vertrag erfüllen — und
sich an denselben 36 Belegen messen lassen, bevor man ihm glaubt.

## 6. Sichern

Alles, was zählt, liegt in zwei Dingen: dem Ordner `FINANZAPP_DATEN` und der Datei `.env`.
Beides getrennt sichern — die `.env` trägt die Zugänge, der Ordner die Daten.

Die Datenbank im Betrieb zu kopieren ist keine Sicherung. Vorher anhalten:

```
docker compose stop finanzapp
```

## 7. Eine neue Fassung einspielen

Die App bringt ihr Schema selbst mit: Beim Start sieht sie nach, welche Migrationen fehlen, und
spielt sie ein. Das heißt auch, dass ein Container, der monatelang läuft, auf einem alten
Schema steht, während der Quelltext längst weiter ist — am 09.12.2026 fehlten neun Migrationen
in der laufenden Aufstellung, und damit alles von Personen bis zur Steuerakte.

**Der Weg, in dieser Reihenfolge:**

```
docker compose stop finanzapp ordnerdienst
```

Dann sichern — erst jetzt, nicht vorher. Im Betrieb steht ein Teil der Daten im
Schreibprotokoll (`finanzapp.db-wal`) und nicht in der Datenbankdatei; beim sauberen Anhalten
wandert es hinein. Eine Kopie des laufenden Ordners wäre unvollständig, und man merkte es erst,
wenn man sie braucht:

```
Copy-Item C:\FinanzApp\daten\finanzapp.db C:\FinanzApp\daten\finanzapp.db.vor-<datum>
```

Jetzt bauen und starten. Der Bau holt den aktuellen Quelltext ins Abbild; die Migrationen
laufen beim ersten Start von selbst:

```
docker compose up -d --build
```

Und nachsehen, dass sie durchgelaufen sind:

```
docker compose logs finanzapp | Select-String "Applying migration"
```

**Was dabei schiefgehen kann.** SQLite kann eine Spalte nicht ändern, ohne die Tabelle
neu zu bauen, und das geht nicht innerhalb einer Transaktion. EF Core warnt beim Lauf
entsprechend: Bricht der Container mitten in einer solchen Migration ab, steht die Datenbank
halb migriert da und muss von Hand zurückgedreht werden. Darum die Sicherung, und darum
während des Starts nichts anderes auf dem Rechner anstoßen, was ihn in die Knie zwingt.

**Vorher proben, wenn länger nichts eingespielt wurde.** Eine Kopie der Datenbank in einen
leeren Ordner legen, die API von Hand dagegen starten und zählen, was danach darin steht:

```
$kopie = "$env:TEMP\migprobe"
New-Item -ItemType Directory -Force $kopie | Out-Null
Copy-Item C:\FinanzApp\daten\finanzapp.db "$kopie\kopie.db"
$env:ConnectionStrings__FinanzApp = "Data Source=$kopie\kopie.db"
dotnet run --project src\FinanzApp.Api -c Release
```

Der Schlüssel heißt **`ConnectionStrings__FinanzApp`**, nicht `__Default`: Mit dem falschen
Namen startet die App klaglos, legt sich eine eigene leere Datenbank daneben und migriert die
Kopie nie — ein Probelauf, der nichts probt und trotzdem grün aussieht.

Was die Probe am 09.12.2026 zeigte: keine Zeile verloren, vierzehn Tabellen dazu, und eine
Zeile je Benutzer in der neuen Personentabelle. Datenverändernde Schritte stecken nur in drei
Migrationen (`Personen`, `Rechtestufe`, `Gemeinschaftsmerkmal`), und alle drei tragen nach,
statt zu löschen.

## 8. Das Labor

Bis zum 18.12.2026 gab es genau eine Aufstellung, und die hielt die gültigen Daten. Jeder
Versuch — eine neue Leseregel, ein geänderter Ablageweg, eine Übernahme, die man einmal
sehen will — lief damit im Archiv. Das geht so lange gut, bis es einmal nicht gut geht.

Daneben steht jetzt das **Labor**: dieselbe Anwendung, eigener Bestand, kein Weg nach
draußen.

| | Betrieb | Labor |
|---|---|---|
| Port | 5111, alle Schnittstellen | 5112, **nur dieser Rechner** |
| Daten | `C:\FinanzApp\daten` | `C:\FinanzApp\labor\daten` |
| Bank, Postausgang, Claude | wie eingestellt | **fest zugenagelt** |
| Ordnerdienst | ja | nein |
| Oben im Schirm | nichts | orangefarbenes Band „LABOR“ |

### Starten und anhalten

Jeder Aufruf braucht **beide** Angaben — den Projektnamen und die `.env.labor`:

```
docker compose -p finanzapp-labor -f docker-compose.labor.yml --env-file .env.labor up -d
docker compose -p finanzapp-labor -f docker-compose.labor.yml --env-file .env.labor ps
docker compose -p finanzapp-labor -f docker-compose.labor.yml --env-file .env.labor down
```

Fehlt der Projektname, teilt sich das Labor Container und Netz mit dem Betrieb, und ein
`down` fasst die laufende Anwendung an. Fehlt die `.env.labor`, bricht schon das Einlesen
ab — `LABOR_DATEN` hat absichtlich keinen Standardwert.

Das ist lästig, und das soll es sein. Ein kurzer Befehl wäre einer, den man aus Gewohnheit
im falschen Fenster tippt.

### Auffrischen

Das Labor ist eine Kopie, kein zweiter Betrieb. Nach einer Weile steht darin, was man
hineinprobiert hat — und das ist gut so, bis man wieder von vorn ansehen will, wie sich
eine Regel am echten Bestand verhält:

```
.\werkzeuge\labor-auffrischen.ps1              # Datenbank und Belege
.\werkzeuge\labor-auffrischen.ps1 -NurDatenbank  # nur die Datenbank, Sekunden
```

Die Richtung ist fest verdrahtet: Betrieb → Labor, nie umgekehrt. Ein Schalter dafür wäre
der eine Schalter, den irgendwann jemand falsch herum stellt.

### Was fest steht und warum

In `docker-compose.labor.yml` stehen Bank, Postausgang und die Claude-Schnittstelle als
**leere Werte**, nicht als `${...}`. Das ist der Unterschied zwischen „ist gerade aus“ und
„kann nicht an“: Eine Einstellung, die man setzen kann, wird irgendwann gesetzt — beim
Kopieren einer Zeile, oder weil jemand die falsche Datei mit `--env-file` angibt.

`LaborAufstellungTests` hält diese Zeilen fest. Die Prüfung misst nicht, ob die Anwendung
läuft; sie misst, dass niemand den Riegel durch einen Schalter ersetzt hat.

Claude ist auch deshalb aus, weil im Labor Kopien echter Belege liegen und nur erfundene
Belege an die Schnittstelle gehen. Wer an diesem Weg arbeiten will, nimmt ein zweites,
leeres Labor mit erfundenen Belegen.

### Ob etwas läuft

```
curl http://localhost:5111/api/instanz
curl http://127.0.0.1:5112/api/instanz
```

Antwortet mit `{"label":"...","databaseReachable":true}`. **Nicht** mit `curl /api/health`
prüfen: Jeder unbekannte `/api`-Pfad bekommt von `MapFallbackToFile` die Startseite des
Clients — mit 200, auch wenn außer dem Webserver nichts läuft.

## 9. Später: auf einen eigenen Rechner umziehen

Es wechseln nur Pfade und Adressen:

1. Projektstand übertragen — gebraucht werden `docker-compose.yml`, `.env.example`,
   `Directory.Build.props` und `src/`.
2. `FINANZAPP_DATEN` und `FINANZAPP_SCANEINGANG` in der `.env` auf die dortigen Pfade setzen
   (`/srv/finanzapp/daten`, `/srv/finanzapp/scaneingang`).
3. Den Inhalt von `FINANZAPP_DATEN` hinüberkopieren — bei angehaltenem Container.
4. `docker compose up -d --build`.

Der Scaneingang muss dann dort liegen oder dorthin eingehängt sein. Und der Ordnerdienst darf
nur **einmal** laufen: Zwei Dienste am selben Ordner und am selben Postfach holen jeden Beleg
doppelt.

## 10. Später: ein Zertifikat davorstellen

Dann ändert sich dreierlei:

1. Ein Reverse Proxy (Caddy) nimmt 443 entgegen und reicht an `finanzapp:8080` weiter. Der
   Portverweis der Anwendung entfällt — sie ist nur noch über den Proxy erreichbar.
2. `HTTP_UNVERSCHLUESSELT` zurück auf `false`. Das Sitzungs-Cookie verlangt dann wieder eine
   verschlüsselte Verbindung.
3. **Der Ordnerdienst muss mit.** Er spricht heute `http://finanzapp:8080/` im Netz von Compose
   an und käme über die Anmeldung nicht hinaus, sobald das Cookie wieder `secure` trägt. Seine
   `BaseAddress` muss auf den Namen zeigen, unter dem der Proxy das Zertifikat führt.

Außerdem fehlt der Anwendung dann `UseForwardedHeaders`: Ohne sie steht im Link einer
Passwort-Zurücksetzung `http://finanzapp:8080/…` statt der Adresse von außen, und die
Anmeldebremse zählt alle Anfragen auf die eine IP des Proxys statt auf die des Anrufers.

Und an der Fritzbox: Ein öffentlicher Name, der auf eine Adresse im Heimnetz zeigt, wird von
ihrem DNS-Rebind-Schutz verworfen. Unter *Internet → Freigaben → DNS-Rebind-Schutz* muss er als
Ausnahme eingetragen werden, sonst löst er auf dem Handy nicht auf.

## Fehlersuche

| Beobachtung | Woran es liegt |
| --- | --- |
| Anmeldung springt zurück auf die Anmeldeseite | `HTTP_UNVERSCHLUESSELT` steht nicht auf `true` |
| Die App zeigt fremde Zahlen und einen Demo-Haushalt | Die Datenbank war beim ersten Start leer |
| Vom Handy kommt nichts an, vom Rechner schon | Windows-Firewall, schlafender Rechner, der Tunnel leitet das Heimnetz nicht — oder die Adresse gehört einem Adapter, an dem nichts hängt |
| Nach einem Neubau ist jeder abgemeldet | `Betrieb__DataProtectionRoot` fehlt, der Schlüsselbund lag im Container |
| Der Ordnerdienst meldet, die App sei nicht erreichbar | Die Anwendung war noch nicht so weit; er versucht es im nächsten Durchgang wieder |
| Der Ordnerdienst startet nicht | `ORDNERDIENST_EMAIL` oder `ORDNERDIENST_PASSWORT` fehlen |
| Belege kommen doppelt an | Ein zweiter Ordnerdienst läuft — als Windows-Dienst oder aus Visual Studio |
| Fälligkeiten liegen einen Tag daneben | `TZ` fehlt, der Container läuft auf UTC |
