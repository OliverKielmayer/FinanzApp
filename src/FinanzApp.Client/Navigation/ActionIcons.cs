namespace FinanzApp.Client.Navigation;

/// <summary>
/// Das Sinnbild zu einer Handlung oder einem Begriff — als Strichzeichnung im Raster 24 × 24.
/// </summary>
/// <remarks>
/// <para><b>Warum neben <see cref="NavIcons"/> und nicht darin.</b> Jenes Verzeichnis ist nach
/// Route geschlüsselt und beantwortet die Frage „wohin führt diese Zeile". Hier geht es um
/// „was tut dieser Knopf" und „worum geht es in diesem Feld". Zwei Fragen, zwei Schlüssel:
/// Ein Verzeichnis, in dem <c>/dokumente</c> neben <c>ablegen</c> steht, wäre ein Verzeichnis,
/// aus dem niemand mehr das Richtige holt.</para>
/// <para><b>Warum deutsche Schlüssel.</b> Sie stehen im Quelltext direkt neben der
/// Beschriftung, die sie begleiten. <c>Fuer("ablegen")</c> neben dem Wort „Ablegen" ist auf
/// einen Blick zu prüfen; <c>Fuer("file")</c> daneben wäre es nicht.</para>
/// <para><b>Was eine Zeichnung aushalten muss.</b> Sie erscheint bei 16 bis 20 Pixeln. Was
/// dort zu Matsch wird, ist falsch gezeichnet, auch wenn es groß gut aussieht — ein Schlüssel
/// mit zwei Zähnen wurde so einmal zur Lupe. Darum: wenige Striche, nichts unter zwei Pixeln
/// Abstand, und jede Zeichnung einmal groß <i>und</i> klein angesehen.</para>
/// <para><b>Ohne Farbe.</b> Wie bei den Bereichen zeichnet jede in <c>currentColor</c> und
/// folgt damit der Schrift daneben — und dem einstellbaren Farbton, ohne ihn zu nennen.</para>
/// </remarks>
public static class ActionIcons
{
    /// <summary>Die Zeichnung je Begriff — der Inhalt des <c>svg</c>-Elements.</summary>
    public static IReadOnlyDictionary<string, string> Alle { get; }
        = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // ── Was ein Beleg bekommt ───────────────────────────────────────────────
            // Anhaenger mit Loch: die Art, die einem Beleg angeheftet wird.
            ["typ"] = """
                <path d="M11.4 3.5H19a1.5 1.5 0 0 1 1.5 1.5v7.6a1.5 1.5 0 0 1-.44 1.06l-6.9 6.9a1.5 1.5 0 0 1-2.12 0l-7.1-7.1a1.5 1.5 0 0 1 0-2.12l6.9-6.9A1.5 1.5 0 0 1 11.4 3.5z"/>
                <circle cx="16" cy="8" r="1.4"/>
                """,

            // Haengemappe: das Fach in der Ablage.
            ["fach"] = """
                <path d="M3.5 7.5h6l1.8 2.2H20a1.5 1.5 0 0 1 1.5 1.5v7.3a1.5 1.5 0 0 1-1.5 1.5H4a1.5 1.5 0 0 1-1.5-1.5V9a1.5 1.5 0 0 1 1.5-1.5z"/>
                <path d="M2.5 13.5h19"/>
                """,

            // Zwei Glieder einer Kette: der Beleg haengt an einem Objekt.
            ["objekt"] = """
                <path d="M10 14a3.5 3.5 0 0 0 5 0l2.5-2.5a3.5 3.5 0 0 0-5-5L11 8"/>
                <path d="M14 10a3.5 3.5 0 0 0-5 0l-2.5 2.5a3.5 3.5 0 0 0 5 5L13 16"/>
                """,

