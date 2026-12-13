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
    start.ArgumentList.Add("tsv");

    using var lauf = Process.Start(start);

    if (lauf is null)
    {
        Fertig(new { ok = false, grund = "Tesseract liess sich nicht starten." });
        return 1;
    }

    var tabelle = await lauf.StandardOutput.ReadToEndAsync();
    var klage = await lauf.StandardError.ReadToEndAsync();
    await lauf.WaitForExitAsync();

    if (lauf.ExitCode != 0)
    {
        Fertig(new { ok = false, grund = Kurz(klage) });
        return 1;
    }

    var erkannt = TesseractAusgabe.Lesen(tabelle);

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
