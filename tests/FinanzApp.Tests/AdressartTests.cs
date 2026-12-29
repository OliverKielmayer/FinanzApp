using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Eine Objektart, die aus der Adresse kommt und keine ist.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> <c>/neu/{Type}</c> ist die einzige Adresse dieser Anwendung,
/// die ein frei getipptes Wort aufnimmt — alle anderen Platzhalter sind Zahlen. Bis zum
/// 29.12.2026 fiel ein Wort, das keine Objektart ist, <em>stillschweigend auf Konto</em>: Wer
/// <c>/neu/vertrag</c> tippte — deutsch statt <c>contract</c> — bekam kommentarlos die
/// Kontomaske und füllte sie aus.</para>
/// <para><b>Warum keine allgemeine Prüfung.</b> Gemessen: Fünf weitere Stellen im Client
/// parsen einen Enum mit Rückfall auf einen festen Wert, und <em>alle fünf sind richtig</em> —
/// es sind Auswahlfelder, deren Werte die Anwendung selbst gerendert hat, dort kann kein
/// unbekanntes Wort entstehen. Eine Regel „kein Rückfall beim Parsen“ hätte fünf gesunde
/// Stellen angemahnt. Der Unterschied ist die Herkunft des Werts, nicht die Form des
/// Ausdrucks.</para>
/// </remarks>
public sealed class AdressartTests
{
    private static string Maske => File.ReadAllText(
        Path.Combine(Quelltext.Wurzel(), "src", "FinanzApp.Client", "Pages", "Create.razor"));

    /// <summary>
    /// <b>Diese eine Adresse bleibt die einzige mit einem getippten Platzhalter.</b>
    /// </summary>
    /// <remarks>
    /// Kommt eine zweite hinzu, braucht sie dieselbe Behandlung — und wer sie anlegt, soll
    /// hier darüber stolpern, nicht erst, wenn jemand die falsche Maske ausgefüllt hat.
    /// </remarks>
    [Fact]
    public void Nur_eine_Adresse_nimmt_ein_getipptes_Wort()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        List<string> offen = [];

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories))
        {
            foreach (Match seite in Regex.Matches(File.ReadAllText(datei), @"@page\s+""([^""]+)"""))
            {
                var weg = seite.Groups[1].Value;

                // {Id:int} ist gebunden, {Type} nicht.
                if (!Regex.IsMatch(weg, @"\{\w+\}")) { continue; }
                if (Path.GetFileName(datei) == "Create.razor") { continue; }

                offen.Add($"{Path.GetFileName(datei)}: \"{weg}\"");
            }
        }

        Assert.True(
            offen.Count == 0,
            "Neue Adresse mit frei getipptem Platzhalter — sie muss einen unbekannten Wert "
            + $"abfangen, wie Create.razor es tut:{Environment.NewLine}{string.Join(Environment.NewLine, offen)}");
    }

    /// <summary>
    /// <b>Ein unbekanntes Wort fällt nicht still auf eine Objektart.</b>
    /// </summary>
    [Fact]
    public void Eine_unbekannte_Art_faellt_nicht_still_auf_Konto()
    {
        var text = Maske;

        // Der Lesevorgang gibt nichts zurück, wenn nichts passt …
        Assert.Matches(
            @"CreateObjectType\?\s+Gewaehlt\s*=>[\s\S]{0,200}?TryParse[\s\S]{0,120}?:\s*null",
            text);

        // … und es gibt eine Stelle, die genau diesen Fall benennt.
        Assert.Contains("TypUnbekannt", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>Der unbekannte Fall führt in die Auswahl, nicht in eine Maske.</b>
    /// </summary>
    /// <remarks>
    /// Der Ausweg ist die Liste, die es für <c>/neu</c> ohne Typ ohnehin gibt. Eine Sackgasse
    /// mit einer Meldung wäre schlechter: Sie sagte, was nicht geht, und ließe offen, was geht.
    /// </remarks>
    [Fact]
    public void Der_unbekannte_Fall_zeigt_die_Auswahl()
    {
        var text = Maske;

        // Mit dem Klammeraffen: Dieselbe Bedingung steht zweimal in der Datei — einmal hier
        // im Markup, einmal in LoadAsync. Ein schlichtes Contains fand am 29.12.2026 die
        // zweite und hielt die erste fuer vorhanden, als sie entfernt war.
        Assert.Contains("@if (string.IsNullOrWhiteSpace(Type) || TypUnbekannt)", text, StringComparison.Ordinal);

        // Und geladen wird dann nichts — sonst fragte die Maske den Server nach Konto.
        var laden = text[text.IndexOf("protected override async Task LoadAsync", StringComparison.Ordinal)..];
        Assert.Contains("TypUnbekannt", laden[..300], StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>Was nicht ging, steht über der Auswahl.</b>
    /// </summary>
    /// <remarks>
    /// Fehler und Folge bleiben: Ohne diese Zeile stünde jemand in der Auswahl und wüsste
    /// nicht, warum er nicht in der Maske ist, nach der er gefragt hat.
    /// </remarks>
    [Fact]
    public void Der_Grund_steht_dabei()
    {
        var text = Maske;
        var ab = text.IndexOf("@if (TypUnbekannt)", StringComparison.Ordinal);

        Assert.True(ab > 0, "keine Stelle, die den unbekannten Fall anzeigt");

        var block = text[ab..Math.Min(ab + 420, text.Length)];

        // Hausform, nicht irgendein Kasten: notice traegt Polster, Hintergrund und
        // Randstreifen; create-problem ist die Meldung unter einem Feld und zeichnet oben
        // auf einem Schirm gar nichts.
        Assert.Contains("notice-title", block, StringComparison.Ordinal);
        Assert.Contains("notice-text", block, StringComparison.Ordinal);
        Assert.Contains("@Type", block, StringComparison.Ordinal);
    }
}