            // ── Was man mit ihm tut ─────────────────────────────────────────────────
            // Archivkasten mit Deckel. Erst stand hier ein Pfeil in eine Schale -- bis die
            // Ansicht bei sechzehn Pixeln zeigte, dass das in jeder Anwendung
            // „Herunterladen" heisst. Ein Kasten, in den man etwas legt, heisst Ablegen.
            ["ablegen"] = """
                <path d="M3.5 5.5h17a1 1 0 0 1 1 1v2.5a1 1 0 0 1-1 1h-17a1 1 0 0 1-1-1V6.5a1 1 0 0 1 1-1z"/>
                <path d="M4.5 10v8A1.5 1.5 0 0 0 6 19.5h12a1.5 1.5 0 0 0 1.5-1.5v-8"/>
                <path d="M9.75 13.5h4.5"/>
                """,

            // Klemmbrett mit Pluszeichen: daraus wird ein Vorgang.
            ["vorgang"] = """
                <path d="M9 4.5H7.5A1.5 1.5 0 0 0 6 6v13a1.5 1.5 0 0 0 1.5 1.5h9a1.5 1.5 0 0 0 1.5-1.5V6a1.5 1.5 0 0 0-1.5-1.5H15"/>
                <path d="M9.75 3h4.5a.75.75 0 0 1 .75.75V6H9V3.75A.75.75 0 0 1 9.75 3z"/>
                <path d="M12 10.5v5"/>
                <path d="M9.5 13h5"/>
                """,

            // Funken an einem Blatt: der Beleg wird gelesen, nicht gesucht. Keine Lupe --
            // ein Kreis mit Strich heisst in jeder Anwendung „Suchen".
            ["lesen"] = """
                <path d="M13.5 3.5H7A1.5 1.5 0 0 0 5.5 5v14A1.5 1.5 0 0 0 7 20.5h10a1.5 1.5 0 0 0 1.5-1.5v-7"/>
                <path d="M8.5 13h5"/>
                <path d="M8.5 16.5h3"/>
                <path d="m17 2.5 1 2.5 2.5 1-2.5 1-1 2.5-1-2.5-2.5-1 2.5-1z"/>
                """,

            // Doppelter Winkel: weiter zum naechsten. Erst war es ein Bogen ueber einen
            // Strich -- klein sah der Strich aus wie ein Versehen, das jemand liegen liess.
            ["ueberspringen"] = """
                <path d="m6 6.5 6 5.5-6 5.5"/>
                <path d="m13 6.5 6 5.5-6 5.5"/>
                """,

            // Papierkorb.
            ["loeschen"] = """
                <path d="M4.5 6.5h15"/>
                <path d="M9.5 6.5V5A1.5 1.5 0 0 1 11 3.5h2A1.5 1.5 0 0 1 14.5 5v1.5"/>
                <path d="M6.5 6.5 7.3 19a1.5 1.5 0 0 0 1.5 1.4h6.4a1.5 1.5 0 0 0 1.5-1.4l.8-12.5"/>
                """,

            // Pfeil nach links in eine Schale: zurueck in den Eingang.
            ["eingang"] = """
                <path d="M3.5 12.5h7.5A1.5 1.5 0 0 1 12.5 14v.5a1.5 1.5 0 0 0 1.5 1.5h2a1.5 1.5 0 0 0 1.5-1.5V14a1.5 1.5 0 0 1 1.5-1.5h3"/>
                <path d="M3.5 12.5 6 5.9A1.5 1.5 0 0 1 7.4 5h9.2a1.5 1.5 0 0 1 1.4 1l2.5 6.6V18a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 2.5 18v-5.5z"/>
                """,

            // ── Begriffe, die an Feldern stehen ─────────────────────────────────────
            // Uhr: die Frist.
            ["frist"] = """
                <circle cx="12" cy="12.5" r="7.5"/>
                <path d="M12 8v4.5l3 2"/>
                """,

