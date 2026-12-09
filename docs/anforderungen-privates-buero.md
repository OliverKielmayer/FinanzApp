# Anforderungsanalyse „Privates Büro“ — gegen den Bestand

**Stand:** 07.12.2026 · **Grundlage:** Projektauftrag „MyHome“ des Auftraggebers, abgeglichen mit
der vorhandenen Implementierung.

---

## 0. Was dieses Dokument ist, und was nicht

Der Projektauftrag beschreibt eine private Verwaltungsplattform auf der grünen Wiese. Dieses
Dokument nimmt denselben Umriss, hält ihn aber **gegen das, was bereits gebaut ist** — jede
Anforderung trägt einen Stand und, wo es ihn gibt, einen Beleg aus dem Quelltext.

Die Entscheidung dahinter: **Es wird nicht neu aufgesetzt.** Begründung in Abschnitt 1.

**Lesehilfe für die Stände**

| Zeichen | Bedeutung |
|---|---|
| **gebaut** | vorhanden und im Einsatz |
| **teilweise** | vorhanden, aber enger als der Auftrag verlangt — die Lücke ist benannt |
| **fehlt** | nicht vorhanden |
| **offen** | Entscheidung des Auftraggebers steht aus |

**Was dieses Dokument bewusst nicht tut:** Es legt das Datenmodell nicht endgültig fest. Der
Auftrag verlangt ausdrücklich, zuerst die offenen fachlichen Entscheidungen zu benennen
(Abschnitt 7).

---

## 1. Die Grundsatzentscheidung: umbauen statt neu bauen

### 1.1 Der Befund

| Maß | Wert |
|---|---|
| Quelltext | 177.000 Zeilen (`src/`), 40.000 Zeilen Prüfungen (`tests/`) |
| Automatische Prüfungen | 1.670, alle grün |
| Entitäten | 49 |
| Fachdienste / Infrastrukturbausteine | 49 / 32 |
| Schema-Migrationen (EF Core) | 44 |
| Aufzählungen (Fachzustände) | 52 |

### 1.2 Warum kein Neuanfang

**Die Technik-Abweichungen des Auftrags sind klein.** Der augenfälligste Punkt — SQL Server statt
SQLite — berührt **drei Stellen** im Quelltext (`Program.cs`, zweimal `SchemaStartup.cs`). Es gibt
kein einziges `FromSqlRaw` oder `ExecuteSqlRaw` im ganzen Projekt; alles läuft über EF Core. Der
Anbieterwechsel ist damit keine Architekturfrage, sondern eine Konfigurationsfrage.

**Die Architektur hat gehalten.** 44 geordnete Migrationen mit einem Wächter für Altbestände
(`SchemaStartup`), Abstraktionen an den Rändern (`IDocumentActionFinder`, `IBillTextExtractor`,
`IClock`, `DocumentStorage`), und eine Prüfabdeckung, die mehrfach echte Fehler gefangen hat.

**Das Teure liegt woanders.** Der Wert dieses Projekts steckt nicht im Gerüst, sondern in den
Leseregeln, Importen und Abgleichen, die über Monate **gegen echte Unterlagen** geeicht wurden:
PDF- und Bildtextlesung, CAMT-Auswertung, FinTS-Dialog, Zahlungsabgleich, Ablagevorschläge,
Vertragskennzahlen. Mehrfach hat sich dabei gezeigt, dass eine grüne Prüfung am echten Beleg
scheitert — dieses Wissen ist in den 1.670 Prüfungen und den Regeln gebunden. Ein Neubau wirft es
weg und beginnt dieselbe Eichschleife von vorn.

**Was der Auftrag wirklich leistet:** Er benennt zum ersten Mal den **Zielumriss**. Die Anwendung
ist längst kein Finanzprogramm mehr — Wohnen, Fahrzeuge, Gesundheit, Beruf, Ladestrom und
Scaneingang sind gebaut. Der Auftrag beschreibt überwiegend den Bestand und ergänzt das Fehlende.
Genau dafür ist er das richtige Werkzeug.

### 1.3 Abweichungen vom Auftrag, mit Begründung

Der Auftrag verlangt in Abschnitt 14, auf Widersprüche hinzuweisen. Drei davon:

**(a) Bankanbindung über einen PSD2-Aggregator — abgelehnt.**
Auftrag 6.4: „Bankverbindungen müssen über einen sicheren, externen Anbieter realisiert werden.“
Der Bestand spricht über **FinTS direkt mit der Bank**; es gibt keinen Dritten. Ein Aggregator
bekäme Zugangsdaten und Umsätze zu sehen. Das steht gegen die stehende Regel des Auftraggebers,
dass echte Finanzdaten an keinen externen Dienst gehen. **Entschieden am 07.12.2026: FinTS
bleibt.** Die Schnittstelle bleibt austauschbar, falls sich die Lage ändert.

Die Nebenbedingung des Auftrags ist dabei bereits erfüllt: Es wird **keine PIN gespeichert**.
`BankAccessOptions` hält ausschließlich die Registriernummer, die Freigabe, das Überweisungslimit.

**(b) SQL Server — zurückgestellt, nicht verworfen.**
Auftrag 3 verlangt SQL Server, fordert aber im selben Abschnitt „Vermeide unnötig komplexe
Technologien“. Für einen Haushalt auf einem eigenen Rechner ist SQLite die leisere Wahl: kein
Serverprozess, Sicherung ist ein Dateikopiervorgang. Dass WAL auf einem Docker-Bind-Mount trägt,
wurde am 06.12.2026 nachgemessen. Da der Wechsel drei Stellen kostet, bleibt er jederzeit möglich
— er braucht einen Anlass, den der Auftrag bisher nicht nennt.

**(c) Blazor Web App statt des heutigen WebAssembly — zurückgestellt.**
Der Auftrag nennt als Ziel eine installierbare PWA. Die ist vorhanden (Service Worker, Manifest).
Der Wechsel des Hostingmodells brächte schnelleren Erststart, kostet aber die Umstellung jeder
Seite. Kein benanntes Ziel hängt daran.

---

## 2. Funktionale Anforderungen

### 2.1 Dokumentenverwaltung (Auftrag 6.1, 6.2)

| Anforderung | Stand | Beleg / Lücke |
|---|---|---|
| PDF- und Bild-Upload | gebaut | `DocumentService`, `DocumentStorage` |
| Mehrseitiger Import, mehrere Dateien | gebaut | `ScanIntakeService` |
| Dokumenten-Posteingang | gebaut | `ScanInboxItem`, `ScanInboxService` |
| OCR-Texterkennung | gebaut | `FinanzApp.Texterkennung`, `ImageTextReading` |
| PDF-Textebene lesen | gebaut | `PdfTextReading` |
| Automatische Klassifizierung | gebaut | `DocumentKinds`, `FilingSuggestions` |
| Metadatenerkennung | gebaut | `DocumentExtraction`, `PaperFacts` |
| **Dublettenerkennung** | gebaut | `ScanInboxItem.DuplicateOfDocumentId` |
| Volltextsuche | gebaut | Suche über Objekte, Dokumente, Buchungen |
| Dokumentenverknüpfungen | gebaut | `DocumentLink`, `LinkTargetType` |
| Dokumentenvorschau | gebaut | `DocumentPreviewKind` |
| Physische + logische Ablage | gebaut | `FilingRule`, `DocumentArea` |
| Smartphone-Kamera | **fehlt** | kein Kamera-Upload in der Oberfläche |
| **Dokumentenversionierung** | **fehlt** | keine `DocumentVersion`-Entität |
| **Freitext-Tags** | **fehlt** | keine `Tag`-Entität |

**Dokumentenstatus.** Der Auftrag verlangt acht Zustände (Neu, In Verarbeitung, Analyse
abgeschlossen, Zuordnung vorgeschlagen, Prüfung erforderlich, Freigegeben, Archiviert,
Fehlerhaft). Vorhanden ist `DocumentStatus` mit **drei** Zuständen: `Active`, `Expired`,
`Archived`.

