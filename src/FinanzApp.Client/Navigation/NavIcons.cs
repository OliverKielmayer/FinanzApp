namespace FinanzApp.Client.Navigation;

/// <summary>
/// Das Sinnbild zu jedem Bereich — als Strichzeichnung in einem Raster von 24 mal 24.
/// </summary>
/// <remarks>
/// <para><b>Warum selbst gezeichnet.</b> Eine Symbolbibliothek waere ein weiterer Bezug nach
/// draussen, mit eigener Lizenz und eigener Version — genau das, was bei den Schriften
/// abgeschafft wurde. Dreiundzwanzig Striche sind weniger Aufwand als ein Paket, das
/// gepflegt werden will.</para>
/// <para><b>Warum ohne Farbe.</b> Jede Zeichnung zeichnet in <c>currentColor</c>. Dadurch
/// folgt sie der Schrift daneben: grau, solange die Zeile ruht, im Akzent, sobald sie
/// gilt — und sie wechselt den Farbton mit, ohne hier eine einzige Farbe zu nennen.</para>
/// <para><b>Warum nach Route und nicht nach Titel.</b> Der Titel ist Anzeigetext und darf
/// sich aendern, ohne dass ein Sinnbild verschwindet. Die Route ist der Schluessel, unter dem
/// der Bildschirm ohnehin schon gefuehrt wird.</para>
/// </remarks>
public static class NavIcons
{
    /// <summary>Die Zeichnung je Route — der Inhalt des <c>svg</c>-Elements.</summary>
    public static IReadOnlyDictionary<string, string> Alle { get; }
        = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // ── Alltag ──────────────────────────────────────────────────────────────
            // Anzeige mit Zeiger: alles auf einen Blick. Erst stand hier das Haus -- bis
            // am Bildschirm auffiel, dass der Schluessel bei „Wohnen & Immobilien" eine
            // Lupe war. Ein Kreis mit einem Strich daran heisst „Suchen", und die zwei
            // Zaehne, die das haetten verhindern sollen, waren bei siebzehn Pixeln knapp
            // zwei breit. Also hat „Wohnen" das Haus bekommen -- dort stimmt es ohnehin
            // besser -- und die Uebersicht etwas Eigenes.
            ["/"] = """
                <path d="M4 17a8 8 0 0 1 16 0"/>
                <path d="m12 17 4.5-4"/>
                <circle cx="12" cy="17" r="1.25"/>
                """,

            // Klemmbrett mit Haken: etwas liegt an und wird abgehakt.
            ["/vorgaenge"] = """
                <path d="M9 4.5H7.5A1.5 1.5 0 0 0 6 6v13a1.5 1.5 0 0 0 1.5 1.5h9A1.5 1.5 0 0 0 18 19V6a1.5 1.5 0 0 0-1.5-1.5H15"/>
                <path d="M9.75 3h4.5a.75.75 0 0 1 .75.75V6H9V3.75A.75.75 0 0 1 9.75 3z"/>
                <path d="m9.25 13 2 2 3.5-3.5"/>
                """,

            ["/kalender"] = """
                <path d="M5 6.5h14A1.5 1.5 0 0 1 20.5 8v11a1.5 1.5 0 0 1-1.5 1.5H5A1.5 1.5 0 0 1 3.5 19V8A1.5 1.5 0 0 1 5 6.5z"/>
                <path d="M3.5 11h17"/>
                <path d="M8 4v4"/>
                <path d="M16 4v4"/>
                """,

            // ── Posteingang ─────────────────────────────────────────────────────────
            // Ablagekorb mit Pfeil hinein: was hereinkommt, nicht was hinausgeht.
            ["/scaneingang"] = """
                <path d="M12 3.5v7"/>
                <path d="m8.75 7.5 3.25 3 3.25-3"/>
                <path d="M3.5 13.5H8l1.2 2.2h5.6l1.2-2.2h4.5V19a1.5 1.5 0 0 1-1.5 1.5H5A1.5 1.5 0 0 1 3.5 19z"/>
                """,

