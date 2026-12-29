using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Mail;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Verteiler: einer je Absender, und die Liste zum Behalten daneben.
/// </summary>
/// <remarks>
/// <para>Seit dem 29.12.2026 erzeugt eine Mail mit Abmeldekopf keinen Vorgang mehr, sondern
/// einen Eintrag hier. Der Grund stand in der Vorgangsliste: Weihnachtsgrüsse,
/// Anmeldecodes und Gewinnspiele neben den Fristen, die dort hingehören.</para>
/// <para><b>Weggeworfen wird nichts.</b> Die Mail bleibt im Postfach wie jede andere; hier
/// steht nur, von wem sie kam und wie man sie abbestellt.</para>
/// </remarks>
public sealed class VerteilerTests : IDisposable
{
    private readonly TestDatabase db = new(householdId: 1);

    public void Dispose() => db.Dispose();

    private NewsletterService Dienst(FinanzAppDbContext c)
        => new(c, new UnbenutzteNetzfabrik(), TestDatabase.ClockAt(2026, 12, 29),
            NullLogger<NewsletterService>.Instance);

    private static Abmeldeweg Weg(bool einklick = true)
        => new("https://musterfunk.example/raus?k=7", "mailto:raus@musterfunk.example", einklick);

    /// <summary>Der Mindestfang: Ein unbekannter Absender legt eine Zeile an.</summary>
    [Fact]
    public async Task Ein_neuer_Absender_wird_vermerkt()
    {
        using var c = db.Context(db.HouseholdId);

        await Dienst(c).NachtragenAsync(
            "Musterfunk GmbH <Post@Musterfunk.example>", "Unser Rundbrief", Weg());

        var liste = await Dienst(c).ListAsync();
        var zeile = Assert.Single(liste);

        Assert.Equal("post@musterfunk.example", zeile.Sender);
        Assert.Equal("Musterfunk GmbH", zeile.SenderName);
        Assert.Equal(1, zeile.Seen);
    }

    /// <summary>
    /// Derselbe Absender legt keine zweite Zeile an, sondern zählt hoch.
    /// </summary>
    /// <remarks>
    /// Ohne das Nachtragen wäre die Verteilerliste genau die Flut, vor der sie schützen
    /// soll — nur eine Ebene tiefer.
    /// </remarks>
    [Fact]
    public async Task Derselbe_Absender_wird_nachgetragen()
    {
        using var c = db.Context(db.HouseholdId);
        var dienst = Dienst(c);

        await dienst.NachtragenAsync("<post@musterfunk.example>", "Erster Brief", Weg());
        await dienst.NachtragenAsync("<post@musterfunk.example>", "Zweiter Brief", Weg());

        var zeile = Assert.Single(await dienst.ListAsync());

        Assert.Equal(2, zeile.Seen);
        Assert.Equal("Zweiter Brief", zeile.LastSubject);
    }

    /// <summary>
    /// Gross und klein führen auf denselben Eintrag.
    /// </summary>
    /// <remarks>
    /// Der Teil hinter dem Klammeraffen gilt nach RFC 5321 ohne Rücksicht auf die
    /// Schreibweise. Schriebe man ihn, wie er kam, stünde derselbe Verteiler zweimal da,
    /// sobald sein Server die Schreibweise ändert — und die Abmeldung träfe nur eine Hälfte.
    /// </remarks>
    [Fact]
    public async Task Die_Schreibweise_macht_keinen_zweiten_Eintrag()
    {
        using var c = db.Context(db.HouseholdId);
        var dienst = Dienst(c);

        await dienst.NachtragenAsync("<POST@Musterfunk.Example>", "Erster", Weg());
        await dienst.NachtragenAsync("<post@musterfunk.example>", "Zweiter", Weg());

        Assert.Single(await dienst.ListAsync());
    }

    /// <summary>Ohne Entscheidung entsteht kein Vorgang.</summary>
    [Fact]
    public async Task Ein_frischer_Verteiler_erzeugt_keinen_Vorgang()
    {
        using var c = db.Context(db.HouseholdId);

        Assert.False(await Dienst(c).NachtragenAsync(
            "<post@musterfunk.example>", "Rundbrief", Weg()));
    }