            // Geldschein: der Betrag.
            ["betrag"] = """
                <path d="M3.5 7h17a1 1 0 0 1 1 1v8a1 1 0 0 1-1 1h-17a1 1 0 0 1-1-1V8a1 1 0 0 1 1-1z"/>
                <circle cx="12" cy="12" r="2.5"/>
                """,

            // Blatt mit Eselsohr: der Beleg selbst.
            ["beleg"] = """
                <path d="M13.5 3.5H7A1.5 1.5 0 0 0 5.5 5v14A1.5 1.5 0 0 0 7 20.5h10a1.5 1.5 0 0 0 1.5-1.5V8.5z"/>
                <path d="M13.5 3.5v5h5"/>
                """,

            // Haken im Kreis: erledigt.
            ["erledigt"] = """
                <circle cx="12" cy="12" r="8.5"/>
                <path d="m8.5 12.2 2.4 2.4 4.6-4.8"/>
                """,

            // Vier Ecken mit Lichtstrich: der Sucher eines Scanners. Erst war es ein Blatt
            // mit einem Strich quer darueber -- klein sah das aus wie ein durchgestrichener
            // Kasten, also wie ein Verbot.
            ["einlesen"] = """
                <path d="M3.5 8.5V6A2.5 2.5 0 0 1 6 3.5h2.5"/>
                <path d="M15.5 3.5H18A2.5 2.5 0 0 1 20.5 6v2.5"/>
                <path d="M20.5 15.5V18a2.5 2.5 0 0 1-2.5 2.5h-2.5"/>
                <path d="M8.5 20.5H6A2.5 2.5 0 0 1 3.5 18v-2.5"/>
                <path d="M3.5 12h17"/>
                """,

            // Kreuz im Kreis -- das Gegenstueck zum Haken: nicht erledigt, sondern
            // beiseitegelegt. Beide im selben Kreis, damit sie als Paar zu lesen sind.
            ["wegraeumen"] = """
                <circle cx="12" cy="12" r="8.5"/>
                <path d="m9.7 9.7 4.6 4.6"/>
                <path d="m14.3 9.7-4.6 4.6"/>
                """,

            // Stift: umbenennen.
            ["umbenennen"] = """
                <path d="M4.5 19.5v-4l11-11a1.8 1.8 0 0 1 2.55 0l1.45 1.45a1.8 1.8 0 0 1 0 2.55l-11 11h-4z"/>
                <path d="m14 6 4 4"/>
                """,

            // Umschlag: die Mail.
            ["mail"] = """
                <path d="M4 5.5h16A1.5 1.5 0 0 1 21.5 7v10a1.5 1.5 0 0 1-1.5 1.5H4A1.5 1.5 0 0 1 2.5 17V7A1.5 1.5 0 0 1 4 5.5z"/>
                <path d="m3 7 9 6 9-6"/>
                """,

            // Ein Plus: hier entsteht etwas Neues.
            ["anlegen"] = """
                <path d="M12 5.2v13.6"/>
                <path d="M5.2 12h13.6"/>
                """,

            // Schraubenschluessel: die Anlage, also das am Haus, was gewartet wird.
            //
            // Hier stand zuerst ein Zahnrad. Bei sechzehn Pixeln blieben von den Zaehnen acht
            // Striche um einen Punkt, und das liest sich als Sonne, nicht als Anlage. Der
            // Schluessel traegt dieselbe Aussage und uebersteht die Groesse.
            ["anlage"] = """
                <path d="M14.8 6.2a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.8-3.8a6 6 0 0 1-7.9 7.9l-6.9 6.9a2.1 2.1 0 0 1-3-3l6.9-6.9a6 6 0 0 1 7.9-7.9l-3.8 3.8z"/>
                """,

            // Liste mit Marken: der Lebenslauf, also die Eintraege dazu.
            ["verlauf"] = """
                <path d="M4 6.6h2.2"/>
                <path d="M4 12h2.2"/>
                <path d="M4 17.4h2.2"/>
                <path d="M9.4 6.6H20"/>
                <path d="M9.4 12H20"/>
                <path d="M9.4 17.4H20"/>
                """,

