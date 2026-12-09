# Datenmodell: Personen und Berechtigungen

**Stand:** 07.12.2026 · **Ergebnis 4 des Projektauftrags**, beschränkt auf Schritt 1 des
Vorgehens aus `anforderungen-privates-buero.md`.

Dies ist eine **Änderung am vorhandenen Modell**, kein neues Blatt. Alles, was hier nicht
erwähnt wird, bleibt wie es ist.

> **Noch nicht freigegeben.** Nach Abschnitt 15 des Auftrags beginnt die Umsetzung erst nach
> ausdrücklicher Freigabe. Dieses Dokument ist der Entwurf, über den entschieden wird.

---

## 1. Ausgangslage — was schon trägt

Bevor etwas Neues dazukommt: Der Bestand löst die Mandantentrennung **bereits auf die Art, die
die Entscheidung 7.2 verlangt.**

### 1.1 Der Haushaltsfilter wird automatisch gesetzt

`FinanzAppDbContext.ApplyHouseholdFilter` läuft über **jede** Entität, die `IHouseholdOwned`
trägt, und hängt ihr den Filter `HouseholdId == CurrentHouseholdId` an. Die Begründung steht im
Quelltext:

> „Bewusst über eine Schleife statt je Entität von Hand: eine neue Tabelle bekommt den Filter
> dadurch automatisch. Wer ihn von Hand setzen müsste, vergisst irgendwann eine — und genau das
> wäre das Datenleck, vor dem der Handoff warnt."

Dazu stempelt `StampHousehold` in `SaveChanges` jeden neuen Datensatz auf den laufenden Haushalt.
Die Anmeldedaten (Benutzer, Sitzungen, Einladungen, Reset-Token) sind bewusst ausgenommen — sie
werden gebraucht, *bevor* ein Haushalt feststeht.

**Folge für diesen Entwurf:** Die Mandantentrennung ist gelöst und wird nicht angefasst. Was
fehlt, ist die Stufe *darunter* — wer innerhalb eines Haushalts was sehen und tun darf.

### 1.2 Vier Entitäten sind bereits feiner geregelt

`ApplyAccountVisibility` **ersetzt** den Reihenfilter für vier Entitäten durch eine engere
Bedingung:

| Entität | Regel |
|---|---|
| `Account` | Eigentümer, oder `Household`, oder in der Freigabeliste |
| `Transaction` | erbt die Bedingung des Kontos — **ausgeschrieben** |
| `BalanceCheckpoint` | erbt die Bedingung des Kontos — **ausgeschrieben** |
| `Document` | Eigentümer, oder `Household` |

Auch hierzu steht die tragende Einsicht schon im Quelltext:

> „Sich darauf zu verlassen, dass EF den Filter über die Navigation mitzieht, wäre genau die
> Annahme, an der so ein Leck entsteht.“

**Dieser Entwurf verallgemeinert dieses Muster.** Er erfindet nichts Neues; er macht aus vier
handgeschriebenen Sonderfällen eine Regel, die jede Ressourcenart bedienen kann.

### 1.3 Was heute an Stufen da ist

| Ebene | Mechanismus | Stufen |
|---|---|---|
| Haushalt | `IHouseholdOwned` + Reihenfilter | drin / draußen |
| Rolle | `HouseholdRole` | `Owner`, `Member`, `ReadOnly` |
| API | Richtlinien `write`, `manage-users` | lesen / schreiben |
| Konto | `AccountSharing` + `AccountShare` | `Household`, `Private`, `Named`, `Shared` |
| Immobilie | `PropertyShare` | geteilt / nicht |
| Dokument | `DocumentSharing` | `Household`, `Private` |

**Die Lücke ist die Abstufung**, nicht die Trennung: Eine Freigabe ist heute ein Schalter, kein
Regler.

---

## 2. Die Entscheidungen, auf denen dieser Entwurf steht

Alle am 07.12.2026 vom Auftraggeber getroffen (Begründungen in
`anforderungen-privates-buero.md`, Abschnitt 7):

1. **`Person` wird eine eigene Entität**, getrennt vom Benutzer.
2. **Je Ressourcenart eine eigene Freigabetabelle** — keine gemeinsame `Resource`-Tabelle.
3. **`HouseholdRole` bleibt** und wird die Vorgabestufe.
4. **Dokumentzustände bleiben getrennt**; „Fehlerhaft“ kommt dazu *(nicht Teil dieses Entwurfs)*.
5. **Die Umstellung ändert keine Sichtbarkeit** — niemand verliert etwas, niemand sieht Neues.

---

## 3. Neue Bausteine

### 3.1 `AccessLevel`

```
None = 0 · Read = 1 · Write = 2 · Manage = 3
```

Aufsteigend, damit sich Stufen vergleichen lassen (`level >= AccessLevel.Write`). `None` ist
ausdrücklich eine Stufe und nicht die Abwesenheit einer — nur so lässt sich jemandem eine
Ressource entziehen, die er über seine Rolle sonst sähe.

| Stufe | Darf |
|---|---|
| `None` | nichts; die Ressource ist nicht einmal sichtbar |
| `Read` | sehen, Auswertungen darüber, Dokumente öffnen |
| `Write` | ändern, Buchungen anlegen, Dokumente anhängen |
| `Manage` | zusätzlich: Freigaben vergeben, löschen |

### 3.2 `Person`

Natürliche Personen **des Haushalts** — Mitglieder, Kinder, versicherte Personen. Ein Benutzer
ist jemand, der sich anmeldet; eine Person ist jemand, über den Daten geführt werden. Meistens
fällt beides zusammen, aber nicht immer: Ein Kind ist versichert und hat keinen Zugang.

| Feld | Typ | Anmerkung |
|---|---|---|
| `Id` | int | |
| `HouseholdId` | int | `IHouseholdOwned` |
| `DisplayName` | string | Anzeigename |
| `GivenName`, `FamilyName` | string? | |
| `BirthDate` | DateOnly? | für PKV und Verträge |
| `UserId` | int? | **optional** — gesetzt, wenn die Person auch einen Zugang hat |
| `CreatedAt` | DateTime | |

**Abgrenzung, bewusst gezogen:** Externe Beteiligte — Versicherungsgesellschaften, Behandler,
Händler — sind **keine** `Person`. Sie bleiben vorerst, wie sie heute geführt werden. Ob sie eine
eigene Gegenpartei-Entität bekommen, ist eine spätere Entscheidung; sie jetzt mit den
Haushaltspersonen in eine Tabelle zu legen, wäre genau die unstrukturierte Universaltabelle, vor
der der Auftrag in Abschnitt 10 warnt.

**Wer bekommt Personenbezüge** (statt oder neben Benutzerbezügen):

| Entität | Rolle |
|---|---|
| `Policy` | Versicherungsnehmer, versicherte Person, Bezugsberechtigte |
| `MedicalBill` | Patient |
| `Employment`, `Payslip` | Arbeitnehmer |
| `Vehicle` | Halter |

### 3.3 `SharingMode` — die Zugriffsdimension

```
Household · Private · Named
```

| Wert | Bedeutung |
|---|---|
| `Household` | alle im Haushalt, Stufe nach Rolle oder Modulrecht |
| `Private` | nur der Eigentümer, Stufe `Manage` |
| `Named` | nur wer in der Freigabetabelle steht |

**Erledigt am 08.12.2026.** `AccountSharing` trug einen vierten Wert `Shared`. Der bedeutete
*Gemeinschaftskonto* — eine **fachliche** Aussage über das Einzahlungssoll, keine
Zugriffsaussage; im Filter verhielt er sich wie `Named`. Er ist jetzt
`Account.IsJointAccount`, und `AccountSharing` ist fort: Das Konto führt dieselbe
Zugriffsdimension wie alle anderen.

> **Gebaut am 07.12.2026, ohne die Entscheidung vorwegzunehmen.** `SharingMode` gab es damit
> schon, `AccountSharing` blieb unangetastet; den Übergang machte `Zugriff.Modus`, und der
> bildete `Shared` auf `Named` ab — genau so, wie der Abfragefilter es seit jeher tat. Damit
> stand als Satz da, was bisher nur eine Nebenwirkung war, und die Entscheidung kostete
> danach eine Zeile statt eines Umbaus.

### 3.4 Freigabetabellen, je Ressourcenart eine

Einheitlicher Zuschnitt:

| Feld | Typ |
|---|---|
| `Id` | int |
| `HouseholdId` | int |
| `<Resource>Id` | int |
| `UserId` | int |
| `Level` | `AccessLevel` |
| `GrantedAt`, `GrantedByUserId` | DateTime, int |

Eindeutig je (`<Resource>Id`, `UserId`). Index auf (`UserId`, `<Resource>Id`) — das ist die
Richtung, in der der Filter fragt.

**Die Freigabe zeigt auf `UserId`, nicht auf `PersonId`.** Eine Freigabe ist eine Aussage über
*Zugang zur Anwendung*; eine Person ohne Zugang kann keine haben. Fachliche Rollen
(Versicherungsnehmer, Patient) zeigen umgekehrt auf `PersonId`. Die beiden Begriffe dürfen sich
hier nicht vermischen.

Vorhanden: `AccountShare`, ~~`PropertyShare` — beide bekommen `Level`~~.
Neu: `PolicyShare`, `VehicleShare`, `DocumentShare`, `LoanShare`, `DepotShare`, `PurchaseShare`,
`EmploymentShare`, `MedicalBillShare`.

> **Gebaut am 08.12.2026, mit einer Abweichung.** Die acht neuen stehen, `AccountShare` hat seit
> Stufe 4 ein `Level` — **`PropertyShare` bekommt keines.** Diese Tabelle trägt `Percent` und
> `Equity`: Eigentumsanteile an einem Haus, eine fachliche Aussage. Eine Zugriffsstufe daneben
> wäre genau das Vermischen zweier Begriffe, vor dem der Absatz darüber warnt. Wer Objekte
> einschränkbar machen will, braucht eine eigene Liste; das gehört zu 7.5 und ist nicht
> entschieden.
>
> Die acht neuen teilen sich eine abstrakte Oberklasse `Freigabe` mit Zugang, Stufe und Herkunft;
> jede Unterklasse trägt nur ihren eigenen Fremdschlüssel. Eingerichtet werden sie von **einer**
> Methode, achtmal gerufen — acht fast gleiche Blöcke wären acht Gelegenheiten, einen davon
> anders zu schreiben.
>
> Vorbelegt sind sie mit `Read` und nicht mit `Write`: Wer jemanden benennt, will ihn in aller
> Regel mitlesen lassen, alles darüber soll man hinschreiben müssen. `AccountShare` steht
> deshalb anders (`Write`) — dort trägt die Vorbelegung nach, was ein Benannter vorher konnte.

### 3.5 `ModulePermission`

Die Stufe zwischen Rolle und Einzelressource.

| Feld | Typ |
|---|---|
| `Id`, `HouseholdId` | int |
| `UserId` | int |
| `Module` | `AppModule` (neue Aufzählung) |
| `Level` | `AccessLevel` |

`AppModule` entspricht den Fachmodulen: `Finanzen`, `Dokumente`, `Wohnen`, `Fahrzeuge`,
`Gesundheit`, `Beruf`, `Steuern`, `Aufgaben`, `Auswertungen`, `System`.

Ohne Eintrag gilt die Rolle. Ein Eintrag überschreibt sie — nach oben wie nach unten.

