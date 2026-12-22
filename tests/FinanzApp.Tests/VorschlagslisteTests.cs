using System.Text.RegularExpressions;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Liste für die Nacharbeit: alle Belege, die ihr Objekt bei der Nummer nennen.
/// </summary>
/// <remarks>
/// <para>Der Vorschlag am einzelnen Belegblatt hilft dem, der den Beleg ohnehin vor sich hat.
/// Wer hunderte nachträglich zuordnen will, braucht sie auf einer Seite — sonst sind es
/// hundert Seitenwechsel.</para>
/// <para>Beide Wege entscheiden nach derselben Regel. Das ist hier ausdrücklich geprüft: Die
/// Kontofalle darf an keinem von beiden wieder hereinkommen, und zwei Fassungen derselben
/// Auswahl gingen beim ersten Nachbessern auseinander.</para>
/// </remarks>
public sealed class VorschlagslisteTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 22);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentService Dienst()
    {
        var context = database.Context();

        return new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            new PdfPigTextReader(),
            NullLogger<DocumentService>.Instance);
    }

    private int Beleg(string titel, string text, DateOnly? datum = null)
    {
        using var context = database.Context();

        var beleg = new Document
        {
            Title = titel,
            FileName = titel + ".pdf",
            RelativePath = titel + ".pdf",
            DocumentDate = datum,
            ContentText = text,
            ContentHash = Guid.NewGuid().ToString("N"),
        };

        context.Documents.Add(beleg);
        context.SaveChanges();
        return beleg.Id;
    }

    private int Police(string name, string nummer)
    {
        using var context = database.Context();

        var police = new Policy
        {
            Name = name,
            Provider = "Nordmuster",
            Kind = PolicyKind.Liability,
            PolicyNumber = nummer,
        };

        context.Policies.Add(police);
        context.SaveChanges();
        return police.Id;
    }

    private async Task<IReadOnlyList<DocumentSuggestionDto>> ListeAsync()
        => await Dienst().LinkSuggestionsAsync();

    // ── Was in der Liste steht ─────────────────────────────────────────────────────────────

    /// <summary>Ein Beleg, der eine Nummer nennt, steht drin — samt seinem Objekt.</summary>
    [Fact]
    public async Task Ein_Beleg_der_seine_Nummer_nennt_steht_in_der_Liste()
    {
        Police("Haftpflicht", "4711000815");
        Beleg("Beitragsrechnung", "Zu Vers.-Nr. 4711 000 815 teilen wir mit");

        var zeile = Assert.Single(await ListeAsync());

        Assert.Equal("Beitragsrechnung", zeile.Title);
        Assert.Equal("Haftpflicht", Assert.Single(zeile.Suggestions).Label);
    }

    /// <summary>Was schon an einem Objekt hängt, steht nicht in der Nacharbeit.</summary>
    [Fact]
    public async Task Ein_verknuepfter_Beleg_steht_nicht_drin()
    {
        var policeId = Police("Haftpflicht", "4711000815");
        var belegId = Beleg("Beitragsrechnung", "Zu Vers.-Nr. 4711 000 815 teilen wir mit");

        await Dienst().LinkAsync(belegId, LinkTargetType.Policy, policeId);

        Assert.Empty(await ListeAsync());
    }

    /// <summary>
    /// Ein Beleg, der an <em>irgendetwas</em> hängt, ist keine Nacharbeit mehr.
    /// </summary>
    /// <remarks>
    /// Auch wenn das vorgeschlagene Objekt ein anderes wäre: Wer schon zugeordnet hat, hat
    /// entschieden. Ihn weiter in der Liste zu führen hieße, seine Entscheidung anzuzweifeln.
    /// </remarks>
    [Fact]
    public async Task Ein_anders_verknuepfter_Beleg_steht_nicht_drin()
    {
        Police("Haftpflicht", "4711000815");
        var andere = Police("Hausrat", "4711000816");
        var belegId = Beleg("Beitragsrechnung", "Zu Vers.-Nr. 4711 000 815 teilen wir mit");

        await Dienst().LinkAsync(belegId, LinkTargetType.Policy, andere);

        Assert.Empty(await ListeAsync());
    }

    /// <summary>Ohne gelesenen Text nennt ein Beleg nichts.</summary>
    [Fact]
    public async Task Ein_Beleg_ohne_Text_steht_nicht_drin()
    {
        Police("Haftpflicht", "4711000815");
        Beleg("Foto", string.Empty);

        Assert.Empty(await ListeAsync());
    }

    /// <summary>
    /// Ein Beleg mit mehreren Treffern steht drin, mit allen.
    /// </summary>
    /// <remarks>
    /// Eine Vermögensübersicht nennt jede Police. Sie stillschweigend wegzulassen, weil die
    /// Zeile dann einfacher wäre, hieße sie aus der Nacharbeit verschwinden zu lassen — und
    /// genau diese Belege sind die, die niemand von Hand findet.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_mit_mehreren_Treffern_steht_mit_allen_drin()
    {
        Police("Haftpflicht", "4711000815");
        Police("Hausrat", "4711000816");
        Beleg("Übersicht", "Bestand: 4711 000 815 und 4711 000 816");

        Assert.Equal(2, Assert.Single(await ListeAsync()).Suggestions.Count);
    }

    /// <summary>
    /// Eine Kontonummer schlägt auch hier nichts vor.
    /// </summary>
    /// <remarks>
    /// Dieselbe Falle wie am Belegblatt, und sie muss an beiden Wegen zugleich zubleiben: Eine
    /// IBAN steht auf jeder Lastschrift. Dass beide Wege dieselbe Auswahl benutzen, ist der
    /// Grund, warum diese Prüfung hier noch einmal steht.
    /// </remarks>
    [Fact]
    public async Task Eine_Kontonummer_schlaegt_auch_in_der_Liste_nichts_vor()
    {
        using (var context = database.Context())
        {
            context.Accounts.Add(new Account
            {
                Name = "Girokonto",
                ShortName = "Giro",
                BankName = "Nordmuster Bank",
                Iban = "DE02120300000000202051",
            });

            context.SaveChanges();
        }

        Beleg("Lastschrift", "Wir buchen ab von DE02 1203 0000 0000 2020 51 zum Monatsende.");

        Assert.Empty(await ListeAsync());
    }

    /// <summary>
    /// Der jüngste Beleg zuerst, der ohne Datum zuletzt.
    /// </summary>
    /// <remarks>
    /// Innerhalb einer Gruppe dieselbe Ordnung wie in der Ablage selbst. Zwei Reihenfolgen für
    /// dieselben Belege hießen, sich beim Wechsel zwischen den Schirmen neu zurechtfinden zu
    /// müssen.
    /// </remarks>
    [Fact]
    public async Task Der_juengste_steht_vorn_und_der_ohne_Datum_hinten()
    {
        Police("Haftpflicht", "4711000815");
        Beleg("Alt", "Nr. 4711000815", new DateOnly(2025, 1, 1));
        Beleg("Ohne", "Nr. 4711000815");
        Beleg("Neu", "Nr. 4711000815", new DateOnly(2026, 6, 1));

        Assert.Equal(["Neu", "Alt", "Ohne"], (await ListeAsync()).Select(z => z.Title));
    }

    // ── Die Reihenfolge der Arbeit ─────────────────────────────────────────────────────────

    /// <summary>
    /// Belege zum selben Ziel stehen beieinander, auch wenn andere dazwischen jünger sind.
    /// </summary>
    /// <remarks>
    /// <para>Der Bestand hängt an wenigen Objekten: Wer die Liste abarbeitet, hängt zwanzig
    /// Belege an dieselbe Police. Nach Datum sortiert stehen die verstreut, und jede Zeile ist
    /// eine eigene Entscheidung.</para>
    /// <para>Beieinander liest sich eine Serie als Serie — und ein Fremdkörper darin fällt
    /// auf. Das ist die Nachkontrolle, die bei verstreuten Zeilen niemand leistet.</para>
    /// </remarks>
    [Fact]
    public async Task Belege_zum_selben_Ziel_stehen_beieinander()
    {
        Police("Haftpflicht", "4711000815");
        Police("Hausrat", "4711000816");
        Beleg("Haft neu", "Nr. 4711000815", new DateOnly(2026, 6, 1));
        Beleg("Hausrat mitten", "Nr. 4711000816", new DateOnly(2026, 5, 1));
        Beleg("Haft alt", "Nr. 4711000815", new DateOnly(2026, 4, 1));

        Assert.Equal(
            ["Haft neu", "Haft alt", "Hausrat mitten"],
            (await ListeAsync()).Select(z => z.Title));
    }

    /// <summary>
    /// Ein Beleg mit mehreren Zielen steht am Ende, auch wenn er der jüngste ist.
    /// </summary>
    /// <remarks>
    /// Er gehört in keine Gruppe, und er ist der einzige, der eine Entscheidung verlangt. Am
    /// Ende steht er, wenn die stumpfe Arbeit getan ist — nicht mittendrin, wo er sie aufhält.
    /// Aus der Liste fällt er dabei nicht: Genau diese Belege findet von Hand niemand.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_mit_mehreren_Zielen_steht_am_Ende()
    {
        Police("Haftpflicht", "4711000815");
        Police("Hausrat", "4711000816");
        Beleg("Nennt beide", "Nr. 4711000815 und Nr. 4711000816", new DateOnly(2026, 12, 1));
        Beleg("Nennt eine", "Nr. 4711000815", new DateOnly(2025, 1, 1));

        Assert.Equal(["Nennt eine", "Nennt beide"], (await ListeAsync()).Select(z => z.Title));
    }

    /// <summary>
    /// Die Reihenfolge der Gruppen hängt nicht an ihrer Größe.
    /// </summary>
    /// <remarks>
    /// Die größte zuerst wäre beim ersten Blick bequemer — und würde sich unter den Händen
    /// umstellen: Jede Zuordnung lässt eine Gruppe schrumpfen. Wer die Seite dann neu lädt,
    /// sucht seine Serie woanders.
    /// </remarks>
    [Fact]
    public async Task Die_Gruppen_stehen_unabhaengig_von_ihrer_Groesse()
    {
        Police("Alpha", "4711000815");
        Police("Zeta", "4711000816");
        Beleg("A1", "Nr. 4711000815");
        Beleg("Z1", "Nr. 4711000816");
        Beleg("Z2", "Nr. 4711000816");

        Assert.Equal(["A1", "Z1", "Z2"], (await ListeAsync()).Select(z => z.Title));
    }

    // ── Belege, die nur Geldbewegungen protokollieren ──────────────────────────────────────

    /// <summary>
    /// Ein Kontoauszug steht nicht in der Liste, auch wenn er Nummern nennt.
    /// </summary>
    /// <remarks>
    /// Auf ihm nennt jede Lastschrift ihre Vertragsnummer im Verwendungszweck. Er nennt damit
    /// jeden Vertrag, der je abgebucht hat — und gehört an keinen davon, sondern ans Konto.
    /// </remarks>
    [Fact]
    public async Task Ein_Kontoauszug_steht_nicht_in_der_Liste()
    {
        Police("Haftpflicht", "4711000815");
        Police("Hausrat", "4711000816");
        Beleg("Kontoauszug", "Lastschrift 4711 000 815 — Lastschrift 4711 000 816");

        Assert.Empty(await ListeAsync());
    }

    /// <summary>
    /// Eine Umsatzliste ebenso — dieselbe Sache unter anderem Namen.
    /// </summary>
    [Theory]
    [InlineData("Umsätze")]
    [InlineData("Umsaetze_Januar")]
    public async Task Eine_Umsatzliste_steht_nicht_in_der_Liste(string titel)
    {
        Police("Haftpflicht", "4711000815");
        Beleg(titel, "Lastschrift 4711 000 815 zum Monatsende");

        Assert.Empty(await ListeAsync());
    }

    /// <summary>
    /// Ein Depotauszug ist keiner und bleibt drin.
    /// </summary>
    /// <remarks>
    /// Er trägt „auszug" im Namen und gehört trotzdem an ein Objekt. Wer das kürzere Wort
    /// für das bessere hält, nimmt ihn mit — deshalb steht er hier.
    /// </remarks>
    [Fact]
    public async Task Ein_Depotauszug_bleibt_in_der_Liste()
    {
        Police("Haftpflicht", "4711000815");
        Beleg("Depotauszug-planmaessig", "Zu Vertrag 4711 000 815 der Stand zum Stichtag");

        Assert.Single(await ListeAsync());
    }

    /// <summary>
    /// Was einen Kontoauszug nur erwähnt, bleibt drin.
    /// </summary>
    /// <remarks>
    /// Eine Sammelmappe mit Vertragsunterlagen schreibt „Sie erhalten monatlich einen
    /// Kontoauszug" — und will sehr wohl zugeordnet werden. Gemessen am echten Bestand traf
    /// eine Regel auf den Belegtext vier solcher Unterlagen und verfehlte dafür jeden
    /// sechsten echten Auszug. Deshalb entscheidet die Beschriftung, nicht der Inhalt.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_der_einen_Kontoauszug_nur_erwaehnt_bleibt_drin()
    {
        Police("Haftpflicht", "4711000815");
        Beleg("Sammelmappe Vertragsunterlagen",
            "Zu Vertrag 4711 000 815. Ihren Kontoauszug erhalten Sie monatlich.");

        Assert.Single(await ListeAsync());
    }

    /// <summary>
    /// Auch das Belegblatt schlägt an einem Kontoauszug nichts vor.
    /// </summary>
    /// <remarks>
    /// Dieselbe Regel muss an beiden Wegen zugleich gelten. Stünde sie nur in der Liste,
    /// fände der Benutzer dieselben falschen Vorschläge beim Öffnen des Auszugs wieder.
    /// </remarks>
    [Fact]
    public async Task Auch_das_Belegblatt_schlaegt_am_Kontoauszug_nichts_vor()
    {
        Police("Haftpflicht", "4711000815");
        var belegId = Beleg("Kontoauszug", "Lastschrift 4711 000 815 zum Monatsende");

        var blatt = await Dienst().GetAsync(belegId);

        Assert.NotNull(blatt);
        Assert.Empty(blatt.LinkSuggestions);
    }

    // ── Der Schirm ─────────────────────────────────────────────────────────────────────────

    /// <summary>Es gibt einen Schirm, und er hat eine Route.</summary>
    [Fact]
    public void Der_Schirm_traegt_seine_Route()
        => Assert.Contains("@page \"/vorschlaege\"", Schirm());

    /// <summary>
    /// Kein Knopf, der alles auf einmal anhängt.
    /// </summary>
    /// <remarks>
    /// Die Eichung am eigenen Bestand lag bei knapp zwei von hundert daneben. Bei hunderten
    /// auf einmal wären das mehrere falsche Zuordnungen, die danach niemand mehr findet —
    /// und die Liste sähe danach erledigt aus.
    /// </remarks>
    [Fact]
    public void Es_gibt_keinen_Sammelknopf()
    {
        var schirm = Schirm();

        Assert.DoesNotContain("Alle anhängen", schirm);
        Assert.DoesNotContain("foreach", schirm.Split("private async Task AnhaengenAsync")[1]);
    }

    /// <summary>Der Grund steht an jeder Zeile, nicht nur der Name.</summary>
    [Fact]
    public void Jede_Zeile_nennt_ihre_Nummer()
        => Assert.Contains("MatchedNumber", Schirm());

    /// <summary>
    /// Die Gruppenklasse hat eine Entsprechung im Stilblatt.
    /// </summary>
    /// <remarks>
    /// Eine Klasse, die nur im Schirm steht, wirkt nichts: Die Gruppe stünde ungerahmt da,
    /// und die Vorschläge hingen ohne Einzug unter fremden Belegen. Das sieht man nur, wenn
    /// man hinsieht — und eine bestandene Prüfung verleitet dazu, es nicht zu tun.
    /// </remarks>
    [Fact]
    public void Die_Gruppenklasse_steht_im_Stilblatt()
    {
        Assert.Contains("suggestion-group", Schirm());
        Assert.Contains(".suggestion-group", Stilblatt());
    }

    /// <summary>
    /// Zu dem Schirm führt ein Weg.
    /// </summary>
    /// <remarks>
    /// Ein Schirm ohne Einstieg ist keiner — erreichbar nur, wer die Adresse kennt. Der Weg
    /// steht in der Ablage, bei den Belegen ohne Objekt: Wer die vor sich hat, will zuordnen.
    /// </remarks>
    [Fact]
    public void Zu_dem_Schirm_fuehrt_ein_Weg()
        => Assert.Contains("/vorschlaege", Lies("Bildschirme", "Documents.razor"));

    /// <summary>
    /// Der Belegtitel steht nicht kleiner da als die Vorschlaege unter ihm.
    /// </summary>
    /// <remarks>
    /// <para>Die Belegzeile stammt aus der Ablage, die Vorschlagszeile aus den
    /// Auswahlblaettern. Jede stimmt fuer sich. Untereinandergestellt drehten sie die
    /// Rangfolge um: Der Vorschlag las sich wichtiger als der Beleg, zu dem er gehoert.</para>
    /// <para>Keine Pruefung, die Klassennamen zaehlt, sieht das, und ein Blick auf einen
    /// der beiden Herkunftsschirme auch nicht — erst der auf den neuen. Hier stehen die
    /// beiden Zahlen deshalb nebeneinander und werden verglichen, statt dass eine von
    /// ihnen behauptet wird.</para>
    /// </remarks>
    [Fact]
    public void Der_Belegtitel_steht_nicht_kleiner_als_seine_Vorschlaege()
    {
        var blatt = Stilblatt();

        int Groesse(string regel)
        {
            var teile = blatt.Split(regel);
            Assert.True(teile.Length == 2, $"Regel nicht genau einmal gefunden: {regel}");

            var treffer = Regex.Match(teile[1].Split('}')[0], @"font-size:\s*(\d+)px");
            Assert.True(treffer.Success, $"Keine Schriftgroesse in: {regel}");
            return int.Parse(treffer.Groups[1].Value);
        }

        var beleg = Groesse(".suggestion-group > .doc-row .doc-name {");
        var vorschlag = Groesse(".more-label {");

        Assert.True(beleg >= vorschlag,
            $"Der Beleg steht mit {beleg}px kleiner da als seine Vorschlaege mit {vorschlag}px.");
    }

    /// <summary>Der Messgriff liest die beiden Dateien.</summary>
    /// <remarks>Ohne ihn bestünden die Prüfungen darüber auch an einer leeren Datei.</remarks>
    [Fact]
    public void Der_Messgriff_liest_Schirm_und_Stilblatt()
    {
        Assert.Contains("AnhaengenAsync", Schirm());
        Assert.Contains(".doc-row", Stilblatt());
        Assert.Contains("ohne Objekt", Lies("Bildschirme", "Documents.razor"));
    }

    private static string Schirm() => Lies("Bildschirme", "LinkSuggestions.razor");

    private static string Stilblatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    private static string Lies(string ordner, string datei)
        => File.ReadAllText(Directory
            .GetFiles(Path.Combine(AppContext.BaseDirectory, ordner), datei,
                SearchOption.AllDirectories)
            .Single());

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
