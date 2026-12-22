using FinanzApp.Client.Pages;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Erst in den Eingang, dann — vielleicht — ein Vorgang.
/// </summary>
/// <remarks>
/// <para>Bis zum 19.12.2026 machte „Übernehmen“ im Postfach sofort einen Vorgang. Damit war
/// entschieden, dass Handlungsbedarf besteht, bevor überhaupt jemand den Anhang gesehen
/// hatte. Seither gehen Anhänge in den Beleg-Eingang; der Vorgang entsteht am Prüfschirm.</para>
/// <para>Eine Mail <em>ohne</em> Anhang geht weiter direkt in einen Vorgang: Es gäbe nichts
/// anzusehen, und ein Eingang ohne Beleg wäre ein leerer Platzhalter.</para>
/// </remarks>
public sealed class EingangVorVorgangTests
{
    /// <summary>
    /// Die Regel, die aus einer Mail einen Eingang macht.
    /// </summary>
    /// <remarks>
    /// Sie stand bis zum 22.12.2026 im Endpunkt. Seit der Zeitplan denselben Weg geht, steht
    /// sie in einem eigenen Dienst — gerade damit es bei <em>einer</em> Regel bleibt und der
    /// Zeitplan keine zweite Fassung davon bekommt.
    /// </remarks>
    private static string Uebernahmeregel() => File.ReadAllText(
        Quelltext.Datei("src", "FinanzApp.Api", "Application", "MailIntakeService.cs"));

    /// <summary>
    /// Mit Anhang endet die Übernahme, bevor ein Vorgang entsteht.
    /// </summary>
    /// <remarks>
    /// Geprüft wird die Reihenfolge und nicht bloß das Vorhandensein: Stünde der Ausstieg
    /// hinter dem Anlegen, wäre er wirkungslos und die Prüfung trotzdem grün.
    /// </remarks>
    [Fact]
    public void Mit_Anhang_endet_die_Uebernahme_vor_dem_Vorgang()
    {
        var text = Uebernahmeregel();

        var ausstieg = text.IndexOf("if (abgelegt.Count > 0)", StringComparison.Ordinal);
        var anlegen = text.IndexOf("vorgaenge.CreateAsync", StringComparison.Ordinal);

        Assert.True(ausstieg > 0, "Der Ausstieg mit Anhang fehlt.");
        Assert.True(anlegen > 0, "Das Anlegen des Vorgangs fehlt.");
        Assert.True(ausstieg < anlegen, "Der Ausstieg steht hinter dem Anlegen und wirkt nicht.");
    }

    /// <summary>Der Umschlag geht mit in die Einlieferung.</summary>
    [Fact]
    public void Die_Mail_wird_an_den_Beleg_gehaengt()
        => Assert.Contains("post: umschlag", Uebernahmeregel(), StringComparison.Ordinal);

    /// <summary>
    /// Der Prüfschirm bietet beide Ausgänge an.
    /// </summary>
    /// <remarks>
    /// Ohne den zweiten wäre die Reihenfolge nur umgestellt und nichts gewonnen: Der Vorgang
    /// liesse sich nirgends mehr anlegen.
    /// </remarks>
    [Fact]
    public void Der_Pruefschirm_hat_beide_Ausgaenge()
    {
        // Der Ausgang mit Vorgang steht wörtlich im Markup: ein eigener Knopf.
        Assert.Contains(
            "AssignAsync(mitVorgang: true)",
            File.ReadAllText(Quelltext.Datei(
                "src", "FinanzApp.Client", "Pages", "ScanTriage.razor")),
            StringComparison.Ordinal);

        // Der ohne Vorgang hängt am Hauptschalter und daran, was dort gewählt ist. Gefragt
        // wird die Regel und nicht ihre Schreibweise: Diese Prüfung stand vorher auf dem
        // Wort „mitVorgang: false“ und schlug an, als derselbe Ausgang über einen Ausdruck
        // lief — obwohl es ihn unverändert gab.
        Assert.False(ScanTriage.MitVorgang(TaskKind.None));
        Assert.True(ScanTriage.MitVorgang(TaskKind.Pay));
    }

    [Fact]
    public void Ein_einzelner_Anhang_wird_nicht_gezaehlt()
        => Assert.Equal(
            "Der Anhang liegt im Beleg-Eingang. Die Mail bleibt liegen.",
            Postfach.Gemeldet(new MailIntakeResultDto { Documents = 1 }));

    [Fact]
    public void Mehrere_Anhaenge_werden_gezaehlt()
        => Assert.Equal(
            "3 Anhänge liegen im Beleg-Eingang. Die Mail bleibt liegen.",
            Postfach.Gemeldet(new MailIntakeResultDto { Documents = 3 }));

    /// <summary>
    /// Ohne Anhang nennt die Meldung den Vorgang.
    /// </summary>
    /// <remarks>
    /// Stünde hier der Satz des anderen Ausgangs, suchte der Benutzer einen Beleg im Eingang,
    /// der nie dort ankam.
    /// </remarks>
    [Fact]
    public void Ohne_Anhang_nennt_die_Meldung_den_Vorgang()
        => Assert.Equal(
            "„Kündigung bestätigen“ steht als Vorgang. Die Mail bleibt liegen.",
            Postfach.Gemeldet(new MailIntakeResultDto
            {
                Documents = 0,
                Task = Vorgang("Kündigung bestätigen"),
            }));

    [Fact]
    public void Der_Pruefschirm_meldet_das_Objekt()
        => Assert.Equal(
            "beleg.pdf liegt jetzt bei Hausratversicherung.",
            ScanTriage.Gemeldet("beleg.pdf", "Hausratversicherung", mitVorgang: false));

    [Fact]
    public void Der_Pruefschirm_meldet_auch_ohne_Objekt()
        => Assert.Equal(
            "beleg.pdf ist abgelegt — noch ohne Objekt.",
            ScanTriage.Gemeldet("beleg.pdf", ziel: null, mitVorgang: false));

    /// <summary>
    /// Wurde ein Vorgang angelegt, sagt die Meldung es.
    /// </summary>
    /// <remarks>
    /// Verschwiege sie ihn, hielte der Benutzer ihn für nicht angelegt — und legte ihn noch
    /// einmal an.
    /// </remarks>
    [Fact]
    public void Der_Pruefschirm_nennt_den_angelegten_Vorgang()
        => Assert.Equal(
            "beleg.pdf liegt jetzt bei Hausratversicherung. Ein Vorgang steht dazu.",
            ScanTriage.Gemeldet("beleg.pdf", "Hausratversicherung", mitVorgang: true));

    private static TaskItemDto Vorgang(string titel) => new()
    {
        Id = 1,
        Title = titel,
        State = TaskState.Open,
        Priority = TaskPriority.Normal,
        Source = TaskSource.Manual,
        HasMail = true,
        CreatedOn = new DateOnly(2026, 12, 19),
        DaysOverdue = 0,
    };
}
