# Befund: Die Übernahme

*Erster Teil des Domänenschnitts, 18.12.2026. Ein Befund, keine Änderung. E1 und E2 sind
entschieden und stehen unten. E3 gab es am Ende nicht — die Nachmessung hat sie aufgelöst,
und wie, steht dort.*

## Die Frage

Auf dem Schirm steht ein Knopf: **„Werte übernehmen"**. Eine Beschriftung, ein
Versprechen. Dahinter liegen vier getrennt gewachsene Verfahren, und welches läuft, hängt
daran, welche Zielart die Leseregel des Belegs zufällig nennt.

Das fällt nicht auf, solange nichts kollidiert. Es fällt auf, sobald ein zweiter Beleg
dieselbe Stelle beansprucht — und genau das ist der Normalfall, nicht die Ausnahme:
Nachberechnungen, korrigierte Aufstellungen, ein Schreiben, das man zweimal bekommen hat.

## Was tatsächlich passiert

Alle vier Ziele schreiben in eine **Reihe, die nach einem Datum geordnet ist**. Nur
darüber, was ein zweiter Beleg auf demselben Punkt bewirkt, sind sie sich uneinig:

| Ziel | Reihe | Schlüssel | Zweiter Beleg auf denselben Punkt |
|---|---|---|---|
| Versicherung | `PolicyReports` | Vertrag + Stichtag | **überschreibt stumm** |
| Vertrag | `ContractFacts` | Vertrag + Kennzahl + gültig ab | **überschreibt stumm** |
| Depot | `DepotStatements` | Depot + Stichtag | **verweigert** — mit Weg zum Ersetzen |
| Gehalt | `Payslips` | Stelle + Monat | **verweigert** — ohne jeden Weg zum Ersetzen |

Vier Antworten auf eine Frage. Keine davon ist für sich falsch; jede hat ihren Grund im
Kommentar daneben. Nur hat die Frage nie jemand im Ganzen gestellt.

### Beide Enden tun weh

**Stummes Überschreiben verliert Daten, ohne es zu sagen.** Am 18.12.2026 trug ein
Stromvertrag zwei Zählernummern im Text — die alte, auf dem Papier maskiert, und die neue.
Die Leseregel nahm die erste. Eine Übernahme hätte die richtige Nummer am selben
Gültigkeitstag ersetzt, lautlos, mit einer Erfolgsmeldung. Aufgehalten hat das kein
Programmteil, sondern ein Mensch, der vorher nachgesehen hat.

**Verweigern macht die Reihenfolge zum Schicksal.** Für denselben Monat lagen zwei
Gehaltsbelege vor: die reguläre Abrechnung und eine Nachberechnung dazu. Übernommen wurde,
welche zuerst drankam. Die andere lässt sich nicht mehr übernehmen — und, schwerwiegender,
ihr Verhältnis zur ersten lässt sich nirgends hinschreiben.

## Was dem Modell fehlt

**Erstens: den Begriff „Übernahme" gibt es nicht.** Es gibt vier Methoden mit ähnlichen
Namen. Darum konnten sie auseinanderlaufen, ohne dass ein Widerspruch entstand — es gab
nichts, womit sie hätten brechen können.