**Das ist weniger schlimm, als es aussieht:** Der Bestand trennt den *Lebenszyklus* des Dokuments
(`DocumentStatus`) vom *Verarbeitungsweg* (`ScanInboxItem` mit `Recognised`, `DuplicateOfDocumentId`,
`FiledAt`). Der Auftrag vermischt beides in einer Leiste. **Stand: teilweise** — die
Verarbeitungszustände sind da, aber nicht als benannte Aufzählung, und ein Zustand „Fehlerhaft“
fehlt ganz.

### 2.2 Finanzverwaltung (Auftrag 6.3)

| Anforderung | Stand | Beleg / Lücke |
|---|---|---|
| Girokonten, Tagesgeld, Kreditkarten | gebaut | `Account`, `AccountKind` |
| Wertpapierdepot, Positionen, Käufe | gebaut | `Depot`, `PortfolioPosition`, `DepotTrade` |
| Kapital-, Renten-, Risikolebensversicherung | gebaut | `Policy`, `PolicyKind` |
| Immobilien | gebaut | `Property`, `PropertyKind` |
| Kredite und Darlehen | gebaut | `Loan`, Tilgungsrechnung |
| Einnahmen, Ausgaben, Budgets | gebaut | `Transaction`, `Budget`, `BudgetService` |
| Kategorien und Regeln | gebaut | `Category`, `CategorizationRule` |
| CSV- und CAMT-Import | gebaut | `ImportService`, `StatementParsing`, `ImportProfile` |
| Automatische Bankschnittstelle | gebaut | FinTS: `FinTsDialog`, `FinTsStatementSource` |
| Nettovermögen, Vermögensentwicklung | gebaut | `NetWorthSnapshot`, `OverviewService` |
| Auswertungen (Monat/Jahr) | gebaut | `ReportService`, `ReportView`, `ReportKind` |
| Wiederkehrende Buchungen erkennen | teilweise | `FixedCostBinding`; keine eigene Regelverwaltung |
| Decimal für Geldbeträge | gebaut | durchgehend `decimal` |

**Historisierung.** Der Auftrag verlangt: „Finanzielle Historien dürfen nicht durch einfaches
Überschreiben verloren gehen.“ Erfüllt — eigene Historientabellen bestehen für Kontostände
(`BalanceCheckpoint`), Vermögen (`NetWorthSnapshot`), Depot (`PortfolioSnapshot`,
`DepotStatement`), Versicherungswerte (`PolicyReport`), Vertragskennzahlen (`ContractFact`) und
Ladestrom (`ChargingReading`, `ChargingStatement`). **Stand: gebaut.**

### 2.3 Versicherungen (Auftrag 6.5)

**Stand: gebaut.** `Policy` mit Gesellschaft, Vertragsnummer, Beginn, Ende, Kündigungsfrist,
Beitrag, Zahlungsweise (`PremiumInterval`), Tarif und Status. Historische Entwicklung über
`PolicyReport` und `ContractFact`. Dokumente hängen über `DocumentLink` am Vertrag.

**Lücke:** Die Rollen *Versicherungsnehmer*, *versicherte Person* und *Bezugsberechtigte* sind
nicht als eigene Felder geführt — es fehlt die `Person`-Entität (siehe 7.1).

### 2.4 Aufgaben und Termine (Auftrag 6.6)

| Anforderung | Stand | Beleg / Lücke |
|---|---|---|
| Aufgaben manuell anlegen | gebaut | `TaskItem`, `TaskService` |
| **Automatisch aus Dokumenten und Modulen** | gebaut | `TaskSource`: `ContractNotice`, `InvoiceDue`, `ReimbursementOverdue`, `DocumentExpiry`, `MedicalBillOpen` |
| Status | gebaut | `TaskState`: `Open`, `Waiting`, `Done` |
| Fälligkeitsdatum, Zuordnung zu Ressource | gebaut | — |
| **Aufgabe von Hand anlegen — auf dem Schirm** | **gebaut 09.12.2026** | Der Knopf trug bis dahin keinen `@onclick` und stand nur im Leer-Zweig; die ganze Kette dahinter gab es schon |
| **Wiederholungsintervall** | **gebaut 09.12.2026** | `RecurrenceUnit`, `TaskItem.RepeatUnit/RepeatEvery/RepeatAnchor` |
| Termine (Kalender) | **gebaut 09.12.2026** | `Appointment`, `CalendarService`, Monatsgitter unter `/kalender` |
| **Erinnerungszeitpunkt** | **gebaut 09.12.2026** | `TaskItem.RemindDaysBefore` — Vorlauf, keine eigene Entität |
| Priorität | **gebaut 09.12.2026** | `TaskPriority`, `TaskItem.Priority` |
| Persönliche + gemeinsame Kalender | **gebaut 09.12.2026** | `Appointment.PrivateToOwner` — ein Schalter, keine Stufe |

**Das war die größte zusammenhängende Modullücke.** Bemerkenswert: Der schwierige Teil — Aufgaben
entstehen automatisch aus Fristen, Rechnungen und Erstattungen — war längst gebaut. Es fehlte der
einfachere Teil.

#### Wie Einstufung und Erinnerung wirken

Beide greifen an derselben Stelle an: der **Reihenfolge der Liste**. Sortiert wurde bis zum
09.12.2026 allein nach Frist — und wer keine hat, stand hinter allen, die eine haben. Eine
wichtige Sache ohne Termin war damit die unsichtbarste von allen, genau umgekehrt, als sie es
verdient.

Die Ordnung lautet jetzt: **überfällig, dann was heute erinnert, dann die Einstufung, zuletzt
die Frist.** Überfällig steht oben, weil eine verpasste Frist nichts mehr besser macht; die
Einstufung über der Frist, weil sonst der Mangel zurückkäme, wegen dem es sie gibt.

Die **Erinnerung ist ein Vorlauf**, kein fester Tag: „vierzehn Tage vorher“ statt „ab dem
fünfzehnten“. Ein wiederkehrender Vorgang rechnet seine nächste Frist selbst aus, und ein
Vorlauf wandert mit; ein fester Tag müsste nach jedem Abhaken nachgezogen werden — und würde
es nicht, womit die Erinnerung nach dem ersten Durchlauf still verfiele.

Gerechnet wird beim Lesen, nicht gespeichert. Ein gespeicherter Stand hängt daran, wann zuletzt
jemand etwas geschrieben hat; ein Bestand, den eine Woche niemand anfasst, erinnerte dann an
nichts. Ohne Frist wird ein Vorlauf **abgewiesen** statt stillschweigend angenommen: Es gäbe
keinen Tag, von dem aus zu rechnen wäre.

Der **Nachfolger einer Reihe erbt beides**. Ohne diese zwei Zeilen verfiele es beim ersten
Abhaken — die Reihe liefe weiter, aber auf normal zurückgefallen und ohne Erinnerung, und
niemandem fällt etwas auf, weil der Nachfolger aussieht wie ein ordentlicher Vorgang.

#### Der Kalender

Gebaut am 09.12.2026. Das Monatsgitter zeigt **zweierlei**: die Fristen der Vorgänge, die es
schon gab, und Termine mit Uhrzeit, die neu dazukommen.

**Warum beides und nicht nur Termine.** Ein Kalender, der allein eigens eingetragene Termine
zeigte, stünde am ersten Tag leer, während die Anwendung die Fristen längst kennt — in der
echten Ablage sechzehn davon. Und wer eine Frist sucht, müsste raten, an welcher der beiden
Stellen sie steht.

**Warum nicht noch mehr.** Der Kalender schaut *nicht* selbst auf Verträge, Rechnungen und
Arztrechnungen. Daraus entstehen bereits Vorgänge; läse er sie noch einmal, stünde jede
Kündigungsfrist zweimal da — einmal als Vertrag, einmal als der Vorgang daraus. Buchungen
bleiben ebenfalls draußen: Ein Monat mit achtzig davon zeigte vor allem Buchungen, und die
zwei Termine, auf die es ankäme, gingen darin unter.

