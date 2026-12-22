using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Der Postfachabruf: was ein Durchgang holt und was er liegen lässt.
/// </summary>
/// <remarks>
/// <para>Geprüft ist hier, was sich ohne IMAP-Server prüfen lässt — und das ist genau das,
/// woran etwas kaputtgehen kann. Eine Prüfung, die ins Netz geht, prüft auch das Netz: Sie
/// ist langsam, sie fällt aus fremden Gründen aus, und grün heißt dann nicht, dass die Regel
/// stimmt.</para>
/// <para>Der Rest — Verbinden, Anmelden, Lesen — ist derselbe Weg, den der Knopf am Postfach
/// seit dem 15.12.2026 geht. Was hier dazukommt, sind die Entscheidungen davor und danach.
/// </para>
/// </remarks>
public sealed class PostfachabrufTests : IDisposable
{
    private readonly TestDatabase database = new();

    private static string Zeitplan() => File.ReadAllText(
        Quelltext.Datei("src", "FinanzApp.Api", "Infrastructure", "MailFetchWorker.cs"));

    // ── Wo ein Durchgang ansetzt ───────────────────────────────────────────────────────────

    /// <summary>
    /// Der erste Durchgang übernimmt nichts, er setzt nur die Marke.
    /// </summary>
    /// <remarks>
    /// Die wichtigste Regel von allen. Ohne sie zöge das Einschalten einen gewachsenen
    /// Posteingang in die Ablage: zu jeder Mail ohne Anhang ein Vorgang, und das für Jahre
    /// rückwärts. Was danach kommt, wird geholt — was davor lag, bleibt liegen.
    /// </remarks>
    [Fact]
    public void Der_erste_Durchgang_setzt_nur_die_Marke()
        => Assert.True(MailFetchPlan.NurMarke(marke: null, gueltigkeit: null, jetzt: 4711));

    /// <summary>Steht die Marke, wird gearbeitet.</summary>
    [Fact]
    public void Mit_stehender_Marke_wird_gearbeitet()
        => Assert.False(MailFetchPlan.NurMarke(marke: 100, gueltigkeit: 42, jetzt: 42));

    /// <summary>
    /// Nach einer Neunummerierung des Ordners wird die Marke neu gesetzt.
    /// </summary>
    /// <remarks>
    /// IMAP-Nummern gelten nur innerhalb einer Ordnerkennung. Legt der Anbieter den Ordner
    /// neu an, fangen sie wieder bei eins an — eine stehengebliebene Marke läge dann über
    /// allem, was je kommt, und der Zeitplan hörte lautlos auf zu arbeiten.
    /// </remarks>
    [Fact]
    public void Nach_einer_Neunummerierung_wird_die_Marke_neu_gesetzt()
        => Assert.True(MailFetchPlan.NurMarke(marke: 100, gueltigkeit: 42, jetzt: 43));

    /// <summary>Ein Durchgang setzt hinter der Marke an, nicht auf ihr.</summary>
    /// <remarks>
    /// Auf ihr hieße, die zuletzt geholte Nachricht jedes Mal noch einmal anzusehen.
    /// </remarks>
    [Theory]
    [InlineData(null, 1u)]
    [InlineData(0L, 1u)]
    [InlineData(100L, 101u)]
    public void Der_Durchgang_setzt_hinter_der_Marke_an(long? marke, uint erwartet)
        => Assert.Equal(erwartet, MailFetchPlan.Ab(marke));

    // ── Das Gedächtnis ─────────────────────────────────────────────────────────────────────

    /// <summary>Eine Mail, die als Beleg ankam, gilt als bekannt.</summary>
    [Fact]
    public async Task Eine_Mail_am_Beleg_gilt_als_bekannt()
    {
        AmBeleg("<brief-1@beispiel.invalid>");

        using var context = database.Context();
        Assert.True(await MailFetchPlan.SchonDaAsync(context, "<brief-1@beispiel.invalid>"));
    }