> **Gebaut am 07.12.2026, mit zwei Feldern mehr:** `GrantedAt` und `GrantedByUserId`. Ab dieser
> Tabelle vergibt jemand Rechte, und Abschnitt 9 verlangt, dass nachlesbar ist, wer. Sie jetzt
> mitzunehmen kostet nichts; sie später nachzutragen hieße, für die ersten Einträge nie zu
> erfahren, woher sie kamen. `GrantedByUserId` ist freiwillig, damit ein Eintrag aus einer
> Wanderung keinen erfundenen Urheber bekommt.
>
> Eindeutig je (`UserId`, `Module`) — zwei Einträge für dasselbe Modul wären zwei Antworten auf
> dieselbe Frage. Wird der Zugang gelöscht, geht das Recht mit; anders als die Person, die
> bleibt.
>
> **In der Einordnung steht sie als `Haushaltsweit`**, und das ist Vorsicht statt Ziel: Niemand
> liest die Tabelle bisher, die Frage ist also noch frei. Enger zu beginnen hieße, dem Eigner
> die Rechte der anderen zu verbergen — und genau die muss er einstellen können. Gehört zu 7.4.

---

## 4. Vererbung und Überschreibung

Der Auftrag verlangt in Abschnitt 5 ausdrücklich, diese Reihenfolge zu dokumentieren. Sie ist
**von speziell nach allgemein** zu lesen; die erste zutreffende Regel gewinnt:

| # | Bedingung | Ergebnis |
|---|---|---|
| 1 | Benutzer gehört nicht zum Haushalt | `None` |
| 2 | Eine Freigabe für genau diese Ressource und diesen Benutzer existiert | **deren `Level`**, auch `None` |
| 3 | Benutzer ist Eigentümer der Ressource | `Manage` |
| 4 | `Sharing == Private` | `None` |
| 5 | `Sharing == Named` (keine Freigabe getroffen, sonst hätte 2 gegriffen) | `None` |
| 6 | Ein `ModulePermission` für das Modul der Ressource existiert | dessen `Level` |
| 7 | sonst: Rollenvorgabe | `Owner` → `Manage` · `Member` → `Write` · `ReadOnly` → `Read` |

**Drei Eigenschaften, die daraus folgen und so gewollt sind:**

- **Eine Freigabe schlägt alles.** Sie kann einem `Owner` eine Ressource entziehen (Stufe `None`)
  und einem `ReadOnly` Schreibrecht an genau einer Sache geben. Das ist der Zweck der Ausnahme.
- **Eigentum steht über dem Modulrecht, aber unter der Freigabe.** Wer etwas angelegt hat,
  verliert es nicht durch eine Modulbeschränkung — kann es aber ausdrücklich abgeben.
- **`Private` ist nicht absolut.** Regel 2 steht davor: Wer eine private Sache ausdrücklich
  freigibt, hat sie freigegeben. `Private` heißt „niemand automatisch“, nicht „niemand“.

> **Gebaut am 07.12.2026** als `Zugriff.Aufloesen(Zugriffslage)` — eine reine Funktion ohne
> Datenbank, Sitzung oder Entität. Darum lässt sie sich prüfen, ohne etwas aufzubauen, und darum
> ändert Stufe 3 nichts: Es ruft sie noch niemand. Das Einhängen ist Stufe 4.
>
> Die Lage kommt als eigener Typ und nicht als sechs Parameter hintereinander. Zwei
> Wahrheitswerte und zwei Stufen in einer Reihe sind eine Falle — wer zwei vertauscht, bekommt
> keine Fehlermeldung, sondern eine falsche Antwort.
>
> **Geeicht, Regel für Regel.** Jede der sieben wurde einzeln aus dem Quelltext entfernt und der
> Bestand laufen gelassen. Ergebnis: Jede Regel macht beim Entfernen **genau ihre eigene**
> Prüfung rot und keine andere.
>
> | Regel entfernt | rot |
> |---|---|
> | 1 fremder Haushalt | `Regel1_Ein_Fremder_bekommt_nichts` |
> | 2 Freigabe | beide `Regel2_…` (Entzug und Anhebung) |
> | 3 Eigentum | `Regel3_Dem_Eigentuemer_nimmt_keine_Modulsperre_seine_Sache` |
> | 4 privat | `Regel4_An_eine_private_Sache_kommt_auch_der_Eigner_nicht` |
> | 5 namentlich | `Regel5_Wer_nicht_in_der_Liste_steht_bekommt_nichts` |
> | 6 Modulrecht | beide `Regel6_…` (nach unten und nach oben) |
> | 7 Rolle | `Regel7_Sonst_entscheidet_die_Rolle` |
>
> Regel 7 ließ sich nicht entfernen, ohne dass die Funktion nichts mehr zurückgibt; dort wurde
> stattdessen die Zuordnung `Owner → Manage` verdreht.

### 4.1 Abhängige Entitäten

Eine Buchung erbt die Sichtbarkeit ihres Kontos, ein Versicherungswert die seines Vertrags. Die
Bedingung wird dabei **ausgeschrieben** und nicht über die Navigation erschlossen — genau wie
heute bei `Transaction` und `BalanceCheckpoint`.

| Abhängig | erbt von |
|---|---|
| `Transaction`, `BalanceCheckpoint`, `BankTransfer` | `Account` |
| `PolicyReport`, `ContractFact` | `Policy` |
| `PortfolioPosition`, `PortfolioSnapshot`, `DepotTrade`, `DepotStatement` | `Depot` |
| `MedicalBill` | eigene Ressource *(Gesundheitsdaten, siehe 7)* |
| `ChargingReading`, `ChargingStatement` | `Property` oder `Vehicle` — **offen**, siehe 7.2 |

---

## 5. Lesen und Schreiben sind zwei Wege

Das ist die wichtigste technische Aussage dieses Entwurfs:

| | Durchsetzung | Vergessensrisiko |
|---|---|---|
| **Lesen** | EF-Abfragefilter, automatisch über die Schleife | gering — wer nichts tut, bekommt den Filter |
| **Schreiben** | ausdrücklicher Aufruf im Dienst | **hoch** — wer nichts tut, prüft nicht |

Ein Abfragefilter kann `Read` durchsetzen, aber nicht `Write`: Er entscheidet, ob eine Zeile
*sichtbar* ist, nicht ob sie *geändert* werden darf. Für den Schreibweg braucht es einen
Wächter, den jeder ändernde Dienst aufruft:

```
IAccessGuard.Require<TResource>(int id, AccessLevel mindestens)
```

Er wirft, wenn die Stufe nicht reicht — in derselben Art wie die vorhandene
`RuleViolationException`.

**Daraus folgt die Prüfung in Abschnitt 6.3.** Ein vergessener Wächteraufruf ist genau die Art
Fehler, die im Betrieb nicht auffällt, solange alle alles dürfen.

---

## 6. Damit nichts durchrutscht

Entscheidung 2 erkauft schlichte Abfragen mit einer Pflicht: Jede neue Ressourcenart muss ihre
Freigabetabelle und ihren Filter mitbringen. Vergisst jemand das, ist die Ressource stumm für
alle sichtbar. Drei Gegenmaßnahmen:

### 6.1 Registrierung statt Handarbeit

Je Ressourcenart **eine** Zeile beim Modellbau:

```
b.Ressource<Account, AccountShare>(a => a.Shares);
b.Abhaengig<Transaction, Account>(t => t.Account!);
b.Haushaltsweit<Category>();     // Stammdaten, die alle sehen
```

Der dritte Fall muss **ausdrücklich** erklärt werden. Eine Entität, die niemand einordnet, soll
nicht stillschweigend für alle sichtbar sein.

> **Gebaut am 07.12.2026, mit einer Abweichung.** `Ressource` nimmt keine Freigabetabelle
> entgegen, sondern die Bedingung selbst:
>
> ```
> s.Ressource<Account>(a => a.OwnerUserId == CurrentUserId || …);
> s.Abhaengig<Transaction, Account>(t => t.Account!);
> s.Haushaltsweit<Category>();
> ```
>
> Die zweistellige Form `Ressource<Account, AccountShare>` setzt voraus, dass jede Ressource eine
> Freigabetabelle derselben Bauart hat. Das trifft heute auf keine der beiden zu: Das Konto
> unterscheidet vier Freigabestufen und fragt die Liste nur bei zweien, das Dokument hat
> überhaupt keine Liste. Die Form hätte also für beide Fälle eine Ausnahme gebraucht — und wäre
> damit nicht die eine Stelle gewesen, um die es hier geht. Sobald Stufe 5 je Ressourcenart eine
> Freigabetabelle anlegt, kann `Ressource` eine zweistellige Schwester bekommen, die die
> Standardbedingung selbst zusammensetzt.
>
> `Abhaengig` schreibt die Bedingung der Eltern **durch den Verweis hindurch um**, über beliebig
> viele Stufen. Die drei abgeschriebenen Kontobedingungen aus `ApplyAccountVisibility` sind damit
> weg; es gibt noch eine.

### 6.2 Keine blinde Erweiterung

Die vier handgeschriebenen Filter aus `ApplyAccountVisibility` werden durch Registrierungen
ersetzt. Danach gibt es einen Ort, an dem die Regel steht, und nicht fünf.

### 6.3 Geeichte Prüfungen

| Prüfung | Was sie fängt | Eichung |
|---|---|---|
| **Jede `IHouseholdOwned`-Entität ist eingeordnet** — Ressource, abhängig oder ausdrücklich haushaltsweit | die vergessene Tabelle | eine Testentität ohne Einordnung muss rot machen |
| **Jede Kaskadenstufe aus Abschnitt 4 einzeln** | falsche Reihenfolge | je Stufe ein Fall, der nur greift, wenn genau sie zieht |
| **Jeder ändernde Dienst ruft den Wächter** | der vergessene Schreibschutz | ein Dienst ohne Aufruf muss rot machen |
| **Suche, Vorschau und Auswertungen zeigen nichts Fremdes** | Risiko R-3 | eine private Ressource eines anderen muss in jeder Trefferliste fehlen |

Die letzte ist die wichtigste und heute die einzige, die gar nicht existiert. Sie gehört
**zusammen mit** der Umstellung gebaut, nicht danach.

---

## 7. Was dieser Entwurf offenlässt

### 7.1 Gesundheitsdaten — eigene Stufe oder nur `Private`?

Der Auftrag sagt: „Persönliche Gesundheitsakte: grundsätzlich nur für die betreffende Person“
und „Die Gesundheitsdaten müssen besonders geschützt werden“. Mit der Kaskade aus Abschnitt 4
ließe sich das über `Sharing = Private` abbilden — aber Regel 2 erlaubt, sie einzeln freizugeben,
und ein `Owner` könnte sich selbst eine Freigabe eintragen.

**Zwei Wege:** entweder das genügt (Freigabe ist dann eine bewusste Handlung und steht im
Audit-Protokoll), oder Gesundheitsressourcen bekommen eine Sperre, die auch `Manage` nicht
umgeht.

> **Entschieden 07.12.2026: Freigabe bleibt möglich, aber sie wird protokolliert.** Die Kaskade
> aus Abschnitt 4 gilt unverändert auch für Gesundheitsdaten — nachvollziehbar statt verhindert,
> und im Notfall kommt jemand heran.
>
> **Daraus folgt eine Verpflichtung:** Das Audit-Protokoll ist für diesen Bereich keine Kür
> mehr, sondern der tragende Teil des Schutzes. Es muss **vor** der ersten Freigabe einer
> Gesundheitsressource stehen — also vor Stufe 5 aus Abschnitt 9, nicht danach. Ohne es wäre
> die Entscheidung eine andere als die hier getroffene.

### 7.2 Woran hängt der Ladestrom? — **am 08.12.2026 entschieden: am Arbeitsverhältnis**

`ChargingReading` und `ChargingStatement` betreffen Wallbox und Fahrzeug zugleich. Erben sie von
der Immobilie oder vom Fahrzeug?

**Von keinem von beiden.** Die Frage war falsch gestellt, und das Nachsehen zeigte es: Eine
Spalte für die Immobilie gibt es an beiden Tabellen gar nicht — sie tragen `EmploymentId` und
`VehicleId`, sonst nichts. Die Immobilie wäre erst eine Spalte und eine Wanderung.