**Warum ein Termin keine Frist ist.** Eine Frist ist ein Tag, bis zu dem etwas getan sein muss,
und meist eine Spanne davor, in der man es tun kann. Ein Termin ist eine Stunde, zu der man
irgendwo sein muss — vorher oder nachher nützt er nichts. Ein gemeinsames Feld hieße, beim
Vorgang eine Uhrzeit zu erfinden; sie stünde auf Mitternacht und sähe aus wie eine Angabe.

**Persönlich und gemeinsam** über einen eigenen Schalter `PrivateToOwner`, nicht über den
vorhandenen `SharingMode`. Der erste Entwurf borgte sich `SharingMode`, weil es ihn schon gab —
und fiel über die Prüfung, die genau das verhindert: *Eine Sache einschränkbar zu machen heißt
drei Dinge auf einmal — die Spalten, die Liste und die Einordnung. Wer eine davon vergisst,
bekommt eine Einstellung, die aussieht, als täte sie etwas.* Ein Termin auf `Named` hätte ohne
Freigabeliste heimlich „niemand“ geheißen. Entschieden wurde für den einen Schalter und gegen
benannte Kalender; wer sie später will, baut alle drei Stücke und nicht eines davon.

Ohne Sitzung fällt die Benutzerbedingung aus und nur die haushaltsweiten bleiben — weniger, nie
mehr, die Richtung, in die ein Filter im Zweifel irren darf. Ein **privater Termin ohne
angemeldeten Benutzer** wird abgewiesen statt angelegt: Der Eigentümer trägt die ganze Zusage,
ohne ihn entstünde ein Termin, den auch sein Urheber nicht mehr sieht.

Der **Schreibweg** steht nicht beim Wächter, und das ist die vierte begründete Ausnahme neben
Protokoll, Depotposition und gespeicherter Auswertung: Was der Lesefilter nicht herausgibt, kann
niemand laden und keiner ändern. Diese Begründung ist nachgemessen — eine eigene Prüfung zeigt,
dass ein fremder privater Termin sich auch nicht löschen lässt.

**Zwei Fallen** tragen eigene Prüfungen. Der abgefragte Zeitraum ist der **sichtbare**, nicht
der Monat: Ein Gitter zeigt vorn und hinten Tage der Nachbarmonate, und die blieben sonst immer
leer. Und gefragt wird nach **Überschneidung**, nicht nach Beginn: Ein Urlaub vom 28. November
bis zum 3. Dezember fiele sonst aus dem Dezember heraus, und die ersten Tage sähen frei aus,
obwohl man verreist ist.

#### Wie die Wiederholung rechnet

Beim Abhaken entsteht **eine neue Zeile**, die Frist wird nicht verschoben. Der abgehakte Vorgang
bleibt stehen und ist die Antwort auf *„wann war die letzte Wartung?“* — ohne ihn wäre die
Wiederholung nur ein Termin, der sich selbst vor sich herschiebt. Genau diese Historie braucht
Abschnitt 2.5 für die Wartungsplanung.

Gerechnet wird vom **Anker**, der ersten Frist der Reihe, und nicht von der Frist des Vorgängers:
Der 31. Januar plus ein Monat ist der 28. Februar — kürzer geht der Monat nicht. Wer von dort
weiterrechnet, landet am 28. März und bleibt für immer dort. Aus dem Monatsletzten würde nach
einem Jahr der Achtundzwanzigste.

Der nächste Termin ist der erste der Reihe, der nach der späteren von zwei Marken liegt: der
eigenen Frist und heute. Wäre es immer heute, käme bei einem pünktlich erledigten Vorgang der
Termin heraus, den man gerade abgehakt hat; wäre es immer die eigene Frist, läge die nächste bei
einem lange liegen gebliebenen Vorgang schon wieder in der Vergangenheit.

**Nur von Hand angelegte Vorgänge wiederholen sich.** Was aus einer Rechnung oder einer Frist am
Beleg entsteht, entsteht beim nächsten Abgleich ohnehin neu, solange die Sache offen ist.

Drei Dinge fielen beim Bauen auf und sind mitbehoben:

- Der eindeutige Index über `(Haushalt, Quelle, Zielart, Ziel)` hing auch vor den erledigten
  Vorgängen. Ein wiederkehrender Vorgang mit Ziel — „Heizung warten“ am Haus — hätte seinen
  Nachfolger nicht anlegen können. Dass nichts wiederbelebt wird, hält weiter `TaskService` fest;
  der Index hängt jetzt nur noch vor den offenen.
- `GetListAsync` zählte alle Felder der Zeile ein zweites Mal auf, obwohl die Bemerkung an `ToDto`
  versprach, es gebe nur eine Stelle. Takt und Abstand gingen der Liste dadurch verloren, und
  sechzehn grüne Prüfungen sahen es nicht — sie fragten nach der Frist, und die stand in beiden
  Aufzählungen.
- Die Spalte `RepeatEvery` hätte in der Wanderung die Vorgabe null bekommen. Ein Abstand von null
  Einheiten ist ein Schritt ohne Fortschritt.

### 2.5 Eigenheim (Auftrag 6.7)

| Anforderung | Stand |
|---|---|
| Immobilien, Anteile, Kosten | gebaut (`Property`, `PropertyShare`, `PropertyCostKind`) |
| Energieverbrauch (Ladestrom) | gebaut (`ChargingRate`, `ChargingReading`, `ChargingStatement`) |
| Gebäudeteile und Anlagen als eigene Akte | gebaut 09.12.2026 (`BuildingComponent`) |
| Wartungen, Reparaturen, Modernisierungen | gebaut 09.12.2026 (`MaintenanceRecord`) |
| Automatisch geplante Wartung | gebaut 09.12.2026 (`TaskSource.MaintenanceDue`) |

**Stand: gebaut.** Eine Anlage steht pflichtig in einem Gebäude und trägt Hersteller, Typ,
Seriennummer, Standort, Baujahr, Einbaudatum und Garantiefrist. Ihr Lebenslauf hängt daneben.

Drei Entscheidungen dazu, am 09.12.2026:

- **Die Anlage ist eine eigene Sache, keine Anschaffung.** Eine Heizung, die mit dem Haus
  übernommen wurde, hat weder Kaufdatum noch Preis — und eine Anschaffung ohne beides ist keine.
- **Eine Wartung für alle drei Träger.** Anlage, Fahrzeug und das Gebäude selbst teilen eine
  Tabelle. Drei Abschriften desselben Formulars liefen auseinander, sobald jemand ein Feld
  ergänzt; welche von ihnen dann die Wahrheit sagte, wäre nicht mehr zu sehen.
- **Der Vorgang hängt an der Sache, nicht an der Wartungszeile.** Trägt jemand die nächste
  Wartung ein, schiebt sich derselbe Vorgang weiter. Hinge er an der Zeile, stünden nach drei
  Jahren drei nebeneinander, von denen zwei längst erledigt sind.

Keine Wiederholungsregel am Wartungsvorgang: Eine Reihe, die sich selbst fortschreibt, ginge
weiter, auch wenn an der Anlage nie wieder jemand arbeitet — und behäuptete damit eine Wartung,
die es nicht gab.

**Die Rechte** stehen im Lesefilter und in der Schreibprüfung, nicht in einem Dienst. Die
Wartung zeigt über Artgrenzen und hat damit keine eine Seite, an der sie hängen könnte; der
Filter zählt die drei erlaubten Arten einzeln auf und fragt je Art in deren Tabelle nach. Weil
jede dieser Tabellen ihren eigenen Filter trägt, erbt die Wartung ihn — gemessen und nicht
angenommen, weil eine Zusicherung des Übersetzers genau die Art Annahme ist, aus der ein Leck
wird.

**Drei Befunde fielen an:**