    /// <summary>
    /// Eine Mail, die als Vorgang ankam, gilt ebenso als bekannt.
    /// </summary>
    /// <remarks>
    /// Beide Orte, nicht einer. Eine Mail ohne Anhang wird nie ein Beleg — nur am Vorgang zu
    /// suchen ließe jede mit Anhang ungeprüft, nur am Beleg jede ohne.
    /// </remarks>
    [Fact]
    public async Task Eine_Mail_am_Vorgang_gilt_als_bekannt()
    {
        AmVorgang("<brief-2@beispiel.invalid>");

        using var context = database.Context();
        Assert.True(await MailFetchPlan.SchonDaAsync(context, "<brief-2@beispiel.invalid>"));
    }

    /// <summary>Eine fremde Kennung gilt als neu.</summary>
    [Fact]
    public async Task Eine_unbekannte_Kennung_gilt_als_neu()
    {
        AmBeleg("<brief-1@beispiel.invalid>");

        using var context = database.Context();
        Assert.False(await MailFetchPlan.SchonDaAsync(context, "<brief-9@beispiel.invalid>"));
    }

    /// <summary>
    /// Ohne Kennung gilt eine Mail als neu.
    /// </summary>
    /// <remarks>
    /// Einer zu viel ist besser als ein verschluckter: Ohne Kennung ließe sich eine Mail nie
    /// wiedererkennen, und „unbekannt heißt übergehen“ hieße, sie nie zu holen.
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Ohne_Kennung_gilt_eine_Mail_als_neu(string? kennung)
    {
        using var context = database.Context();
        Assert.False(await MailFetchPlan.SchonDaAsync(context, kennung));
    }

    // ── Die Zusagen des Zeitplans ──────────────────────────────────────────────────────────

    /// <summary>
    /// Der Zeitplan geht denselben Weg wie der Knopf am Postfach.
    /// </summary>
    /// <remarks>
    /// Zwei Wege, eine Regel. Baute der Zeitplan seine eigene Übernahme, ginge sie beim
    /// ersten Nachbessern auseinander — und niemand merkte es, weil beide für sich grün
    /// blieben.
    /// </remarks>
    [Fact]
    public void Der_Zeitplan_geht_denselben_Weg_wie_der_Knopf()
        => Assert.Contains("eingang.UebernehmenAsync(", Zeitplan(), StringComparison.Ordinal);

    /// <summary>
    /// Der Zeitplan verändert am Postfach nichts.
    /// </summary>
    /// <remarks>
    /// Die Zusage, unter der er überhaupt gebaut wurde: Er liest den Posteingang, er räumt
    /// ihn nicht auf. Nichts wird verschoben, nichts als gelesen markiert, nichts gelöscht.
    /// Woran er sich erinnert, steht in der eigenen Datenbank — deshalb die Marke und das
    /// Gedächtnis oben, und deshalb hier kein <c>MailboxWriter</c>.
    /// </remarks>
    [Fact]
    public void Der_Zeitplan_veraendert_am_Postfach_nichts()
        => Assert.DoesNotContain("MailboxWriter", Zeitplan(), StringComparison.Ordinal);

    /// <summary>
    /// Nach dem Setzen der Marke endet der Durchgang.
    /// </summary>
    /// <remarks>
    /// <para>Die Zusage hinter dem ersten Durchgang. Setzte er die Marke <em>und</em> arbeitete
    /// danach weiter, läge der ganze Posteingang in der Ablage — und die Entscheidung darüber
    /// wäre getroffen worden, ohne etwas zu bewirken.</para>
    /// <para><b>Gelesen wird der Block und nicht die Datei.</b> Eine erste Fassung suchte das
    /// nächste <c>return;</c> hinter der Entscheidung. Die Eichlage, die den Ausstieg
    /// herausnahm, blieb grün: Zwischen Marke und Übernahme stehen andere Ausstiege, und
    /// einer davon wurde gefunden. Eine Prüfung, die irgendein Vorkommen sucht, misst die
    /// Datei und nicht die Regel.</para>
    /// </remarks>
    [Fact]
    public void Nach_dem_Setzen_der_Marke_endet_der_Durchgang()
    {
        var zeilen = File.ReadAllLines(Quelltext.Datei(
            "src", "FinanzApp.Api", "Infrastructure", "MailFetchWorker.cs"));

        var ab = Array.FindIndex(
            zeilen, z => z.Contains("MailFetchPlan.NurMarke(", StringComparison.Ordinal));

        Assert.True(ab >= 0, "Die Entscheidung über die Marke fehlt.");

        var block = string.Join("\n", Quelltext.Block(zeilen, ab));

        Assert.Contains("FetchedUid = fenster.Newest", block, StringComparison.Ordinal);
        Assert.DoesNotContain("UebernehmenAsync", block, StringComparison.Ordinal);
        Assert.Contains("return;", block, StringComparison.Ordinal);
    }

