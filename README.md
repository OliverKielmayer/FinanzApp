# FinanzApp

Mobiler Begleit-Client für die persönliche Vermögens-, Haushalts- und Dokumentenverwaltung,
umgesetzt nach den Design-Handoffs *Finanz-App Prototyp Deutsch* — zuletzt **Handoff v4**
(Design-System **Industry**, responsiver Client, neue Bereiche), davor Nachtrag 2
*Login & Mehrbenutzerbetrieb* und die *Erweiterung zum Finanz- und Dokumentenmanagement*.

Der Client trägt die täglichen Aufgaben — Vermögen und Liquidität prüfen, Ausgaben erfassen,
importierte Buchungen kategorisieren, Budgets und Depot verfolgen — dazu Vorgänge und Fristen,
eine Dokumentablage, den PKV-Flow von der Arztrechnung bis zur verbuchten Erstattung,
Vorsorge und Absicherung, Wohnen mit Verträgen und Rechnungen, Darlehen, Import sowie Anmeldung und
Benutzerverwaltung eines Haushalts.

Wie die Anwendung bedient wird, steht in der [Bedieneranleitung](docs/bedienung.md). Wie sie
in Docker läuft und vom Handy aus erreichbar wird, steht in
[Die FinanzApp in Docker](docs/betrieb-docker.md).

## Stack

| Schicht | Technologie |
| --- | --- |
| Frontend | Blazor WebAssembly (.NET 10), PWA-fähig |
| Backend | ASP.NET Core Minimal API (.NET 10) |
| Persistenz | EF Core 10 mit SQLite, Schema über Migrationen |
| Dokumente | Dateien im Dateisystem unter `DocumentRoot`, nur der relative Pfad in der Datenbank |
| Anmeldung | Cookie-Authentifizierung, PBKDF2-Hashing, serverseitig widerrufbare Sitzungen |
| Mailversand | MailKit über SMTP |
| Ordnerdienst | .NET 10 Worker, liefert Belege aus einem überwachten Ordner und aus einem Postfach ein — als Windows-Dienst oder im Container |
| Tests | xUnit gegen SQLite im Arbeitsspeicher |
| Verträge | gemeinsames Projekt `FinanzApp.Shared`, von Client und API referenziert |

Die API hostet den WebAssembly-Client mit — es läuft ein Prozess, es gibt keinen zweiten Ursprung
und damit weder CORS noch ein Token im Browserspeicher.

## Starten

```bash
dotnet run --project src/FinanzApp.Api
```

Danach <http://localhost:5111> öffnen. Beim ersten Start legt die Anwendung
`src/FinanzApp.Api/finanzapp.db` an, wendet die Migrationen an und füllt sie mit den Beispieldaten.
Dabei entstehen unter `src/FinanzApp.Api/App_Data/Dokumente` echte Platzhalterdateien — nur so
lässt sich die Pfadauflösung an etwas prüfen. Weder Datenbank noch Dokumentordner sind versioniert;
beide zu löschen stellt den Ausgangszustand wieder her.

> **Datenbank aus einer älteren Fassung?** Frühere Stände haben das Schema mit `EnsureCreated`
> angelegt; solche Dateien haben alle Tabellen, aber keine Migrationshistorie. Die Anwendung
> erkennt das beim Start und nennt die Datei, die zu löschen ist. Übernehmen lässt sich so eine
> Datenbank nicht — je nach Alter fehlen ihr ganze Tabellen.

```bash
dotnet test
```

### Demo-Zugänge

Alle drei Benutzer des Haushalts *Haushalt Mustermann* teilen das Passwort
`Demo-Haushalt-2026!`:

| E-Mail | Rolle | Was er darf |
| --- | --- | --- |
| `oliver@haushalt-mustermann.de` | Inhaber | alles, inklusive Benutzerverwaltung und Einladungen |
| `sabine@haushalt-mustermann.de` | Mitglied | alle Daten ändern, keine Benutzerverwaltung |
| `kanzlei@haas-stb.de` | Lesezugriff | nur ansehen — kein Erfassen, keine Kategorieauswahl, kein Import |

> Diese Konten und ihr Passwort stehen im Quelltext, damit die Vorführung ohne Einrichtung läuft.
> **Vor jedem echten Betrieb gehören sie gelöscht.** Der Einladungscode des Demo-Haushalts lautet
> `HH-4K2P-9XQ1` und lässt sich einmal einlösen.

> Der Start über das Profil setzt `ASPNETCORE_ENVIRONMENT=Development`. Das ist nötig, weil die
> statischen Dateien des Clients im Entwicklungsbetrieb aus dem referenzierten Projekt kommen und
> erst beim `dotnet publish` in das `wwwroot` der API wandern. Im Entwicklungsbetrieb darf das
> Anmelde-Cookie außerdem über HTTP laufen; in jeder anderen Umgebung verlangt es HTTPS — es
> sei denn, `Betrieb:AllowInsecureHttp` steht ausdrücklich auf `true`. Wann das vertretbar ist
> und was es kostet, steht in `OperationOptions` und in
> [Die FinanzApp in Docker](docs/betrieb-docker.md).

### Texterkennung für Fotos und Scans

Ein Beleg kommt auf vier Wegen herein: als Datei, aus dem überwachten Ordner, **mit der Kamera**
und als Kontoauszug über den Import. Für die ersten beiden tragen die Originale von Versicherung
und Bank eine Textebene — da ist nichts zu erkennen. Ein Foto und ein Scan tragen keine.

`Texterkennung:Command` zeigt auf das Hilfsprogramm. **Leer heißt: keine Erkennung** — ein Bild
wird dann abgelegt und sagt am Beleg, dass es ungelesen ist. Dieselbe Regel wie beim Mailversand:
was nicht eingerichtet ist, läuft nicht und behauptet auch nicht, es liefe.

```bash
dotnet build src/FinanzApp.Texterkennung
```

Danach den Pfad zur gebauten `FinanzApp.Texterkennung.exe` eintragen, oder als Umgebungsvariable
`Texterkennung__Command` setzen. `Texterkennung:Language` ist die Sprache **des Papiers** (Vorgabe
`de`), nicht die des Rechners: eine englische Erkennung verliest deutsche Wörter, ohne es zu
melden.

Das Programm benutzt die in Windows eingebaute Erkennung. Sie kommt mit dem Sprachpaket —
*Einstellungen › Zeit und Sprache › Sprache*, dort bei den Sprachoptionen die **Texterkennung**
mitinstallieren. Fehlt sie, sagt das Programm genau das.

Es ist bewusst ein **eigener Prozess** und keine Bibliothek: die Erkennung von Windows liegt in
WinRT und verlangt einen Windows-Zielrahmen. Hätte die API ihn, hätten ihn auch die Tests, und
auf einem Linux-Rechner ließe sich nichts mehr bauen. Was das Programm liefert, sind Wörter mit
Koordinaten — damit ist es gegen eine andere Erkennung austauschbar, ohne dass die API davon
erfährt.

**Gelesen wird danach wie bei jedem PDF.** Aus den Wörtern setzt dieselbe Stelle die Zeilen und
Spalten, die auch die Textebene eines PDF verarbeitet, und dieselben Leseregeln greifen darauf.
Vor allem: dieselben Rechenproben prüfen nach. Eine verlesene Zahl bringt die Fondstabelle nicht
mehr auf den ausgewiesenen Gesamtwert, und der Beleg sagt das — statt sie still in einen Vertrag
zu schreiben.

### Scannen

**Mit der Kamera.** Auf dem Telefon öffnet das Dateifeld direkt die Kamera-App. Am Rechner führt
dasselbe Feld nur in den Dateiwähler, deshalb gibt es daneben *Mit der Kamera aufnehmen*: Vorschau
im Bild, Auslöser, Beurteilen, Verwenden. Mehrere Kameras stehen zur Auswahl. Der Browser gibt
eine Kamera nur in einem **gesicherten Kontext** frei — über `https` oder auf `localhost`. Über
`http` von einem anderen Gerät aus bleibt sie gesperrt, und die Seite sagt es.

**Mit dem Scanner.** Browser können keinen Scanner ansprechen; dafür gibt es keine Schnittstelle.
Der Weg führt über den [Ordnerdienst](src/FinanzApp.Ordnerdienst/README.md): das Gerät scannt in
den überwachten Ordner (bei Netzwerkgeräten „Scan to Folder“ über SMB), der Dienst liefert die
Datei ein. Zugelassen sind unter anderem `.pdf`, `.jpg`, `.png` und `.tif`.

### Dokumentordner und Mailversand

`Documents:Root` in `appsettings.json` bestimmt, wo die Dateien liegen (Vorgabe
`App_Data/Dokumente`, relativ zum Anwendungsverzeichnis oder absolut). Dazu kommen
`MaxFileSizeMegabytes` und `AllowedExtensions`.

Der Passwort-Reset verschickt eine echte Mail, sobald `Mail:Host` **und** `Mail:Password`
gesetzt sind. Fehlt eines davon, schreibt die Anwendung die Nachricht samt Link ins
Protokoll und arbeitet sonst unverändert; beim Start steht in der Konsole, welcher der
beiden Fälle gerade gilt.

Dass beides nötig ist, ist Absicht: `appsettings.json` bringt den Host für mail.de schon
mit. Würde der allein genügen, wäre der echte Versand ab dem ersten Start aktiv, jede
Nachricht scheiterte an der Anmeldung — und der Link stünde nicht mehr im Protokoll, wo man
ihn ohne Postausgang braucht. Ein Relay ganz ohne Anmeldung ist damit nicht vorgesehen.

Zum Scharfschalten fehlen nur die beiden persönlichen Angaben:

```bash
dotnet user-secrets --project src/FinanzApp.Api set "Mail:User" "vorname.name@mail.de"
```

```bash
dotnet user-secrets --project src/FinanzApp.Api set "Mail:Password" "…"
```