- `Upsert` hätte jeden künftigen Wartungsvorgang gesperrt. Wer den März-Termin abhakt, die
  Wartung einträgt und dabei den nächsten März nennt, bekäme nie wieder einen — still, ohne
  Meldung, und erst in einem Jahr zu merken. „Eine erledigte Aufgabe wird nicht wiederbelebt“
  ist überall sonst richtig, wo die Quelle dieselbe Sache bleibt; hier bleibt die Anlage ein
  Leben lang dieselbe.
- Die Schließschleife hätte den fremden Vorgang abgehakt. Dieselbe Falle wie am 08.12.2026: Für
  einen Blick, der die Anlage nicht sehen darf, fällt sie aus dem Lesefilter und hätte damit
  scheinbar keinen Termin mehr.
- Die Prüfung, dass der Lebenslauf mit der Anlage geht, war blind. Sie zählte durch den
  Lesefilter, und eine verwaiste Wartung ist dort ohnehin unsichtbar — die Zeile wäre als
  Leiche in der Tabelle geblieben, und irgendwann hätte eine neue Anlage dieselbe Nummer
  bekommen. Aufgefallen erst beim Eichen.

### 2.6 Fahrzeuge und Inventar (Auftrag 6.8)

| Anforderung | Stand |
|---|---|
| Fahrzeuge, Fahrzeugdaten | gebaut (`Vehicle`) |
| Anschaffungen, Rechnungen | gebaut (`Purchase`, `Invoice`) |
| TÜV, Inspektionen, Kilometerstände | gebaut 09.12.2026 (`MaintenanceRecord`) |
| Garantien, Seriennummern, Standorte | gebaut 09.12.2026 (`BuildingComponent`) |

Dieselbe Wartung wie am Haus, mit einem Feld mehr: Der Kilometerstand aus einem Eintrag zieht am
Fahrzeug mit — **aber nur nach oben.** Wer den Lebenslauf nachträgt und den Stand von vor drei
Jahren nennt, setzt den heutigen nicht zurück; ein Auto fährt nicht rückwärts in seine
Historie. Die Zeile behält ihren eigenen Stand, denn der gehört zu ihr und nicht zum Fahrzeug.

Garantie, Seriennummer und Standort stehen an der Anlage im Haus. Am beweglichen Inventar gibt
es sie noch nicht — daführ fehlt eine eigene Sache, und keine der echten Anschaffungen hätte
heute eine Seriennummer zu tragen.

### 2.7 Gesundheit und PKV (Auftrag 6.9)

**Stand: gebaut** — und zwar vollständiger als der Auftrag verlangt. Der Abrechnungsweg ist als
Zustandsfolge geführt (`MedicalBillStatus`): `Recorded` → `Submitted` → `SettlementReceived` →
`PaymentReceived` → `Completed`, mit den Abzweigen `PartiallyReimbursed` und `Rejected`.
Eigenanteil und Deckel werden getrennt geführt (`HealthBalanceService`).

**Lücken:** `Medication`, `Prescription`, `Examination` und eine eigene `HealthRecord`-Akte fehlen.
Befunde und Arztberichte liegen heute als Dokumente, nicht als strukturierte Einträge.

**Besonderer Schutz:** Heute über `DocumentSharing.Private` und die Haushaltstrennung. Der Auftrag
verlangt mehr (siehe 4).

### 2.8 Beruf und Steuern (Auftrag 6.10)

| Anforderung | Stand |
|---|---|
| Arbeitsverträge, Vertragsänderungen | gebaut (`Employment`, `WorkAgreement`) |
| Gehaltsabrechnungen | gebaut (`Payslip`) |
| Steuerliche Einordnung von Belegen | gebaut (`TaxCategory`, `TaxSectionKind`, `TaxYearService`) |
| Steuerakte je Jahr | gebaut (`TaxYear`, `TaxYearStatus`) |
| Checkliste fehlender Unterlagen | gebaut (`TaxYearDto.Missing`, `AddDocumentTaskAsync`) |

**Die Akte hält fest, was mit dem Gerechneten geschah.** Der Bericht leitet jede Position aus
Belegen, Buchungen und Verträgen ab und pflegt keine. Die Akte daneben trägt, was der Bericht
nicht wissen kann: ob abgegeben wurde, wann der Bescheid kam, was herauskam, und eine Notiz.
Drei Stände — offen, eingereicht, beschieden —, und jeder trägt nur die Felder, die zu ihm
gehören: Ein offenes Jahr hat kein Abgabedatum, ein eingereichtes kein Ergebnis, und ein
Bescheid liegt nicht vor der Abgabe. Vier Prüfungen weisen das ab, statt es stillschweigend
wegzuwerfen; ein weggeworfenes Datum fällt niemandem auf.

**Die Checkliste macht aus einer Lücke einen Vorgang.** Jede Position ohne Beleg steht mit
Betrag und erwarteter Unterlage da, und ein Knopf legt den Vorgang an. Zweimal geklickt
entsteht kein zweiter: Wiedererkannt wird am Titel, denn eine gerechnete Position hat keine
Zeile, an der eine Kennung hinge. Zu einer Position, die der Bericht nicht ausweist, entsteht
gar keiner — geprüft wird am gerechneten Bericht, nicht am Zuruf.

**Der Befund aus der echten Ablage (09.12.2026).** Die Jahresauswahl fragte nur Arztrechnungen
und Buchungen. Beide tragen dort allein das laufende Jahr, die Vorsorgeverträge aber laufen
seit Jahren — der Bericht rechnete also für jedes zurückliegende Jahr Positionen aus, zu denen
die Oberfläche keinen Weg anbot. Die Auswahl zählt die Vertragsjahre jetzt mit, begrenzt auf
die Laufzeit: Ein 2023 beendeter Vertrag öffnet kein Jahr 2024.

**Der zweite Befund — und der größere (09.12.2026, nach dem Einspielen der Migrationen).** Der
Vertragsbeginn stand in der Datenbank, die Oberfläche zeigte ihn an („seit …“ oder „Beginn
offen“), und geschrieben hat ihn niemand: In keinem der beiden Vertragsformulare gab es ein
Feld dafür. In der echten Ablage trug ihn deshalb kein einziger Vertrag, und der Fix oben lief
ins Leere — die Auswahl blieb beim laufenden Jahr.

Seitdem zweierlei. Die Formulare haben ein Beginnfeld, beim Anlegen wie beim Nachtragen, und
ein Beginn nach dem Ende wird abgewiesen. Und die Auswahl zählt zusätzlich die **Belege an
den abzugsfähigen Verträgen**: Ein Beitragsnachweis von 2017 sagt nicht, wann der Vertrag
begann, aber sehr wohl, dass es 2017 etwas zu berichten gab — und das ist die Frage dieser
Auswahl. Beides nebeneinander, weil beides andere Lücken hat: Der Beginn kennt auch Jahre ohne
Beleg, die Belege kennen auch Verträge ohne Beginn. Wer den Beginn nachträgt, verliert dadurch
kein Jahr.

**Was die Akte nicht tut.** Sie rechnet keine Steuer. Höchstbeträge, zumutbare Belastung und
das Einkommen kennt die Anwendung nicht, und der Hinweis darauf steht auf dem Schirm.

### 2.9 Auswertungen (Auftrag 6.11)

**Stand: gebaut.** `ReportService`, `ReportView`, `ReportKind`, `CostTrendSort`,
`ComparisonBasis`, `PeriodScope`. Kosten je Immobilie und je Fahrzeug, Fixkosten, Budgetabweichung
und PKV-Salden sind abgedeckt.

**Betriebshinweis, kein Konzeptmangel:** Der Graph der Vermögensentwicklung zeichnet im laufenden
Monat nur zwei Achsenlinien und keine Reihe. Für einen Bestandswert wäre eine waagerechte Linie
richtig. Siehe Risiko R-6.

### 2.10 KI-Verarbeitung (Auftrag 7, 8)

