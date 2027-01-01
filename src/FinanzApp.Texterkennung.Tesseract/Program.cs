// Texterkennung fuer den Container.
//
// Aufruf:  FinanzApp.Texterkennung <bild> [sprache]
// Antwort: { "ok": true, "breite": .., "hoehe": .., "drehung": .., "sprache": "..", "woerter": [ { "zeile",
//            "text", "links", "rechts", "oben", "hoehe" } ] }   oder   { "ok": false, "grund": ".." }
//
// Dieselbe Verabredung wie beim Windows-Programm. Die API ruft ein Programm auf, uebergibt
// Bild und Sprache und liest die Standardausgabe -- welches der beiden dort liegt, muss sie
// nicht wissen.
using System.Diagnostics;
using System.Text.Json;
using FinanzApp.Texterkennung.Tesseract;

if (args.Length == 0)
{
    Fertig(new { ok = false, grund = "Kein Bild angegeben." });
    return 1;
}

var bild = args[0];
var sprache = TesseractAusgabe.Sprache(args.Length > 1 ? args[1] : null);

if (!File.Exists(bild))
{
    Fertig(new { ok = false, grund = $"Die Datei gibt es nicht: {bild}" });
    return 1;
}

try
{
    // Erster Lauf MIT Ausrichtungserkennung (--psm 1).
    //
    // Bis hierher lief er nur als zweiter Versuch, wenn der erste Fang verdreht wirkte — mit
    // dem ausdrücklichen Vorbehalt, dass nirgends gemessen war, was --psm 1 an geraden
    // Blättern anrichtet. Das ist nachgeholt worden, über alle eingescannten Blätter der
    // Ablage: An den geraden kam bis auf ein einziges Zeichen für Zeichen derselbe Text
    // heraus, und jenes eine wurde lesbarer. Kein Blatt hat etwas verloren.
    //
    // Was es dafür löst: ein QUER liegendes Blatt. Das Foto eines hochkant gehaltenen
    // Formulars liegt im Querformat auf der Platte, und ohne Ausrichtungserkennung liest
    // Tesseract es in waagrechten Streifen — quer über die Spalten des Formulars hinweg.
    // Die Wörter stimmen dann, ihre Reihenfolge nicht: Die Beschriftung steht in der einen
    // Zeile, ihre Zahl Dutzende Zeilen weiter. Jede Leseregel dieser Anwendung sucht
    // Beschriftung und Wert in DERSELBEN Zeile und findet deshalb gar nichts.
    //
    // Die Regel darunter sieht das nicht und kann es nicht sehen: Sie misst den Anteil von
    // y und q, und der verrät ein Blatt, das auf dem Kopf steht. Bei einem quer liegenden
    // stehen die Buchstaben richtig herum — sie schweigt zu Recht und hilft trotzdem nicht.
    //
    // Der Aufschlag sind fünfzehn Prozent Laufzeit, über vierzig Blätter gemessen.
    var (klageMitAusrichtung, erkannt) = await Lesen("1");

    // Der gewohnte Lauf ohne Seitenmodus, aus zwei Gründen gebraucht und deshalb an einer
    // Stelle geholt:
    //
    // Erstens als Rückfall. Die Ausrichtungserkennung hängt an einer eigenen Datendatei;
    // fehlt die, scheitert --psm 1, während der gewohnte Lauf weiterliest. Ohne diesen
    // Rückfall bekäme nach einer Paketänderung überhaupt kein Beleg mehr Text — und das ist
    // der Preis dafür, den Seitenmodus zum Normalfall zu machen.
    //
    // Zweitens als Gegenprobe. Eine Ausrichtung zu erkennen ist Schätzen; schätzt sie an
    // einem geraden Blatt daneben, dreht sie es und macht aus heilem Text Kauderwelsch.
    // Genau das misst die Regel darunter, und dann gilt der Lauf ohne sie.
    if (erkannt is null || TesseractAusgabe.WirktVerdreht(erkannt))
    {
        var (klageOhneAusrichtung, ohneAusrichtung) = await Lesen(null);

        if (erkannt is null)
        {
            if (ohneAusrichtung is null)
            {
                // Die Klage des gewohnten Laufs zuerst: Scheitern beide, liegt es an
                // Tesseract selbst und nicht an der Ausrichtungserkennung.
                Fertig(klageOhneAusrichtung ?? klageMitAusrichtung
                    ?? new { ok = false, grund = "Tesseract hat nichts gelesen." });
                return 1;
            }

            erkannt = ohneAusrichtung;
        }
        else if (ohneAusrichtung is not null && !TesseractAusgabe.WirktVerdreht(ohneAusrichtung))
        {
            erkannt = ohneAusrichtung;
        }
    }

    Fertig(new
    {
        ok = true,
        breite = erkannt.Breite,
        hoehe = erkannt.Hoehe,
        drehung = erkannt.Drehung,
        sprache,
        woerter = erkannt.Woerter.Select(w => new
        {
            zeile = w.Zeile,
            text = w.Text,
            links = w.Links,
            rechts = w.Rechts,
            oben = w.Oben,
            hoehe = w.Hoehe,
        }),
    });

    return 0;

    // Ein Lauf von Tesseract. Entweder ein Fehlschlag, den der Aufrufer bekommt, oder
    // ein Fang — nie beides und nie keines.
    async Task<(object? Fehlschlag, Erkanntes? Fang)> Lesen(string? seitenmodus)
    {
        var start = new ProcessStartInfo("tesseract")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        start.ArgumentList.Add(bild);
        start.ArgumentList.Add("stdout");
        start.ArgumentList.Add("-l");
        start.ArgumentList.Add(sprache);

        if (seitenmodus is not null)
        {
            start.ArgumentList.Add("--psm");
            start.ArgumentList.Add(seitenmodus);
        }

        start.ArgumentList.Add("tsv");

        using var lauf = Process.Start(start);

        if (lauf is null)
        {
            return (new { ok = false, grund = "Tesseract liess sich nicht starten." }, null);
        }

        var tabelle = await lauf.StandardOutput.ReadToEndAsync();
        var klage = await lauf.StandardError.ReadToEndAsync();
        await lauf.WaitForExitAsync();

        return lauf.ExitCode == 0
            ? (null, TesseractAusgabe.Lesen(tabelle))
            : (new { ok = false, grund = Kurz(klage) }, null);
    }
}
catch (Exception ex)
{
    // Auch der Fehlschlag kommt als Antwort und nicht als Absturz: Der Aufrufer liest die
    // Standardausgabe, und ein leerer Strom sagte ihm nur, dass etwas war.
    Fertig(new { ok = false, grund = Beschreiben(ex) });
    return 1;
}

static string Beschreiben(Exception ex) => ex switch
{
    System.ComponentModel.Win32Exception =>
        "Tesseract ist auf diesem Rechner nicht installiert.",
    _ => ex.Message,
};

/// <summary>Die erste Zeile der Klage — mehr sagt dem Aufrufer nichts.</summary>
static string Kurz(string klage)
{
    var erste = klage.Split('\n').FirstOrDefault(z => !string.IsNullOrWhiteSpace(z))?.Trim();
    return string.IsNullOrEmpty(erste) ? "Tesseract hat nichts gelesen." : erste;
}

static void Fertig(object antwort)
    => Console.Out.Write(JsonSerializer.Serialize(antwort));