**Zweitens: ein Beleg kann keinen anderen korrigieren.** Im Datenmodell steht nichts
dergleichen; eine Suche nach *ersetzt*, *korrigiert*, *Nachberechnung* findet keine Zeile.
Dabei ist das keine Randerscheinung — Nachberechnungen sind in der Lohnabrechnung
gewöhnlich, und auf dem Papier stehen sie sogar als solche da („1. NB").

**Drittens — und hier lag ich zweimal falsch.** Vollständig ausgezählt: Vier Stellen im
Quelltext schreiben eine Belegart, zwei davon aus der Bibliothek, zwei aus eigenen
Konstanten (Kontoauszug, Vermögensübersicht). Die Ablage trägt genau diese zehn Werte und
keinen elften. Es gibt also acht Arten in der Bibliothek, alle acht mit Ziel, und zwei
daneben.

Mein erster Schluss daraus war, ein Beleg mit einer der beiden sehe erkannt aus, ohne
übernehmbar zu sein, und nichts im Modell sage das. **Das stimmt nicht.** `ScanReview` sagt
es, an einer einzigen Stelle, und begründet dort auch, warum es eine ist: „Werte
übernehmen" über einem Kontoauszug wäre falsch, weil aus ihm Buchungen werden und keine
Werte — und zwei Stellen, die das je für sich entscheiden, laufen auseinander, sobald eine
Art dazukommt.

Drei Fragen stehen dort beisammen: wohin der Knopf führt, wie er heißt, und ob sich der
Beleg noch einmal lesen lässt. Jede Oberfläche holt die Antwort von dort. Gegenprobe in der
echten Ablage: Kein Beleg dieser beiden Arten hat offene Lesewerte, und kein einziger
Vorgang zeigt auf einen. Der Fall, den ich beschrieben hatte, tritt nicht ein.

## Was nicht zu beanstanden ist

Damit der Befund nicht nur Mängel zählt — drei Dinge sind quer durch alle vier Wege
einheitlich und gut:

- **Am Objekt selbst wird nur ergänzt, nie überschrieben.** Was ein Mensch gepflegt hat,
  weiß er besser als ein Leseergebnis (`vertrag.MaturesOn ??= ablauf`).
- **Kein Wert ohne Stichtag.** Ein Jahresstand ohne Datum sähe im Vermögen aus wie ein
  Tageskurs.
- **Nachlauf überall gleich:** verknüpfen, neu ablegen, den Scaneingang schließen.

Die Uneinigkeit betrifft genau eine Stelle — und die ist dafür die gefährlichste.

## Die Entscheidungen

**E1 — Was gilt, wenn zwei Belege denselben Punkt einer Reihe belegen?**
**Entschieden am 18.12.2026: einmal fragen, mit Liste.** Die Übernahme hält an und zeigt in
einem Schirm, welche Punkte schon belegt sind und womit — eine Frage je Beleg, nicht je
Kennzahl. Dann entscheidet der Mensch: ersetzen oder stehen lassen. Begründung: Die beiden
anderen Fassungen entscheiden selbst, die eine zugunsten des neuen Belegs, die andere
zugunsten des alten; damit läge die Entscheidung bei der Reihenfolge statt beim Menschen.
Der Schirm erscheint **nur bei Kollision** — ein sauberer Beleg läuft durch wie bisher,
sonst klickt ihn nach dem dritten Mal niemand mehr aufmerksam weg.

**E2 — Soll ein Beleg einen anderen korrigieren können?**
**Entschieden am 18.12.2026: ja, als Rolle an der Verknüpfung, gesetzt aus dem Schirm von
E1.** `LinkTargetType.Document` gibt es schon, aber die Verknüpfung trägt keine Art — mehr
als „hängt zusammen" lässt sich heute nicht sagen, und in der echten Ablage steht keine
einzige. Sie bekommt deshalb eine Rolle. Der Ort zum Eintragen ist der Kollisionsschirm:
genau der Augenblick, in dem ohnehin über das Verhältnis zweier Belege nachgedacht wird.
Eine Verknüpfung, die man eigens anlegen müsste, legt niemand an.

Ausdrücklich **nicht** beschlossen: das automatische Erkennen an „1. NB", „Korrektur",
„Storno". Eine Regel, die an einer Formulierung hängt, bricht beim ersten Absender, der es
anders schreibt. Als Vorschlag im Schirm wäre es später denkbar; als Automatik nicht.

**E3 — beantwortet, aber nicht vom Nutzer.**
Die Frage hieß zuerst „Sonderweg oder Normalweg?" und stützte sich auf „116 Belegarten,
davon acht mit Ziel". Die Zahl war falsch gezählt — der Ausdruck traf Feldschlüssel. Dann
hieß sie „Ist Belegart ein Begriff oder zwei?" und stützte sich auf einen Mangel, den ich
nicht nachgeprüft hatte. Beide Male stand die Antwort schon im Quelltext: zwei Begriffe,
bewusst getrennt, mit `ScanReview` als der einen Stelle, die den Unterschied kennt.

Es bleibt keine dritte Entscheidung. Dieser Befund trägt zwei.

**Was daraus zu lernen ist, gehört in den Befund und nicht nur in ein Gedächtnis:** Beide
Fehlgriffe hatten dieselbe Ursache — gesucht wurde nach dem, was fehlen sollte, statt
gelesen, was dasteht. Ein `grep` nach einem Mangel findet ihn fast immer. Die Gegenprobe
kostete danach jeweils zwei Minuten: einmal die Arten über die Daten auszählen statt über
den Quelltext, einmal nachsehen, wer die Weiche schon stellt. Vor jedem „das Modell kann
das nicht" steht künftig die Frage, welche Stelle es könnte — und ein Blick dorthin.