| Anforderung | Stand | Beleg / Lücke |
|---|---|---|
| Abstraktionsschicht für KI-Anbieter | gebaut | `IDocumentActionFinder`, `IBillTextExtractor` |
| Lokale Verarbeitung als Vorgabe | gebaut | `OllamaActionFinder` — lokales Modell |
| Erkannte Daten nur als Vorschlag | gebaut | `DocumentExtraction.Confirmed` |
| Konfidenzwert | gebaut | `DocumentExtraction.Confidence` |
| Verarbeitungszeitpunkt | gebaut | `DocumentExtraction.CreatedAt` |
| Quellenseite | gebaut | `DocumentExtraction.SourcePage` — über den Auftrag hinaus |
| Benutzerentscheidung | gebaut | `Confirmed` |
| Verwendeter Anbieter | gebaut | `Document.ActionModel` — seit 09.12.2026 |
| Verarbeitungsstatus und Fehler | gebaut | Fehllauf lässt den Beleg offen; `ActionScanResultDto.Gescheitert` |
| Externe Anbieter mit Datenschutzprüfung | **fehlt** | bislang nur lokal — bewusst |
| **Zentraler Assistent (Auftrag 8)** | **fehlt** | — |

#### Was am 09.12.2026 dazukam

Am Beleg steht jetzt, **welches** Modell ihn durchgesehen hat (`ActionModel`) und **wann**
(`ActionCheckedAt`) — der Name, wie er eingestellt war, nicht bloß „vom Sprachmodell“. Die Größe
entscheidet über das Ergebnis: Am 06.11.2026 gegen echte Schreiben gemessen fand ein Modell mit
drei Milliarden Gewichten deutlich weniger als eines mit sieben. Wer wechselt, will die Belege
des kleineren erneut durchsehen — und findet sie nur an diesem Vermerk.

Der Name steht auch an Belegen, die nichts verlangen. Dort ist die Frage sogar die wichtigere:
Ein übersehener Satz fällt niemandem auf. Was gar nicht erst durch ein Modell geht, bleibt
dagegen ohne Namen — sonst behauptete der Vermerk eine Durchsicht, die nie stattfand. Das
trifft auf zwei Wege zu, und beide fielen erst beim Prüfen auf:

* Ein **Kontoauszug** und seine Verwandten werden an ihrer erkannten Art abgehakt. Die Eichung
  zeigte, dass sie zunächst trotzdem einen Modellnamen trugen.
* Ein Text, in dem **keine einzige Zeile wie eine Forderung aussieht**, kommt gar nicht erst
  bis zur Frage — die Vorauswahl ist Regelarbeit und hängt an keinem Modell. Im Probelauf
  gegen die echte Ablage trug ein solcher Beleg den Namen eines Modells, das an dem Tag nie
  geantwortet hatte.

#### Der Befund, der dahinterstand

Bis dahin gaben „geantwortet, nichts dabei“ und „nicht erreichbar“ **dasselbe** zurück. Ein
Ollama, das gerade neu startete, in eine Zeitüberschreitung lief oder schlicht aus war, ließ den
Beleg mit dem Vermerk *nachgesehen, nichts gefunden* zurück — und der ging nie wieder durch ein
Modell.

In der echten Ablage trugen **112 von 194 Belegen** diesen Vermerk. Wie viele davon je ein
Modell gesehen hatten, lässt sich für die Zeit davor nicht mehr sagen; sie stehen ohne
`ActionModel` da und sind damit wenigstens als „Herkunft unbekannt“ erkennbar. Ein Bestand, den
nie jemand ansah, hätte vollständig geprüft ausgesehen.

Seitdem lässt ein Fehllauf den Beleg offen, und er kommt beim nächsten Durchlauf wieder dran.
Der Preis ist, dass ein dauerhaft totes Modell jeden Lauf von vorn beginnen lässt — und genau
das ist richtig: Ein Bestand, der ungeprüft ist, soll auch ungeprüft aussehen. Das Laufergebnis
nennt die Zahl der nicht beantworteten Belege, damit ein toter Lauf nicht aussieht wie ein
erfolgreicher, bei dem nichts zu finden war.

**Offen bleibt der zentrale Assistent (Auftrag 8)** und die Frage, ob je ein externer Anbieter
dazukommen soll — bisher bewusst nicht.

---

## 3. Nichtfunktionale Anforderungen

| Anforderung (Auftrag 3, 4, 12) | Stand | Anmerkung |
|---|---|---|
| Containerfähig, Windows und Linux | gebaut | Beide Dienste laufen in Docker, Abbilder auch für ARM |
| Keine fest verdrahteten Pfade | gebaut | `Documents__Root`, `ConnectionStrings`, alles über Konfiguration |
| Austauschbarer Dokumentenspeicher | teilweise | `DocumentStorage` kapselt den Zugriff, kennt aber nur das Dateisystem |
| Konfigurierbare Datenbankverbindung | gebaut | — |
| Konfigurierbare KI- und OCR-Komponente | teilweise | Schnittstellen da, Auswahl nicht über Konfiguration |
| Zentrale Konfigurationsverwaltung | gebaut | `appsettings` + Umgebungsvariablen + user-secrets |
| Sichere Verwaltung von Geheimnissen | gebaut | user-secrets lokal, `.env` im Container, nichts versioniert |
| TLS | **offen** | bewusst abgeschaltet (`Betrieb:AllowInsecureHttp`), siehe R-1 — als einziger Punkt aus Schritt 10 zurückgestellt |
| Sichere Authentifizierung | gebaut | Cookie-Anmeldung, `IPasswordHasher<User>` (PBKDF2) |
| Mehr-Faktor-Authentifizierung | gebaut | Einmalcode nach RFC 6238, zehn Rettungsschlüssel, in den Einstellungen schaltbar |
| Ressourcenbezogene Autorisierung | teilweise | siehe Abschnitt 4 |
| **Audit-Protokollierung** | **teilweise** | seit 07.12.2026: `AuditEntry` hält jede Rechteänderung fest, seit 08.12.2026 auf `/protokoll` zu sehen. Lesezugriffe werden nicht protokolliert — siehe R-2 |
| Backup und Restore | teilweise | Datei kopieren genügt; kein dokumentierter Rückweg |
| Lösch- und Exportprozesse | **fehlt** | — |
| Volltextsuche legt nichts offen | **geprüft seit 08.12.2026** | an `DocumentService` selbst, nicht am Modell |

---

## 4. Benutzergruppen und Berechtigungen

### 4.1 Was heute gilt

Das Modell ist **uneinheitlich, aber weiter entwickelt als ein bloßer Haushaltsfilter**:

| Ebene | Mechanismus |
|---|---|
| Haushalt | `IHouseholdOwned` an jeder Entität; EF-`HasQueryFilter` |
| Rolle im Haushalt | `HouseholdRole`: `Owner`, `Member`, `ReadOnly` |
| Rechte in der API | zwei Richtlinien: `write`, `manage-users` |
| Konto | `AccountSharing`: `Household`, `Private`, **`Named`** + `AccountShare` je Benutzer, seit 08.12.2026 mit `Level` |
| Immobilie | `PropertyShare` je Benutzer — fachliche Anteile, **keine** Zugriffsstufe |
| Versicherung, Fahrzeug, Darlehen, Depot, Anschaffung, Arbeitsverhältnis, Arztrechnung | seit 08.12.2026 `OwnerUserId` + `SharingMode` + je eine Freigabeliste; alle stehen auf „Haushalt“ |
| Dokument | `DocumentSharing`: `Household`, `Private` |
| Modul | seit 07.12.2026 `ModulePermission` je Benutzer und Fachgebiet |
| Ändern | seit 08.12.2026 ein Wächter im Speichern: Wer eine Sache nicht ändern darf, ändert sie auch nicht über eine Zeile, die daran hängt |

**`AccountSharing.Named` ist bereits eine Berechtigung auf Ressourcenebene.** Der Baustein
existiert — er war nur auf zwei Ressourcenarten beschränkt und kannte keine Abstufung.

