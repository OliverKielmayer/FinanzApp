// Texterkennung fuer den Container.
//
// Aufruf:  FinanzApp.Texterkennung <bild> [sprache]
// Antwort: { "ok": true, "breite": .., "hoehe": .., "sprache": "..", "woerter": [ { "zeile",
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
    // Erster Lauf, wie Tesseract von sich aus liest.
    var (fehlschlag, ersterFang) = await Lesen(null);

    if (ersterFang is null)
    {
        Fertig(fehlschlag ?? new { ok = false, grund = "Tesseract hat nichts gelesen." });
        return 1;
    }

    var erkannt = ersterFang;

    // Sieht der Fang nach einem Blatt aus, das auf dem Kopf stand, ein zweiter Lauf mit
    // Ausrichtungserkennung (--psm 1). Nicht gleich beim ersten Mal: Was --psm 1 an
    // geraden Blättern anders macht, ist hier nie gemessen worden, und ein Blatt, das
    // heute richtig gelesen wird, darf dabei nichts verlieren.
    //
    // Der zweite Fang wird nur übernommen, wenn er die Verdrehtheit auch wirklich
    // loswird. Scheitert er oder bleibt er Kauderwelsch, behält der erste das Feld —
    // dann ist nichts gewonnen, aber auch nichts verloren.
    if (TesseractAusgabe.WirktVerdreht(erkannt))
    {
        var (_, zweiterFang) = await Lesen("1");

        if (zweiterFang is not null && !TesseractAusgabe.WirktVerdreht(zweiterFang))
        {
            erkannt = zweiterFang;
        }
    }

    Fertig(new
    {
        ok = true,
        breite = erkannt.Breite,
        hoehe = erkannt.Hoehe,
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
