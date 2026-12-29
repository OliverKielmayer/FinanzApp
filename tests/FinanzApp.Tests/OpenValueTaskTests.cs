using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Ein Beleg, dessen gelesene Werte niemand übernommen hat, wird ein Vorgang.
/// </summary>
/// <remarks>
/// <para>Der Scaneingang zeigt so einen Beleg, solange er dort steht. Weggeräumt verschwindet er
/// daraus, und danach zeigte nichts mehr auf ihn: die Zahl steht am Beleg, aber nur wer ihn
/// ohnehin öffnet, sieht sie. Genau so sind dreizehn Statusreporte eines Vertrags
/// durchgerutscht, und am Vertrag stand hinterher eine Null.</para>
/// <para>Die Vorgänge sind die Stelle, an der Unerledigtes einen holt, statt darauf zu warten,
/// dass jemand nachsieht.</para>
/// </remarks>
public sealed class OpenValueTaskTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 10, 27);

    [Fact]
    public async Task Ein_Beleg_mit_offenen_Werten_steht_in_den_Vorgaengen()
    {
        var belegId = Beleg("Statusreport Lebensversicherung", offen: 3, uebernommen: 0);

        var vorgang = await EinzigerVorgangAsync();

        Assert.Equal(TaskSource.DocumentValuesOpen, vorgang.Source);
        Assert.Equal(LinkTargetType.Document, vorgang.SourceType);
        Assert.Equal(belegId, vorgang.SourceId);
        Assert.Equal(TaskState.Open, vorgang.State);
        Assert.Contains("Statusreport Lebensversicherung", vorgang.Title);
        Assert.Contains("3 gelesene Angaben", vorgang.Detail);
    }

    /// <summary>
    /// Ohne Termin — hier läuft nichts ab, es bleibt nur etwas liegen.
    /// </summary>
    /// <remarks>
    /// Ein erfundenes Fälligkeitsdatum machte daraus eine Dringlichkeit, die das Papier nicht
    /// hergibt, und der Vorgang stünde eines Tages als „überfällig“ da, ohne dass jemand eine
    /// Frist versäumt hätte.
    /// </remarks>
    [Fact]
    public async Task Der_Vorgang_erfindet_keine_Frist()
    {
        Beleg("Statusreport", offen: 2, uebernommen: 0);

        var vorgang = await EinzigerVorgangAsync();

        Assert.Null(vorgang.DueOn);
        Assert.False(vorgang.IsOverdue);
    }

    [Fact]
    public async Task Eine_einzelne_Angabe_wird_im_Singular_genannt()
    {
        Beleg("Statusreport", offen: 1, uebernommen: 4);

        var vorgang = await EinzigerVorgangAsync();

        Assert.Equal("1 gelesene Angabe steht noch nicht im Objekt", vorgang.Detail);
    }

    [Fact]
    public async Task Ein_vollstaendig_uebernommener_Beleg_wird_kein_Vorgang()
    {
        Beleg("Statusreport", offen: 0, uebernommen: 7);

        Assert.Empty(await VorgaengeAsync());
    }

    /// <summary>
    /// Ein Beleg ohne Leseabdruck wird kein Vorgang.
    /// </summary>
    /// <remarks>
    /// Was nie gelesen wurde, hat auch nichts Offenes. Sonst stünde jeder abgelegte Zettel —
    /// Zulagenantrag, Bezugsrechtsänderung, der eingescannte Brief der Versicherung — als
    /// Aufgabe da, und die Liste wäre nach einer Woche unbrauchbar.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_ohne_gelesene_Werte_wird_kein_Vorgang()
    {
        Beleg("Zulagenantrag", offen: 0, uebernommen: 0);

        Assert.Empty(await VorgaengeAsync());
    }

    /// <summary>
    /// Sind die Werte übernommen, ist der Vorgang erledigt.
    /// </summary>
    [Fact]
    public async Task Die_Uebernahme_erledigt_den_Vorgang()
    {
        var belegId = Beleg("Statusreport", offen: 5, uebernommen: 0);

        await EinzigerVorgangAsync();

        using (var context = database.Context())
        {
            foreach (var wert in context.DocumentExtractions.Where(x => x.DocumentId == belegId))
            {
                wert.Confirmed = true;
            }

            await context.SaveChangesAsync();
        }

        var danach = await VorgaengeAsync();

        Assert.Single(danach);
        Assert.Equal(TaskState.Done, danach[0].State);
    }

    /// <summary>
    /// Ein gelöschter Beleg lässt keinen Vorgang zurück, der ins Leere führt.
    /// </summary>
    /// <remarks>
    /// Geschlossen wird deshalb über die vorhandenen Vorgänge und nicht über die Belege: in
    /// einer Schleife über Belege käme ein gelöschter nicht mehr vor, und sein Vorgang bliebe
    /// für immer offen.
    /// </remarks>
    [Fact]
    public async Task Ein_geloeschter_Beleg_laesst_keinen_offenen_Vorgang_zurueck()
    {
        var belegId = Beleg("Statusreport", offen: 3, uebernommen: 0);

        await EinzigerVorgangAsync();

        using (var context = database.Context())
        {
            context.Documents.RemoveRange(context.Documents.Where(d => d.Id == belegId));
            await context.SaveChangesAsync();
        }

        var danach = await VorgaengeAsync();

        Assert.Single(danach);
        Assert.Equal(TaskState.Done, danach[0].State);
    }

    /// <summary>
    /// Zwei Belege sind zwei Vorgänge, und jeder nennt seinen eigenen.
    /// </summary>
    [Fact]
    public async Task Jeder_Beleg_bekommt_seinen_eigenen_Vorgang()
    {
        var eins = Beleg("Statusreport 2024", offen: 2, uebernommen: 0);
        var zwei = Beleg("Statusreport 2025", offen: 4, uebernommen: 0);

        var vorgaenge = await VorgaengeAsync();

        Assert.Equal(2, vorgaenge.Count);
        Assert.Equal([eins, zwei], vorgaenge.Select(v => v.SourceId).Order().ToList());
    }

    /// <summary>
    /// Zweimal lesen legt den Vorgang nicht zweimal an.
    /// </summary>
    /// <remarks>
    /// Die Ableitung läuft vor jedem Lesen der Liste. Ohne diesen Test fiele erst im Betrieb
    /// auf, dass der Vorgänge-Tab bei jedem Öffnen eine Zeile mehr trägt.
    /// </remarks>
    [Fact]
    public async Task Zweimal_nachsehen_legt_den_Vorgang_nicht_zweimal_an()
    {
        Beleg("Statusreport", offen: 3, uebernommen: 0);

        await VorgaengeAsync();
        var zweites = await VorgaengeAsync();

        Assert.Single(zweites);
    }

    /// <summary>
    /// <b>Zwei Belege derselben Art sind in der Liste auseinanderzuhalten.</b>
    /// </summary>
    /// <remarks>
    /// <para>Das ist der eigentliche Zweck. Am 16.12.2026 standen neun Abrechnungen in den
    /// Vorgängen und hießen alle „Werte übernehmen: Gehaltsabrechnung“ — der Titel des Belegs
    /// sagt, was für ein Papier es ist, nicht welches. Wer sie abarbeiten wollte, musste jeden
    /// öffnen, um zu sehen, welcher es ist, und Öffnen schreibt: Die Nachschau ersetzt dabei
    /// den gespeicherten Leseabdruck.</para>
    /// <para>Die Prüfung fragt nicht nach einer Schreibweise, sondern nach dem, was gefehlt
    /// hat: dass die zwei Zeilen verschieden heißen.</para>
    /// </remarks>
    [Fact]
    public async Task Zwei_Belege_derselben_Art_heissen_verschieden()
    {
        Beleg("Gehaltsabrechnung", offen: 2, uebernommen: 0,
            art: "gehaltsabrechnung", feld: "monat", wert: "Dezember 2024");
        Beleg("Gehaltsabrechnung", offen: 2, uebernommen: 0,
            art: "gehaltsabrechnung", feld: "monat", wert: "Januar 2025");

        var vorgaenge = await VorgaengeAsync();

        Assert.Equal(2, vorgaenge.Count);
        Assert.Equal(2, vorgaenge.Select(v => v.Title).Distinct().Count());
    }

    /// <summary>Der Stichtag steht im Titel, roh wie er gelesen wurde.</summary>
    /// <remarks>
    /// Nicht umformatiert: „Dezember 2024“ sagt an einer Abrechnung mehr als „01.12.2024“, und
    /// eine zweite Schreibweise daneben wäre eine zweite Lesart, die niemand prüfen kann.
    /// </remarks>
    [Fact]
    public async Task Der_Stichtag_steht_im_Titel()
    {
        Beleg("Gehaltsabrechnung", offen: 2, uebernommen: 0,
            art: "gehaltsabrechnung", feld: "monat", wert: "Dezember 2024");

        var vorgang = await EinzigerVorgangAsync();

        Assert.Equal("Werte übernehmen: Gehaltsabrechnung Dezember 2024", vorgang.Title);
    }

    /// <summary>
    /// <b>Jede Art hat ihr eigenes Stichtagsfeld.</b> Ein fremdes zählt nicht.
    /// </summary>
    /// <remarks>
    /// Eine Abrechnung führt ihren Stichtag unter <c>monat</c>, eine Aufstellung unter
    /// <c>stichtag</c>. Ein fest verdrahtetes Feld ginge an der Hälfte der Arten vorbei und
    /// träge an der anderen Hälfte eine Zahl in den Titel, die etwas anderes meint.
    /// </remarks>
    [Fact]
    public async Task Ein_fremdes_Feld_gilt_nicht_als_Stichtag()
    {
        Beleg("Gehaltsabrechnung", offen: 2, uebernommen: 0,
            art: "gehaltsabrechnung", feld: "stichtag", wert: "31.12.2024");

        var vorgang = await EinzigerVorgangAsync();

        Assert.Equal("Werte übernehmen: Gehaltsabrechnung", vorgang.Title);
        Assert.StartsWith("Stichtag fehlt", vorgang.Detail);
    }

    /// <summary>Fehlt der Stichtag, sagt die Zeile warum — und unterscheidet sich damit auch.</summary>
    /// <remarks>
    /// Die Übernahme bricht genau daran ab („ein Stand ohne Datum ist keiner“). Das vorher zu
    /// wissen erspart den Weg dorthin — und der Weg dorthin schreibt.
    /// </remarks>
    [Fact]
    public async Task Ohne_Stichtag_sagt_die_Zeile_warum()
    {
        Beleg("Stromvertrag", offen: 1, uebernommen: 0, art: "stromvertrag");

        var vorgang = await EinzigerVorgangAsync();

        Assert.Equal("Werte übernehmen: Stromvertrag", vorgang.Title);
        Assert.Equal(
            "Stichtag fehlt — ohne ihn wird nichts übernommen · "
            + "1 gelesene Angabe steht noch nicht im Objekt",
            vorgang.Detail);
    }

    /// <summary>
    /// <b>Ohne erkannte Art steht kein Hinweis auf den Stichtag.</b>
    /// </summary>
    /// <remarks>
    /// Dann ist nicht der Stichtag das Problem, sondern dass gar keine Regel greift. Der
    /// Hinweis zeigte auf die falsche Stelle, und wer ihm folgte, suchte ein Datum auf einem
    /// Papier, von dem die Anwendung noch nicht einmal weiß, was es ist.
    /// </remarks>
    [Fact]
    public async Task Ohne_erkannte_Art_steht_kein_Hinweis_auf_den_Stichtag()
    {
        Beleg("Scannen0002", offen: 1, uebernommen: 0);

        var vorgang = await EinzigerVorgangAsync();

        Assert.Equal("1 gelesene Angabe steht noch nicht im Objekt", vorgang.Detail);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Ein abgelegter Beleg mit so vielen offenen und übernommenen Werten.</summary>
    /// <remarks>
    /// <paramref name="feld"/> benennt den ersten offenen Wert um, statt einen weiteren
    /// anzulegen: Die Menge bleibt damit die, die der Aufruf nennt, und die Prüfungen über die
    /// Anzahl bleiben lesbar. Dafür braucht ein Beleg mit <paramref name="feld"/> mindestens
    /// einen offenen Wert.
    /// </remarks>
    // ── Was sich nicht übernehmen lässt ───────────────────────────────────────────────────

    /// <summary>
    /// <b>Ein Beleg, der nichts beizutragen hat, lässt sich von Hand schließen.</b>
    /// </summary>
    /// <remarks>
    /// <para>Der Anlass: ein Stromvertrag, dessen Bestätigung längst übernommen war. Die eine
    /// Angabe, die der Auftrag hergab, war die Zählernummer der alten Lieferstelle — sie hätte
    /// die richtige überschrieben. Der Vorgang meldete trotzdem bei jedem Blick, es stünde
    /// etwas aus, und es gab keinen Weg, das zu beenden.</para>
    /// <para>Die Prüfung hängt am Zusammenspiel zweier Stellen: Der Haken steht nur, weil
    /// <c>CanComplete</c> ihn zulässt, und er hält nur, weil <c>Upsert</c> eine erledigte
    /// Aufgabe nicht wiederbelebt. Fiele eine der beiden weg, stünde die Zeile beim nächsten
    /// Durchgang wieder offen — und der Haken wäre eine Geste ohne Wirkung.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_abgehakter_Werte_Vorgang_steht_nach_dem_Kehren_nicht_wieder_auf()
    {
        Beleg("Stromvertrag", offen: 2, uebernommen: 0);

        var vorgang = await EinzigerVorgangAsync();
        Assert.True(vorgang.CanComplete);

        using (var context = database.Context())
        {
            Assert.True(await new TaskService(context, clock, new ObjectLabelService(context))
                .SetStateAsync(vorgang.Id, TaskState.Done));
        }

        // Seit dem Abhaken hat der Beleg keine offenen Angaben mehr — der Schluss nimmt sie
        // mit. Die Zeile bleibt trotzdem stehen und erledigt, und nur deshalb ist dieser
        // Haken mehr als eine Geste: Käme sie durch einen zweiten Weg zurück, stünde sie
        // beim nächsten Durchgang wieder offen.
        var danach = await VorgaengeAsync();
        var zeile = Assert.Single(danach);

        Assert.Equal(TaskState.Done, zeile.State);
        Assert.False(zeile.CanComplete);

        using var pruefung = database.Context();
        Assert.NotNull(pruefung.TaskItems.Single(t => t.Id == vorgang.Id).CompletedAt);
    }

    /// <summary>
    /// <b>Wer „Nichts zu übernehmen" drückt, hakt die Werte mit ab.</b>
    /// </summary>
    /// <remarks>
    /// <para>Bis zum 29.12.2026 tat er das nicht, und das hinterließ eine Zahl, die niemand
    /// mehr auf null bringen konnte: Am Beleg stand weiter „N gelesene Angaben stehen noch
    /// nicht im Objekt", der Scaneingang zählte sie mit — und der einzige Weg, sie
    /// abzuhaken, war derselbe Vorgang, den man gerade geschlossen hatte.</para>
    /// <para>Es ist dieselbe Entscheidung: Der Knopf heißt an dieser Zeile nicht „Erledigt",
    /// sondern „Nichts zu übernehmen". Wer ihn drückt, sagt, dass die Angaben nicht ins
    /// Objekt gehören — damit ist gesagt, dass sie niemand mehr bestätigen wird.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_geschlossener_Werte_Vorgang_hakt_die_Werte_mit_ab()
    {
        var belegId = Beleg("Statusreport Lebensversicherung", offen: 3, uebernommen: 0);
        var vorgang = await EinzigerVorgangAsync();

        using (var context = database.Context())
        {
            await new TaskService(context, clock, new ObjectLabelService(context))
                .SetStateAsync(vorgang.Id, TaskState.Done);
        }

        using var pruefung = database.Context();

        Assert.Empty(pruefung.DocumentExtractions
            .Where(x => x.DocumentId == belegId && !x.Confirmed));
    }

    /// <summary>
    /// <b>Ein anderer Vorgang am selben Beleg lässt die Werte in Ruhe.</b>
    /// </summary>
    /// <remarks>
    /// Ein abgehakter Zahlungsvorgang sagt nichts darüber, ob die am Beleg gelesenen Werte
    /// irgendwo angekommen sind. Nähme der Schluss sie mit, verschwände die Zahl am Beleg,
    /// weil jemand eine Rechnung bezahlt hat.
    /// </remarks>
    [Fact]
    public async Task Ein_anderer_Vorgang_am_selben_Beleg_laesst_die_Werte_stehen()
    {
        var belegId = Beleg("Statusreport Lebensversicherung", offen: 3, uebernommen: 0);

        int fremderId;

        using (var anlegen = database.Context())
        {
            var fremder = new TaskItem
            {
                HouseholdId = database.HouseholdId,
                Title = "Rechnung bezahlen",
                State = TaskState.Open,
                Source = TaskSource.InvoiceDue,
                SourceType = LinkTargetType.Document,
                SourceId = belegId,
                CreatedAt = clock.Now,
            };

            anlegen.TaskItems.Add(fremder);
            anlegen.SaveChanges();
            fremderId = fremder.Id;
        }

        using (var context = database.Context())
        {
            await new TaskService(context, clock, new ObjectLabelService(context))
                .SetStateAsync(fremderId, TaskState.Done);
        }

        using var pruefung = database.Context();

        Assert.Equal(
            3,
            pruefung.DocumentExtractions.Count(x => x.DocumentId == belegId && !x.Confirmed));
    }

    /// <summary>
    /// <b>Schon bestätigte Werte bleiben bestätigt, und die anderen werden es.</b>
    /// </summary>
    /// <remarks>
    /// <para>Der Beleg trägt beides, damit der Schluss an einer gemischten Lage gemessen
    /// wird und nicht nur an der einfachen.</para>
    /// <para><b>Was diese Prüfung <em>nicht</em> leistet:</b> Die Schranke
    /// <c>!x.Confirmed</c> im Dienst fängt sie nicht. Gemessen am 29.12.2026 — nimmt man sie
    /// weg, bleibt die Prüfung grün, und zu Recht: Eine schon bestätigte Zeile noch einmal
    /// auf bestätigt zu setzen ändert nichts. Die Schranke spart Zeilen, sie sichert nichts.
    /// Wer hier eine Prüfung dafür sucht, sucht etwas, das es nicht geben kann.</para>
    /// </remarks>
    [Fact]
    public async Task Der_Schluss_greift_nur_die_offenen_Werte()
    {
        var belegId = Beleg("Statusreport Lebensversicherung", offen: 2, uebernommen: 3);
        var vorgang = await EinzigerVorgangAsync();

        using (var context = database.Context())
        {
            await new TaskService(context, clock, new ObjectLabelService(context))
                .SetStateAsync(vorgang.Id, TaskState.Done);
        }

        using var pruefung = database.Context();

        Assert.Equal(5, pruefung.DocumentExtractions.Count(x => x.DocumentId == belegId));
        Assert.Empty(pruefung.DocumentExtractions
            .Where(x => x.DocumentId == belegId && !x.Confirmed));
    }

    private int Beleg(
        string titel, int offen, int uebernommen,
        string? art = null, string? feld = null, string? wert = null)
    {
        using var context = database.Context();

        var dokument = new Document
        {
            Title = titel,
            RelativePath = $"Versicherungen/{titel}_{Guid.NewGuid():N}.pdf",
            FileName = $"{titel}.pdf",
            Extension = ".pdf",
            Area = DocumentArea.Insurance,
            ScanKind = art,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(dokument);
        context.SaveChanges();

        for (var i = 0; i < offen + uebernommen; i++)
        {
            var benannt = i == 0 && feld is { Length: > 0 };

            context.DocumentExtractions.Add(new DocumentExtraction
            {
                DocumentId = dokument.Id,
                FieldKey = benannt ? feld! : $"feld{i}",
                Label = benannt ? feld! : $"Feld {i}",
                Value = benannt ? wert ?? string.Empty : $"{i}00,00",
                Confirmed = i >= offen,
                CreatedAt = clock.Now,
            });
        }

        context.SaveChanges();
        return dokument.Id;
    }

    private async Task<IReadOnlyList<TaskItemDto>> VorgaengeAsync()
    {
        using var context = database.Context();
        var liste = await new TaskService(context, clock, new ObjectLabelService(context)).GetListAsync();

        return [.. liste.Items.Where(i => i.Source == TaskSource.DocumentValuesOpen)];
    }

    private async Task<TaskItemDto> EinzigerVorgangAsync()
        => Assert.Single(await VorgaengeAsync());

    public void Dispose() => database.Dispose();
}