**Der Quelltext hatte die Antwort schon.** Am `ChargingReading` steht seit jeher: *„Am
Arbeitsverhältnis und nicht am Fahrzeug. Erstattet wird vom Arbeitgeber, und der Zähler hängt an
der Wand: Ein Wechsel des Dienstwagens bricht die Reihe der Stände nicht.“* Die
Sichtbarkeitsregel sagte das Gegenteil und hängte beide Tabellen ans Fahrzeug.

**Der Satz zieht mit.** `ChargingRate` stand bei den Stammdaten des Haushalts, und der Verweis
auf das Arbeitsverhältnis galt dort als bloße Herkunftsangabe. Das hält nicht: Ein Satz je
Kilowattstunde, ein Geltungstag und der Arbeitgeber daneben sagen, was jemand mit seinem
Arbeitgeber vereinbart hat.

**Es sind zwei Türen, nicht eine.** Der Wächter hängte den Ladestrom ebenfalls ans Fahrzeug —
dieselbe Annahme an einer zweiten Stelle, und beim Aufschreiben der Frage ist sie niemandem
aufgefallen. Beide ziehen jetzt um. **Dass es zwei sind, hat eine Prüfung gesagt und kein
Mensch:** Weil der Satz mitkam, stand er danach eingeschränkt sichtbar und ungeprüft beim
Schreiben da, und `Die_beiden_Listen_laufen_nicht_auseinander` wurde rot. Wäre der Satz
liegengeblieben, hätten Lesen und Schreiben stillschweigend auseinandergelaufen: die eine Tür
am Arbeitsverhältnis, die andere am Fahrzeug.

Damit hängen drei Tabellen über einen freiwilligen Verweis am Arbeitsverhältnis. Ohne Verweis
bleiben sie sichtbar — sonst wäre es kein Schutz, sondern ein Verschwinden.

### 7.3 Wird `AccountSharing.Shared` aufgeteilt? — **am 08.12.2026 entschieden: ja**

Siehe 3.3. Betraf eine Aufzählung in Gebrauch — neun Fundstellen im Quelltext, acht Prüfdateien.

**Entschieden hat es ein Befund und keine Abwägung.** Beim Nachzählen für diese Frage fiel auf,
dass im Bestand *kein einziges* Konto auf `Shared` steht und `AccountShares` leer ist. Das
passte nicht zu dem, was über das Gemeinschaftskonto festgehalten war. Der Vergleich der
Sicherungen zeigte warum:

| Stand | Konten | Beteiligungen |
|---|---|---|
| 12.11.2026 21:07 | Haushalt 3, privat 1, **Gemeinschaft 1** | **2 Zeilen, beide mit Soll** |
| 13.11.2026 21:48 | Haushalt 3, privat 1, **Gemeinschaft 1** | **2 Zeilen, beide mit Soll** |
| 14.11.2026 14:44 | Haushalt 4, privat 1 | 0 |
| … bis 08.12.2026 | Haushalt 4, privat 1 | 0 |

Am **14.11.2026** hat das Gemeinschaftskonto seine Eigenschaft verloren, und beide
Einzahlungssollbeträge gingen mit. Der Weg dorthin steht im Quelltext: `SetSharingAsync` setzt
den neuen Wert und löscht **ausnahmslos alle** Beteiligungszeilen; wieder angelegt werden sie
nur für `Named`. Auf `/benutzer` genügt dafür ein Klick auf „Haushalt“.

**Genau das ist der Preis der Vermischung**: Weil das fachliche Merkmal auf der
Zugriffsaufzählung mitritt, hat ein Klick auf einen *Zugriffs*schalter *Fach*daten gelöscht.

Zurück führte kein Weg — „Gemeinschaftskonto“ bietet kein Bildschirm an, den Wert setzen nur
die Beispieldaten. **Einen Schreibweg für `MonthlyTarget` gibt es überhaupt nicht**; die beiden
Beträge müssen seinerzeit von Hand in die Datenbank eingetragen worden sein.

Umgesetzt in drei Schritten, jeder für sich lauffähig: das Modell samt Wanderung, das stille
Löschen abstellen, und der fehlende Bildschirmweg.

**Was die Eichung ergab.** Fünf Proben, jede für sich eingesetzt und wieder herausgenommen,
gegen eine Grundlinie von 1.802 grünen Prüfungen:

| Probe | Was sie kaputt macht | Ergebnis |
|---|---|---|
| Wanderung ohne Datenschritt | Die Spalte kommt, aber niemand trägt etwas ein | rot — `SchemaStartupTests` |
| Wanderung verdreht | Erst den Wert umschreiben, dann das Merkmal suchen | rot — dieselbe |
| Lesefilter mit Bedingung | Die Freigabeliste zählt wieder nur bei `Named` | rot — `FreigabeTests` |
| Dienst über den Zugriffswert | Der Bericht sucht `Sharing == Named` statt das Merkmal | rot — `JointAccountTests`, `PropertyReportTests` |
| Merkmal nicht in der Projektion | `IsJointAccount` fehlt im `AccountDto` | **grün** — bis die fehlende Prüfung dazukam |

**Die fünfte Probe ist der Ertrag.** Das Merkmal stand im Modell, in der Wanderung und im
Abfragefilter — aber der Weg zum Schirm war ungedeckt. Die Zeile aus der Projektion zu nehmen
brach keine einzige der 1.801 Prüfungen; die Beschriftung unter *Konten* wäre still von
„Gemeinschaftskonto“ auf „Haushalt“ gefallen. `AccountSharingTests` prüft sie seither, mit
beiden Hälften, damit auch eine Projektion auffällt, die schlicht `true` einsetzt.

**Und eine zweite Lücke, die dabei auffiel:** Von den drei Prüfungen, die Wanderungen laufen
lassen, lief bis dahin **keine gegen vorhandene Daten** — alle drei starteten leer. Ein
Datenschritt, der Zeilen umschreibt, war damit grundsätzlich ungedeckt. Die erste Probe hätte
ohne die neue Prüfung geschwiegen.

**Eine Verhaltensänderung kommt mit.** Das Konto war die einzige der nun acht einschränkbaren
Sachen, die ihre Freigabeliste an eine Bedingung knüpfte — sie zählte nur bei `Named` und
`Shared`. Mit dem vierten Wert fällt die Bedingung: Eine Zeile in der Liste heißt jetzt
dasselbe wie überall sonst, und das ist Regel 2 der Kaskade, die vor „privat“ steht. **Wer
einzahlt, sieht das Konto** — sonst zahlte jemand monatlich auf etwas ein, das er nicht sehen
darf.

#### Schritt 2 — das stille Löschen

`SetSharingAsync` löschte beim Umstellen der Freigabe **ausnahmslos alle** Beteiligungszeilen
und legte sie nur für `Named` wieder an: ohne Stufe, ohne Einzahlungssoll, ohne
Fälligkeitstag. Darin steckten **zwei** Verluste, und erst der zweite fiel beim Bauen auf:

1. **Das Einzahlungssoll ging mit.** Ein Klick auf „Haushalt“ nahm dem Gemeinschaftskonto die
   vereinbarten Monatsbeiträge — der Verlust vom 14.11.2026.
2. **Die Freigabestufe ging auch mit.** Weil die Zeilen neu angelegt wurden, standen sie
   danach auf der Vorbelegung `Write`. Wer auf `Read` herabgestuft war, durfte wieder ändern —
   und zwar, ohne dass sich an der Namensliste etwas geändert hätte. Dieselbe Liste noch
   einmal zu speichern genügte. **Eine Rechteerweiterung, die niemand gewählt hat.**

Jetzt bleibt stehen, was nicht zur Freigabe gehört:

| Zeile | was mit ihr geschieht |
|---|---|
| Benutzer bleibt in der Namensliste | bleibt unverändert — Stufe, Soll und Tag |
| fällt heraus, trägt **kein** Soll und keinen Tag | wird gelöscht; sie war nur eine Freigabe |
| fällt heraus, trägt ein Soll oder einen Tag | **bleibt** und fällt auf `Read` |

**Die dritte Zeile ist die Entscheidung** (08.12.2026, vom Nutzer): Wer aus der Namensliste
genommen wird, soll das Konto nicht weiter *ändern* dürfen. *Sehen* muss er es, weil er darauf
einzahlt — sonst zahlte er ins Dunkle. Die Alternative, es ganz zu verbieten, solange ein Soll
eingetragen ist, hätte zwei Handgriffe aus einem gemacht.

**Eichung:** vier Proben gegen 1.805 grüne Prüfungen.

| Probe | Was sie kaputt macht | Ergebnis |
|---|---|---|
| Löschen wie vorher | Alle Zeilen weg, Benannte neu angelegt | rot |
| Bedingung verdreht | Die Zeile mit Soll fällt, die ohne bleibt | rot |
| Stufe fällt nicht | Die behaltene Zeile behält `Write` | rot |
| Benannte neu anlegen | Wer bleibt, bekommt eine frische Zeile | rot |

#### Schritt 3 — der Bildschirmweg

**Es gab ihn nie.** `AccountShare.MonthlyTarget` wurde außerhalb der Beispieldaten an keiner
Stelle gesetzt. Die *Anzeige* stand dagegen seit dem Handoff „Gemeinsame Immobilie“
vollständig da: Soll gegen Eingang je Person, Jahresstand, Termin, Abweichung, Farbe bei
Rückstand. Die beiden Beträge im Bestand müssen von Hand in die Datenbank geschrieben worden
sein.

> **Eine fertige Anzeige verbirgt einen fehlenden Eingabeweg vollständig**, solange die Daten
> einmal dastehen. Aufgefallen ist es erst, als sie weg waren. Das ist die Umkehrung des
> üblichen Falls, in dem die Funktion da ist und nur der Knopf fehlt.

Dazu kommen zwei Endpunkte und ihre Masken auf `/benutzer`, bei den Kontofreigaben:

| Weg | was er tut |
|---|---|
| `PUT /accounts/{id}/gemeinschaft` | das Merkmal setzen oder nehmen |
| `PUT /accounts/{id}/beitrag/{userId}` | Soll und Fälligkeitstag setzen; beides leer löscht |

**Der Schalter steht ausdrücklich nicht in der Chip-Reihe der Freigabe**, sondern in einer
eigenen Zeile darunter. Genau diese Vermischung war das Problem: „wer kommt heran“ und „wie
wird das Konto geführt“ sind zwei Fragen, und sie als vierten Chip nebeneinanderzustellen
hieße, den Fehler in der Oberfläche zu wiederholen, nachdem er im Modell behoben ist.

**Der Eigentümer steht mit in der Beitragsliste.** Im echten Bestand war sein Soll das höhere
der beiden. Ihn wegzulassen — wie es die Namensliste darüber tut, wo er sich selbst nicht
benennen muss — hieße, die Hälfte der Vereinbarung nicht eintragen zu können.

Drei Regeln, die der Dienst durchsetzt:

1. **Ein Soll gibt es nur am Gemeinschaftskonto.** Sonst stünde im Bestand ein vereinbarter
   Betrag an einem Konto, das ihn nirgends anzeigt.
2. **Null ist keine Vereinbarung.** Leer heißt *nichts vereinbart*, null hieße *vereinbart,
   und zwar nichts* — der Schirm zöge daraus eine erfüllte Vereinbarung, wo keine besteht.
3. **Wer einzahlt, bekommt eine Zeile auf `Read`.** Sie muss entstehen, damit die Person das
   Konto sieht, auf das sie einzahlt. Sie darf nicht auf `Write` stehen: Ein Einzahlungssoll
   ist keine Vollmacht, und niemand hätte sie vergeben.

**Eichung:** sechs Proben gegen 1.817 grüne Prüfungen.

