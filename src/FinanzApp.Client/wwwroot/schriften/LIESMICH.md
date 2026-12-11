# Barlow — mitgeliefert statt geladen

Die Anwendung holte ihre Schriften bis zum 11.12.2026 bei jedem Start von
`fonts.googleapis.com`. Das hatte zwei Folgen: Ohne Internet startete sie mit der
System-Schrift, und jeder Aufruf erzählte Google davon — auch der vom Handy aus dem
Wohnzimmer.

## Was hier liegt

| Datei | Schnitt | wofür |
|---|---|---|
| `barlow-400-*.woff2` | Barlow, Gewicht 400 | Fließtext — der weitaus größte Teil |
| `barlow-700-*.woff2` | Barlow, Gewicht 700 | Hervorhebungen; **auch das Gewicht 600** |
| `barlow-condensed-600-*.woff2` | Barlow Condensed, 600 | Überschriften und Beschriftungen |

Je Schnitt zwei Dateien: `latin` und `latin-ext`. Welche der Browser lädt, entscheidet der
`unicode-range` in `industry.css` — für deutschen Text in aller Regel nur `latin`.

## Warum kein echtes Gewicht 600

Die Oberfläche setzt an 75 Stellen `font-weight: 600`, aber der frühere Import holte Barlow nur
in 400, 500 und 700. Der Browser nahm für 600 den nächsthöheren vorhandenen Schnitt, also 700 —
seit jeher. Ein echtes 600 mitzuliefern hieße, dass diese 75 Stellen auf einmal dünner stünden.
Das Selbstausliefern soll nichts am Aussehen ändern, deshalb bleibt es bei 400 und 700.

Umgekehrt fehlen hier Barlow 500 und Barlow Condensed 400: Beide wurden geladen und nirgends
benutzt. Nachgemessen am laufenden Programm, nicht aus dem Quelltext geschlossen.

## Woher und unter welcher Lizenz

Barlow von Jeremy Tribby, SIL Open Font License 1.1 — der volle Text steht in `OFL.txt`.
Die `.woff2`-Dateien sind die Teilmengen, die `fonts.gstatic.com` ausliefert (Fassung v13),
einmal geholt und hier abgelegt. Die Lizenz erlaubt das Weitergeben ausdrücklich; sie verlangt,
dass dieser Lizenztext mitgeht und die Schrift nicht unter ihrem Namen verändert wird.

Zum Erneuern: dieselben Dateien bei Google holen, hier ersetzen, Dateinamen beibehalten.
