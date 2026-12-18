# Befund: Die Übernahme

*Erster Teil des Domänenschnitts, 18.12.2026. Ein Befund, keine Änderung. E1 und E2
sind inzwischen entschieden und stehen unten; E3 ist offen.*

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

**Drittens: „Belegart" ist in Wahrheit zwei Begriffe.** Die Bibliothek kennt **acht**
Arten, und alle acht haben ein Ziel — es gibt keinen Rückstand an Arten, denen eines
fehlt:

    statusreport-lv · statusreport-fonds-lv · statusreport-riester
    quartalsaufstellung · gehaltsabrechnung
    stromvertrag-zusammenfassung · stromvertrag · stromrechnung

Daneben stehen aber Arten, die **nicht** in der Bibliothek liegen, sondern als einzelne
Konstanten an ihrem eigenen Weg (`ImportContracts`, `PolicyValueContracts`). Ein Beleg mit
einer davon **sieht erkannt aus** — die Übernahme sucht ihn in der Bibliothek, findet ihn
nicht und antwortet: „Für dieses Dokument ist kein Typ erkannt worden."

*Erkannt* und *übernehmbar* sind also zwei verschiedene Eigenschaften, und nichts im Modell
sagt das. Ein Beleg kann die eine haben und die andere nicht, ohne dass es irgendwo
auffällt — dieselbe Form von Schaden wie oben: Es gab nichts, womit der Widerspruch hätte
brechen können.

## Was nicht zu beanstanden ist

Damit der Befund nicht nur Mängel zählt — drei Dinge sind quer durch alle vier Wege
einheitlich und gut:

- **Am Objekt selbst wird nur ergänzt, nie überschrieben.** Was ein Mensch gepflegt hat,
  weiß er besser als ein Leseergebnis (`vertrag.MaturesOn ??= ablauf`).
- **Kein Wert ohne Stichtag.** Ein Jahresstand ohne Datum sähe im Vermögen aus wie ein
  Tageskurs.
- **Nachlauf überall gleich:** verknüpfen, neu ablegen, den Scaneingang schließen.

Die Uneinigkeit betrifft genau eine Stelle — und die ist dafür die gefährlichste.

## Offene Entscheidungen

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

**E3 — offen, und anders als zuerst gestellt.**
Die erste Fassung dieses Befunds fragte, ob die Übernahme Sonderweg oder Normalweg sei, und
stützte sich dabei auf „116 Belegarten, davon acht mit Ziel". Diese Zahl war falsch: Es
sind **acht Arten insgesamt**, alle acht mit Ziel. Es gibt keinen Rückstand an zielfreien
Arten, und damit auch nicht die Frage, ob sie Ziele bekommen sollen.

Was die Messung stattdessen zeigt, steht oben unter *Drittens*: Es gibt Belegarten außerhalb
der Bibliothek, und ein Beleg mit einer davon sieht erkannt aus, ohne übernehmbar zu sein.
Die dritte Frage lautet deshalb: **Ist „Belegart" ein Begriff oder zwei?**