| Probe | Was sie kaputt macht | Ergebnis |
|---|---|---|
| Zeile auf schreiben | Wer einzahlt, bekommt `Write` statt `Read` | rot |
| Merkmal löscht Soll | Das Merkmal abzuschalten nimmt die Zeilen mit | rot |
| Ohne Gemeinschaftszwang | Ein Soll geht an jedem Konto | rot |
| Null ist Vereinbarung | 0 € zählt als vereinbart | rot |
| Haushalt fällt weg | Ein Fremder bekommt ein Soll | rot |
| Soll nicht im DTO | `MonthlyTarget` kommt nicht bis zum Schirm | rot |

**Die letzte ist dieselbe Probe, die in Schritt 1 geschwiegen hat.** Damals deckte nichts den
Weg vom Modell zum Bildschirm ab; jetzt fangen sie zwei Prüfungen. Dieselbe Lücke zweimal zu
messen hat sie beim zweiten Mal geschlossen gefunden — und das ist der einzige Beleg dafür,
dass die Prüfung aus Schritt 1 wirklich etwas misst.

### 7.4 Sieht ein `ReadOnly` die Freigaben anderer?

Also: Darf jemand sehen, *dass* es eine Ressource gibt, die er nicht sehen darf? **Vorschlag:
nein** — was `None` ist, existiert für den Benutzer nicht.

**Am 08.12.2026 gemessen, und die Frage hat eine andere Antwort als erwartet: Sie lässt sich so
nicht stellen.** Eine Freigabeliste an ihre Sache zu hängen geht nicht, denn die
Sichtbarkeitsregel der Sache fragt die Liste bereits (`Shares.Any(…)`). Die Liste fragte dann
die Regel, und die Regel wieder die Liste — ein Kreis, den EF beim Auflösen der Abfragefilter in
einen Stapelüberlauf läuft. Gemessen: `AccountShare` allein umgehängt, der Lauf brach nach 209
Prüfungen ab; alle neun zusammen ebenso.

Zu schließen wären die Listen nur, wenn jede Freigabezeile Eigentümer und Freigabestufe ihrer
Sache als eigene Spalten mitführte — eine zweite Wahrheit über dieselbe Sache. Damit ist dies
keine Entscheidung mehr über eine Zeile Arbeit, sondern über ein Stück Datenmodell. **Offen,
aber jetzt mit einem Preisschild.**

Erreichbar ist die Lücke heute über keinen Bildschirm: Die neun Listen werden an genau zwei
Stellen gelesen — im Freigabeschirm, dort nur zu Sachen, die der Angemeldete ohnehin sieht, und
in `AccountService` für eine einzelne Zeile, deren Änderung der Wächter prüft.

### 7.4a Der Beleg fragte seine Freigabeliste nicht

**Beim Messen von 7.4 aufgefallen, am 08.12.2026 — einen Tag nach dem Freigabeschirm.** Die
sieben Sachen aus Stufe 5 enden alle auf `Shares.Any(x => x.UserId == CurrentUserId)`. Der Beleg
als einziger nicht: Seine Regel kannte nur Haushalt und Eigentümer.

Die Folge war eine Einstellung, die nichts tat. Der Wächter ließ einen Benannten beim Schreiben
heran, die Entität sagte in ihrem eigenen Kommentar „privat heißt niemand von allein, nicht
niemand“ — und gesehen hat er den Beleg trotzdem nie. **Aufgefallen ist es nie, weil es keinen
Weg gab, eine solche Zeile anzulegen.** Die Liste stand seit Stufe 5 leer da; erst der
Freigabeschirm machte sie füllbar.

Behoben: Die dritte Zeile steht jetzt in der Regel. Die Prüfung dazu wurde **vor** der Behebung
geschrieben und war rot (`Expected: ["Auf mich benannt"], Actual: []`).

### 7.5 Fünf Stellen, die heute mehr zeigen, als sie sollten

**Beim Aufschreiben der Einordnung am 07.12.2026 aufgefallen.** Vier Entitäten hängen über einen
*pflichtigen* Verweis an einer Sache, die nicht jeder sehen darf — sind aber selbst haushaltsweit
sichtbar:

| Entität | hängt an | was ein Unberechtigter heute sieht |
|---|---|---|
| `AccountShare` | `Account` | dass es ein privates Konto gibt, und wer es sehen darf |
| `BankTransfer` | `Account` | die Überweisungen eines Kontos, das er nicht sehen darf |
| `DocumentExtraction` | `Document` | den ausgelesenen Text eines Belegs, der auf „nur ich“ steht |
| `DocumentLink` | `Document` | woran ein solcher Beleg hängt — Vertrag, Rechnung, Objekt |

**Die fünfte kam am 08.12.2026 dazu**, beim Einordnen der neuen Ressourcen — und sie hängt an
nichts, sie gehört schon jemandem:

| Entität | gehört | was ein anderer heute sieht |
|---|---|---|
| `ReportView` | einem Benutzer (`OwnerUserId`) | die gespeicherten Auswertungen eines anderen — samt der Buchungen, die er ausgeschlossen hat |

Der Kommentar an der Entität sagt es selbst: „Sie gehört einem **Benutzer**, nicht dem
Haushalt.“ Eingeordnet ist sie trotzdem haushaltsweit. Sie umzuhängen wäre eine Zeile — und
dieselbe Verhaltensänderung wie bei den vier darüber.

Zwei weitere stehen bewusst offen und gehören **nicht** in diese Liste, weil sie keine fremde
Sache verraten: `ChargingRate` (ein Tarif — Stammdaten des Haushalts; der Verweis auf das
Arbeitsverhältnis sagt, wer erstattet) und `Property` (verweist freiwillig auf ein Darlehen; das
Haus ist die größere Sache, nicht das Darlehen).

Das ist kein neuer Fehler; so ist es gewachsen, und niemand hat es je entschieden. Genau deshalb
ist es aufgefallen: Die Einordnung zwingt dazu, über jede Tabelle einmal zu sprechen.

**Nicht mit Stufe 2 behoben, und das mit Absicht.** Jede der vier wäre eine Zeile Arbeit —
`Abhaengig` statt `Haushaltsweit`. Aber Stufe 2 soll nachweislich *nichts* am Verhalten ändern,
und hier verschwänden Zeilen von Seiten, die heute laufen. Was dann leer bliebe, weiß niemand,
ohne nachzusehen. Die vier Zahlen stehen deshalb in `ZaehlpruefungTests` fest: Wer sie umhängt,
macht die Prüfung rot und muss die Frage beantworten, statt sie zu übergehen. Dasselbe gilt seit
Stufe 5 für die neun Freigabelisten — sie stehen alle gleich, damit eine Entscheidung eine
Stelle betrifft und nicht neun.

~~**Gehört zu Stufe 6**, zusammen mit Suche, Vorschau und Auswertungen — dort geht es um dieselbe
Frage: Wo taucht etwas auf, das gar nicht auftauchen dürfte?~~

> **Am 08.12.2026 geschlossen: `BankTransfer`, `DocumentExtraction`, `DocumentLink`.** Kein
> bestehender Test wurde davon rot — es blieb also keine Seite leer, und das alte Verhalten war
> durch nichts gedeckt.
>
> **Am selben Tag entschieden: `ReportView`.** Der Nutzer hat die Frage beantwortet, und die
> Antwort war nicht die, nach der es zuerst aussah. Beim Nachsehen zeigte sich: Der Dienst
> fragte den Eigner längst an allen drei Stellen ab — beim Auflisten, beim Doppelnamen und beim
> Löschen. Auf dem Bildschirm sah also nie jemand eine fremde Ansicht. Die Frage war darum
> nicht, **ob** sie geschützt ist, sondern **woran der Schutz hängt**: an drei
> handgeschriebenen Bedingungen oder am Modell. Jetzt am Modell —
> `s.Ressource<ReportView>(v => v.OwnerUserId == CurrentUserId)`. Die drei Bedingungen bleiben
> stehen; zwei Schlösser an einer Tür sind kein Fehler.
>
> **Offen bleibt `AccountShare`.** Die Freigabeliste zu verbergen hieße, dem Eigner die Rechte
> zu verbergen, die er einstellen soll — das ist 7.4 und gehört dem Haushalt.

### 7.6 Ein Modulrecht entscheidet über das Ändern, nicht über das Sehen

**Gefunden am 08.12.2026, beim Bau der Rechtetafel.** Abschnitt 4 schreibt eine Kaskade auf, in
der ein Modulrecht an sechster Stelle steht. Gerufen wird diese Kaskade vom Wächter — und der
sitzt im Speichern. Beim **Lesen** ruft sie niemand: Dort steht der Abfragefilter, und der fragt
Haushalt, Eigentum und Einzelfreigabe. Ein Modulrecht `None` auf Gesundheit nimmt heute also das
Schreiben an Arztrechnungen und nicht das Sehen.

Das ist keine Nachlässigkeit von Stufe 4, sondern eine Folge davon, wie die beiden Wege gebaut
sind — Abschnitt 5 beschreibt sie als zwei verschiedene Mechanismen, und das sind sie. Es ist
aber auch nicht das, was Abschnitt 4 verspricht.

**Warum es nicht nebenbei geschlossen wurde.** Ein Abfragefilter kann kein Verzeichnis
nachschlagen; er braucht einen Wert, der beim Aufbau des Kontexts feststeht. Machbar ist das —
die Modulrechte des Angemeldeten einmal laden und wie `CurrentUserId` in den Ausdruck geben —,
aber es ändert, **was Menschen sehen**, und zwar rückwirkend für jeden bereits vergebenen
Eintrag. Das ist eine Entscheidung des Haushalts und keine des Umbaus.

**Bis dahin stand es dort, wo es gebraucht wird:** über der Rechtetafel auf dem
Benutzerscreen, in einem Satz. Und `RechtetafelTests.Ein_Modulrecht_nimmt_nicht_das_Sehen` hielt
es fest.

> **Am 08.12.2026 entschieden: `Nichts` nimmt auch das Sehen.** Die Prüfung wurde rot und hat
> danach gefragt — genau dafür stand sie da. Was sich dabei herausstellte:
>
> **Die Reihenfolge der Kaskade musste mit.** Ein schlichtes „und das Modul ist offen“ hätte
> jemandem die **eigene** Arztrechnung genommen, weil ein anderer ihm ein Modul zudreht.
> Eigentum und Einzelfreigabe stehen davor, wie in Abschnitt 4; das Modulrecht entscheidet nur
> im Zweig „dem Haushalt offen“. Nur `None` verbirgt — `Read` und darüber sehen ohnehin, und
> dort entscheidet weiter der Wächter.
>
> **Gefragt wird die Tabelle, nicht ein mitgeführter Wert.** Ein vierter Wert am Kontext neben
> Haushalt, Benutzer und Rolle wäre billiger, müsste aber überall gesetzt werden — und wer ihn
> vergäße, bekäme „sieht alles“. Das ist die Richtung, in die hier nie geirrt werden darf. Der
> Filter stellt stattdessen eine Unterabfrage auf `ModulePermissions`.
>
> **Die Absage wandert.** Wer eine Sache nicht mehr sieht, kommt zum Schreibverbot nicht mehr
> hin. Die Prüfung dafür misst deshalb jetzt die Stufe `Read`: Dort bleibt die Sache sichtbar,
> und erst im Speichern fällt die Absage. Sonst stünde sie für den Wächter gerade, ohne ihn zu
> prüfen.
>
> **Rückwirkend ändert sich nichts.** Im Bestand ist noch kein einziges Modulrecht vergeben —
> die Tabelle gibt es dort noch gar nicht, die Wanderungen dieser Woche stehen aus.

### 7.7 Versicherungen haben kein eigenes Modul — **am 08.12.2026 entschieden: sie bekommen eines**

Der Wächter ordnet jede Ressource einem Fachmodul zu. Versicherung, Darlehen, Depot und
Anschaffung zählten dabei zu `Finanzen`. Das war eine Annahme beim Bau von Stufe 5 und keine
Entscheidung.