    /// <summary>
    /// Ein verriegeltes Konto wird gar nicht erst angefasst.
    /// </summary>
    /// <remarks>
    /// Der Riegel hält zwar auch im Kontendienst. Hier steht er ein zweites Mal, und das ist
    /// Absicht: Ein Zeitplan, der alle fünfzehn Minuten in eine Ausnahme läuft, schreibt Tag
    /// und Nacht Fehler ins Protokoll — bis niemand mehr hinsieht.
    /// </remarks>
    [Fact]
    public void Ein_verriegeltes_Konto_kommt_nicht_in_die_Liste()
        => Assert.Contains("AuthRejectedAt == null", Zeitplan(), StringComparison.Ordinal);

    /// <summary>Der Takt bleibt in seinen Grenzen.</summary>
    /// <remarks>
    /// Null Minuten hieße, ohne Pause anzuklopfen — davon sperren Anbieter die Herkunft.
    /// </remarks>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(15, 15)]
    [InlineData(100000, 1440)]
    public void Der_Takt_bleibt_in_seinen_Grenzen(int eingetragen, int erwartet)
        => Assert.Equal(
            erwartet,
            new MailFetchOptions { IntervalMinutes = eingetragen }.Interval.TotalMinutes);

    /// <summary>
    /// Der Abruf ist aus, solange ihn niemand einschaltet.
    /// </summary>
    /// <remarks>
    /// Wer ein Mailkonto einträgt, hat einen Bildschirm bestellt, auf dem er je Nachricht
    /// entscheidet — nicht einen Dienst, der ihm den Posteingang in die Ablage räumt.
    /// </remarks>
    [Fact]
    public void Der_Abruf_ist_aus_solange_ihn_niemand_einschaltet()
        => Assert.False(new MailFetchOptions().Enabled);

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private void AmBeleg(string kennung)
    {
        using var context = database.Context();

        var beleg = new Document
        {
            Title = "Anhang",
            FileName = "anhang.pdf",
            RelativePath = "anhang.pdf",
            ContentHash = Guid.NewGuid().ToString("N"),
        };

        context.Documents.Add(beleg);
        context.SaveChanges();

        context.DocumentMails.Add(new DocumentMail
        {
            DocumentId = beleg.Id,
            MessageId = kennung,
            Subject = "Betreff",
            From = "jemand@beispiel.invalid",
            SentAt = new DateTime(2026, 12, 22),
            Body = "Text",
        });

        context.SaveChanges();
    }

    private void AmVorgang(string kennung)
    {
        using var context = database.Context();

        var vorgang = new TaskItem
        {
            Title = "Aus einer Mail",
            State = TaskState.Open,
            Source = TaskSource.Manual,
            CreatedAt = new DateTime(2026, 12, 22),
        };

        context.TaskItems.Add(vorgang);
        context.SaveChanges();

        context.TaskMails.Add(new TaskMail
        {
            TaskItemId = vorgang.Id,
            MessageId = kennung,
            Subject = "Betreff",
            From = "jemand@beispiel.invalid",
            SentAt = new DateTime(2026, 12, 22),
            Body = "Text",
        });

        context.SaveChanges();
    }

    public void Dispose() => database.Dispose();
}