Das Passwort gehört **nicht** in `appsettings.json` — die Datei liegt im Repository. Die
Mailadresse aus demselben Grund nicht: sie ist persönlich und hätte in der Versionierung
nichts verloren. `Mail:FromAddress` bleibt leer, dann wird als Absender genau die Adresse
benutzt, mit der wir uns anmelden — mail.de weist eine fremde Absenderadresse zurück.

Ein anderer Anbieter braucht zusätzlich `Mail:Host`, `Mail:Port` und ggf.
`Mail:UseStartTls=false` für Port 465.

### Bankzugang (FinTS)

Ein Konto mit Bankzugang bekommt auf der Kontenseite den Schalter **„Stand bei der Bank
abfragen“**. Er holt den Saldo und stellt ihn neben den gerechneten. Mehr nicht: Der Abruf
schreibt nichts, und der gerechnete Stand bleibt stehen, wie er ist.

**Eine Abweichung ist der Befund, nicht der Fehler.** Sie heisst: Es fehlen Buchungen, oder
es stehen welche zu viel da. Den gerechneten Saldo auf die Zahl der Bank zu setzen, hiesse
eine Rechnung durch eine Behauptung zu ersetzen — und die Differenz, die man eigentlich
sucht, verschwände im selben Zug.

**Der Zugang steht am Konto.** Bank und IBAN stehen dort ohnehin; Bankleitzahl, FinTS-Adresse,
Benutzerkennung, Kunden-ID und TAN-Verfahren kommen im Anlegen- und Bearbeiten-Formular
dazu, alle freiwillig. Ein Konto ohne diese Angaben verhält sich wie bisher: Auszüge werden
als Datei eingelesen. Die Werte stehen im FinTS-Zugangsdatenblatt der Bank. Die Kunden-ID
bleibt leer, wenn sie der Benutzerkennung entspricht — bei den meisten Banken ist das so.

**In der Konfiguration steht nur, was das Programm bezeichnet.** Die
Produkt-Registrierungsnummer der Deutschen Kreditwirtschaft gilt für alle Konten — sie sagt,
welche Software anklopft, nicht wer. Sie ist genau 25 Zeichen lang und enthält keine
Leerzeichen; was länger ist, weist die Bank mit einer Meldung über ein ungültiges Segment ab.

```bash
dotnet user-secrets --project src/FinanzApp.Api set "Bankzugang:ProductId" "…"
```

Im Betrieb entsprechend die Umgebungsvariable `Bankzugang__ProductId`. Die Nummer gehört
**nicht** in `appsettings.json` — die Datei liegt im Repository. Sie ist kein Passwort, aber
sie ist auf einen Betreiber registriert: Wer sie veröffentlicht, lässt fremde Software unter
seinem Namen anklopfen, und muss sich die Folgen zurechnen lassen. `ProductVersion` bleibt in
`appsettings.json`; sie bezeichnet nur die eigene Fassung.

**Die FinTS-Bibliothek protokolliert nicht mit.** Unterhalb von „Warnung“ schreibt sie den
Nachrichtenstrom selbst, und darin steht die PIN. Der Filter dafür steht in `Program.cs` und
nicht in der Konfiguration, damit ihn niemand versehentlich wegstellt. Dasselbe gilt für ihre
Ausnahmen: Deren Text kommt weder auf den Bildschirm noch ins Protokoll — übernommen wird nur,
was vom Netz spricht, also Rechnername, Port, Zeitüberschreitung. Dort kann keine PIN stehen.

**Antwortet die Bank gar nicht, steht das in der Tafel.** Kein Netz, Wartungsfenster, ein
Tippfehler in der FinTS-Adresse: Der Abruf endet dann mit einem Satz, der die Leitung benennt
und ausdrücklich sagt, dass es **nicht** an der PIN liegt. Das ist der Punkt — wer eine
Fehlermeldung über einen Abruf liest, tippt sonst die PIN neu, und drei Fehlversuche sperren
den Zugang.

**Verlangt die Bank eine TAN, endet der Abruf.** Der Saldo ändert nichts und ist meist ohne
TAN zu haben; viele Banken verlangen eine Freigabe nur alle 90 Tage. Wer dort landet, meldet
sich einmal im Online-Banking an. Eine TAN entgegenzunehmen ist zu bauen, aber noch nicht
gebaut.

**Die PIN wird nirgends hinterlegt.** Sie wird bei jedem Abruf eingegeben und lebt nur für
diesen Dialog. Die Datenbank ist eine unverschlüsselte Datei, und eine Banking-PIN darin wäre
eine andere Größenordnung als ein Mail-Passwort. Der Preis ist bekannt: kein Abruf im
Hintergrund, nur auf Knopfdruck.

Geprüft wird beim Abruf, nicht beim Start — ein Konto ohne Bankzugang ist kein Mangel. Was
fehlt, sagt die Anwendung dann einzeln und beim Namen.

## Aufbau

```
src/
  FinanzApp.Shared/        Verträge (DTOs), Passwortregeln, deutsche Formatierung
  FinanzApp.Api/
    Data/                  Entitäten, DbContext mit Mandantenfilter, Migrationen, Beispieldaten
    Application/           Fachlogik je Bereich
    Endpoints/             HTTP-Oberfläche, ohne Fachlogik
    Infrastructure/        Uhr, aktueller Benutzer, Rollen, Mail, Dokumentablage, Belegerkennung
  FinanzApp.Ordnerdienst/  Windows-Dienst: überwachter Ordner → POST /api/scan/intake
  FinanzApp.Texterkennung/ Windows-Programm: Bild → erkannte Wörter mit Koordinaten
  FinanzApp.Client/
    Layout/                Kopfzeile, Tab-Bar, Seitennavigation, Anmelderahmen
    Pages/                 die Screens
    Components/            Sheets, Toast, Diagramm, Balken, Lade-/Fehlerhülle
    Navigation/            Screen-Katalog, Anmeldepfade, Zurück-Weg
    Services/              API-Zugriff, Anmeldezustand, Geräteprofile, Beträge-Maske, Toasts
tests/FinanzApp.Tests/     Rechenwege, Pfadauflösung, Mandantentrennung, PKV-Regeln
docs/
  design-handoff/          Erst-Handoff samt Nachtrag 2, wie geliefert
  design-handoff-erweiterung/  Erweiterungs-Handoff mit den Wireframes
  erweiterungsplan.md      der Plan, den der Erweiterungs-Handoff vor dem Bauen verlangt
  design-handoff-v4/       Handoff v4 — Industry, responsiv, neue Bereiche (maßgeblich)
  handoff-v4-umsetzung.md  Arbeitsliste zu v4, Stand je Schritt
  bedienung.md             Bedieneranleitung für den täglichen Gebrauch
```

Die Geschäftslogik liegt in den Application-Services, nicht in den Komponenten. Die Endpunkte nehmen
Parameter entgegen, rufen einen Service und geben dessen Ergebnis zurück.

## Umsetzung des Designs

**`wwwroot/css/industry.css` ist unverändert die Datei aus Handoff v4.** Sie bleibt die Quelle für
Farben, Ramps, Typografie, Abstände und die Basiskomponenten; eine neue Fassung des Design-Systems
lässt sich darüberkopieren. `app.css` enthält nur Layout und Screens und nimmt jeden Wert aus den
Variablen — **keine einzige hartkodierte Farbe**, keine eigenen Radien, keine zentrierten
Button-Labels.

Dass diese Disziplin sich auszahlt, hat der Wechsel von *Modernist* auf *Industry* gezeigt: der
gesamte Farbumstieg fiel allein durch den Dateitausch an. Nachzuziehen waren nur die Dinge, die
nicht in Tokens stehen — Linienstärken, das Überschriftengewicht und die Schriftgrade, weil
Barlow Condensed schmaler läuft als Archivo.

Die Tab-Bar trägt seit der Erweiterung **Vermögen · Vorgänge · Erfassen · Dokumente · Mehr**
(freigegeben: Navigation 1a mit der zentralen Scan-Aktion aus 1c). Die Mitte ist eine **Aktion, kein
Ziel**: sie öffnet ein Sheet über allem. Konten, Budgets und Depot sind unverändert erhalten und
über die Bereichsliste auf „Mehr“ erreichbar.

Seit Handoff v4 schaltet der Client in **drei Modi**: Telefon unter 768 px, Tablet bis 1200 px,
Desktop darüber. Ab Tablet ersetzt eine Seitennavigation die Tab-Bar — mit dem angemeldeten
Benutzer oben, den Bereichen samt Kennzahl in der Mitte und dem Erfassen-Knopf fest am Fuß.
Die Kacheln laufen über zwei, drei und vier Spalten, das Erfassen-Sheet wird ab Tablet zu einem
Panel an der rechten Kante, und Chart und Bilanz stehen dort nebeneinander statt untereinander.
Die Logik der Screens ändert sich dabei nicht, nur ihre Anordnung.

Vier Zustände tragen dasselbe Akzentmuster: **überfällig**, **fällig**, **Datei nicht gefunden**,
**Frist läuft**. Ein leerer Bereich zeigt nie eine leere Liste, sondern eine Erklärzeile mit der
Primäraktion.

### Abweichungen vom Prototyp, und warum

| Punkt | Prototyp | Hier |
| --- | --- | --- |
| Tappbare Zeilen und Kacheln | `div` mit `onClick` | `button` — sonst weder mit der Tastatur erreichbar noch für Screenreader bedienbar. Optisch identisch. |
| Statusleiste, Gerätrahmen | vorhanden | entfallen — im Handoff als Attrappe gekennzeichnet, die reale App ist responsiv. |
| Zähler „7 von 7“ | 7 Beispielbuchungen | mehr, siehe Beispieldaten. |
| „Profile auf diesem Gerät“ | drei feste Profile | nur Benutzer, die sich auf diesem Gerät schon angemeldet haben. |
| Neues Passwort setzen | nicht entworfen | minimal ergänzt, sonst führte der Link aus der Mail ins Leere. |
| Sparpotential | eine Summe für alles | beziffert wird nur, was sich beziffern lässt. Was ein Anbieterwechsel bringt, weiß die Anwendung nicht — dort steht die Gelegenheit ohne Zahl. |
| Wireframe 1a | Tab-Bar mit „Konten“ | maßgeblich ist die Tabelle in Abschnitt 1 des Handoffs; sie führt 1a mit der Scan-Mitte aus 1c zusammen. |