**Erst mit der Rechtetafel wurde es sichtbar**, denn dort steht, welche Module belegt sind. Und
entschieden wurde es erst, als 7.6 das Gewicht der Frage änderte: Solange ein Modulrecht nur das
Ändern nahm, war der grobe Schnitt verzeihlich. Seit `None` auch das **Sehen** nimmt, verbirgt
ein zugedrehtes `Finanzen` auf einen Griff Konto, Police, Darlehen, Depot und Anschaffung — und
in einer Berufsunfähigkeits- oder Krankenversicherung stehen Gesundheitsangaben, die man enger
halten können soll als ein Girokonto.

Die Police zieht darum nach `AppModule.Versicherungen`. Belegt sind damit **sechs von elf**
Modulen.

**Darlehen, Depot und Anschaffung bleiben bei `Finanzen`** — dieselbe Annahme, nur hat danach
niemand gefragt. Sie steht hier, damit sie beim nächsten Mal wieder auffällt.

Die Zehn als Zahlenwert und keine Eins nach `Finanzen`: Die Werte liegen in der Datenbank. Ein
neues Modul wird angehängt, nie eingeschoben.

---

## 8. Migration

Nach Entscheidung 5 darf die Umstellung **keine einzige Sichtbarkeit verändern**.

| Schritt | Regel | Begründung |
|---|---|---|
| 1 | `Person` je Haushaltsmitglied anlegen, `UserId` setzen | 1:1, keine Fachwirkung |
| 2 | Personenbezüge aus vorhandenen Benutzerbezügen ableiten | derselbe Mensch |
| 3 | Vorhandene `AccountShare` bekommen `Level = Write` | **die einzige Wertung** — siehe unten. ~~`PropertyShare`~~ bekommt keines: Die Tabelle trägt Eigentumsanteile, keine Rechte |
| 4 | Alles ohne Freigabe behält sein `Sharing` | unverändert |
| 5 | **Keine** `ModulePermission` anlegen | leer heißt: Rolle gilt, also wie heute |
| 6 | Neue Freigabetabellen bleiben leer | Ressourcen stehen auf `Household` und bleiben sichtbar |

**Zu Schritt 3:** Eine Freigabe bedeutet heute „darf das Konto benutzen“ — das entspricht `Write`.
Wer `Read` gemeint hatte, muss es nachtragen. Das ist die einzige Stelle, an der die Migration
eine Annahme trifft; sie ist nach oben gerichtet und damit die, die auffällt statt stillzuschweigen.

**Prüfung vor und nach der Umstellung:** Für jeden Benutzer die Menge der sichtbaren Datensätze je
Entität zählen. Die Zahlen müssen gleich sein. Weicht eine ab, ist die Migration falsch — nicht
die Zählung.

---

## 9. Reihenfolge der Umsetzung

Jede Stufe ist für sich lauffähig und prüfbar.

| | Inhalt | Fertig, wenn |
|---|---|---|
| ~~**1**~~ | `AccessLevel`, `Person`, Migration Schritte 1–2 | **fertig 07.12.2026** |
| ~~**2**~~ | Registrierungsmechanik (6.1), vier vorhandene Filter überführt | **fertig 07.12.2026** |
| ~~**3**~~ | `ModulePermission` + Kaskade (Abschnitt 4), noch ohne neue Freigabetabellen | **fertig 07.12.2026** |
| ~~**4**~~ | Wächter am Schreibweg — ~~`IAccessGuard` in allen ändernden Diensten~~ **im Speichern** | **fertig 08.12.2026.** Abnahme nicht „jeder Dienst ruft“, sondern: keine Zeilenart ist sichtbar eingeschränkt und beim Schreiben ungeprüft |
| ~~**5**~~ | Neue Freigabetabellen je Ressourcenart | **fertig 08.12.2026.** Zählprüfung gleich geblieben — und eine zweite Abnahme kam dazu: Was an einer eingeschränkten Sache hängt, verschwindet mit ihr |
| ~~**6**~~ | Suche, Vorschau, Auswertungen gegen Rechte (R-3) | **fertig 08.12.2026.** Geprüft an den Diensten selbst, nicht am Modell — und drei der fünf Befunde aus 7.5 sind dabei geschlossen worden |

~~**Audit-Protokoll** (Schritt 2 des übergeordneten Plans) gehört **vor** Stufe 4 hier hinein:
Ab da vergibt jemand Rechte, und wer das tat, muss nachlesbar sein.~~
**Gebaut am 07.12.2026, vor Stufe 4.**

### Das Protokoll

`AuditEntry` hält fest, wer wann an welchem Recht etwas geändert hat. Drei Entscheidungen
stecken darin:

**Geschrieben wird beim Speichern, nicht von den Diensten.** 35 Dienste ändern Daten; einer
würde den Aufruf vergessen, und niemand merkte es. An `SaveChanges` kommt jeder Weg vorbei, auch
ein künftiger. Ist nichts zu protokollieren — der Normalfall —, ändert sich am Speichern gar
nichts: kein zweiter Durchgang, keine Transaktion.

**Festgehalten werden Rechteänderungen, sonst nichts.** Bei den Freigabetabellen zählt schon
das Anlegen und Löschen; an Konto und Beleg nur `Sharing` und `OwnerUserId`. Ein Konto anzulegen oder umzubenennen ist Alltag und
gehört nicht hinein — ein Protokoll, in dem jede Buchung steht, liest nach zwei Wochen niemand
mehr, und ein ungelesenes Protokoll schützt niemanden. **Lesezugriffe stehen nicht darin**; das
wäre eine eigene Entscheidung mit eigenen Kosten.

**Kein Fremdschlüssel auf den Handelnden.** Mit `Cascade` löschte das Entfernen eines Zugangs
ausgerechnet die Belege seiner Handlungen; mit `SetNull` bliebe die Zeile ohne Namen. Wer etwas
getan hat, hat es getan, auch wenn er später geht.

**Geschrieben werden nur benannte Felder.** Bis zum 08.12.2026 stand bei einer Freigabezeile
die ganze Zeile im Protokoll — und eine Kontofreigabe trägt neben dem Recht auch ein monatliches
Soll, ein Objektanteil einen Betrag. Der Code behauptete das Gegenteil, und die Prüfung darüber
hielt nur die Liste der *Tabellen* fest; sie konnte den Fehler nicht sehen. Jetzt steht je
Tabelle, welche Felder ein Recht tragen, und eine Prüfung geht sie Feld für Feld gegen das
Modell durch: Zahl, Aufzählung oder Zeitpunkt, nichts anderes. Gefunden beim Probelauf gegen
eine Kopie der echten Ablage — im Quelltext stand nur, was im Protokoll stehen *soll*.

Gelesen wird es nur vom Inhaber — zweimal gesichert: durch den Abfragefilter und noch einmal
durch die Richtlinie am Endpunkt `GET /api/audit`. Dafür kennt der Kontext jetzt
`CurrentUserRole`; bewusst nullable, weil `HouseholdRole.Owner` den Zahlenwert 0 hat und ein
nicht gesetztes Feld sonst ausgerechnet der Inhaber wäre.

### Der Wächter (Stufe 4)

Bis hierher setzte nur der Abfragefilter Rechte durch. Der sorgt dafür, dass niemand sieht, was
ihn nichts angeht — über das Ändern sagt er nichts, und er kann es auch nicht: Eine neue Buchung
lädt das Konto gar nicht erst, an dem sie hängt.

**Lesen und Schreiben sind zwei Wege, und sie sind nicht symmetrisch.** Beim Lesen bekommt den
Schutz, wer nichts tut — der Filter hängt im Modell. Beim Schreiben ist es umgekehrt: Wer nichts
tut, prüft nicht. Der Entwurf oben schlug dafür einen `IAccessGuard` vor, den jeder ändernde
Dienst aufruft. Gebaut ist er stattdessen **im Speichern**, aus demselben Grund wie das
Protokoll: 35 Dienste ändern Daten, und der eine, der den Aufruf vergisst, fällt niemandem auf,
solange noch alle alles dürfen.

**Welche Zeile unter welcher Ressource steht**, sagt eine Liste in `Zugriffswaechter`: Konto und
Beleg regieren sich selbst, Buchung und Kontostandspunkt hängen über ihren Fremdschlüssel am
Konto. Das ist eine **zweite** Liste neben der Einordnung aus Stufe 2 — nötig, weil die eine
einen Ausdruck für die Abfrage trägt und die andere eine einzelne Zeile nachschlägt. Zwei
Listen laufen auseinander, darum hält eine Prüfung beide gegeneinander: Was die Einordnung
einschränkt, muss der Wächter kennen. Die beiden gewollten Unterschiede stehen dort namentlich —
das Protokoll (sichtbar eingeschränkt, geschrieben nur vom Kontext selbst) und die Freigabeliste
(haushaltsweit sichtbar, beim Schreiben regiert).

**Eine Freigabe zu ändern verlangt `Manage`, nicht `Write`.** Sonst trüge sich jeder ein, der
schreiben darf, und die Freigabe wäre keine. Welche Änderungen das sind, beantwortet **dieselbe
Liste, die auch das Protokoll führt**: Was festgehalten wird, weil es ein Recht ändert, verlangt
auch die Stufe, die Rechte ändern darf. Und umgekehrt — am monatlichen Soll einer Freigabe zu
drehen ist keines von beidem.

**Drei Stellen, an denen bewusst nicht geprüft wird:**

- **Ohne angemeldeten Benutzer.** Einrichtung, Wanderungen und Hintergrunddienste haben keine
  Rolle und kommen nicht aus dem Netz; eine Anfrage von außen ohne Anmeldung kommt gar nicht
  durch. Prüfte der Wächter auch sie, ließe sich der Bestand nicht mehr einrichten.
- **Beim Anlegen einer Ressource.** Es gibt sie noch nicht, also kann sie nicht über sich
  bestimmen. Darüber entscheidet die Rolle an der Schnittstelle.
- **Beim Modulrecht.** Es steht unter keiner einzelnen Ressource, sondern gilt für ein ganzes
  Fachgebiet — es setzt darum nur der Inhaber, ausdrücklich und nicht über die Liste.

**Eine Abfrage je Ressourcenart, nicht eine je Zeile.** Ein Einlesen von tausend Buchungen
betrifft ein Konto, nicht tausend.

**`AccountShare` bekommt ein `Level`.** Vorbelegt mit `Write`, und die Wanderung trägt denselben
Wert an allen vorhandenen Zeilen nach — das ist, was ein Benannter bisher konnte. Bewusst *ohne*
Standardwert in der Datenbank: Ein solcher verschluckt eine ausdrückliche `None` (Zahlenwert 0),
und `None` ist hier eine Aussage und kein fehlender Wert.

### Die Freigabelisten (Stufe 5)

Sieben weitere Ressourcenarten lassen sich jetzt einschränken: Versicherung, Fahrzeug, Darlehen,
Depot, Anschaffung, Arbeitsverhältnis, Arztrechnung. Sie bekommen `OwnerUserId` und `Sharing`
(als `SharingMode`, nicht als eigene Aufzählung je Art) und je eine Freigabeliste. Belege
bekommen ihre Liste nach; `DocumentSharing` bleibt bei zwei Werten, denn in der Kaskade steht die
ausdrückliche Freigabe **vor** der Regel für „nur ich“.

**Alles steht auf „Haushalt“, und darum ändert sich nichts.** Der Probelauf gegen eine Kopie der
echten Ablage zeigt es Zeile für Zeile: 24 Versicherungen, 3 Fahrzeuge, 2 Darlehen, 2 Depots, 7
Anschaffungen, 1 Arbeitsverhältnis, 5 Arztrechnungen — alle auf `Household`, keine mit
Eigentümer. Der Filter lässt damit genau dieselben durch wie vorher.