            // Pfeil in die Schale: die Datei kommt auf dieses Geraet.
            ["herunterladen"] = """
                <path d="M12 3.6v10.8"/>
                <path d="m7.6 10 4.4 4.4L16.4 10"/>
                <path d="M3.9 16.4v2.3a1.8 1.8 0 0 0 1.8 1.8h12.6a1.8 1.8 0 0 0 1.8-1.8v-2.3"/>
                """,

            // Auge: ansehen, ohne etwas zu aendern.
            ["vorschau"] = """
                <path d="M2.2 12S5.8 5.8 12 5.8 21.8 12 21.8 12 18.2 18.2 12 18.2 2.2 12 2.2 12z"/>
                <circle cx="12" cy="12" r="2.9"/>
                """,

            // Gehaeuse mit Sucherbuckel und Linse: aufnehmen.
            ["kamera"] = """
                <path d="M3.8 7.6h16.4A1.8 1.8 0 0 1 22 9.4v8.8a1.8 1.8 0 0 1-1.8 1.8H3.8A1.8 1.8 0 0 1 2 18.2V9.4a1.8 1.8 0 0 1 1.8-1.8z"/>
                <path d="M8.6 7.6 10 5.1a1 1 0 0 1 .87-.5h2.26a1 1 0 0 1 .87.5l1.4 2.5"/>
                <circle cx="12" cy="13.6" r="3.3"/>
                """,

            // Eine Linie, die sich teilt: aus einer Buchung werden mehrere.
            // Zwei Entwuerfe sind vorher durchgefallen. Mit Punkten an den Enden schloss sich
            // der Umriss bei sechzehn Pixeln zu einem C. Ohne Pfeilspitzen blieb ein
            // Kleiner-als-Zeichen. Ein geteilter Geldschein waere dem Betrag zu nah gewesen.
            ["splitten"] = """
                <path d="M3 12h5"/>
                <path d="M8 12c3.4 0 3-5 6.4-5H19"/>
                <path d="M8 12c3.4 0 3 5 6.4 5H19"/>
                <path d="m16.6 4.6 2.4 2.4-2.4 2.4"/>
                <path d="m16.6 14.6 2.4 2.4-2.4 2.4"/>
                """,

            // Ein offener Ring mit einem Pfeilkopf oben: noch einmal.
            // Der Kopf steht ausserhalb des Rings, und nur deshalb traegt das Zeichen.
            // Vier Entwuerfe mit dem Kopf auf dem Ring sind vorher durchgefallen: bei
            // sechzehn Pixeln verschmolz er mit der Linie, und uebrig blieb ein blosser
            // Ring, eine Tortengrafik oder ein G.
            ["nochmal"] = """
                <path d="M20 12a8 8 0 1 1-8-8"/>
                <path d="M12 1 15.5 4 12 7"/>
                """,

            // Geliehen wie die drei darunter: Dasselbe Haus, dieselbe Sache, eine Zeichnung.
            ["kalender"] = NavIcons.Alle["/kalender"],
            ["haus"] = NavIcons.Alle["/wohnen"],
            ["fahrzeug"] = NavIcons.Alle["/fahrzeuge"],
            ["anschaffung"] = NavIcons.Alle["/anschaffungen"],

            // Balken auf einer Grundlinie: eine gemessene Zahl. In der Seitenleiste heisst das
            // Auswertungen, und das ist dieselbe Sache -- eine Zahl, die man danebenlegt.
            // Hier stand zuerst der Wuerfel von "Alle Objekte". Der war schlicht falsch: Ein
            // Objekt ist keine Kennzahl, und im selben Haus darf ein Zeichen nicht zweierlei
            // heissen. Gesehen hat das erst der Blick auf den fertigen Schirm.
            ["kennzahl"] = NavIcons.Alle["/auswertungen"],