            // Umschlag. Das einzige Sinnbild der Leiste, das eine Sache abbildet statt
            // einer Handlung -- hier geht es auch um eine: das Postfach selbst.
            ["/postfach"] = """
                <path d="M4 5.5h16A1.5 1.5 0 0 1 21.5 7v10a1.5 1.5 0 0 1-1.5 1.5H4A1.5 1.5 0 0 1 2.5 17V7A1.5 1.5 0 0 1 4 5.5z"/>
                <path d="m3 7 9 6 9-6"/>
                """,

            // Vier Ecken und eine Linie: der Rahmen, in den man den Beleg legt.
            ["/scannen"] = """
                <path d="M4 9V6a2 2 0 0 1 2-2h3"/>
                <path d="M15 4h3a2 2 0 0 1 2 2v3"/>
                <path d="M20 15v3a2 2 0 0 1-2 2h-3"/>
                <path d="M9 20H6a2 2 0 0 1-2-2v-3"/>
                <path d="M4.5 12h15"/>
                """,

            ["/dokumente"] = """
                <path d="M14 3.5H7.5A1.5 1.5 0 0 0 6 5v14a1.5 1.5 0 0 0 1.5 1.5h9a1.5 1.5 0 0 0 1.5-1.5V7.5z"/>
                <path d="M14 3.5V7a.5.5 0 0 0 .5.5H18"/>
                <path d="M9 12.5h6"/>
                <path d="M9 16h4"/>
                """,

            // ── Finanzen ────────────────────────────────────────────────────────────
            // Gestapelte Muenzen: was zusammengekommen ist. Bewusst kein Tresor und
            // keine Karte -- beides waere bei siebzehn Pixeln kaum vom Kaestchen bei
            // "Konten & Buchungen" zu unterscheiden.
            ["/vermoegen"] = """
                <path d="M19 7a7 3 0 0 1-14 0 7 3 0 0 1 14 0"/>
                <path d="M5 7v4c0 1.66 3.13 3 7 3s7-1.34 7-3V7"/>
                <path d="M5 11v4c0 1.66 3.13 3 7 3s7-1.34 7-3v-4"/>
                """,

            ["/konten"] = """
                <path d="M3 6.5h18a.5.5 0 0 1 .5.5v10a.5.5 0 0 1-.5.5H3a.5.5 0 0 1-.5-.5V7a.5.5 0 0 1 .5-.5z"/>
                <circle cx="12" cy="12" r="2.75"/>
                """,

            // Steigende Linie: das Depot wird am Verlauf gelesen, nicht am Bestand.
            ["/depot"] = """
                <path d="m3.5 16.5 5.5-5.5 3.5 3.5L20 7"/>
                <path d="M15 7h5v5"/>
                """,

            // Austrieb: was jetzt eingezahlt wird, steht spaeter da. Die Blaetter sind
            // groesser als beim ersten Entwurf -- der war bei siebzehn Pixeln ein Strich
            // mit zwei Haerchen.
            ["/vorsorge"] = """
                <path d="M12 20.5v-7.5"/>
                <path d="M12 13.5C12 9.3 8.9 6.2 4.7 6.2c0 4.2 3.1 7.3 7.3 7.3z"/>
                <path d="M12 12c0-3.4 2.4-5.8 5.8-5.8 0 3.4-2.4 5.8-5.8 5.8z"/>
                """,

            ["/darlehen"] = """
                <path d="m3 9 9-5 9 5"/>
                <path d="M7 10v8"/>
                <path d="M12 10v8"/>
                <path d="M17 10v8"/>
                <path d="M3.5 20.5h17"/>
                """,

            // Pfeil in eine Klammer: etwas von aussen wird hereingenommen.
            ["/import"] = """
                <path d="M14 3.5h4.5A1.5 1.5 0 0 1 20 5v14a1.5 1.5 0 0 1-1.5 1.5H14"/>
                <path d="M3.5 12h10"/>
                <path d="m10 8.5 3.5 3.5-3.5 3.5"/>
                """,

            // Ring mit Schnitt: ein Ganzes, in Teile aufgeteilt.
            ["/budgets"] = """
                <circle cx="12" cy="12" r="8.5"/>
                <circle cx="12" cy="12" r="3.5"/>
                <path d="M12 3.5v5"/>
                """,

