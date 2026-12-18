# Befund: Die Übernahme

*Erster Teil des Domänenschnitts, 18.12.2026. Ein Befund, keine Änderung — die
Entscheidungen am Ende sind offen.*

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

**Drittens: die Reichweite ist klein.** Die Bibliothek kennt **116 Belegarten**. Davon
haben **acht** ein Ziel:

    statusreport-lv · statusreport-fonds-lv · statusreport-riester
    quartalsaufstellung · gehaltsabrechnung
    stromvertrag-zusammenfassung · stromvertrag · stromrechnung

Die übrigen 108 Arten können gelesen werden, aber ihre Werte gehen nirgendwohin. Das ist
nicht zwingend falsch — nicht jeder Beleg trägt etwas, das in ein Objekt gehört. Es
verschiebt aber die Frage: Ist die Übernahme ein Sonderweg für wenige Arten, oder der
Normalweg, der bei den meisten nur noch nicht angelegt ist?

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
Eine Regel für alle vier, statt vier. Denkbar: immer fragen (wie heute beim Depot); oder
immer annehmen und den verdrängten Stand sichtbar behalten; oder immer verweigern, aber
überall mit einem Weg zum Ersetzen. Stummes Überschreiben sollte in keiner Fassung
übrigbleiben.

**E2 — Soll ein Beleg einen anderen korrigieren können?**
Ohne das bleibt bei zwei Belegen zu einem Monat die Reihenfolge entscheidend, und der
Zusammenhang steht nirgends. Mit dem Begriff wird das Modell größer.

**E3 — Ist die Übernahme Sonderweg oder Normalweg?**
Davon hängt ab, ob sich der Aufwand einer gemeinsamen Regel lohnt — und ob die übrigen
Belegarten Ziele bekommen sollen.

*Nichts davon ist entschieden. Dieser Befund beschreibt nur, was ist.*