**Die eigentliche Arbeit war nicht die Liste, sondern das, was daran hängt.** Ein Depot auf „nur
ich“, dessen Auszüge, Posten und Geschäfte weiter dastehen, ist keine Einschränkung — es sieht
nur aus wie eine. Sechs Zeilenarten hängen fest an einer der neuen Ressourcen und erben ihre
Sichtbarkeit jetzt: Versicherungsbericht, Arbeitsvereinbarung, Depotauszug samt Posten,
Depotgeschäft, Portfolioposten.

**Drei hängen freiwillig daran**, und dafür kam eine vierte Einordnung dazu:
`AbhaengigWennGesetzt`. Ein Lohnzettel gehört zu einem Arbeitsverhältnis, muss es aber nicht;
steht dort nichts, hängt er an nichts. Fest eingeordnet verschwände jede solche Zeile — das wäre
kein Schutz, sondern ein Verschwinden. Die Bedingung lautet darum „kein Verweis gesetzt **oder**
die Eltern sind sichtbar“. Betroffen: Lohnzettel, Ladezählerstand, Ladeabrechnung.

> Ladestrom hängt dabei am **Fahrzeug** und nicht am Arbeitsverhältnis, obwohl beide Verweise
> dastehen: Was geladen wurde, ist eine Aussage über das Fahrzeug; dass der Arbeitgeber es
> erstattet, steht am Arbeitsverhältnis. Abschnitt 7.2 fragt dasselbe von der anderen Seite und
> bleibt offen.

**`SharingMode` liegt jetzt in sieben Tabellen.** Die Zahlenwerte stehen deshalb ausgeschrieben
da — wer die Reihenfolge ändert, deutet den Bestand um, und niemand bekäme etwas davon mit.
`Household` bleibt die 0, damit eine Spalte, die mit 0 angelegt wird, „der ganze Haushalt“ heißt
und nicht versehentlich eine Sperre.

**Was Stufe 5 ausdrücklich nicht tut:** Sie legt keine einzige Einschränkung an. Alle neun
Freigabelisten sind leer, alle Spalten stehen auf „Haushalt“. Erst wer etwas einträgt, schränkt
ein — und dafür fehlt noch die Bedienung.

**Zwei Stellen, die der Wächter nicht erreicht**, beide benannt in der Prüfung, die beide Listen
gegeneinander hält:

| | |
|---|---|
| `DepotStatementPosition` | liegt zwei Schritte vom Depot entfernt (über den Auszug). Der Lesefilter folgt der Kette, der Wächter schlägt nur einen Schritt nach — **lesen** ist eingeschränkt, **schreiben** nicht |
| die neun Freigabelisten | haushaltsweit sichtbar, beim Schreiben regiert. Dass alle neun gleich stehen, ist Absicht: Eine Entscheidung zu 7.4 soll eine Stelle betreffen und nicht neun |

### Suche, Vorschau, Auswertung (Stufe 6)

Ein Abfragefilter kann richtig stehen und trotzdem wirkungslos sein. Es genügt ein Dienst, der
an ihm vorbeiliest, und eine Liste, die aus einer Tabelle kommt, an der die Einschränkung gar
nicht hängt. Stufe 6 fragt darum nicht mehr das Modell, sondern `DocumentService` und
`ReportService` selbst — mit demselben Aufbau, den die Schnittstelle benutzt.

**Drei Befunde aus 7.5 sind geschlossen**, und sie waren der eigentliche Inhalt von R-3:

| | vorher | jetzt |
|---|---|---|
| `DocumentExtraction` | der aus einem privaten Beleg ausgelesene Betrag, das Datum, die Vertragsnummer standen haushaltsweit da | hängt am Beleg |
| `DocumentLink` | woran ein privater Beleg hängt — Vertrag, Rechnung, Objekt | hängt am Beleg |
| `BankTransfer` | Empfänger, Betrag und Zweck einer Überweisung von einem privaten Konto | hängt am Konto |

Gemessen: **kein einziger** bestehender Test wurde davon rot außer dem, der die Liste des
Wächters gegen die Einordnung hält. Das heißt zweierlei — keine Seite bleibt leer, und das
Verhalten war vorher durch nichts gedeckt. Die Prüfungen dazu kamen deshalb jetzt.

**Die Volltextsuche war nie das Leck.** Sie liest `Document.ContentText`, und der Beleg selbst
ist seit jeher eingeschränkt. Was danebenlag — die ausgelesenen Einzelwerte — war es.

**Was `IgnoreQueryFilters` ruft, steht jetzt namentlich fest.** Ein Aufruf davon hebt die ganze
Einordnung auf; richtig ist das beim Einrichten, in Hintergrunddiensten und im Wächter selbst.
Überall sonst ist es das Ende jeder Einschränkung, und es fällt niemandem auf: Die Abfrage
läuft, sie gibt nur mehr zurück, als sie darf. Eine Prüfung zählt die Vorkommen je Datei im
Quelltext und hält sie gegen eine Liste mit Begründung. Wer eine neue Stelle einbaut, muss sie
eintragen — und dabei sagen, warum sie dazugehört.

**Was offenbleibt:** die beiden übrigen Befunde aus 7.5 (`AccountShare` samt den acht neuen
Freigabelisten → 7.4, und `ReportView`), die KI-Antworten aus R-3 — es gibt bisher keinen
Assistenten, der antwortet — und die Bedienung, mit der sich überhaupt etwas freigeben ließe.

### Die Rechtetafel (die Bedienung)

Nach sechs Stufen stand das Modell und war zur Hälfte unerreichbar. Konten ließen sich freigeben,
Belege auf „nur ich“ stellen — **Modulrechte nicht**. Die Tabelle lag seit Stufe 3 da, der
Wächter las sie seit Stufe 4, das Protokoll schrieb jede Änderung mit, nur anlegen ließ sich
kein Eintrag. Der Knopf „Rechte“ auf dem Benutzerscreen zeigte dafür einen Hinweis an.

Was dazukam, ist wenig, weil fast alles schon dastand:

| | |
|---|---|
| Vertrag | `AccessLevel` und `AppModule` sind aus den Entitäten in `FinanzApp.Shared` gezogen — sie stehen jetzt zwischen Server und Oberfläche, und zwei Aufzählungen desselben Namens wären zwei Wahrheiten |
| Dienst | `PermissionService` — lesen, setzen, herausnehmen. Keine eigene Schranke: die steht im Speichern |
| Endpunkte | zwei, beide hinter `ManageUsers` — wer keine Benutzer verwaltet, hat mit ihren Rechten nichts zu tun, auch nicht lesend |
| Bedienung | die Tafel klappt unter der Mitgliederzeile auf; je Modul fünf Chips — *Rolle*, *Nichts*, *Lesen*, *Ändern*, *Verwalten* |

**Drei Dinge, die die Tafel ausdrücklich sagt, weil sie sonst täuschte:**

*„Rolle“ ist nicht „Nichts“.* Kein Eintrag heißt „frag weiter oben“; `None` heißt „ausdrücklich
nichts“. Stünde nur ein Schalter da, ließe sich ein einmal vergebenes Recht nie zurücknehmen,
sondern nur auf Null stellen — und das sperrte das Modul in dem Moment, in dem jemand es
freigeben will. Herausnehmen **löscht** darum die Zeile.

~~*Fünf Module sind leer.* Wohnen, Steuern, Aufgaben, Auswertungen und System stehen hinter
keiner Ressource.~~ **Seit dem 08.12.2026 sind es drei** — Steuern, Auswertungen, System. Ein
Recht darauf bewirkt nichts, und das steht an der Zeile. Hergeleitet aus
`Zugriffswaechter.Module`, nicht aufgeschrieben: Wer eine Ressource einhängt, braucht nichts
nachzutragen — und genau das ist dann auch passiert.

*Eine Stufe entscheidet über das Ändern.* Siehe Abschnitt 7.6 — was jemand **sieht**, hängt
weiter an der Freigabe der einzelnen Sache.

**Gemessen:** elf neue Prüfungen, einzeln geeicht — elf Fehler eingebaut, jeder für sich, und
jeder macht genau die erwartete Prüfung rot. Zwei Dinge kamen dabei heraus, die ohne Eichung
durchgegangen wären:

**Der Eichlauf selbst maß zuerst nichts.** Er meldete zwölfmal „nichts angeschlagen“ und hatte
keinen einzigen Test ausgeführt — aus drei voneinander unabhängigen Gründen, von denen jeder
für sich wie ein Ergebnis aussah. Der hinterhältigste: Eine zurückgestellte Datei trug ihren
alten Zeitstempel, also hielt MSBuild das Kompilat für aktuell und prüfte einen Stand, den es
im Quelltext längst nicht mehr gab.

**Eine Prüfung sah an der falschen Stelle nach.** `Ein_Zugang_aus_einem_anderen_Haushalt_bleibt_
aussen_vor` hielt im *fremden* Haushalt nach, ob eine Zeile entstanden war. Nimmt man die
Vorprüfung im Dienst heraus, entsteht sie im **eigenen**: Sie trägt den eigenen Haushalt und
nennt einen fremden Zugang, und erst danach fliegt beim Zurücklesen eine Absage. Von außen sah
alles richtig aus — die Absage kam, der Nachbar sah nichts. Die Zeile stand trotzdem da. Es war
der einzige der elf Fehler, den keine Prüfung rot machte.

Die beiden letzten Prüfungen halten keine Leistung fest, sondern die Grenze aus 7.6.

### Die Stufe an einer Kontofreigabe

`AccountShare.Level` lag seit Stufe 4 in der Tabelle, der Wächter setzte sie seit damals durch,
und einstellen ließ sie sich nirgends. **Jede Kontofreigabe hieß damit stillschweigend
*Ändern*:** Wer ein Konto freigab, gab das Buchen mit frei, ohne gefragt zu werden.

Unter den Namenschips steht jetzt je Freigegebenem eine Zeile mit drei Stufen — *lesen*,
*ändern*, *verwalten*. **„Nichts“ steht nicht zur Wahl**, und der Dienst weist es ab: Wer nichts
darf, gehört aus der Liste heraus, und dafür ist der Namenschip darüber da. Eine Zeile, die
„nichts“ sagt, stünde in jeder Aufzählung der Freigaben mit drin und sähe aus wie eine.

Die **Vorbelegung bleibt `Write`**. Das ist kein Versehen, sondern was eine Freigabe bis zum
07.12.2026 bedeutete; eine neue Voreinstellung hätte jede bestehende stillschweigend umgedeutet.

### Der Freigabeschirm (die Bedienung für Stufe 5)

Stufe 5 gab sieben weiteren Sachen Eigentümer und Freigabe — Vertrag, Fahrzeug, Darlehen, Depot,
Anschaffung, Arbeitsverhältnis, Arztrechnung —, und der Beleg kannte „Haushalt“ und „nur ich“
ohne jede namentliche Freigabe. Acht Freigabelisten standen da, und **keine ließ sich füllen
außer über die Datenbank.**

`/freigaben` zeigt sie alle. Je Art eine Überschrift, je Sache eine Zeile mit einem Satz dazu
(„gehört Oliver · verschlossen · 2 benannt“), und wer sie verwaltet, klappt vier Chipreihen auf:
*steht offen*, *gehört*, *dürfen außerdem*, und je Benanntem die Stufe.

| | |
|---|---|
| Vertrag | `FreigabeContracts.cs` in `FinanzApp.Shared` — `Ressourcenart`, `SacheDto`, `ArtDto`. `SharingMode` ist aus den Entitäten in den Vertrag gezogen, wie zuvor `AccessLevel` |
| Schnittstelle | `IGeteilteSache` — Kennung, Eigentümer, Freigabe. Acht Entitäten tragen sie; ohne sie stünden dieselben vier Handgriffe achtmal nebeneinander |
| Dienst | `FreigabeService` — lesen, Sichtbarkeit, Eigentümer, namentliche Freigabe. Keine eigene Rechteschranke: die steht im Speichern |
| Endpunkte | vier unter `/api/freigaben`; lesen darf jeder Angemeldete, ändern verlangt `Write` — und am Ende des Weges verlangt der Wächter `Manage` an der einzelnen Sache |
| Bedienung | `/freigaben`, erreichbar aus den Einstellungen; das Konto bleibt unter *Benutzer & Freigaben* |