    /// <summary>
    /// Wer auf der Liste zum Behalten steht, erzeugt weiter einen Vorgang.
    /// </summary>
    /// <remarks>
    /// Das ist der Zweck der Liste: An demselben Verteiler kann die Änderung der
    /// Geschäftsbedingungen hängen wie der Weihnachtsgruss. Der Kopf der Mail unterscheidet
    /// das nicht — ein Mensch schon.
    /// </remarks>
    [Fact]
    public async Task Ein_behaltener_Verteiler_erzeugt_weiter_einen_Vorgang()
    {
        using var c = db.Context(db.HouseholdId);
        var dienst = Dienst(c);

        await dienst.NachtragenAsync("<post@musterfunk.example>", "Erster", Weg());
        var zeile = Assert.Single(await dienst.ListAsync());

        await dienst.KeepAsync(zeile.Id, keep: true);

        Assert.True(await dienst.NachtragenAsync(
            "<post@musterfunk.example>", "Zweiter", Weg()));
    }

    /// <summary>
    /// Auch der behaltene Verteiler steht in der Liste.
    /// </summary>
    /// <remarks>
    /// Stünde er nicht da, wäre er nicht abzumelden, wenn er es einmal nicht mehr sein soll —
    /// und die Entscheidung von gestern liesse sich nie zurücknehmen.
    /// </remarks>
    [Fact]
    public async Task Auch_ein_behaltener_Verteiler_bleibt_sichtbar()
    {
        using var c = db.Context(db.HouseholdId);
        var dienst = Dienst(c);

        await dienst.NachtragenAsync("<post@musterfunk.example>", "Erster", Weg());
        var zeile = Assert.Single(await dienst.ListAsync());
        await dienst.KeepAsync(zeile.Id, keep: true);
        await dienst.NachtragenAsync("<post@musterfunk.example>", "Zweiter", Weg());

        var nachher = Assert.Single(await dienst.ListAsync());

        Assert.True(nachher.Keep);
        Assert.Equal(2, nachher.Seen);
    }

    /// <summary>
    /// Ohne Absenderadresse entsteht weiter ein Vorgang.
    /// </summary>
    /// <remarks>
    /// Es gäbe nichts wiederzuerkennen. Dann lieber den bisherigen Weg: eine Zeile, die
    /// jemand sieht, statt einer Mail, die lautlos verschwindet.
    /// </remarks>
    [Fact]
    public async Task Ohne_Absender_bleibt_es_beim_Vorgang()
    {
        using var c = db.Context(db.HouseholdId);

        Assert.True(await Dienst(c).NachtragenAsync("", "Rundbrief", Weg()));
        Assert.Empty(await Dienst(c).ListAsync());
    }

    /// <summary>
    /// Ohne Einklick wird nichts abgeschickt — und gesagt, warum.
    /// </summary>
    /// <remarks>
    /// Ein Knopf, der „abgeschickt“ meldet, während beim Verteiler nichts ankam, ist
    /// schlimmer als keiner: Man hielte die Sache für erledigt.
    /// </remarks>
    [Fact]
    public async Task Ohne_Einklick_geht_nichts_hinaus()
    {
        using var c = db.Context(db.HouseholdId);
        var dienst = Dienst(c);

        await dienst.NachtragenAsync("<post@musterfunk.example>", "Brief", Weg(einklick: false));
        var zeile = Assert.Single(await dienst.ListAsync());

        var ergebnis = await dienst.UnsubscribeAsync(zeile.Id);

        Assert.NotNull(ergebnis);
        Assert.False(ergebnis.Sent);
        Assert.Contains("Browser", ergebnis.Message, StringComparison.Ordinal);
        Assert.Equal("https://musterfunk.example/raus?k=7", ergebnis.Url);
    }