## Erweiterung: Dokumente, Vorgänge, Gesundheit, Wohnen

### Dokumente

Ein Dokumentmodell für alle Bereiche: `Document`, `DocumentType` (eine **Tabelle**, kein Enum) und
`DocumentLink` als polymorphe Verknüpfung.

- In der Datenbank steht **nur der relative Pfad**. Ein absoluter würde die Daten an einen Rechner
  binden. Zusammengesetzt wird erst beim Öffnen, gegen den konfigurierten Wurzelordner.
- Jede Auflösung prüft, dass das Ergebnis **innerhalb** der Wurzel bleibt. Ein gespeicherter Pfad
  ist eine Eingabe wie jede andere; ohne diese Prüfung ließe sich mit `../` jede Datei des Servers
  ausliefern. Der Test dazu steht in `DocumentPathTests`.
- **Fehlt die Datei, ist das ein Zustand, kein Fehler**: der Eintrag bleibt vollständig sichtbar und
  verknüpft, zeigt den gesuchten Pfad und bietet drei Auswege.
- Die Suche trifft **auch Objekte**, nicht nur Dateinamen — wer „hausrat“ tippt, meint meist den
  Vertrag.
- Verknüpft wird am Objekt; das Dokument zeigt seine Bezüge nur an. `DocumentLink` verzichtet auf
  einen Fremdschlüssel je Zieltyp — dafür prüft `ObjectLabelService` vor dem Anlegen, ob das Ziel im
  eigenen Haushalt existiert.

### Vorgänge

Ein Tab für alles Unerledigte. Die meisten Einträge entstehen von selbst — aus Vertragsende minus
Kündigungsfrist, aus einer Rechnungsfälligkeit, aus einer Erstattung ohne Zahlungseingang. Erzeugt
wird beim Lesen der Liste; ein eindeutiger Index auf Quelle und Quell-Id verhindert Dubletten. **Der
Erzeugungsgrund steht mit in der Aufgabe** und wird in der Zeile erklärt — sonst stünde dort eine
Zeile, die niemand angelegt hat und deren Herkunft niemand nachvollziehen kann.

### Gesundheit / PKV

Der Kernflow: scannen → prüfen → Vorgang → überfällig → Zahlung zuordnen.

- **Der Eigenanteil ist keine offene Forderung.** Er ist eine gebuchte Ausgabe. Offen ist
  ausschließlich die erwartete Erstattung. Diese Regel steht als Test, nicht nur als Kommentar.
- Die Belegerkennung liegt hinter `IBillTextExtractor`. Eingebaut ist eine Umsetzung, die nichts
  erkennt — die Maske ist dann leer, der Flow läuft trotzdem vollständig.
- Die Zahlungszuordnung **schlägt vor, sie entscheidet nicht**: bewertet wird über Betrag, Datum und
  Verwendungszweck, bestätigt wird von Hand. Eine automatische Verknüpfung würde bei jedem
  Fehltreffer stillschweigend die Buchhaltung verfälschen.

### Liquidität

Rechnet ausschließlich auf dem Bestand — Buchungen, Budgets, Rechnungen, PKV-Vorgänge,
Vertragsfristen. Keine neue Eingabe, keine neue Tabelle.

- **Fix gegen variabel wird erkannt, nicht gepflegt**: eine Kategorie gilt als fix, wenn sie in fast
  jedem Monat vorkommt und ihre Monatssummen wenig schwanken.
- Das Sparpotential findet Budgetüberschreitungen, laufende Kündigungsfristen und wiederkehrende
  Buchungen ohne Vertrag. Für „Abo“ gelten zwei Schranken — höchstens 100 € im Monat und höchstens
  5 % Schwankung. Ohne sie landet die Miete in der Liste, und die lässt sich nicht kündigen.

### Vorsorge & Kapital, Absicherung

Seit Handoff v4 sind die früheren „Versicherungen“ **zwei Bereiche mit einem Modell**. Das
Entscheidungsmerkmal ist, ob ein Vertrag einen Wert hat, der ins Vermögen zählt: Kapital-LV,
Riester und Bausparen haben einen (**Vorsorge**), Risikoleben, BU, Hausrat und Kfz haben keinen
(**Absicherung**). Technisch ist es **eine** Tabelle mit dem Flag `IsCapitalForming`, und die
Regel steht an einer einzigen Stelle:

```csharp
public decimal? AssetValue => IsCapitalForming ? CurrentValue : null;
```

So kann ein Risikoleben-Vertrag nicht ins Nettovermögen geraten, selbst wenn versehentlich ein
Wert eingetragen wäre — er zahlt im Todesfall, er ist kein Guthaben. Genau daran ist die alte
Sammelkategorie gescheitert. Jeder Vorsorgewert trägt seinen **Stichtag**; ein Jahresstand ist
kein Tageskurs und wird auch nicht wie einer gezeigt.

### Fristen, Wohnen

Fristen werden **abgeleitet** (Vertragsende minus Kündigungsfrist), nicht gepflegt — ein von Hand
gesetztes Datum liefe der Verlängerung hinterher. Davon getrennt ist die **Erinnerung**: ein
Vertrag kann ein Jahr vor dem Termin auf den Tisch gehören, weil ein Vergleich Vorlauf braucht. Die Immobilie **verweist** über `LoanId` auf das
bestehende Darlehen; es gibt weiterhin genau einen Darlehensbereich mit einem Tilgungsplan.
Zahlungen sind überall Verweise auf echte Buchungen — Geldbewegungen bleiben Buchungen.

### Fahrzeuge und Scaneingang

Ein **Fahrzeug** ist strukturgleich zur Immobilie: ein Objekt, an dem Verträge, Rechnungen,
Fristen und Dokumente hängen. Seine Kosten der letzten zwölf Monate werden aus echten Buchungen
gerechnet, nicht gepflegt. Die Kfz-Versicherung wird **verwiesen**, nicht kopiert — sie bleibt
unter Absicherung.

Ein **Dienstwagen** kostet nichts, was vom Konto ginge, und stünde deshalb mit 0 € da. Steht ein
**Bruttolistenpreis** am Fahrzeug, rechnet die Anwendung den geldwerten Vorteil nach der
1-%-Regelung und stellt ihn in die Kostenzeile — als eigener, benannter Posten neben
„Versicherung“ und „Steuer, Werkstatt“. Gerechnet wird auf den auf volle hundert Euro
abgerundeten Listenpreis (§ 6 Abs. 1 Nr. 4 EStG): ein Prozent je Monat, dazu **0,03 % je
Kilometer** einfacher Entfernung für den Arbeitsweg. Die Entfernung kommt aus dem verknüpften
Arbeitsverhältnis — derselben Angabe, aus der die Entfernungspauschale entsteht; ohne sie
entsteht der Zuschlag gar nicht, statt mit einer geratenen Strecke zu rechnen. Bei Hybrid und
Elektro wird die **Bemessungsgrundlage** auf die Hälfte oder ein Viertel gemindert, nicht der
Monatssatz: so sinkt der Wegzuschlag im selben Verhältnis mit. Endet das Arbeitsverhältnis,
entfällt der Vorteil — beendetes ist keine laufende Last.

Was die Anwendung **nicht** rechnet: die Einzelbewertung mit 0,002 % je tatsächlicher Fahrt (sie
setzt ein Fahrtenbuch voraus) und das, was vom Vorteil tatsächlich im Netto fehlt. Der geldwerte
Vorteil wird nicht überwiesen, er erhöht das zu versteuernde Einkommen; wie viel davon Steuer und
Sozialabgaben kosten, hängt am persönlichen Satz und stünde hier als geschätzte Zahl in einer
Summe, der man glauben soll. Der Schirm sagt das, statt zu rechnen.

Findet die Analyse kein Zielobjekt, nennt die Meldung die gesuchte Nummer, **den Haushalt** und
— wenn es einen gibt — das Objekt mit **denselben Ziffern**. Verglichen wird dafür auf die Ziffern
herunter: „R-10020030-04“ auf dem Papier und „10020030-04“ im Vertrag treffen sich dabei. Genannt
wird er und nicht zugeordnet: das R steht bei diesem Absender für die geförderte Tranche desselben
Stammvertrags, es kann beide geben, und ein Beleg am falschen Vertrag ist von allen möglichen
Fehlern der teuerste.

Der Grund steht auf **jedem** Schirm, der den Knopf abschaltet — auch im Werteschritt. Dort stand
er lange nicht, und aus dem Scaneingang steigt man genau dort ein: gelesene Werte, ein toter
Schalter, keine Auskunft. Über die Haushaltsgrenze sieht kein Dienst hinweg — das ist richtig so, und
genau deshalb ist es der wahrscheinlichste Grund, aus dem eine gelesene Nummer nichts findet. Der
eigene Haushaltsname verrät nichts über den anderen; er sagt nur, auf welcher Seite die Suche
stand.

Der **Scaneingang** ist ein Posteingang: gescannt wird stapelweise, eingeordnet wird später. Ein
Beleg bleibt darin, bis Typ **und** Objekt bestimmt sind. Ohne diese Schwelle verschwände er in
der Ablage, ohne dass jemand entschieden hätte, wozu er gehört — und genau solche Dokumente
findet später niemand wieder.

Was die Erkennung nicht selbst hinbekommen hat, trägt der Benutzer im Eingang nach: **Zuordnen**
fragt nach Typ und Objekt und räumt den Beleg in einem Aufruf weg. Beides zusammen, weil der
Eingang beides verlangt — ein Beleg mit Typ und ohne Objekt wäre nach dem halben Weg immer noch
nicht eingeordnet und stünde nach einem gescheiterten zweiten Aufruf halb geändert da.

### Gelesen ist nicht übernommen