> **Stand 08.12.2026:** Die Abstufung gibt es (`AccessLevel` mit vier Stufen, `AccountShare.Level`,
> `ModulePermission`), die Kaskade aus sieben Regeln steht, und ein Wächter im Speichern setzt
> sie beim Ändern durch. Was fehlt, sind Freigabetabellen für die übrigen Ressourcenarten
> (Stufe 5) und die Prüfung von Suche, Vorschau und Auswertungen gegen Rechte (Stufe 6, R-3).
> Einzelheiten in `docs/datenmodell-berechtigungen.md`.
>
> **Stand 08.12.2026, abends:** Stufe 5 steht ebenfalls — sieben weitere Ressourcenarten
> lassen sich einschränken, und was an ihnen hängt, folgt ihnen. Eingetragen ist nichts:
> Es fehlt die Bedienung, um eine Freigabe zu vergeben. Stufe 6 steht ebenfalls: Suche,
> Vorschau und Auswertung sind an den Diensten selbst geprüft, und drei alte Lecks sind
> dabei geschlossen worden. **Damit sind alle sechs Stufen gebaut.** Was bleibt, sind zwei
> Entscheidungen des Haushalts (7.1 bis 7.5) und die Bedienung.
>
> **Stand 08.12.2026, spät:** Die **Modulrechte** sind bedienbar — der Knopf „Rechte“ auf dem
> Benutzerscreen klappt eine Tafel auf, je Modul fünf Stufen, und der Inhaber vergibt sie dort.
> Dabei kamen zwei Dinge heraus, die vorher niemand aufgeschrieben hatte: Ein Modulrecht nimmt
> heute das **Ändern** und nicht das **Sehen** (7.6), und fünf der zehn Module stehen hinter
> keiner Ressource — das steht jetzt an der Zeile, damit niemand einen Schalter umlegt, der
> nichts bewirkt.
>
> Dazu ist das **Protokoll** sichtbar geworden. Es wurde seit dem 07.12.2026 geschrieben, der
> Endpunkt stand, eine Seite nicht — niemand im Haushalt konnte nachlesen, wer eine Freigabe
> vergeben hat. Beim Bauen fiel auf, dass acht der dreizehn protokollierten Tabellen gar keinen
> deutschen Namen hatten; sie wären als `MedicalBillShare` dagestanden. Eine Prüfung hält jetzt
> beide Listen gegeneinander.
>
> **Stand 08.12.2026, Abschluss der Bedienung:** Jetzt lässt sich **jede** Freigabe einstellen,
> die das Modell kennt. Zweierlei kam dazu: die **Stufe an einer Kontofreigabe** — sie lag seit
> Stufe 4 in der Tabelle, der Wächter setzte sie durch, und jede Freigabe hieß stillschweigend
> *Ändern* — und der **Freigabeschirm** `/freigaben` für die acht Sachen aus Stufe 5: Vertrag,
> Fahrzeug, Darlehen, Depot, Anschaffung, Arbeitsverhältnis, Arztrechnung, Beleg.
>
> Beim Entwurf des Schirms fiel eine Lücke auf, die vorher niemand bemerken konnte: Die
> Beobachtungsliste des Protokolls kannte für Eigentümer und Freigabe nur Konto und Beleg. Die
> sieben Sachen aus Stufe 5 standen nicht darin — ihr Eigentümerwechsel war weder protokolliert
> noch an *Verwalten* gebunden. Niemand hatte ihn je ausführen können, außer über die Datenbank;
> der Schirm hätte ihn als erster angeboten. Geschlossen, bevor er es tat.

### 4.2 Was der Auftrag verlangt

Vier Stufen (*kein Zugriff · lesen · bearbeiten · verwalten*), anwendbar auf **Modulebene und
Ressourcenebene**, mit dokumentierter Vererbung und Überschreibung.

### 4.3 Die Lücke

| | heute | Ziel |
|---|---|---|
| Stufen | 2 (lesen / schreiben, über Rolle) | 4 |
| Ressourcenarten mit eigener Freigabe | 3 (Konto, Immobilie, Dokument) | alle |
| Abstufung je Ressource | nein (geteilt oder nicht) | ja |
| Vererbung | implizit über den Haushalt | ausdrücklich und dokumentiert |
| Prüfung zentral | teilweise — je Dienst | zentral |

**Das ist die teuerste Lücke im ganzen Abgleich**, weil sie jede Entität und jeden Dienst berührt
— und sie wird mit jedem weiteren Modul teurer. Sie gehört deshalb an den Anfang (Abschnitt 8).

Ein Neubau macht sie **nicht** billiger: Dort fiele derselbe Aufwand an, zuzüglich der
Wiederherstellung aller Fachlogik.

---

## 5. Geschäftsprozesse

Die tragenden Abläufe, mit Stand:

**P-1 Beleg einliefern** — Scanordner oder Postfach → `ScanIntakeService` → Text lesen (PDF-Ebene,
sonst Texterkennung) → Art erkennen → Dublette prüfen → Werte vorschlagen → Posteingang →
Mensch bestätigt → Ablage nach `FilingRule`. **Stand: gebaut**, im täglichen Einsatz.

**P-2 Umsätze abrufen** — FinTS-Dialog je Konto → Buchungen lesen → Dubletten vermeiden →
kategorisieren über `CategorizationRule` → Kontostand als `BalanceCheckpoint` fortschreiben.
**Stand: gebaut.**

**P-3 Arztrechnung abrechnen** — Rechnung erfassen → Patient und Behandler → Betrag → Einreichung
bei der PKV → Erstattung → Eigenanteil → offene Erstattungen. **Stand: gebaut**, als
Zustandsfolge in `MedicalBillStatus`.

**P-4 Frist erkennen und zur Aufgabe machen** — Dokument liefert Datum → `TaskSource`
(`ContractNotice`, `DocumentExpiry`, `InvoiceDue`, …) → `TaskItem`. **Stand: gebaut.**
**Lücke:** keine Erinnerung, keine Wiederholung.

**P-5 Wartung planen** — **fehlt vollständig** (hängt an `BuildingComponent` und
`RecurrenceRule`).

**P-6 Steuerjahr vorbereiten** — Belege tragen `TaxCategory`. **Teilweise**: die Jahresakte und
die Checkliste fehlender Unterlagen fehlen.

**P-7 Vermögen fortschreiben** — Kontostände, Depotwerte, Versicherungswerte und Immobilienanteile
fließen in `NetWorthSnapshot`. **Stand: gebaut.**

---

## 6. Abhängigkeiten

| | hängt ab von |
|---|---|
| Wartungsplanung (P-5) | `BuildingComponent` **und** `RecurrenceRule` |
| Kalender und Erinnerungen | `Appointment`, `Reminder`, `RecurrenceRule` |
| Steuerakte | `TaxYear`; nutzt vorhandenes `TaxCategory` |
| KI-Assistent (Auftrag 8) | **Berechtigungsmodell** — er darf nichts zeigen, was der Fragende nicht sehen darf |
| Externe KI-Anbieter | Datenschutzprüfung, die wiederum am Berechtigungsmodell hängt |
| Mehr-Faktor-Anmeldung | — (unabhängig umsetzbar) |
| PWA-Installation, Service Worker | **TLS** — ohne sicheren Kontext gibt es `navigator.serviceWorker` nicht |
| Modulschnitt | nichts; jederzeit in Etappen möglich |

**Der wichtigste Pfeil im Diagramm:** Der KI-Assistent, das sichtbarste Ziel des Auftrags, steht
hinter dem Berechtigungsmodell. Ohne es kann er nicht gebaut werden, ohne Regeln zu verletzen.

---

## 7. Fachliche Entscheidungen

**Alle fünf am 07.12.2026 vom Auftraggeber entschieden.** Die Begründungen bleiben stehen, damit später nachvollziehbar ist, wogegen entschieden wurde.