            ["/liquiditaet"] = """
                <path d="M12 3.5C12 3.5 18 10 18 14a6 6 0 0 1-12 0c0-4 6-10.5 6-10.5z"/>
                """,

            ["/auswertungen"] = """
                <path d="M4 20.5h16"/>
                <path d="M7.5 20.5v-6"/>
                <path d="M12 20.5v-11"/>
                <path d="M16.5 20.5v-8"/>
                """,

            ["/arbeit"] = """
                <path d="M4.5 8.5h15A1.5 1.5 0 0 1 21 10v8.5a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 18.5V10a1.5 1.5 0 0 1 1.5-1.5z"/>
                <path d="M9 8.5V6a1.5 1.5 0 0 1 1.5-1.5h3A1.5 1.5 0 0 1 15 6v2.5"/>
                <path d="M3 13h18"/>
                """,

            // ── Absicherung ─────────────────────────────────────────────────────────
            ["/absicherung"] = """
                <path d="M12 3.5 4.5 6.5v5.5c0 4.5 3 7.5 7.5 9 4.5-1.5 7.5-4.5 7.5-9V6.5z"/>
                """,

            ["/gesundheit"] = """
                <path d="M12 20.5C12 20.5 3.5 15.5 3.5 10A4.5 4.5 0 0 1 12 8a4.5 4.5 0 0 1 8.5 2c0 5.5-8.5 10.5-8.5 10.5z"/>
                """,

            // ── Objekte ─────────────────────────────────────────────────────────────
            ["/bestand"] = """
                <path d="m12 3.5 8.5 4.5v8L12 20.5 3.5 16V8z"/>
                <path d="m3.5 8 8.5 4.5L20.5 8"/>
                <path d="M12 12.5v8"/>
                """,

            ["/wohnen"] = """
                <path d="M4 10.5 12 4l8 6.5V19a1.5 1.5 0 0 1-1.5 1.5h-13A1.5 1.5 0 0 1 4 19z"/>
                <path d="M9.5 20.5V14h5v6.5"/>
                """,

            ["/fahrzeuge"] = """
                <path d="M3 15.5v-2.7l2-4.4A1.5 1.5 0 0 1 6.4 7.5h11.2a1.5 1.5 0 0 1 1.4.9l2 4.4v2.7a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1z"/>
                <path d="M3.2 12.8h17.6"/>
                <circle cx="7" cy="16.5" r="1.5"/>
                <circle cx="17" cy="16.5" r="1.5"/>
                """,

            ["/anschaffungen"] = """
                <path d="M11.3 3.5H19A1.5 1.5 0 0 1 20.5 5v7.7a1.5 1.5 0 0 1-.44 1.06l-7.3 7.3a1.5 1.5 0 0 1-2.12 0l-7.7-7.7a1.5 1.5 0 0 1 0-2.12l7.3-7.3A1.5 1.5 0 0 1 11.3 3.5z"/>
                <circle cx="16" cy="8" r="1.5"/>
                """,

            // ── System ──────────────────────────────────────────────────────────────
            // Schieberegler statt Zahnrad: ein Zahnrad braucht Zaehne, und Zaehne von
            // zwei Pixel werden beim Verkleinern zu Matsch.
            ["/einstellungen"] = """
                <path d="M4 8.5h9"/>
                <path d="M18 8.5h2"/>
                <circle cx="15.5" cy="8.5" r="2.5"/>
                <path d="M4 15.5h3"/>
                <path d="M12 15.5h8"/>
                <circle cx="9.5" cy="15.5" r="2.5"/>
                """,

            // ── Die Zelle, die kein Bildschirm ist ──────────────────────────────────
            ["#bereiche"] = """
                <path d="M4.5 4.5h5a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1z"/>
                <path d="M14.5 4.5h5a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1z"/>
                <path d="M4.5 13.5h5a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1z"/>
                <path d="M14.5 13.5h5a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1z"/>
                """,
        };

    /// <summary>Die Zeichnung zu einer Route, oder <c>null</c>, wenn es keine gibt.</summary>
    public static string? Fuer(string route)
        => Alle.TryGetValue(route, out var zeichnung) ? zeichnung : null;
}