`DocumentExtractions.Confirmed` ist der Unterschied zwischen **abgelegt** und **übernommen**, und
er war nirgends zu sehen. Ein Beleg konnte eingelesen, einsortiert und mit seinem Vertrag
verknüpft sein, während im Vertrag nichts stand — wer im Scaneingang „Wegräumen“ drückt, erzeugt
genau das, denn Wegräumen nimmt keine Werte. Dreizehn Statusreporte eines Vertrags standen so da,
und am Vertrag stand eine Null.

Zwei Flächen tragen es jetzt. Die **Dokumentseite** zählt die offenen Angaben und führt zum
Prüfschritt — angeboten wird der Weg nur, wo etwas offen ist, denn ein Schalter ohne Aufgabe ist
eine Einladung zum Verdoppeln. Und **„Wegräumen“ fragt nach**, wo Werte offen sind, mit „Werte
übernehmen“ daneben statt dahinter. Wo nichts offen ist, fragt es nicht: eine Rückfrage, die
immer kommt, liest irgendwann niemand mehr.

Welcher Prüfschritt zu einem Beleg gehört, entscheidet `ScanReview.Href` — eine Stelle für beide
Flächen. Zwei Fassungen davon liefen auseinander, sobald eine dritte Belegart dazukommt.

### Eine Zeile von Hand

Ein beschädigter Scan verliert einzelne Zahlen. Eine Fondszeile wird deshalb an **Anteilen und
Anteilspreis** erkannt und nicht am Betrag am Ende — der ist genau das, was verlorengeht. Ohne
lesbaren Betrag steht die Zeile trotzdem da und sagt es; hinge sie am Betrag, wäre sie unsichtbar
und nicht einmal von Hand nachzutragen.

`POST /api/scan/{id}/review` nimmt eingetragene Zeilenwerte entgegen und rechnet **auf dem
Server** neu. Nicht im Browser: es soll eine Rechenprobe geben und nicht zwei, von denen die
sichtbare die unverbindliche wäre. Dieselben Werte gehen mit `POST /api/scan/confirm` mit, denn
bei einer Aufstellung werden die Zeilen zu Positionen — eine Berichtigung, die nur die Anzeige
beruhigt, wäre beim Speichern verschwiegen.

Die Probe sagt, was von Hand kam: „6 Zeilen = 24.100,00 EUR (eine Zeile von Hand eingetragen) —
entspricht dem ausgewiesenen Gesamtwert.“ Eine Probe, die aufgeht, weil ein Mensch die fehlende
Zahl beigesteuert hat, ist etwas anderes als eine, die das Papier trägt. Und sie bleibt eine
Prüfung: wer sich vertippt, bekommt dieselbe Antwort wie ein falsch gelesener Beleg.

### Was schon dalag — zwei Stufen

Belege kommen doppelt: derselbe Ordnerinhalt zweimal übergeben, dasselbe Blatt zweimal
eingescannt, im Zweifel noch einmal eingelesen. Geprüft wird das auf zwei Stufen, und sie sind
verschieden sicher — deshalb tun sie Verschiedenes.

**Auf beiden Wegen herein.** Der Ordnerdienst und das Einlesen von Hand gehen durch dieselbe
Prüfung. Dass sie zuerst nur am Ordnerdienst saß, war im gewachsenen Bestand zu sehen: drei
Abzüge desselben Riester-Statusreports, von Hand eingelesen, einer davon an keinem Vertrag.

1. **Dieselbe Datei kommt gar nicht erst herein.** Jedes Dokument trägt den SHA-256-Abdruck
   seines Inhalts (`Document.ContentHash`); ist er schon da, wird nichts abgelegt und nichts in
   den Eingang gestellt. Die Antwort nennt das *vorhandene* Dokument — eine Abweisung, die
   nicht sagt, wo der Beleg liegt, schickt den Nutzer suchen. Aus dem Ordner heißt das
   `ScanIntakeOutcome.Duplicate`, von Hand ein Vorschlag mit `DuplicateOfDocumentId` und dem
   Weg zum Beleg statt einer gelesenen Zeile. Gewachsene Bestände tragen den Abdruck noch
   nicht; er wird beim ersten Suchlauf nachgetragen, denn eine Wanderung käme an den
   Dokumentordner nicht heran.
2. **Derselbe Beleg wird gemeldet, nicht aufgehalten.** Ein zweiter Scan desselben Blatts ergibt
   nie dieselbe Datei. Gemessen wird deshalb am **Ablagenamen**: den bildet die Analyse aus Art,
   Zuordnung und Stichtag, und zwei Belege, die sie unter denselben Namen legen würde, sind
   derselbe Beleg. Er wird trotzdem abgelegt — genau denselben Namen bekäme auch eine berichtigte
   Fassung — und trägt den Hinweis samt Verweis auf den vorhandenen dorthin, wo ein Mensch ihn
   sieht: in den Scaneingang und neben den Vorschlag im Prüfschritt. Im Weg steht er nicht; der
   Knopf bleibt an.

Nicht am `DocumentDate`: das trägt den Ablagetag, wo kein Schreibdatum gelesen wurde, und dann
wären zwei Berichte aus verschiedenen Jahren, am selben Tag eingeliefert, plötzlich derselbe
Beleg. Der Stichtag im Ablagenamen unterscheidet sie.

### Ordnerdienst — Belege aus einem überwachten Ordner

Ein Windows-Dienst (`src/FinanzApp.Ordnerdienst`) überwacht einen Scanordner und reicht jede neue
Datei an `POST /api/scan/intake` weiter. Die Anwendung liest sie mit **derselben** Analyse wie der
Flow „Beleg einlesen“, legt sie im passenden Bereich ab, verknüpft sie mit ihrem Objekt und stellt
sie in den Scaneingang. Die Einrichtung steht in
[der Anleitung des Dienstes](src/FinanzApp.Ordnerdienst/README.md).

Drei Entscheidungen tragen das Ganze:

1. **Der Dienst übernimmt keine Werte.** Ablegen, den Dokumenttyp setzen und mit dem Vertrag
   verknüpfen ist Einordnung: sichtbar, und mit einem Griff zu ändern. Ein erreichter Wert im
   Vertrag ist das nicht — er stünde danach in einer Vermögenssumme, die nie jemand geprüft hat.
   Die Übernahme bleibt `POST /api/scan/confirm` und damit dem Menschen vorbehalten.
2. **Jede Einlieferung landet im Eingang**, auch die vollständig zugeordnete. Sonst käme ein Beleg
   an, ohne dass irgendwo stünde, dass er angekommen ist — und ein Ordnerdienst, dessen Ergebnis
   man nicht sieht, ist einer, dem man nicht trauen kann. Erkannt heißt dann: es fehlt nur noch
   ein Tipp.
3. **Der Dienst legt keinen Dokumenttyp an.** Welche Typen es gibt, entscheidet der Haushalt. Er
   nimmt den gleichnamigen, wenn es ihn gibt, und lässt das Feld sonst leer — dann trägt ihn der
   Nutzer im Eingang nach. Ein Haushalt, der „Statusreport Lebensversicherung“ in seine Typenliste
   aufnimmt, bekommt die Einlieferung damit vollständig automatisch.

Der Dienst selbst analysiert nichts. Zwei Fassungen derselben Leseregeln liefen zwangsläufig
auseinander; er sorgt nur dafür, dass keine Datei liegen bleibt und keine zweimal hinausgeht.
Dafür ist **der Ordner die Warteschlange** — was noch daliegt, ist noch nicht übergeben; was
übergeben ist, liegt im Unterordner `_erledigt`. Ein Neustart mitten im Betrieb kostet nichts.

### Was ein zerlegter Scan noch hergibt

Dieselbe Leseregel muss mit derselben Berichtsart über zwölf Jahrgänge und mehrere Scanner
hinweg auskommen. Vier Zugeständnisse, alle an echten Berichten gelernt und alle so eng gefasst,
dass sie nichts anderes treffen:

- **Der Stichtag über einen Umbruch hinweg.** „Vertragsstandzum 31.10.2023“ ohne Leerzeichen, und
  ein zerlegter Satz, der das Datum allein auf eine Zeile stellt — dann beginnt sie mit „zum“.
  Das „zum“ muss die Zeile *eröffnen*: „Leistung im Erlebensfall zum Ablauf 01.11.2036“ ist eine
  Prognose und nie der Stand, und ein freies „zum“ träfe irgendwann genau das.
- **Eine kurze Beschriftung, wo ein Buchstabe fehlt.** „Gesamileistung“ statt
  „Gesamtleistung“ — „Gesam“ trifft beides und ist im Abschnitt „Wert der Versicherung“
  eindeutig.
- **Beschriftung allein in ihrer Zeile.** Kippt die Wertspalte gegen die Beschriftungen
  („erreichter Wert der“ / „18.120,65 Euro“ / „Gesamtleistung“), steht der Betrag eine Zeile
  *über* seinem Namen. Gesucht wird erst die Zeile danach, dann die davor — und nicht weiter.
- **Punkt statt Komma, unter der Rechenprobe.** „24.310.55“ wird berichtigt, weil das Papier die
  Gegenprobe mitliefert: Rückkaufswert + Ansammlungsguthaben = Gesamtleistung.

Die Berichtigung hat dabei einen Riegel, der lange fehlte: **nur Ziffern und Trennzeichen.** Sie
strich vorher alle Nichtziffern, und damit wurde aus „Überschussbeteiligung 1.180,40“ der Betrag
1.180,40 — im Scan von 2017 stand er danach als *Rückkaufswert* da. In der Fondstabelle fiel das
nie auf, weil dort ein Muster den Betrag schon herausgeschnitten hatte; über eine Beschriftung
kommt die ganze Zelle herein.

### Statusreport einer staatlich geförderten Altersvorsorge

Der dritte Berichtstyp desselben Absenders, und der andersartigste: er rechnet ein **Jahr** vor,
statt einen Stand aufzuschlüsseln — Kapital zum Jahresbeginn, Beiträge, Zulagen, Kosten, Ergebnis,
Kapital zum Jahresende. Damit bringt er seine Rechenproben selbst mit, und gleich drei: die
Jahresbewegung, die Aufteilung des Endkapitals in garantiertes Deckungskapital und
Anteilsguthaben, und die Trennung von den nicht garantierten Posten.