### 7.1 Gibt es eine eigene `Person`, getrennt vom `User`?

Heute fallen Benutzer und Person zusammen. Der Auftrag führt beide getrennt — und braucht das
auch: Versicherte Personen, Bezugsberechtigte, Patienten und Behandler sind nicht zwingend
Benutzer der Anwendung. **Empfehlung: ja, trennen.** Folge: `Policy`, `MedicalBill` und
`Employment` bekommen Personenbezüge statt Benutzerbezügen.

> **Entschieden 07.12.2026: ja.** `Person` wird eine eigene Entität. Abgrenzung: Sie führt
> *natürliche Personen des Haushalts* — Mitglieder, Kinder, versicherte Personen. Externe
> Beteiligte (Gesellschaften, Behandler) bleiben vorerst, wie sie sind; ob sie eine eigene
> Gegenpartei-Entität bekommen, ist eine spätere Entscheidung.

### 7.2 Wie fein wird abgestuft — und woran hängt das Recht?

Vier Stufen sind gesetzt. Offen ist, **woran** sie hängen: an einer gemeinsamen
`Resource`-Grundstruktur, oder je Ressourcenart eine eigene Freigabetabelle wie heute
(`AccountShare`, `PropertyShare`)?

Der Auftrag verlangt beides zugleich: „Nutze eine gemeinsame Resource-Grundstruktur“ **und**
„Vermeide jedoch eine unstrukturierte universelle Tabelle“. Das ist auflösbar — eine schlanke
`Resource`-Tabelle nur für Identität und Rechte, die Fachdaten bleiben in ihren eigenen Tabellen
— aber es ist eine Entscheidung mit Folgen für jede Abfrage.

> **Entschieden 07.12.2026: je Ressourcenart eine eigene Freigabetabelle.** Keine gemeinsame
> `Resource`-Tabelle. Jede Abfrage bleibt damit schlicht und indizierbar, und die Fachdaten
> bleiben, wo sie hingehören. Der Preis: Jede neue Ressourcenart muss ihre Freigabetabelle
> und ihren Haushaltsfilter selbst mitbringen — vergisst jemand das, ist die Ressource
> stumm für alle sichtbar. Gegenmaßnahme in `docs/datenmodell-berechtigungen.md`, Abschnitt 6.

### 7.3 Werden die drei Haushaltsrollen abgelöst oder ergänzt?

`HouseholdRole` (`Owner`, `Member`, `ReadOnly`) ist in Gebrauch. Wird sie zur Vorgabestufe, die
eine Ressourcenfreigabe überschreiben kann? **Empfehlung: ergänzen, nicht ablösen** — die Rolle
als Grundrecht, die Ressourcenfreigabe als Ausnahme nach oben oder unten.

> **Entschieden 07.12.2026: ergänzen.** `HouseholdRole` bleibt und wird die Vorgabestufe.

### 7.4 Werden die Dokumentzustände zusammengelegt?

Heute getrennt: Lebenszyklus (`DocumentStatus`) und Verarbeitungsweg (`ScanInboxItem`). Der
Auftrag legt beides in eine Leiste. **Empfehlung: getrennt lassen**, aber den Verarbeitungsweg als
benannte Aufzählung führen und den Zustand „Fehlerhaft“ ergänzen.

> **Entschieden 07.12.2026: getrennt lassen**, Verarbeitungsweg als benannte Aufzählung,
> Zustand „Fehlerhaft“ kommt dazu.

### 7.5 Was geschieht mit vorhandenen Daten bei der Rechteumstellung?

Es liegen echte Belege, Buchungen und Verträge im Bestand. Die Umstellung braucht eine Migration
mit einer Vorgabe: Was wird aus heute ungeteilten Daten? **Empfehlung: alles behält seine heutige
Sichtbarkeit**, neue Stufen gelten nur für Neues und ausdrücklich Geändertes.

> **Entschieden 07.12.2026: heutige Sichtbarkeit bleibt.** Die Umstellung darf niemandem
> etwas wegnehmen und niemandem etwas zeigen, was er heute nicht sieht.

### 7.6 Soll der Assistent überhaupt externe Modelle nutzen dürfen?

Der Auftrag sieht eine hybride Architektur vor. Die stehende Regel des Auftraggebers schließt
Cloud-Modelle bislang aus. Bleibt es dabei, entfällt die Datenschutzprüfung aus Auftrag 7 —
und der Assistent ist auf das begrenzt, was lokal läuft. **Offen.**

---

## 8. Risiken

| | Risiko | Wirkung | Vorschlag |
|---|---|---|---|
| **R-1** | **Kein TLS.** Die Anmeldung läuft über ungeschütztes http. | Das Sitzungs-Cookie geht offen über die Leitung; Service Worker und PWA-Installation sind nicht verfügbar. | Heute durch den WireGuard-Tunnel abgedeckt. Vor jedem Betrieb außerhalb des Tunnels: Zertifikat. |
| **R-2** | **Protokoll nur für Rechteänderungen.** Seit 07.12.2026 hält `AuditEntry` fest, wer wann welche Freigabe, welches Modulrecht und welche Freigabestufe geändert hat — geschrieben beim Speichern, nicht von den Diensten. **Seit 08.12.2026 auch lesbar:** die Seite `/protokoll`, nur für den Inhaber, erreichbar aus den Einstellungen. Vorher gab es den Endpunkt und keine Seite. **Lesezugriffe stehen nicht darin.** | Wer eine Gesundheitsakte freigegeben hat, ist nachlesbar. Wer sie gelesen hat, nicht. | Lesezugriffe zu protokollieren ist eine eigene Entscheidung mit eigenen Kosten: Jede Abfrage schriebe eine Zeile. Erst entscheiden, dann bauen. |
| **R-3** | **Suche, Vorschau und Auswertung sind seit 08.12.2026 geprüft** — an den Diensten selbst, mit geeichten Prüfungen. Dabei kam heraus: Die Volltextsuche war nie das Leck (sie liest den Beleg, und der ist eingeschränkt); die daneben liegenden **ausgelesenen Einzelwerte** waren es, ebenso die Verknüpfungen eines Belegs und die Überweisungen eines Kontos. Alle drei hängen jetzt an ihrer Sache. **KI-Antworten bleiben offen** — es gibt noch keinen Assistenten. | Ein Beleg auf „nur ich“ verriet seinen Betrag und sein Datum an jeden im Haushalt. | Bleibt zu tun, sobald der Assistent kommt: Er muss durch dieselben Filter lesen. |
| **R-4** | **Die Rechtelücke wächst mit jedem Modul.** | Jedes neue Modul erhöht die Umstellungskosten. | Deshalb Schritt 1 in Abschnitt 9. |
| **R-5** | **Navigation geordnet — seit 08.12.2026.** Die Zählung vom 07.12.2026 war von Hand und beschrieb einen überholten Stand: Die Seitennavigation führt längst vier Gruppen, die Tab-Leiste vier Zellen, und „Mehr“ hat der Katalog selbst verworfen. Nachgemessen blieben drei Befunde, alle behoben: *Auswertungen* und *Gesundheit & PKV* waren am Telefon über keinen Knopf erreichbar — sie hängen jetzt an der Übersicht und an der Absicherung, nicht in einer Sammelseite; der Bestand nannte sich „eine Liste über alle Objektklassen“ und kannte die **gekauften Gegenstände** nicht; `ScreenCatalog.Areas` und `InAreaList` sind als Reste der verworfenen Seite gegangen. | Gebaute Funktionen waren unbenutzbar. | Erledigt. Zwei geeichte Prüfungen halten es: eine am Bestand, eine an den beiden Knöpfen. |
| **R-6** | Der Graph der Vermögensentwicklung zeichnet im laufenden Monat keine Reihe. | Sieht nach einem Fehler aus, wo eine waagerechte Linie richtig wäre. | Kleine Korrektur, unabhängig vom Rest. |
| ~~**R-7**~~ | ~~Keine Mehr-Faktor-Anmeldung~~ | — | **Behoben 09.12.2026.** Der zweite Faktor ist freiwillig: Wer ihn einschaltet, braucht nach dem Kennwort einen Einmalcode. |
| **R-8** | **Kein dokumentierter Wiederherstellungsweg.** Rund 20 alte Datenbankkopien liegen unversioniert im Quellbaum, die laufende Datenbank liegt woanders. | Im Ernstfall ist unklar, welche Datei der gültige Stand ist. | Sicherungsweg festlegen und die Altkopien aufräumen. |