    /// <summary>Der Abmeldeweg wird bei jedem Wiedersehen frisch übernommen.</summary>
    /// <remarks>
    /// Verteiler wechseln ihre Abmeldeadresse. Eine veraltete wäre ein Knopf ins Leere.
    /// </remarks>
    [Fact]
    public async Task Der_Weg_wird_aufgefrischt()
    {
        using var c = db.Context(db.HouseholdId);
        var dienst = Dienst(c);

        await dienst.NachtragenAsync("<post@musterfunk.example>", "Erster", Weg(einklick: false));
        await dienst.NachtragenAsync("<post@musterfunk.example>", "Zweiter", Weg(einklick: true));

        Assert.True(Assert.Single(await dienst.ListAsync()).OneClick);
    }

    // ── Die Stelle im Ablauf ───────────────────────────────────────────────────────────────

    private static string Uebernahmeregel() => File.ReadAllText(
        Quelltext.Datei("src", "FinanzApp.Api", "Application", "MailIntakeService.cs"));

    /// <summary>
    /// Die Abzweigung steht vor dem Anlegen des Vorgangs.
    /// </summary>
    /// <remarks>
    /// Stünde sie dahinter, wäre sie wirkungslos: Der Vorgang entstünde, und der Vermerk am
    /// Verteiler käme als zweites obendrauf. Die Prüfung wäre trotzdem grün, denn beide
    /// Stellen stünden ja da.
    /// </remarks>
    [Fact]
    public void Die_Abzweigung_steht_vor_dem_Vorgang()
    {
        var text = Uebernahmeregel();

        var abzweig = text.IndexOf("NewsletterKopf.Lesen(nachricht)", StringComparison.Ordinal);
        var anlegen = text.IndexOf("vorgaenge.CreateAsync", StringComparison.Ordinal);

        Assert.True(abzweig > 0, "Die Abzweigung fehlt.");
        Assert.True(anlegen > 0, "Das Anlegen des Vorgangs fehlt.");
        Assert.True(abzweig < anlegen, "Die Abzweigung steht hinter dem Anlegen und wirkt nicht.");
    }

    /// <summary>
    /// Und hinter dem Ausstieg für Anhänge.
    /// </summary>
    /// <remarks>
    /// Ein Rundbrief kann eine Rechnung im Anhang tragen. Stünde die Abzweigung davor, ginge
    /// der Anhang verloren — die Mail wäre am Verteiler vermerkt, und der Beleg läge
    /// nirgends. Das ist der teurere der beiden Fehler: Ein Vorgang zu viel ist eine Zeile,
    /// ein Beleg zu wenig ist eine Rechnung, die niemand sieht.
    /// </remarks>
    [Fact]
    public void Der_Anhang_geht_der_Abzweigung_vor()
    {
        var text = Uebernahmeregel();

        var ausstieg = text.IndexOf("if (abgelegt.Count > 0)", StringComparison.Ordinal);
        var abzweig = text.IndexOf("NewsletterKopf.Lesen(nachricht)", StringComparison.Ordinal);

        Assert.True(ausstieg > 0, "Der Ausstieg mit Anhang fehlt.");
        Assert.True(abzweig > ausstieg, "Die Abzweigung steht vor dem Anhang — der ginge verloren.");
    }

    /// <summary>
    /// Der Aufrufer erfährt, dass es ein Verteiler war.
    /// </summary>
    /// <remarks>
    /// Ohne dieses Feld sähe er nur, dass nichts entstand — und könnte einen stillen
    /// Fehlschlag nicht davon unterscheiden.
    /// </remarks>
    [Fact]
    public void Der_Verteiler_steht_im_Ergebnis()
        => Assert.Contains("NewsletterFrom = von", Uebernahmeregel(), StringComparison.Ordinal);

    /// <summary>
    /// Eine Netzfabrik, die nie gebraucht werden darf.
    /// </summary>
    /// <remarks>
    /// Keine Prüfung hier schickt etwas hinaus. Griffe eine doch zum Netz, soll sie daran
    /// scheitern und nicht an einer fremden Antwort hängen — eine Prüfung, die den Draht
    /// benutzt, misst irgendwann das Wetter beim Verteiler.
    /// </remarks>
    private sealed class UnbenutzteNetzfabrik : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => throw new InvalidOperationException(
                "Keine Pruefung dieser Klasse darf ins Netz greifen.");
    }
}