**Der erreichte Wert ist „Kapital zum Jahresende“** und nicht „Gebildetes Kapital zum
Jahresende“, das im neueren Jahrgang darunter steht: letzteres enthält Bewertungsreserven und
Schlussüberschüsse, die das Papier selbst als nicht garantiert ausweist. Dieselbe Entscheidung
wie beim klassischen Statusreport.

Drei Dinge waren dafür zu lernen, alle drei an zehn echten Berichten von 2012 bis 2025:

1. **Er trägt das Kennzeichen der fondsgebundenen Lebensversicherung.** In einem Nebensatz nennt
   er ein „Anteilsguthaben“, und damit gehörte er bisher deren Regel — die in ihm keinen einzigen
   Wert fand. Erkannt wird er jetzt an „Kapital zum Jahresende“: der Zeile, die es dort nicht
   gibt. Ein Produktname wäre die naheliegende Wahl und die schlechtere — er bände die Regel an
   einen Vertrag statt an einen Aufbau.
2. **Eine Probe muss abziehen können.** „Jahresbeginn + Beiträge + Zulagen + Ergebnis − Kosten =
   Jahresende“ ließe sich sonst nicht aufschreiben. `DocumentCheck.Minus` trägt die Abzüge, und
   ein Abzug darf **fehlen** und zählt dann als null: bis 2017 wies der Bericht keine Fondskosten
   aus. Beide Richtungen des Irrtums sind sicher — was nicht dasteht, wurde nicht einbehalten,
   und ein übersehener Abzug lässt die Probe *scheitern*.
3. **Das Vorzeichen des Jahresergebnisses steht nicht am Betrag.** Die Texterkennung legt es auf
   eine eigene Zeile; am Betrag ist nicht zu sehen, ob das Jahr gewonnen oder verloren hat.
   `DocumentCheck.Unsigned` probiert deshalb beide Richtungen — die Rechnung des Papiers lässt
   nur eine zu. Damit ist das Vorzeichen **bewiesen** und nicht geraten, und ein Verlustjahr
   steht als Verlust da.

Wie ernst die Proben zu nehmen sind, hat der Jahrgang 2024 gezeigt: er fiel um 9.420,50 EUR
auseinander. Die Ursache stand auf demselben Blatt — zwei Zeilen, die es nur in diesem Jahr gibt:
Entnahme und Kosten des Versorgungsausgleichs. Nicht der Bericht war falsch, sondern die Regel
unvollständig.

### Vermögensübersicht — Vertragsstände aus einer Tabelle

Nicht jede eingelieferte Datei ist ein Beleg. Die **Vermögensübersicht** des Maklers ist eine
CSV mit einer Zeile je Vertrag; sie kommt monatlich und trägt für jeden Vertrag einen Wert mit
Stichtag. `POST /api/scan/intake` erkennt sie an ihrer **Kopfzeile** — nicht am Dateinamen, der
über den Inhalt nichts sagt — und schickt sie an einer anderen Stelle vorbei, statt ein PDF in
ihr zu suchen.

Von da an gilt derselbe Ablauf und dieselbe Schwelle: abgelegt unter *Versicherungen*, im
Scaneingang wartend, und übernommen erst auf `POST /api/policy-values/uebernehmen`. Gerade hier
wäre der unbeaufsichtigte Durchlauf am teuersten — es stünden acht Vermögenswerte in der
Anwendung, die nie jemand gesehen hat.

Vier Entscheidungen:

1. **Ein Format für beides.** Eine über zwanzig Jahre von Hand geführte Tabellenkalkulation ist
   in dieses Format umgewandelt worden, statt eine zweite Strecke für das Einmalige zu bauen.
   Eine Datei mit 264 Ständen unterscheidet sich von einer mit acht nur in der Anzahl.
2. **Gewählt wird je Vertrag, nicht je Stand.** Bei Hunderten Ständen wäre alles andere eine
   Zumutung; ein einzelner Stand lässt sich über `DELETE /api/policies/reports/{id}` wieder
   entfernen. Geschrieben wird über dieselbe Stelle wie beim Statusreport
   (`PolicyService.RecordReportAsync`) — ein Stichtag, ein Stand, und der Vertrag führt den
   jüngsten. Ein nachgetragener älterer Stand ergänzt die Reihe, ohne den Kopfwert zu senken.
3. **Was übernommen wird, entscheidet der Bestand.** Eine Zeile zählt, wenn die Datei sie als
   Vorsorgevertrag ausweist *oder* ihre Nummer an einem kapitalbildenden Vertrag steht. Konten
   und Depots fallen damit heraus, ein Bausparvertrag unter „Sonstiges“ kommt mit, sobald es ihn
   gibt — und geraten wird nichts. Jede nicht übernommene Zeile steht mit Nummer und Grund in
   der Vorschau.
4. **Der Beitrag wird ergänzt, nie überschrieben.** Die umgewandelte Historie nennt keinen — der
   Wert der Tabellenkalkulation war ein gerundeter Jahreswert —, die Monatsdatei nennt ihn auf
   den Cent. So kommt er in beiden Reihenfolgen richtig an, und eine Dynamik ändert trotzdem
   niemand außer dem Nutzer.

Der Leser nimmt **Windows-1252 und UTF-8 mit Signatur**: das eine liefert der Makler, das andere
die Umwandlung. Gesucht wird über die Spaltenüberschriften, damit eine zusätzliche Spalte in der
nächsten Fassung nicht alles dahinter verschiebt.

### Anlegen

Alle Objekttypen teilen sich **einen** Formularscreen, gesteuert über eine Feldliste, die der
Server liefert — und gegen die er auch prüft. Deshalb kann eine Meldung das fehlende Feld bei
dem Namen nennen, den der Benutzer gesehen hat („Versicherer fehlt“), und ein neuer Objekttyp
kostet einen Listeneintrag statt einer neuen Seite. Der Einstieg steht jeweils am Ende der
zugehörigen Liste, nicht unter „Mehr“.

Jeder Flow schreibt wirklich und rechnet durch: ein neues Konto ist sofort in der Vertragsanlage
wählbar, ein neues Budget verändert Plan und Verbleibend. Doppelte Anlage wird abgelehnt.
„Depot“ und „Darlehen“ im Konto-Formular legen kein Konto an, sondern führen in ihre eigene
Maske.

Das Darlehen hat diese Maske lange nicht gehabt, und sein Fehlen war ein Kreis: Die Wahl führte
auf den Darlehensbereich, der ohne erfasstes Darlehen auf die Typenübersicht verwies, und dort
stand wieder nur „Konto“. Seine sechs Felder sind genau die, aus denen der Tilgungsplan rechnet.
Eine Rate unterhalb des Monatszinses wird abgelehnt und der Zins genannt: Sie tilgte nichts,
sondern ließe die Schuld wachsen — der Plan rechnete das brav vor, und die steigenden Zahlen
sähen aus wie eine Aussage über das Darlehen.

### Bearbeiten und Löschen

Jeder Datensatz, den die App anlegt, ist auch änderbar und löschbar. Bearbeitet wird im
**selben** Formular, nur vorbefüllt — dieselbe Feldliste, gegen die auch geprüft wird.

Zwei Regeln stecken im Datenmodell:

1. **Keine Metadaten aus Anzeigetexten parsen.** Die Werte kommen aus den Rohfeldern. Ein
   Vertragsname wie „Risikoleben“ trägt keinen Versicherer im Namen; wer ihn dort herausparsen
   wollte, ließe das Pflichtfeld leer.
2. **Ein gepflegter Name wird nie neu zusammengesetzt.** Beim Anlegen wird er abgeleitet, beim
   Bearbeiten nie wieder — sonst würde aus „Risikoleben“ beim bloßen Öffnen und Speichern
   „Risikoleben Musterstädter“.

Gelöscht wird zweistufig, ohne Systemdialog, und die Folgen werden **gezählt**, nicht behauptet:
„3 Buchungen hängen an diesem Konto — sie bleiben erhalten und werden auf ‚Ohne Konto‘ gesetzt.“
Und so geschieht es dann auch. Buchungen sind Tatsachen; das Konto war nur ihre Schublade.

### Kontoauszug einlesen

Ein Flow mit drei Zuständen — leer, liest, prüfen —, ab Tablet zweispaltig. Die
**Duplikatprüfung läuft gegen den Bestand**, nicht nur innerhalb der Datei: derselbe Auszug
zweimal eingelesen ergibt beim zweiten Mal null Vorschläge. Zähler und Aktionsschalter lesen
dieselbe Auswahl, damit der Kopf dem Knopf nicht widerspricht. Fehlerhafte Sätze werden gezählt
und benannt — nie stillschweigend übersprungen.

Gelesen werden **camt.052 und camt.053**. Beide Formate sind unterhalb von `Ntry` gleich
aufgebaut und unterscheiden sich nur im Namen des Wurzelberichts — derselbe Leser nimmt
deshalb beide. Gesucht wird ausschließlich über lokale Elementnamen: der Namensraum trägt die
Version, und die liefert jede Bank anders.

Vier Stellen, an denen ein Auszug leise kippt, und was dagegen steht:

1. **Der Betrag steht ohne Vorzeichen in der Datei**; die Richtung trägt `CdtDbtInd`. Wer den
   Indikator übersieht, bucht jede Abbuchung als Eingang und die Bilanz sieht großartig aus.
2. **Die Gegenseite wechselt mit der Richtung** — bei einer Abbuchung der Gläubiger, bei einer
   Gutschrift der Zahler. Immer den Gläubiger zu nehmen ergäbe beim eigenen Gehalt den eigenen
   Namen als Empfänger.
3. **Die Referenz trägt die Wiedererkennung.** Bevorzugt wird `AcctSvcrRef` von der Bank;
   `EndToEndId` steht oft auf `NOTPROVIDED` und taugt dann nicht. Fehlt jede Referenz, wird aus
   Tag, Empfänger und Betrag ein Fingerabdruck gebildet — stabil über Wiederholungen, sonst
   erkännte die Duplikatprüfung denselben Satz beim zweiten Einlesen nicht wieder.