**Vier Dinge, die der Schirm ausdrücklich sagt oder verweigert:**

*Es gibt zwei Zustände, nicht drei.* `Named` wäre ein dritter ohne dritte Wirkung: Der
Abfragefilter dieser acht fragt „Haushalt? Eigentümer? benannt?“, und für die letzten beiden
Fälle antwortet er gleich. Der Dienst weist `Named` ab. Wer benannt ist, steht in der
Freigabeliste — dort ist der Unterschied sichtbar und nachprüfbar.

*Eine Sache ohne Eigentümer lässt sich nicht verschließen, und eine verschlossene gibt den
Eigentümer nicht ab.* Beides zusammen ergäbe eine Sache, die niemandem gehört und niemandem
offensteht; gibt es keine namentliche Freigabe, verschwände sie für alle, und niemand könnte sie
zurückholen.

*Der Schalter steht nur da, wo er auch wirkt.* `DarfVerwalten` kommt aus derselben Kaskade, die
der Wächter beim Speichern fragt, und wird in der Oberfläche nicht nachgerechnet. Ein Schalter,
den der Server danach abweist, ist schlimmer als keiner.

*Die Liste schneidet ab und sagt es.* Fünfzig je Art, jüngste zuerst, mit der Gesamtzahl daneben.
Belege gibt es tausende; eine Liste, die stillschweigend abschneidet, wäre bei Rechten das Letzte.

*Ein Handgriff kann die Sache dem Handelnden nehmen.* Wer einen fremden Vertrag auf „nur der
Eigentümer“ stellt, sieht ihn danach selbst nicht mehr — der Abfragefilter fragt Haushalt,
Eigentum und Freigabe, und auf keines davon trifft er noch zu. Das ist erlaubt und richtig; nur
erfahren muss man es. Die Antwort trägt deshalb ein Feld `Sichtbar`, und der Schirm nimmt die
Zeile fort und sagt, warum.

**Eine Lücke fiel dabei auf und wurde zuerst geschlossen.** `Protokoll.Beobachtet` kannte für
`Sharing` und `OwnerUserId` nur Konto und Beleg. Die sieben Sachen aus Stufe 5 standen nicht
darin — ihr Eigentümerwechsel war weder protokolliert noch an `Manage` gebunden, und ein
Mitglied hätte sich einen Vertrag zueignen können, den es nur sehen durfte. Vorher brauchte es
niemand: Einen Eigentümer konnte man nur über die Datenbank umstellen.

### Was Stufe 1 bis 3 gemessen ergaben

| | |
|---|---|
| Prüfungen vorher | 1.670 grün |
| Prüfungen nachher | 1.712 grün (37 neue, keine geänderte) |
| Zählprüfung | dieselben Zahlen vor und nach dem Umbau — die sechs Prüfungen aus `ZaehlpruefungTests` wurden eigens gegen die alte Fassung laufen gelassen |
| Probelauf der Wanderung | gegen eine Kopie der echten Ablage: fünf Zugänge, fünf Personen, keine Abweichung bei Haushalt, Name oder Anlagedatum; von 51 Tabellen änderte außer dem Wanderungsbuch keine ihre Zeilenzahl |
| Eichung der Einordnung | eine Zeile entfernt (`Vehicle`) → 1.125 der 1.688 Prüfungen fielen |
| Eichung der Personenprüfungen | `UserId` pflichtig gemacht → 4 von 5 fielen |
| Eichung der Kaskade | jede der sieben Regeln einzeln entfernt → jede macht genau ihre eigene Prüfung rot, keine andere |
| Probelauf Stufe 3 | gegen eine frische Kopie: `ModulePermissions` angelegt und leer, `People` wie gehabt mit fünf Zeilen, von 51 Tabellen änderte außer dem Wanderungsbuch keine ihre Zeilenzahl |
| Prüfungen nach dem Protokoll | 1.725 grün (50 neue seit Beginn, keine geänderte) |
| Eichung des Protokolls | fünf Zusicherungen einzeln gebrochen; vier machten genau die erwarteten Prüfungen rot, **eine war ungedeckt** |
| Die ungedeckte beim Protokoll | die selbst geöffnete Transaktion. Dafür kam eine Prüfung dazu, die den Fehlschlag erzwingt (Protokolltabelle entfernen) und zeigt: Lässt sich der Eintrag nicht schreiben, unterbleibt die Änderung |
| Prüfungen nach Stufe 4 | 1.744 grün (69 neue seit Beginn, keine gestrichene) |
| Eichung des Wächters | acht Zusicherungen einzeln gebrochen; **sechs** machten sofort die erwarteten Prüfungen rot, **zwei waren ungedeckt** |
| Die zwei ungedeckten | dass Unbekanntes als *nicht* erlaubt gilt, und dass beim Löschen der Urzustand des Fremdschlüssels zählt — sonst hängt man eine Freigabe erst ans eigene Konto und löscht sie dann. Drei Prüfungen kamen dafür dazu; danach ist jede der acht gedeckt |
| Probelauf Stufe 4 | gegen eine frische Kopie der echten Ablage: `AccountShares.Level` angelegt und alle Zeilen auf `Write` nachgetragen — das sind dort derzeit **null** Zeilen, die Nachtragung ist Vorsorge. Von 54 Tabellen änderte außer dem Wanderungsbuch keine ihre Zeilenzahl |
| Befund aus dem Probelauf | `AccountShares` trägt `MonthlyTarget` und `DueDay`; das Protokoll schrieb damit Beträge mit, und der Wächter hätte ein Haushaltssoll dem Verwalten vorbehalten. Behoben, siehe oben |
| Eichung der Protokollfelder | das Soll wieder als Recht eingetragen → beide neuen Prüfungen rot; wieder die ganze Zeile geschrieben → eine rot |
| Prüfungen nach Stufe 5 | 1.752 grün (77 neue seit Beginn, keine gestrichene) |
| Eichung von Stufe 5 | sieben Zusicherungen einzeln gebrochen; **jede** machte genau die erwarteten Prüfungen rot, keine war ungedeckt |
| Prüfungen nach der Bedienung | 1.770 grün (95 neue seit Beginn, keine gestrichene) |
| Eichung der Bedienung | elf Zusicherungen einzeln gebrochen; zehn machten sofort genau die erwartete Prüfung rot, die elfte deckte ein Loch in einer Prüfung auf — nachgebessert, dann auch sie |
| Prüfungen nach Stufe 6 | 1.758 grün (83 neue seit Beginn, keine gestrichene) |
| Eichung von Stufe 6 | sieben Zusicherungen einzeln gebrochen; **jede** machte genau die erwarteten Prüfungen rot |
| Folgen des Schließens | drei Befunde umgehängt → **kein** bestehender Test außer dem Abgleich zwischen Wächter und Einordnung wurde rot |
| Probelauf Stufe 5 | gegen eine frische Kopie der echten Ablage: 51 Tabellen wurden 62, von den alten änderte außer dem Wanderungsbuch keine ihre Zeilenzahl. Alle neuen Freigabelisten leer; 44 Zeilen in den sieben Ressourcen, **alle** auf `Household` und ohne Eigentümer |
| Prüfungen nach der Stufe an der Kontofreigabe | 1.776 grün (fünf neue) |
| Eichung der Stufe | sechs Fehler eingebaut; fünf machten die erwartete Prüfung rot. Der sechste **zu Recht nicht**: Ob das Anlegen einer Zeile für sich ein Recht ändert, entscheidet beim Ändern nicht die ganze Zeile, sondern die Feldliste. Der Fehler, der dort wirklich trifft — die Stufe aus der Feldliste nehmen —, wurde rot |
| Prüfungen nach dem Schließen der Protokolllücke | 1.778 grün (zwei neue) |
| Eichung der Lücke | fünf Fehler eingebaut, **alle fünf** rot — darunter der entfernte deutsche Name „Depot“, den die vorige Fassung jener Prüfung nicht hätte sehen können: Sie erkannte einen fehlenden Namen daran, dass die Benennung den Namen unverändert zurückgab, und „Depot“ heißt auf Deutsch ebenso. Aus dem `switch` wurde darum eine Liste, und die Prüfung fragt sie ab |
| Prüfungen nach dem Freigabeschirm | 1.798 grün (20 neue) |
| Eichung des Freigabeschirms | 21 Fehler eingebaut, **20** rot; 18 der 20 Prüfungen wurden dabei von mindestens einem getroffen. Die beiden übrigen halten fest, was anderswo durchgesetzt wird — der Wächter und der Abfragefilter haben ihre eigene Eichung |
| Probelauf des Schirms | gegen eine Wegwerf-Datenbank mit dem Beispielbestand: 49 Sachen über acht Arten, Freigeben, Stufe heraufsetzen und Verschließen am Bildschirm durchgespielt. Die Protokollzeilen standen danach da, mit Urheber |
| Befund aus dem Probelauf | **Ein Handgriff kann dem Handelnden die Sache nehmen, und die erste Fassung log darüber.** Einen fremden Vertrag zu verschließen schrieb die Änderung — und antwortete dann „Diese Sache gibt es nicht“, weil der Rückblick durch denselben Abfragefilter ging, den die Änderung gerade geschlossen hatte. Auf dem Schirm stand eine Absage und der alte Zustand; in der Datenbank stand der neue. **Keine der 18 Prüfungen sah das**, weil in allen der Angemeldete die Sache hinterher noch sah |
| Nachgebessert | zwei Prüfungen und ein Feld `Sichtbar`; der Rückblick liest einmal durch den Filter und einmal daran vorbei, innerhalb desselben Haushalts. Drei weitere Fehler eingebaut, alle drei rot. Der vierte — den Haushalt aus der zweiten Abfrage nehmen — blieb stumm und ist es noch: Er ist Gürtel neben Hosenträgern, denn vor dem Rückblick hat der gefilterte Zugriff die Sache bereits gefunden |
| Die benannten Stellen am Filter vorbei | von 9 auf 10. Dass es auffiel, war keine Umsicht: `Nur_die_benannten_Stellen_lesen_am_Filter_vorbei` wurde rot und verlangte die Begründung |
| Gespeicherte Auswertungen | 1.798 grün (keine neue Prüfung — vier vorhandene Zahlen kamen dazu). Geeicht mit vier Fehlern: Die Regel zurückzunehmen macht **5** Prüfungen rot, sie verkehrt herum zu schreiben **10** |
| Zwei Proben blieben stumm, und das ist der Beleg | Dem Dienst die Eignerbedingung zu nehmen — beim Auflisten wie beim Löschen — ändert **nichts**. Der Abfragefilter trägt den Schutz jetzt allein; die Bedingungen im Dienst sind seither Gürtel neben Hosenträgern |
| Eine Eins ist kein Name | Beim Eichen fiel auf: Stünde die Bedingung verkehrt herum, sähe jeder genau *eine* Ansicht — die des anderen. `Assert.Single` wäre grün geblieben. Die beiden Zahlen fragen darum nach dem **Namen** |
| Die begründeten Ausnahmen beim Wächter | von zwei auf drei. Dass es auffiel, war keine Umsicht: `Die_beiden_Listen_laufen_nicht_auseinander` wurde rot und verlangte die Begründung — eine gespeicherte Ansicht trägt kein Recht, und eine fremde ist nicht mehr ladbar |
| Freigabelisten umhängen | **geht nicht.** Alle neun auf einmal: Stapelüberlauf. `AccountShare` allein: Stapelüberlauf nach 209 Prüfungen. `DocumentShare` allein: läuft durch, 1.798 Prüfungen, **eine** rot — und das war die Anti-Drift-Prüfung, keine leere Seite. Der Unterschied erklärt den Kreis: Der Beleg fragte seine Liste als einziger nicht |
| Befund daraus | **Der Beleg fragte seine Freigabeliste nicht** — siehe 7.4a. Die Prüfung dazu entstand vor der Behebung und war rot. Geeicht mit vier Fehlern, alle vier rot; drei davon trafen genau diese eine Prüfung, auf drei verschiedenen Wegen |
| Prüfungen danach | 1.799 grün (eine neue) |
| Modulrecht nimmt auch das Sehen | neun Sichtbarkeitsregeln bekamen eine Unterabfrage auf die Modulrechte. 1.801 grün (drei neue) |
| Eichung davon | fünf Fehler eingebaut, **alle fünf** rot — Modul nicht gefragt, Kaskade verdreht, falsche Stufe, falsches Modul, und: wessen Recht |
| Der fünfte war zuerst stumm | `m.UserId == CurrentUserId` wegzunehmen hieße, dass das `Nichts` **einer** Person die Sache **allen** nimmt — und keine Prüfung wurde rot. Jetzt fragt `Ein_Modulrecht_Nichts_nimmt_auch_das_Sehen` eine dritte Hälfte: Die Inhaberin, die kein Recht bekommen hat, sieht weiter |
| Im Bestand nachgesehen | auf einer Kopie, die echte Datei unangetastet: kein einziges Modulrecht vergeben, die Tabelle existiert dort noch nicht. Rückwirkend ändert sich also nichts |
| Versicherungen aus `Finanzen` gelöst | ein eigenes Modul, die Police zieht um. 1.801 grün — **keine neue Prüfung, keine gestrichene**: Zwei vorhandene Zählprüfungen gingen von fünf auf sechs belegte Module, und genau das ist der Nachweis. Der Umzug ist eine Zeile im Wächter; dass er nirgends sonst durchschlägt, sagen die 1.801 |
| Warum erst jetzt | 7.7 stand seit dem Bau von Stufe 5 offen und war verzeihlich, solange ein Modulrecht nur das Ändern nahm. **7.6 hat die Frage dringend gemacht**, nicht neu |
| Zwei Türen, zwei Module | Beim Eichen gemessen und **älter als dieser Umzug**: Nennt der *Lesefilter* ein anderes Modul als der *Wächter*, bleiben alle 1.801 grün. Ein Recht nähme dann das Ändern an der einen Tür und das Sehen an der anderen, und niemand sähe es. `Jede_Ressource_mit_Modul_fragt_das_Modulrecht` fragt seither nicht mehr nur, **ob** ein Modul gefragt wird, sondern **welches** — danach: richtig 1.801 grün, mit dem Fehler eine rot |
| Ladestrom ans Arbeitsverhältnis | 1.803 grün (zwei neue). Die erste Prüfung hat zwei Hälften, und die erste Hälfte ist die wichtigere: Erst wird das **Fahrzeug** verschlossen und nachgezählt, dass alles dasteht. Dass etwas verschwindet, wenn man irgendetwas zudreht, belegt nichts — es belegt erst etwas, wenn das *falsche* Schloss nichts bewirkt |
| Zwei Türen, und nur eine war gemeint | Der Wächter hängte den Ladestrom ebenfalls ans Fahrzeug. **Gesagt hat das eine Prüfung, kein Mensch**: Weil `ChargingRate` mitkam, stand er eingeschränkt sichtbar und ungeprüft beim Schreiben da, und `Die_beiden_Listen_laufen_nicht_auseinander` wurde rot. Ohne den Satz wäre der Umzug halb geblieben, ohne dass es aufgefallen wäre |
| Eichung von 7.2 | fünf Fehler eingebaut, **vier** rot: Ablesung ans Fahrzeug, Abrechnung ans Fahrzeug, Satz wieder haushaltsweit (zwei rot), Verweis pflichtig gemacht. Der fünfte blieb **stumm** |
| Der fünfte: zwei Listen, zwei Sachen | Nur den *Wächter* ans Fahrzeug zurückgehängt und den Lesefilter am Arbeitsverhältnis gelassen: **1.802 grün.** `Die_beiden_Listen_laufen_nicht_auseinander` fragt, *ob* eine Zeilenart in beiden Listen steht, nicht *woran* sie dort hängt. Dafür kam `Beide_Listen_haengen_an_derselben_Sache` dazu: Sie geht die vierzehn regierten Zeilenarten durch, die an einer Sache hängen, und nennt bei einem Treffer beide Seiten mit Namen. Mit dem Fehler: rot |
| Die Prüfung war zuerst selbst falsch | Der erste Versuch verglich den **Wortlaut** der Bedingung und war in beide Richtungen rot: Im `ToString()` steht die Aufzählung als **Zahl**, nie als Name. Gelesen wird das Modul jetzt aus dem Ausdruck, mit abgezogenen `Convert`-Hüllen. Eine Prüfung, die immer rot ist, misst so wenig wie eine, die immer schweigt — welche von beiden man hatte, sagte erst die Eichung |
| Befund aus der Eichung | der Haushaltsfilter an der Namensabfrage war zuerst ungedeckt. Er ist es nicht mehr: Eine Prüfung legt einen Eigentümer aus einem fremden Haushalt an — wie er aus einer Wanderung käme — und verlangt, dass der Schirm schweigt statt zu verraten, wie jemand heißt |

