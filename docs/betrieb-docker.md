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

## 7. Später: auf einen eigenen Rechner umziehen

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

## 8. Später: ein Zertifikat davorstellen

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