4. **Die IBAN steht in den Stammdaten mit Leerzeichen und in der Datei ohne.** Ohne
   Normalisierung träfe die Kontozuordnung nie zu und die App schlüge stumm das falsche Konto
   vor.

Ein nur vorgemerkter Umsatz ist keine Buchung — er steht trotzdem in der Liste, mit Grund und
unwählbar. Ein Sammler mit eigenen Einzelbeträgen wird zerlegt, damit Empfänger und Kategorie
nicht geraten werden müssen; der Sammelbetrag entfällt dann, sonst stünde er doppelt da.

Die Datei wird ohne DTD gelesen (`DtdProcessing.Prohibit`, kein `XmlResolver`). Ein Auszug
kommt von außen; mit erlaubter DTD ließe sich über eine externe Entität jede Serverdatei in
die Antwort ziehen.

Zwischen Vorschau und Übernahme liegt die gelesene Datei im Zwischenspeicher des Servers, nicht
beim Client. Käme sie zurückgereicht, entschiede der Aufrufer über Beträge und Referenzen. Nach
der Übernahme ist die Vorschau verbraucht — ein zweiter Klick bucht nicht noch einmal.

Zum Ausprobieren liegt `docs/beispiele/camt052-sparkasse.xml` bereit; dieselbe Datei prüfen
auch die Tests. CSV ist weiterhin nicht angebunden.

### Wenn der Empfänger nicht der Empfänger ist

An einer echten Bankdatei mit 459 Umsätzen geprüft. Bei Kartenzahlungen und über
Zahlungsdienstleister steht im Gläubigerfeld nicht der Laden, sondern der Acquirer
(„PAYONE GmbH“, „DZ BANK AG“, „EDEKABANK AG“) oder ein Platzhalter
(„Lastschrift aus Kartenzahlung“). Der Laden steht im Verwendungszweck — in mehreren
Schreibweisen, alle in derselben Datei; der Klinikbeleg trägt hier einen
erfundenen Namen, seine Form ist unverändert:

```
Setzer 24/7 Vell./Musterhausen/DE 31.12.2025 um 19:08:01 Uhr
Muster Klinikum Landkrei/Am Musterweg 1/Musterstad/D08.03.2026 / 11:20 Ortszeit
NYX.DeinAutomat/Musterstrasse/Musterstadt/DE/0 16.01.2026 / 16:01 Ortszeit
KJNUUX Ihr Einkauf bei Markt Mustermann vom 30.12.2025 EREF: T000111222
```

Geschnitten wird am Datum und sonst nirgends — Ladennamen enthalten selbst Schrägstriche
(„Setzer 24/7 Vell.“). Ein **angehängtes Buchungsdatum fällt weg**: bliebe es stehen, wäre jeder
Einkauf ein eigener Empfänger, und aus einer Gruppe mit 42 Sätzen würden 42 Fragen. Nennt das
Gläubigerfeld dagegen schon den Laden, bleibt es dabei — „REWE Martin Sitter“ liest sich besser
als „REWE SAGT DANKE. 45655449/Heidenheim“, und beide ergeben dasselbe Regelmuster.

Wirkung auf der Testdatei: 105 Sätze lagen unter vier nichtssagenden Namen, jetzt nur noch 24.
Ist die Stelle im Zweck leer — bei PayPal in 21 von 36 Fällen — bleibt es beim Dienstleister;
ein geratener Name wäre schlechter.

### Der Buchungstext ist keine Kategorie

Die Bank benennt jede Buchung: „Lastschrift“, „Dauerauftrag“, „SB-Auszahlung“,
„Lohn/Gehalt/Rente“. Daraus eine Kategorie abzuleiten wäre nahegelegen — gemessen bringt es
nichts. Von 96 Empfängern trugen neun mehr als einen Buchungstext, und bei acht davon
unterschied er nur Ein- von Ausgang, was Vorzeichen und Chipliste ohnehin trennen. Der Text
steht deshalb als **Angabe an der Empfängergruppe**, wo die Zuordnung getroffen wird, und nur
dann, wenn er für alle Sätze der Gruppe gilt.

### Kategorien beim Import — lernende Regeln

Gefragt wird je **Empfänger**, nicht je Buchung. Niemand kategorisiert dreihundert Zeilen
einzeln, und dieselbe Antwort dreißigmal zu geben ist keine Sorgfalt. Eine Chip-Wahl gilt für
alle Sätze des Empfängers und kann als Regel hängenbleiben.

Vier Entscheidungen stecken darin:

1. **Die Herkunft gehört in die Vorschau, nicht in den Client.** Die Vorschau liefert je Satz
   Status, Vorschlagskategorie und die greifende Regel-Id; der Client zeigt und bestätigt nur.
   Ohne die Herkunft ließe sich „automatisch zugeordnet“ nicht von „von Hand gewählt“
   unterscheiden.
2. **Gelernt wird erst bei der Übernahme.** Wer den Import verwirft, soll keine Regel
   hinterlassen haben — statt sie anzulegen und wieder wegzuräumen, entstehen sie gar nicht
   erst. Dieselbe Regel zweimal gelernt wird überschrieben, nicht verdoppelt.
3. **Verglichen wird normalisiert** (Groß/Klein, Mehrfachleerzeichen, Satzzeichen). Bankdaten
   schreiben denselben Empfänger je nach Zahlungsweg anders; ein Vergleich, der daran
   scheitert, fragt beim nächsten Import wieder dasselbe. Bei mehreren Treffern gewinnt die
   **längste** Regel — sonst entschiede die Reihenfolge in der Tabelle.
4. **Die Chipliste folgt dem Vorzeichen der Gruppe.** Ein Gehaltseingang darf nicht nur als
   „Sonstiges“ ablegbar sein, sonst wird eine falsche Regel gelernt — und die greift dann bei
   jedem weiteren Import.

Vorrang: die Wahl im Import schlägt jede Regel. Eine Regel ändert **nie**, was schon gebucht
ist. Was ohne Kategorie bleibt, nennt die Meldung nach dem Import — diese Zahl ist die Brücke
zum Triage-Banner der Buchungsliste.

Gelernte Regeln sind unter `/kategorieregeln` einsehbar und löschbar, mit Herkunft. Was die
App sich selbst beigebracht hat, muss sichtbar und widerrufbar sein; eine Regel, die still im
Hintergrund zuordnet und die niemand einsehen kann, ist keine Hilfe.

### Kategorien sind Daten

`/kategorien` verwaltet sie: zwei getrennte Listen für Ausgaben und Einnahmen — eine
Ausgabenkategorie darf bei einer Gutschrift nicht erscheinen, sonst wird die falsche Zuordnung
erst möglich gemacht.

Vor jedem Löschen steht ein **Verwendungsnachweis**, gezählt statt behauptet: „19 Buchungen ·
2 Regeln · Budget“. Beim Löschen fallen die Buchungen auf „nicht zugeordnet“ und erscheinen im
Triage-Banner — sie verschwinden nicht und werden auch nicht stillschweigend umgehängt; Regeln
auf die Kategorie werden entfernt, weil sie sonst beim nächsten Import ins Leere griffen. Läuft
ein Budget darauf, wird abgewiesen.

Umbenennen wirkt überall zugleich, weil Buchungen, Regeln und Budgets **per Id** auf die
Kategorie zeigen und nicht per Text. Genau das hält die Historie zusammen.

Der Prototyp kennt weder eine Sortier-Bedienung noch einen archivierten Zustand — deshalb
Reihenfolge nach Anlage und echtes Löschen, kein Sortierfeld ohne Weg es zu ändern.

### Die Felder des Auszugs

Jeder Satz der Vorschau ist aufklappbar; das Panel zeigt zehn Felder, jedes mit seinem
CAMT-Elementnamen als Herkunftsmarke — `BookgDt / ValDt`, `Amt`, `RltdPties`,
`CdtrAcct / DbtrAcct`, `Agt`, `RmtInf`, `BkTxCd`, `Domn/Fmly`, `AcctSvcrRef`, `Stmt`. Nach dem
Import bleibt dasselbe Panel über das Kategorie-Fenster erreichbar.

Drei Regeln stecken darin:

1. **Die Anzeige liest ausschließlich, was an der Buchung steht** — nie eine
   Nachschlagetabelle über den Empfängernamen. Sonst trüge eine von Hand erfasste Buchung
   plötzlich Auszugsdaten samt erfundener Referenz.
2. **Fehlende Felder sind `null`, nie Leerstring.** Sonst wäre „steht nicht drin“ von „steht
   drin, ist leer“ nicht mehr zu unterscheiden.
3. **Der Grund steht dabei.** Im Import heißt ein leeres Feld „nicht im Auszug“, an der
   gespeicherten Buchung „nicht gespeichert“. Am Datensatz sind die beiden Fälle nicht mehr
   auseinanderzuhalten — dann gilt die Aussage, die belegbar ist: gespeichert ist es nicht.

„Beim Import behalten“ hat drei Schalter (Vorgabe alles an) und „Für alle Sätze“. Der dritte
verdient Vorsicht: **die Importreferenz ist das Duplikatkriterium**. Tag, Betrag und Empfänger
sind nur der Notnagel für Auszüge ohne Referenz — wer sie abwählt, fällt beim nächsten
Einlesen desselben Auszugs von „bereits vorhanden“ auf „mögliches Duplikat“ zurück.

Der gespeicherte Verwendungszweck wird in der Buchungsliste **mitdurchsucht**. Bei einer
Kartenzahlung steht der Laden dort und sonst nirgends.

### Fehlende Kategorie an Ort und Stelle anlegen

Neben den Chips einer Empfängergruppe steht ein gestrichelter Knopf „+ Neue Kategorie“. Er legt
an, ordnet allen Sätzen des Empfängers zu und merkt die Regel — in einem Schritt, ohne den
Import zu verlassen. Ein Screenwechsel und Rücksprung köstete alle bisherigen Zuordnungen, und
das ist Arbeitsverlust.