**Zwei Behauptungen wurden dabei berichtigt.** Der Kommentar am gefilterten Index sagte, der
Filter mache die vielen Personen ohne Zugang erst möglich — auf SQLite stimmt das nicht, die
Prüfung blieb ohne ihn grün. Und die Bemerkung an der Einordnungsprüfung sagte „dann gehen alle
Prüfungen rot“; es sind 1.125 von 1.688. Beides steht jetzt gemessen im Quelltext.

---

### Wohnen und Aufgaben waren Schalter ohne Draht

**Am 08.12.2026, beim Schnitt nach Fachmodulen.** Hinter beiden Modulen stand durchaus ein
Inhalt — die Immobilien und die Vorgänge —, er war nur nirgends eingehängt: In der Einordnung
standen beide als `Haushaltsweit`. Die Rechtetafel bot die Schalter an und schrieb ehrlich
daran, dass sie nichts bewirken. Zugedreht änderte sich dann auch nichts.

**Ein eigener Begriff dafür war nicht nötig.** Eine haushaltsweite Sache ist eine Ressource, die
*niemandem* gehört und *allen* offensteht. Setzt man sie so in die Kaskade aus Abschnitt 4 ein,
fallen die Regeln 2 bis 5 durch, und es entscheiden Modulrecht und Rolle — genau das, was
gemeint ist. Im Wächter steht darum `(null, Household, null)` und sonst nichts Neues.

**Mit dem Haus verschwindet jetzt auch, wem es gehört.** `PropertyShare` hing pflichtig am
Objekt und war haushaltsweit sichtbar — dieselbe Form wie die Lücken aus 7.5. Bei zugedrehtem
Wohnen hätte der verborgene Besitz samt Prozentsatz und eingebrachtem Eigenkapital in der
Nebentabelle offen dagestanden.

**Zwei Befunde, die erst der Umbau zutage gefördert hat:**

*Die Forderung am Eigentumsanteil lief ins Leere.* `PropertyShare` steht im Protokoll als Zeile,
die selbst ein Recht ist, und dieselbe Liste verlangt dafür *Verwalten*. Nur fragt der Wächter
zuerst, **wer** über eine Zeile bestimmt — und für den Eigentumsanteil bestimmte niemand. Die
Antwort war leer, die Prüfung wurde übersprungen, bevor die Stufe zur Sprache kam. Wer schreiben
durfte, konnte verschieben, wem das Haus gehört. Die Grenze steht jetzt in zwei Prüfungen: Wer
in der Liste steht, ist ein Recht; wie hoch sein Anteil ist, ist eine Zahl über Eigentum.

*Das Lesen der Vorgänge schreibt.* Die Ableitung läuft vor jeder Liste und legt an, benennt um
und schließt ab. Solange über den Vorgang niemand bestimmte, fiel das nicht auf; unter einem
Modul fragt der Wächter beim Speichern, und für einen Zugang mit *Lesen* ist die Antwort Nein.
Im Demo-Haushalt sitzt ein Steuerbüro mit genau dieser Rolle: Es hätte die Seite als Absage
gesehen, und zwar nicht immer, sondern genau dann, wenn gerade etwas abzuschließen war. Der
Abgleich fragt jetzt vorher — `Hausstufe` beantwortet die Frage ohne eine Zeile zu kennen, denn
für eine haushaltsweite Sache ist sie für jede Zeile dieselbe.

~~**Offen geblieben: Vertrag und Rechnung.**~~ **Am 09.12.2026 entschieden: ein eigenes Modul
*Verträge*, angehängt als zwölftes.** Für die Immobilie heißt das Modul *Wohnen* und für den
Vorgang *Aufgaben*; für einen laufenden Vertrag — Strom, Internet, Wartung — gab es keinen
solchen Namen in der Liste. *Wohnen* wäre falsch gewesen, weil nur ein Teil der Verträge an
einer Immobilie hängt und der Rest an nichts: Der Mobilfunkvertrag wäre mit dem Haus
verschwunden. *Finanzen* hätte sie mit Konto, Darlehen, Depot und Anschaffung unter einen
einzigen Schalter gelegt.

Derselbe Grund wie bei den Versicherungen zwei Tage zuvor, und dieselbe Form: angehängt, nie
eingeschoben, denn die Zahlenwerte liegen in der Datenbank.

**Die Rechnung steht mit dort.** Sie ist das, was ein Vertrag in Rechnung stellt, und die
Händlerrechnung ohne Vertrag ist dieselbe Art Papier. Sie an ein anderes Modul zu hängen hieße,
den offenen Posten von dem zu trennen, aus dem er stammt.

**Mit dem Vertrag verschwinden seine Kennzahlen.** `ContractFact` — Grundpreis, Arbeitspreis —
hängt pflichtig am Vertrag und war haushaltsweit sichtbar. Dieselbe Form wie bei den
Eigentumsanteilen am Tag zuvor: Die Konditionen eines verborgenen Vertrags hätten in der
Nebentabelle offen dagestanden.

**Ein Name, der im Quelltext nicht geht.** Ein C#-Bezeichner trägt kein Ä. Die Aufzählung heißt
deshalb `Vertraege`, und `Berechtigungsnamen.Name` nennt genau diesen einen Fall beim richtigen
Namen — die Stelle dafür stand schon da und war bis dahin leer. Der Auffangfall nennt weiter den
Bezeichner: Ein neues Modul steht dann sichtbar und etwas kantig da, statt still falsch
beschriftet zu sein.

**Damit ist der Schnitt nach Fachmodulen vollständig.** Drei Module bleiben leer — Steuern,
Auswertungen, System —, und hinter allen dreien steht heute wirklich nichts. Steuern bekommt
mit Schritt 8 einen Inhalt.

## 10. Was jetzt entschieden werden muss

**7.1 ist am 07.12.2026 entschieden**, **7.2, 7.4a, 7.5 (teilweise), 7.6 und 7.7 am
08.12.2026** (siehe jeweils dort). Offen bleiben **7.3** und die Hauptfrage von **7.4**; beide
lassen sich während der Umsetzung klären.

**Freigabe nach Abschnitt 15 des Auftrags: am 07.12.2026 erteilt für die Stufen 1 und 2.** Beide
ändern nichts am Verhalten; der Nachweis ist mechanisch (Prüfungen grün, Zählung unverändert).
Ab Stufe 3 ist erneut freizugeben.