---

## 9. Vorgehensvorschlag

Nach Abhängigkeit und Kostenverlauf geordnet — teuer und alles berührend zuerst, weil es sonst
teurer wird:

| Schritt | Inhalt | Warum hier |
|---|---|---|
| ~~**1**~~ | **Berechtigungs- und Ressourcenmodell** (4.3), vorher die Entscheidungen 7.1 bis 7.7 | Wächst mit jedem Modul; blockierte den Assistenten. **Alle sechs Stufen fertig 07./08.12.2026**, und seit dem 08.12.2026 ist jede Freigabe auch bedienbar: Modulrechte, die Stufe an einer Kontofreigabe und der Freigabeschirm für die acht Sachen aus Stufe 5. Offen bleiben nur die Entscheidungen 7.2 bis 7.7 |
| ~~**2**~~ | **Audit-Protokoll** (R-2) | **fertig 07.12.2026** — rechtzeitig vor der Rechteumstellung |
| ~~**3**~~ | **Navigation ordnen** (R-5) | **fertig 08.12.2026** — eine „Mehr“-Seite wurde dabei nicht gebaut, sondern endgültig verworfen: Wer keinen Platz in der Navigation hat, hängt an der Sache, zu der er gehört |
| ~~**4**~~ | **Suche, Vorschau, KI gegen Rechte prüfen** (R-3) | **Suche, Vorschau und Auswertung fertig 08.12.2026**; die KI steht noch aus, weil es sie noch nicht gibt |
| ~~**5**~~ | **Schnitt nach Fachmodulen** | **fertig 09.12.2026.** Wohnen und Aufgaben standen hinter nichts, obwohl ein Inhalt da war; Vertrag und Rechnung bekamen ein eigenes Modul, weil keines der vorhandenen gepasst hätte. Drei Module sind noch leer, und hinter ihnen steht auch wirklich nichts. Drei Befunde fielen dabei an: eine Forderung am Eigentumsanteil, die ins Leere lief, ein Bildschirm, dessen Lesen schreibt, und ein fremder Blick, der fremde Vorgänge abhakte |
| ~~**6**~~ | ~~Termine, Erinnerungen, Wiederholungen~~ (2.4) | **fertig 09.12.2026.** Wiederholung, Einstufung und Erinnerung zuerst, der Kalender zuletzt — damit ist die Wartungsplanung entsperrt. Das Monatsgitter zeigt die Fristen der Vorgänge *und* Termine mit Uhrzeit; es liest aus zwei Tabellen und keiner dritten, weil aus Verträgen und Rechnungen bereits Vorgänge entstehen. Persönliche Termine über den vorhandenen `SharingMode` statt eines eigenen Schalters. Entschieden am 09.12.2026: Eine Erinnerung wirkt **nur in der App** — kein Dienst, der nachts etwas verschickt — und hängt als **Vorlauf** an der Frist, damit sie bei einer Wiederholung mitwandert. Dabei fielen zwei Befunde an: ein Index, der den Nachfolger blockiert hätte, und eine Liste, die ihre Felder ein zweites Mal aufzählte |
| ~~**7**~~ | **Gebäudeteile und Wartung** (2.5), **Fahrzeughistorie** (2.6) | **fertig 09.12.2026.** Anlage, Lebenslauf und der Vorgang daraus; eine Wartung trägt an Anlage, Fahrzeug und Gebäude. Die Rechte über Artgrenzen stehen im Lesefilter und in der Schreibprüfung, nicht in einem Dienst. Drei Befunde: ein Upsert, das jeden künftigen Wartungsvorgang gesperrt hätte, eine Schließschleife, die den fremden Vorgang abgehakt hätte, und eine Prüfung, die am Lesefilter blind zählte |
| ~~8~~ | ~~Steuerakte (2.8)~~ | **fertig 09.12.2026** |
| ~~**9**~~ | ~~KI-Herkunft vermerken~~ (2.10) | **fertig 09.12.2026.** Am Beleg steht, welches Modell ihn durchgesehen hat und wann — der Name, nicht bloß „vom Sprachmodell“. Dabei fiel der ernstere Befund an: „geantwortet, nichts dabei“ und „nicht erreichbar“ sahen gleich aus, und ein abgeschaltetes Modell hakte Belege ab, die es nie gesehen hatte — 112 von 194 in der echten Ablage tragen diesen Vermerk. Ein Fehllauf lässt den Beleg jetzt offen. Ein zweiter Befund kam aus der Eichung: Eine erkannte Mitteilung trug zunächst einen Modellnamen, obwohl sie gar nicht erst gefragt wurde; der Probelauf gegen die echte Ablage fand denselben Fehler an einem Beleg ohne forderungsähnliche Zeile |
| ~~**10**~~ | ~~Mehr-Faktor-Anmeldung~~ (R-7) | **fertig 09.12.2026.** Einmalcode nach RFC 6238, gegen die sechs Testwerte des Anhangs B geprüft — die Codes stimmen also mit jeder Authenticator-App überein. Nichts geht nach außen: Die App rechnet aus demselben Geheimnis dasselbe Ergebnis, ohne Netz. Zwei Entscheidungen tragen den Entwurf: Das Einrichten allein schaltet **nicht** scharf, sonst sperrte sich aus, wer den Schlüssel anzeigt und das Fenster schließt; und die Rettungsschlüssel entstehen erst beim Scharfschalten, liegen nur als Fingerabdruck in der Datenbank und gelten je einmal. Beim Bauen fiel auf, dass `SignInAsync` das vorhandene Feld `TwoFactorEnabled` **nirgends** prüfte — die Einstellungen hätten „aktiv“ zeigen können, während das Kennwort allein weiter öffnete |
| **10a** | **Versuchszähler am Einmalcode** | Offen, bewusst. Die Drosselung lässt zehn Versuche je Minute und Adresse zu, und ein Schein gilt fünf Minuten — aber wer das Kennwort schon hat, holt sich beliebig viele neue Scheine. Bei einer Million Möglichkeiten und drei gültigen Codes je Zeitfenster dauert das im Mittel Wochen ununterbrochenen Probierens; ein Zähler je Benutzer würde es beenden, brächte aber die Gefahr, sich mit vertippten Codes selbst auszusperren. Entscheidung steht aus |
| **10b** | **TLS** (R-1) | Zurückgestellt: Betriebsarbeit (Zertifikat und Container), heute durch den Tunnel abgedeckt |
| **später** | Assistent (Auftrag 8) | Steht hinter Schritt 1 und 4 |
| **offen** | SQL Server, Hangfire, Blazor Web App, PSD2 | Erst bei Anlass — Begründung in 1.3 |

**Jeder Schritt gilt erst als fertig, wenn er läuft, geprüft ist und die Prüfungen an dem Fehler
geeicht wurden, den sie bewachen.**

---

## 10. Was als Nächstes entschieden werden muss

Die fünf Entscheidungen aus Abschnitt 7 sind am 07.12.2026 gefallen. Damit ist der Weg zu
Schritt 1 frei.

Das Datenmodell dazu — Ergebnis 4 des Auftrags, als *Änderung* am vorhandenen Modell und nicht
als neues Blatt — steht in **`docs/datenmodell-berechtigungen.md`**.

**Noch nicht freigegeben ist die Umsetzung.** Nach Abschnitt 15 des Auftrags beginnt die
Programmierung erst nach ausdrücklicher Freigabe des Konzepts.