Die Richtung folgt dem Vorzeichen der Gruppe; das Feldlabel sagt es. Trifft der Name eine
vorhandene Kategorie, ist das kein Fehler: sie wird benutzt, die Meldung sagt „bestand
bereits“, und nichts wird verdoppelt. Dafür gibt es `EnsureAsync` — anlegen oder finden, statt
einer Zurückweisung, die den Nutzer aus dem Fluss wirft.

Derselbe Gedanke gilt allgemein: jeder Fluss, der eine fehlende Stammdatenzeile braucht, muss
sie an der Stelle anlegen können, an der sie fehlt.

## Kontofreigaben — die zweite Stufe der Mandantentrennung

Konten gehören **einem Benutzer** und sind freigebbar: Haushalt, „Nur ich“ oder namentlich.
Sichtbar ist ein Konto, wenn der Angemeldete Eigentümer ist, die Freigabe auf Haushalt steht
oder er namentlich benannt ist.

Der Filter sitzt im `DbContext` neben dem Haushaltsfilter, nicht in den Diensten — dort kann ihn
keiner vergessen, und ein direkter API-Aufruf umgeht ihn nicht. Buchungen tragen die Bedingung
ihres Kontos noch einmal ausdrücklich: sich darauf zu verlassen, dass EF den Filter über die
Navigation mitzieht, wäre genau die Annahme, an der so ein Leck entsteht.

`CurrentUserId` kommt wie der Haushalt aus dem Anmelde-Cookie und bleibt sonst 0 — dann zeigt der
Filter nur, was auf Haushalt steht. **Weniger, nie mehr.**

Was daraus folgt, gilt für alles: Kontenliste, Buchungen, Suche, Filter, Zähler und Summen. Neun
Tests prüfen das über die Dienste statt über die Tabellen — ein Test, der direkt hineinsieht,
umginge den Filter und prüfte damit nicht, worum es geht.

Das **Schreiben** ist eigens geschützt: die Freigabe ändert nur der Eigentümer. Der Filter
schützt das Lesen, diese Prüfung das Schreiben — sonst könnte sich jedes Mitglied selbst Zugang
verschaffen. Ein Bestandskonto ohne Eigentümer bleibt beim Haushalt und für alle sichtbar; die
Umstellung nimmt niemandem etwas weg.

Der Tag an der Kontozeile ist **perspektivisch**, nie der Rohwert: dasselbe Konto heißt für den
Eigentümer „geteilt mit Sabine K.“ und für Sabine „geteilt von Oliver W.“. Ein fremdes Konto
führt gar nicht erst zum Bearbeiten.

Eine Folge, die beim Bauen auffiel: **das Seeden liest durch den Filter**. Beim Seeden gibt es
keinen angemeldeten Benutzer, also ist ein privates Konto unsichtbar und eine Nachschlagetabelle
findet es nicht. Die Seed-Pfade lesen deshalb mit `IgnoreQueryFilters` — Seeden ist keine
Benutzeranfrage.

Die Freigabe ist **reine Lesefreigabe**; Änderungen bleiben beim Eigentümer. Der Handoff stellt
das ausdrücklich zur Entscheidung und der Prototyp beantwortet es so.

## Anmeldung und Mehrbenutzerbetrieb

Ein **Haushalt** besitzt die Daten. Ein **Benutzer** meldet sich mit eigenen Zugangsdaten an und
gehört genau einem Haushalt. Drei Rollen: Inhaber, Mitglied, Lesezugriff.

**Ohne Sitzung zeigt die Anwendung nur den Anmeldescreen** — keine Kopfzeile, keine Tab-Bar, keine
Seitennavigation. Die Rollen wirken an drei Stellen: im Client (keine Schaltflächen, die nicht
funktionieren), am Endpunkt (Policy, sonst 403) und in der Datenbank (Mandantenfilter).

### Mandantentrennung

Jede Entität mit Haushaltsbezug trägt `IHouseholdOwned`. Der `DbContext` hängt daran **per Schleife**
einen globalen Abfragefilter — nicht von Hand je Tabelle, denn dabei vergisst man irgendwann eine.
Eine neue Tabelle bekommt den Filter automatisch. Neue Datensätze werden beim Speichern auf den
aktuellen Haushalt gestempelt, im synchronen wie im asynchronen Weg.

Der Haushalt kommt ausschließlich aus dem Anmelde-Cookie. Ist keiner gesetzt, bleibt er 0 und der
Filter findet **nichts** — der Standardfall ist „nichts sichtbar“, nicht „alles sichtbar“.
`HouseholdIsolationTests` prüft das über alle neuen Entitäten.

### Was beim Anmelden passiert

- Passwörter liegen als PBKDF2-Hash. **Eine einzige Meldung** für „Adresse unbekannt“ und „Passwort
  falsch“; auch eine unbekannte Adresse durchläuft eine Hash-Berechnung, damit sie sich nicht über
  die Antwortzeit verrät.
- Nach fünf Fehlversuchen 15 Minuten Sperre, dazu ein Rate-Limit von 10 Anfragen je Minute und IP.
- Die Sitzung steht als Datensatz in der Datenbank, das Cookie trägt nur ihre Id. Abmelden wirkt
  sofort, auch für ein Cookie, das kryptografisch noch gültig wäre.
- **Passwort ändern** (angemeldet) verlangt das bisherige und beendet danach alle *anderen*
  Sitzungen — wer sein Passwort ändert, will fremde Zugänge loswerden, nicht sich selbst
  abmelden. Offene Reset-Links werden dabei entwertet.
- Der Passwort-Reset antwortet **immer** gleich. Vom Token liegt nur der SHA-256-Hash in der
  Datenbank; er gilt 30 Minuten, ist einmal einlösbar und widerruft alle offenen Sitzungen.

## Beispieldaten

Alle Summen werden **gerechnet**, nicht gespeichert.

**Die Beträge sind erfunden.** Der Beispielbestand der Handoffs war aus einer echten Ablage
abgeleitet, und dieses Repository ist öffentlich; maßgeblich bleiben die Handoffs deshalb für
den Aufbau, nicht mehr für die Zahlen. Gewählt sind die Sätze so, dass die Kopfzahlen glatt
aufgehen: Liquidität **+1.204,60 €** (Einnahmen 4.180 €, Ausgaben 2.975,40 €, Sparquote 29 %),
Nettovermögen **60.042,75 €**, Bruttovermögen **181.542,75 €**, Depotwert 95.534,00 €,
Vorsorge **42.760,00 €** aus vier Verträgen, Absicherung **9.840 €/Jahr** aus acht,
G/V +11.697,30 €, Budgets 755,80 € von 1.080 €, Kontosalden
3.964,20 € / 1.284,55 € / 38.000,00 €, Erinnerung Kündigung Hausrat in **18 Tagen**,
PKV-Erstattung **560 €** überfällig,
Arztrechnung **175 €** noch nicht eingereicht, Stromrechnung **117,60 €** offen. Der Dienstwagen
trägt **48.900 €** Bruttolistenpreis und damit 841,08 € geldwerten Vorteil im Monat — 489,00 €
private Nutzung plus 352,08 € für 24 km Arbeitsweg.

Damit das aufgeht, enthält der August 2026 mehr Buchungen als die sieben des ersten Prototyps, und
die Erweiterung bringt fünf Monate Vorgeschichte (März bis Juli) mit — ohne Historie könnte „Wohin
fließt es“ nicht zwischen fix und variabel unterscheiden und das Sparpotential nichts erkennen. Der
August bleibt davon unberührt; die Anfangsbestände werden danach neu ausgerichtet.

Ein Dokument hat **mit Absicht keine Datei** auf der Platte (`Lohn_07_2026.pdf`), damit der Zustand
„Datei nicht gefunden“ vorführbar ist. Die Erstattung zum überfälligen PKV-Vorgang ist als Buchung
vorhanden, aber nicht zugeordnet — genau der Fall, für den es den Screen „Zahlung zuordnen“ gibt.

Die Beispieldaten hängen am 23.08.2026 — so sind sie geschrieben. **`Demo:Today` ist leer**, die
Anwendung läuft also auf der echten Uhr; die Monatssummen des Demo-Haushalts zeigen deshalb den
laufenden Monat und nicht den August 2026. Wer die Demo stimmig vorführen will, trägt dort
`2026-08-23T08:24:00` ein.

Leer ist es, weil ein gesetzter Stichtag nicht bei den Beispieldaten bleibt: er ist die Uhr der
*ganzen* Anwendung. Jeder eingelesene Beleg bekam damit den 23.08.2026 als Ablagetag, und wo kein
Dokumentdatum im Papier steht, stand dieses Datum als Datum des Schreibens — drei Berichte aus drei
Jahren trugen dasselbe. **Sitzungen, Sperren und Reset-Token hingen nie daran** — sie laufen über
`TimeProvider` auf der echten Uhr, denn der Browser prüft die Gültigkeit des Cookies ebenfalls
dagegen.

**Der Import ist echt.** „34 Buchungen importieren“ schreibt tatsächlich 34 Buchungen; danach
stimmen die Demo-Zahlen nicht mehr. `finanzapp.db` löschen stellt den Ausgangszustand her.

## API

Alle Endpunkte außerhalb von `/api/auth` verlangen eine Anmeldung; schreibende zusätzlich die Rolle
Inhaber oder Mitglied.