            // Derselbe Pfeil wie in der Seitenleiste bei Importvorschau. Aus demselben Grund
            // geliehen wie der Schild darunter.
            ["auszug"] = NavIcons.Alle["/import"],

            // Derselbe Schild wie in der Seitenleiste bei Absicherung. Bewusst geliehen und
            // nicht abgeschrieben: Zwei Schilde waeren zwei Zeichnungen, die auseinanderlaufen.
            ["versicherung"] = NavIcons.Alle["/absicherung"],

            // Die fuenf darunter aus demselben Grund geliehen, und alle fuer leere Flaechen:
            // Wo kein Konto, kein Depot, kein Darlehen, keine Stelle und kein Vorsorgevertrag
            // steht, soll dasselbe Zeichen stehen wie im Bereich daneben. Vorher trugen diese
            // Flaechen den Geldschein -- fuer ein Depot und ein Darlehen nicht falsch, aber
            // auch nicht gesagt, und fuer das Gemeinschaftskonto stand der Importpfeil da.
            ["konto"] = NavIcons.Alle["/konten"],
            ["depot"] = NavIcons.Alle["/depot"],
            ["darlehen"] = NavIcons.Alle["/darlehen"],
            ["arbeit"] = NavIcons.Alle["/arbeit"],
            ["vorsorge"] = NavIcons.Alle["/vorsorge"],

            // Drucker: Blatt oben, Gehaeuse, Blatt unten. Die drei Stufen sind der ganze
            // Grund, warum er bei sechzehn Pixeln traegt -- ein Entwurf ohne das obere Blatt
            // las sich als Koffer, einer ohne das untere als Bildschirm auf einem Fuss, und
            // einer mit zu schmalem oberem Blatt als Kreuz.
            //
            // Gegen die Nachbarn gehalten, bevor er blieb: Archivkasten, Eingangsschale,
            // Pfeil in die Schale, Haengemappe und Blatt. Keiner kommt ihm nah.
            ["drucken"] = """
                <path d="M7 9V3h10v6"/>
                <path d="M7 19H5a2 2 0 0 1-2-2v-4a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2h-2"/>
                <path d="M7 15h10v6H7z"/>
                """,

            // Schluessel: der Rettungsschluessel der Zwei-Faktor-Anmeldung.
            //
            // Schraeg, und das ist der ganze Grund, warum er traegt. Vier waagerechte
            // Entwuerfe sind vorher durchgefallen: Ring links, Schaft nach rechts -- bei
            // sechzehn Pixeln schmilzt der Bart in den Schaft, und uebrig bleibt eine Lupe.
            // Ein senkrechter las sich als Luftballon, und einer mit Punkt im Ring als
            // Zielscheibe.
            //
            // Gegen die Nachbarn gehalten, bevor er blieb: nochmal, erledigt, wegraeumen
            // und vorschau. Alle vier bauen auf einem liegenden Ring auf -- die Schraege
            // ist das Einzige im ganzen Satz, das sonst nirgends vorkommt.
            ["schluessel"] = """
                <circle cx="7.5" cy="16.5" r="3.6"/>
                <path d="m10 14 8.5-8.5"/>
                <path d="m15 9 2.4 2.4"/>
                <path d="m17.6 6.4 2.4 2.4"/>
                """,

            // Dreieck mit Ausrufezeichen
            ["achtung"] = """
                <path d="M12 4.2 2.9 19.3a1 1 0 0 0 .86 1.5h16.48a1 1 0 0 0 .86-1.5L12 4.2z"/>
                <path d="M12 10v4"/>
                <path d="M12 17.2v.1"/>
                """,
        };

    /// <summary>Die Zeichnung zu einem Begriff, oder <c>null</c>, wenn es keine gibt.</summary>
    public static string? Fuer(string begriff)
        => Alle.TryGetValue(begriff, out var zeichnung) ? zeichnung : null;
}