| Bereich | Endpunkte |
| --- | --- |
| Anmeldung | `POST /api/auth/login`, `/register`, `/logout`, `/password-reset`, `/password-reset/redeem` · `GET /api/auth/me` |
| Haushalt | `GET /api/household` · `POST /api/household/invitations` |
| Übersicht | `GET /api/dashboard`, `/api/overview` |
| Konten | `GET /api/accounts` · `GET|POST /api/transactions` · `PATCH /api/transactions/{id}/category` |
| Kataloge | `GET /api/categories`, `/api/rules` |
| Budgets | `GET /api/budgets?period=Month\|Quarter\|Year` |
| Depot | `GET /api/portfolio` |
| Darlehen | `GET /api/loans/primary`, `/api/loans/{id}?months=` |
| Import | `GET /api/import/preview` · `POST /api/import/{id}/commit` |
| Dokumente | `GET /api/documents`, `/types`, `/search`, `/{id}`, `/{id}/file`, `/for/{typ}/{id}` · `POST /api/documents` (Upload), `/{id}/links` · `PUT /{id}`, `/{id}/path` · `DELETE /{id}`, `/links/{id}` |
| Belege | `POST /api/scan/analyse`, `/api/scan/intake` (Ordnerdienst), `/api/scan/confirm` · `GET /api/scan/{id}/review` |
| Vermögensübersicht | `POST /api/policy-values/einlesen` · `GET /api/policy-values/{documentId}` · `POST /api/policy-values/uebernehmen` |
| Scaneingang | `GET /api/scan-inbox` · `POST /api/scan-inbox/{id}/assign`, `/{id}/file` |
| Vorgänge | `GET /api/tasks`, `/summary` · `POST /api/tasks` · `PATCH /api/tasks/{id}/state` |
| Gesundheit | `GET /api/health/bills`, `/{id}`, `/{id}/payment-candidates` · `POST /api/health/bills`, `/{id}/payment`, `/api/health/extract` · `PATCH /{id}/status` |
| Versicherungen | `GET /api/insurances`, `/{id}` |
| Wohnen | `GET /api/properties`, `/{id}`, `/api/contracts/{id}`, `/api/invoices/{id}`, `/{id}/payment-candidates` · `POST /api/invoices/{id}/pay` |
| Liquidität | `GET /api/liquidity`, `/cashflow?months=`, `/savings` |

## Entscheidungen, die man kennen sollte

- **Geld ist überall `decimal`.** In SQLite liegen Beträge als ganzzahlige Cent (Wertkonverter im
  `DbContext`) — sonst legt EF Core `decimal` als TEXT ab, und Summen und Sortierungen in SQL wären
  falsch. Gerundet wird erst in der Anzeige.
- **Deutsche Formatierung ohne ICU-Abhängigkeit.** `GermanFormat` definiert Zahlen- und Datumsformate
  explizit. Minus ist das typografische „−“ (U+2212), zwischen Zahl und Einheit steht ein
  geschütztes Leerzeichen.
- **Zwei Uhren.** `IClock` trägt die fachliche Zeit und darf für die Vorführung stillstehen;
  `TimeProvider` trägt die echte und entscheidet über Gültigkeiten.
- **Geldbewegungen bleiben Buchungen.** Ein Versicherungsbeitrag, eine Rechnungszahlung, eine
  PKV-Erstattung sind Verweise auf eine `Transaction`, keine eigenen Finanzsätze.
- **Umbuchungen** zählen weder als Einnahme noch als Ausgabe.
- **Anlegen ist idempotent**: der Client vergibt je Formular einen `requestKey`, eine eindeutige
  gefilterte Indexspalte trägt die Zusage bis in die Datenbank.
- **Der Kurszeitstempel bleibt sichtbar**, weil die Kurse aus einem austauschbaren Anbieter stammen.
- **Der App-Rahmen hat feste Höhe**, nicht Mindesthöhe: sonst wächst er mit dem Inhalt, das Fenster
  wird zum Scroller und die Tab-Bar wandert aus dem Bild.
- **`System.Security.Cryptography.Pkcs` steht in der Projektdatei, obwohl kein Quelltext es
  anspricht.** MimeKit verlangt es. Ohne den Eintrag lässt der Bau die Paketfassung liegen und
  bindet die gleichnamige Datei aus dem ASP.NET-Core-Rahmenwerk — also die des Rechners, auf dem
  gebaut wird. Gemessen: ohne Eintrag taucht sie weder im Ausgabeordner noch in `deps.json` auf,
  mit Eintrag liegt sie dort. Für zwei Sicherheitshinweise ist sie bis 10.0.12 anfällig, und
  darauf will man sich nicht je nach Maschine verlassen. Wer die Zeile wegräumt, weil sie
  überflüssig aussieht, tauscht die ausgelieferte Krypto-Bibliothek still gegen eine ältere.

## Tests

`dotnet test` — 621 Tests. Abgedeckt sind die Stellen, an denen ein Fehler teuer wäre:

- **Eigenanteil zählt nicht als offene Forderung**, Teilerstattung, abgelehnter Vorgang,
  Zahlungsvorschlag mit bestem Treffer.
- **Pfadauflösung** relativ ↔ absolut, fehlende Datei, Ausbruchsversuch aus `DocumentRoot`,
  Dateinamen entschärfen, kein Überschreiben bei Namensgleichheit.
- **Benutzerisolierung** über alle neuen Entitäten, auch der Fall „kein Haushalt gesetzt“.
- **Rechenwege**: Tilgungsplan, Budgetzeiträume, abgeleitete Kündigungsfristen, Beitragsumrechnung,
  Regelpräfix, deutsche Formatierung, Passwortbewertung.
- **Start gegen eine Datenbank ohne Migrationshistorie** — der Fall, der sonst in einer
  unverständlichen SQLite-Meldung endet.
- **Die Einlieferung aus dem überwachten Ordner verändert keine Vermögenszahl**, ordnet zu, was
  ohne Rückfrage geht, und stellt jeden Beleg sichtbar in den Scaneingang — auch den, zu dem es
  kein Objekt gibt. Dazu das Nachtragen von Typ und Objekt und der Fall, in dem es scheitert.
- **Wann eine Datei fertig geschrieben ist**: erster Blick, wachsende Datei, leere Datei, von
  einem anderen Programm belegte Datei — und wohin sie danach wandert, ohne je zu überschreiben.

Der erste Testlauf hat dabei eine echte Lücke gefunden: der Haushalts-Stempel griff nur im
asynchronen `SaveChanges`.

## Offene Punkte

Aus den Handoffs bewusst offen und noch zu entwerfen:

- **Arbeit & Beruf** und **Administration** — laut Erweiterungs-Handoff nicht gestaltet und vor dem
  Bau anzufragen. Auf „Mehr“ stehen sie als Zeile mit Hinweis, statt ins Leere zu führen.
- **Rechteverwaltung**, Sperrmeldung, Sitzungsübersicht. Die **Zwei-Faktor-Anmeldung** ist seit
  dem 09.12.2026 gebaut und steht unter *Einstellungen → Sicherheit*.
- Ladezustände, Offline, Fehlerdialoge — derzeit eine Textzeile in der Sprache des Systems.
- Auswertungen, wiederkehrende Buchungen, Split-Buchung, Sondertilgung, CSV-Spalten-Mapping,
  Verwaltung von Kategorien und Regeln, Budgetanlage. Die Schaltflächen melden das mit einem Toast.

Technisch offen:

- **Kein CAMT-Parser und keine Texterkennung.** `DemoImportBatch` steht für die Importdatei,
  `NoBillTextExtractor` für die Belegerkennung; beide hängen hinter der Schnittstelle, die später
  eine echte Umsetzung bekommt.
- **Umbuchungen legen noch keine Gegenbuchung an.**
- **Barlow und Barlow Condensed kommen von Google Fonts** — für den Produktivbetrieb selbst hosten.
- **Backups**: die Datenbank wird gesichert, die Dateien unter `DocumentRoot` nicht. Das gehört in
  ein Dateisystem-Backup. Eine Prüffunktion „sind alle referenzierten Dateien vorhanden?“ ist
  vorgesehen; der Zustand „Datei nicht gefunden“ ist dafür bereits gestaltet.
- **Jede Anfrage prüft die Sitzung in der Datenbank** — der Preis für sofort wirksames Abmelden.
- **Der Start prüft das Schema, bevor er migriert.** Eine Datenbank ohne Migrationshistorie wird
  nicht stillschweigend übernommen und auch nicht gelöscht — die Anwendung sagt, was zu tun ist,
  und überlässt die Entscheidung dem Menschen.
- **Die Buchungssuche filtert im Speicher.** Bei Jahren an Buchungen gehört sie in SQL.

## Handoffs

Unverändert abgelegt:

- [`docs/design-handoff/`](docs/design-handoff/) — Erst-Handoff samt Nachtrag 2 (`handoff.md`),
  Prototyp (`FinanzApp.dc.html`), Token-Quelle (`_ds/modernist/styles.css`). Gestalterisch überholt
  durch v4, fachlich weiter gültig.
- [`docs/design-handoff-erweiterung/`](docs/design-handoff-erweiterung/) — Erweiterungs-Handoff
  (`handoff.md`) und die 24 Wireframes (`Wireframes Erweiterung.dc.html`).
- [`docs/erweiterungsplan.md`](docs/erweiterungsplan.md) — der Erweiterungsplan, den der Handoff vor
  dem Bauen verlangt.
- [`docs/design-handoff-v4/`](docs/design-handoff-v4/) — **der maßgebliche Handoff**: Prototyp
  (`FinanzApp v4 Responsive.dc.html`), Token-Quelle (`_ds/industry/styles.css`). `HINWEIS.md`
  erklärt, was am Export ergänzt werden musste und wie sich der Prototyp öffnen lässt.
- [`docs/handoff-v4-umsetzung.md`](docs/handoff-v4-umsetzung.md) — die Arbeitsliste dazu, mit
  Stand je Schritt.

## Lizenz

FinanzApp steht unter der [MIT-Lizenz](LICENSE). Verwenden, ändern und weitergeben ist
erlaubt, solange der Urheberrechtsvermerk erhalten bleibt.

**Nicht mitlizenziert sind die Beispieldaten.** Der Beispielhaushalt in `SeedData.cs` und
`ExtensionSeedData.cs` ist aus einer echten Ablage abgeleitet; die Namen sind ersetzt, die
Beträge noch nicht. Wer den Code verwendet, sollte eigene Beispieldaten setzen — nicht aus
rechtlichen Gründen, sondern weil fremde Zahlen in der eigenen Vorführung nichts zu suchen
haben.
