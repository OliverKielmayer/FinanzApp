using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Client.Pages;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Was an einem Vorgang zu tun ist — und bis wann.
/// </summary>
/// <remarks>
/// <para>Die Quelle sagt, woher ein Vorgang kam; die Art sagt, was zu tun ist. Beides nebeneinander
/// und nicht ineinander: Die Herkunft ändert sich nie, die Lesart eines Menschen darf es.</para>
/// <para>Die Frist ist mehr als ein Datum. Ein Vorgang mit Frist steht im Kalender, einer ohne
/// nicht — und in einem gewachsenen Bestand hat fast kein offener Vorgang eine. Setzen ließ sie
/// sich bis hierher nur beim Anlegen.</para>
/// </remarks>
public sealed class VorgangsartTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 19);

    // ── Die Art ───────────────────────────────────────────────────────────────────────────

    /// <summary>Jede Art hat ein Wort — sonst fliegt die Anzeige auf die Nase.</summary>
    /// <remarks>
    /// Die Maske schlägt den Namen in einer Liste nach. Fehlt zu einem Wert der Eintrag,
    /// scheitert nicht der Wert, sondern die ganze Zeile — und zwar erst im Browser. Eine
    /// Aufzählung wächst leicht; diese Liste wächst nicht von selbst mit.
    /// </remarks>
    [Fact]
    public void Jede_Art_traegt_ein_Wort()
    {
        var ohne = Enum.GetValues<TaskKind>()
            .Where(k => ScanTriage.Arten.All(a => a.Wahl != k))
            .ToList();

        Assert.Empty(ohne);
    }

    /// <summary>Keine zwei Arten heißen gleich.</summary>
    [Fact]
    public void Keine_zwei_Arten_heissen_gleich()
        => Assert.Equal(
            ScanTriage.Arten.Count,
            ScanTriage.Arten.Select(a => a.Name).Distinct().Count());

    /// <summary>Die gewählte Art steht danach am Vorgang.</summary>
    [Fact]
    public async Task Die_gewaehlte_Art_steht_am_Vorgang()
    {
        using var context = database.Context();

        var neu = await Dienst(context).CreateAsync(new CreateTaskRequest
        {
            Title = "Rechnung vom Dachdecker",
            Kind = TaskKind.Pay,
        });

        Assert.Equal(TaskKind.Pay, neu.Kind);
        Assert.Equal(TaskKind.Pay, context.TaskItems.Single().Kind);
    }

    /// <summary>Ohne Wahl ist nichts Besonderes zu tun.</summary>
    [Fact]
    public async Task Ohne_Wahl_ist_nur_zu_merken()
    {
        using var context = database.Context();

        var neu = await Dienst(context).CreateAsync(new CreateTaskRequest { Title = "Irgendwas" });

        Assert.Equal(TaskKind.None, neu.Kind);
    }

    /// <summary>
    /// Die Art darf sich später anders lesen.
    /// </summary>
    /// <remarks>
    /// Anders als die Quelle: Wer beim Ansehen „bezahlen“ wählte und dann merkt, dass erst zu
    /// antworten ist, soll das hinschreiben können, statt einen zweiten Vorgang anzulegen.
    /// </remarks>
    [Fact]
    public async Task Die_Art_laesst_sich_spaeter_anders_sehen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var neu = await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Schreiben der Versicherung",
            Kind = TaskKind.Pay,
        });

        Assert.True(await dienst.SetKindAsync(neu.Id, TaskKind.Reply));
        Assert.Equal(TaskKind.Reply, context.TaskItems.Single().Kind);
    }

    /// <summary>Zu einem Vorgang, den es nicht gibt, lässt sich nichts setzen.</summary>
    [Fact]
    public async Task Ohne_Vorgang_wird_keine_Art_gesetzt()
    {
        using var context = database.Context();

        Assert.False(await Dienst(context).SetKindAsync(99999, TaskKind.Pay));
    }

    // ── Gibt es den Vorgang schon ─────────────────────────────────────────────────────────

    /// <summary>
    /// Zeigt schon ein Vorgang auf den Beleg, landet die Entscheidung trotzdem.
    /// </summary>
    /// <remarks>
    /// <para><b>Im Probelauf gefunden, nicht im Testlauf.</b> Alle Prüfungen waren grün, die
    /// Eichung bestanden — und am Schirm wählte „bezahlen, bis Ende Januar“ nichts aus, weil
    /// zu dem Beleg längst ein Vorgang lief. Die Dublettenschranke gab den vorhandenen zurück
    /// und warf alles weg, was sonst noch mitkam. Die Maske zeigte eine Bestätigung.</para>
    /// <para>Dass ein zweiter Vorgang nicht entsteht, ist richtig. Dass die Entscheidung dabei
    /// verfällt, war es nie.</para>
    /// </remarks>
    [Fact]
    public async Task Am_vorhandenen_Vorgang_wird_die_Entscheidung_nachgetragen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var erster = await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Scannen_0002",
            SourceType = LinkTargetType.Document,
            SourceId = 4711,
        });

        var zweiter = await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Scannen_0002",
            SourceType = LinkTargetType.Document,
            SourceId = 4711,
            Kind = TaskKind.Pay,
            DueOn = new DateOnly(2027, 1, 31),
            RemindDaysBefore = 7,
        });

        // Derselbe Vorgang, kein zweiter.
        Assert.Equal(erster.Id, zweiter.Id);
        Assert.Single(context.TaskItems);

        var danach = context.TaskItems.Single();

        Assert.Equal(TaskKind.Pay, danach.Kind);
        Assert.Equal(new DateOnly(2027, 1, 31), danach.DueOn);
        Assert.Equal(7, danach.RemindDaysBefore);

        // Und die Zeile, die zurückkommt, sagt dasselbe — sonst stünde am Schirm der alte
        // Stand, während in der Ablage der neue steht.
        Assert.Equal(TaskKind.Pay, zweiter.Kind);
        Assert.Equal(new DateOnly(2027, 1, 31), zweiter.DueOn);
    }

    /// <summary>
    /// „Nur ablegen“ nimmt einem vorhandenen Vorgang nichts weg.
    /// </summary>
    /// <remarks>
    /// Keine Art und keine Frist sind keine Entscheidung, sondern ihr Ausbleiben. Würden sie
    /// nachgetragen, löschte jeder Beleg, den jemand bloß ablegt, die Frist eines Vorgangs,
    /// die ein anderer gesetzt hat — und zwar lautlos.
    /// </remarks>
    [Fact]
    public async Task Ohne_Entscheidung_bleibt_am_vorhandenen_Vorgang_alles_stehen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Scannen_0002",
            SourceType = LinkTargetType.Document,
            SourceId = 4711,
            Kind = TaskKind.Cancel,
            DueOn = new DateOnly(2027, 1, 31),
            RemindDaysBefore = 7,
        });

        await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Scannen_0002",
            SourceType = LinkTargetType.Document,
            SourceId = 4711,
        });

        var danach = context.TaskItems.Single();

        Assert.Equal(TaskKind.Cancel, danach.Kind);
        Assert.Equal(new DateOnly(2027, 1, 31), danach.DueOn);
        Assert.Equal(7, danach.RemindDaysBefore);
    }

    /// <summary>Eine neue Frist bringt ihren eigenen Vorlauf mit — auch den fehlenden.</summary>
    /// <remarks>
    /// Der Vorlauf gehört zur Frist und nicht zum Vorgang. Bliebe er beim Verschieben stehen,
    /// erinnerte der Vorgang nach einem Wechsel von „sieben Tage vorher“ auf gar keine
    /// Erinnerung weiter — an einem Tag, den niemand mehr gewählt hat.
    /// </remarks>
    [Fact]
    public async Task Eine_neue_Frist_bringt_ihren_Vorlauf_mit()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Scannen_0002",
            SourceType = LinkTargetType.Document,
            SourceId = 4711,
            DueOn = new DateOnly(2027, 1, 31),
            RemindDaysBefore = 7,
        });

        await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Scannen_0002",
            SourceType = LinkTargetType.Document,
            SourceId = 4711,
            DueOn = new DateOnly(2027, 2, 28),
        });

        var danach = context.TaskItems.Single();

        Assert.Equal(new DateOnly(2027, 2, 28), danach.DueOn);
        Assert.Null(danach.RemindDaysBefore);
    }

    // ── Die Maske steht in einer Huelle, die wachsen muss ─────────────────────────────────

    /// <summary>
    /// Die Fristmaske sitzt in einer Hülle, die wachsen darf — und die Regel dazu steht.
    /// </summary>
    /// <remarks>
    /// <para><b>Im Probelauf gefunden, nicht im Testlauf.</b> Die Maske übernahm die Hülle
    /// der Umbenennen-Maske. Die trägt sonst nur Text und darf deshalb auf ihre
    /// Inhaltsbreite schrumpfen — gemessen 239 Pixel, während die Zeile mit den Knöpfen
    /// darum 1209 breit war. Das zweite Feld rutschte unter das erste, die Knöpfe blieben
    /// oben: zwei Masken statt einer.</para>
    /// <para><b>Beide Seiten, nicht eine.</b> Eine Prüfung, die nur den Klassennamen im
    /// Markup sucht, ist grün, wenn die Regel im Stilblatt fehlt — und umgekehrt. Ein
    /// Klassenname ohne Regel ist ein Wort ohne Wirkung. Siehe
    /// <c>Zwei Wege, dieselbe Zeile</c>: Was an zwei Stellen stimmen muss, wird an beiden
    /// geprüft oder an keiner.</para>
    /// </remarks>
    [Fact]
    public void Die_Fristmaske_sitzt_in_einer_Huelle_die_waechst()
    {
        var seite = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "Tasks.razor"));
        var stil = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

        // Die Hülle, in der die Fristfelder stehen, trägt die Klasse.
        var block = seite[seite.IndexOf("dating == item.Id", StringComparison.Ordinal)..];
        block = block[..block.IndexOf("deadline-add", StringComparison.Ordinal)];

        // Am Attribut und nicht am Wort: Die Bemerkung darüber nennt die Klasse auch, und
        // eine Suche nach dem blossen Wort bestand an ihr, während das Markup sie längst
        // verloren hatte. Siehe „Ein Name, zwei Bedeutungen".
        Assert.Contains("class=\"work-match-text work-match-grow\"", block);

        // Und die Klasse bewirkt etwas.
        var regel = stil[stil.IndexOf(".work-match-grow", StringComparison.Ordinal)..];
        regel = regel[..(regel.IndexOf('}') + 1)];

        Assert.Contains("flex", regel);
        Assert.DoesNotContain("flex: 0 0", regel);
    }

    // ── Ein Hinweis muss lesbar sein, auch auf dem Telefon ───────────────────────────────

    /// <summary>
    /// Ein Zusatz ohne <c>multiline</c> ist ein kurzer Wert und kein Satz.
    /// </summary>
    /// <remarks>
    /// <para><b>Zum zweiten Mal dieselbe Falle.</b> <c>work-match-why</c> schneidet in einer
    /// Zeile ab — richtig für einen Nebenwert, falsch für einen Hinweis, den jemand lesen
    /// soll. Am 15.12.2026 endete so der Rat unter dem Kennwortfeld des Postfachs nach der
    /// Hälfte; <c>.multiline</c> entstand deswegen. Am 19.12.2026 stand unter der neuen
    /// Fristmaske „Ohne Frist steht der Vorgang in k…“, und zwei Zeilen weiter traf es die
    /// Umbenennen-Maske genauso — seit jeher.</para>
    /// <para><b>Darum eine Liste und keine Textregel.</b> Was in so einem Zusatz steht, kommt
    /// oft aus einem Ausdruck: <c>@fehler</c> und <c>Fristhinweis(…)</c> tragen ihren Satz
    /// nicht im Markup, und keine Suche nach einem Punkt findet sie. Wer einen neuen Zusatz
    /// ohne <c>multiline</c> schreibt, muss ihn hier eintragen — und dabei entscheiden, ob er
    /// wirklich ein Wert ist.</para>
    /// </remarks>
    [Fact]
    public void Ein_Zusatz_ohne_multiline_ist_ein_kurzer_Wert()
    {
        // Kurze Werte und Beschriftungen: eine Zeile, Abschneiden ist richtig.
        var werte = new[]
        {
            "Ordner werden geholt",
            "Wohin?",
            "Wird geholt",
            "@inhalt.From",
            "@mail.From",
            "@(fund.Evidence",

            // Aus dem Umbau auf Zeichen statt Saetze, 20.12.2026. Jeder dieser drei war
            // vorher ein Satz mit multiline; was blieb, ist die Angabe selbst. Abschneiden
            // ist hier richtig, denn mehr steht nicht dahinter.
            "aus der HTML-Fassung",
            "gekürzt",
            "nur der Titel wird deiner",
        };

        var ordner = Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages");
        var klagen = new List<string>();
        var gesehen = 0;

        foreach (var datei in Directory.GetFiles(ordner, "*.razor"))
        {
            var text = File.ReadAllText(datei);
            const string suche = "class=\"work-match-why";

            for (var p = text.IndexOf(suche, StringComparison.Ordinal); p >= 0;
                 p = text.IndexOf(suche, p + 1, StringComparison.Ordinal))
            {
                gesehen++;

                var ab = p + suche.Length;

                // Trägt er multiline, ist er als Satz gemeint und in Ordnung.
                if (text[ab] != '"') { continue; }

                var roh = text[(ab + 2)..Math.Min(ab + 122, text.Length)];
                var inhalt = string.Join(' ', roh.Split(
                    (char[]?)null, StringSplitOptions.RemoveEmptyEntries));

                if (!werte.Any(w => inhalt.StartsWith(w, StringComparison.Ordinal)))
                {
                    klagen.Add($"{Path.GetFileName(datei)}: "
                               + $"{inhalt[..Math.Min(40, inhalt.Length)]}");
                }
            }
        }

        // Wie weit sie wirklich sieht. Ohne das hier ist eine Regel, die nur noch in eine
        // Datei schaut, genauso grün wie eine, die alle liest — gemessen am 19.12.2026,
        // als genau diese Mutation nichts rot machte. Siehe „Prüfung erst eichen".
        Assert.True(gesehen > 12, $"Nur {gesehen} Zusätze angesehen — die Suche greift zu kurz.");

        Assert.Empty(klagen);
    }

    // ── Die Frist ─────────────────────────────────────────────────────────────────────────

    /// <summary>Eine Frist lässt sich nachtragen.</summary>
    [Fact]
    public async Task Eine_Frist_laesst_sich_nachtragen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var neu = await dienst.CreateAsync(new CreateTaskRequest { Title = "Ohne Frist geboren" });

        Assert.Null(neu.DueOn);
        Assert.True(await dienst.SetDueAsync(neu.Id, new DateOnly(2027, 1, 31), 7));

        var danach = context.TaskItems.Single();

        Assert.Equal(new DateOnly(2027, 1, 31), danach.DueOn);
        Assert.Equal(7, danach.RemindDaysBefore);
    }

    /// <summary>Eine Frist lässt sich auch wieder wegnehmen.</summary>
    [Fact]
    public async Task Die_Frist_laesst_sich_wegnehmen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var neu = await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Mit Frist geboren",
            DueOn = new DateOnly(2027, 1, 31),
            RemindDaysBefore = 3,
        });

        Assert.True(await dienst.SetDueAsync(neu.Id, null, null));

        var danach = context.TaskItems.Single();

        Assert.Null(danach.DueOn);
        Assert.Null(danach.RemindDaysBefore);
    }

    /// <summary>
    /// Ein Vorlauf ohne Frist wird abgewiesen, nicht stillschweigend fallengelassen.
    /// </summary>
    /// <remarks>
    /// Dieselbe Schranke wie beim Anlegen, und aus demselben Grund: Ohne Frist gibt es keinen
    /// Tag, von dem aus zurückzurechnen wäre. Der Vorlauf stünde im Feld, der Vorgang rückte
    /// nie vor, und niemand erführe warum.
    /// </remarks>
    [Fact]
    public async Task Ein_Vorlauf_ohne_Frist_wird_abgewiesen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var neu = await dienst.CreateAsync(new CreateTaskRequest { Title = "Ohne Frist" });

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.SetDueAsync(neu.Id, null, 7));

        Assert.Contains("Frist", fehler.Message);
        Assert.Null(context.TaskItems.Single().RemindDaysBefore);
    }

    /// <summary>Ein Vorlauf unter null ergibt nichts.</summary>
    [Fact]
    public async Task Ein_Vorlauf_unter_null_wird_abgewiesen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var neu = await dienst.CreateAsync(new CreateTaskRequest { Title = "Mit Frist" });

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.SetDueAsync(neu.Id, new DateOnly(2027, 1, 31), -1));
    }

    /// <summary>
    /// Einem wiederkehrenden Vorgang die Frist zu nehmen, wird abgewiesen.
    /// </summary>
    /// <remarks>
    /// Es wäre kein Löschen eines Feldes, sondern das stille Abschalten der Wiederholung: Der
    /// Nachfolger rechnet von der Frist aus. Ohne sie käme nie wieder einer, und in der Maske
    /// stünde weiter „alle drei Monate“.
    /// </remarks>
    [Fact]
    public async Task Einem_wiederkehrenden_Vorgang_bleibt_die_Frist()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var neu = await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Alle drei Monate",
            DueOn = new DateOnly(2027, 3, 1),
            RepeatUnit = RecurrenceUnit.Month,
            RepeatEvery = 3,
        });

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.SetDueAsync(neu.Id, null, null));

        Assert.Contains("wiederholt", fehler.Message);
        Assert.Equal(new DateOnly(2027, 3, 1), context.TaskItems.Single().DueOn);
    }

    /// <summary>
    /// Verschiebt man die Frist einer Wiederholung, wandert der Anker mit.
    /// </summary>
    /// <remarks>
    /// Von ihm aus rechnet der Nachfolger. Bliebe er stehen, käme nach dem Verschieben der
    /// alte Termin wieder heraus — und das Verschieben wäre folgenlos, ohne dass es auffiele.
    /// </remarks>
    [Fact]
    public async Task Beim_Verschieben_wandert_der_Anker_mit()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var neu = await dienst.CreateAsync(new CreateTaskRequest
        {
            Title = "Alle drei Monate",
            DueOn = new DateOnly(2027, 3, 1),
            RepeatUnit = RecurrenceUnit.Month,
            RepeatEvery = 3,
        });

        await dienst.SetDueAsync(neu.Id, new DateOnly(2027, 4, 15), null);

        Assert.Equal(new DateOnly(2027, 4, 15), context.TaskItems.Single().RepeatAnchor);
    }

    /// <summary>Zu einem Vorgang, den es nicht gibt, lässt sich keine Frist setzen.</summary>
    [Fact]
    public async Task Ohne_Vorgang_wird_keine_Frist_gesetzt()
    {
        using var context = database.Context();

        Assert.False(await Dienst(context).SetDueAsync(99999, new DateOnly(2027, 1, 1), null));
    }

    // ── Was auf dem Schirm steht ──────────────────────────────────────────────────────────

    /// <summary>
    /// Der Hauptschalter sagt, dass er einen Vorgang mitnimmt.
    /// </summary>
    /// <remarks>
    /// Ohne das verfiele die Wahl stumm: Wer „bezahlen“ wählt und den ersten Knopf drückt,
    /// bekäme einen abgelegten Beleg und nichts, was ihn ans Bezahlen erinnert.
    /// </remarks>
    [Theory]
    [InlineData(false, true, TaskKind.None, "Ablegen und weiter")]
    [InlineData(false, false, TaskKind.None, "Ablegen und fertig")]
    [InlineData(true, true, TaskKind.None, "Zuordnen und weiter")]
    [InlineData(true, false, TaskKind.None, "Zuordnen und fertig")]
    [InlineData(false, true, TaskKind.Pay, "Ablegen und Vorgang")]
    [InlineData(true, false, TaskKind.Cancel, "Zuordnen und Vorgang")]
    public void Am_Hauptschalter_steht_was_er_tut(
        bool mitObjekt, bool esFolgtEiner, TaskKind art, string erwartet)
        => Assert.Equal(erwartet, ScanTriage.Hauptschalter(mitObjekt, esFolgtEiner, art));

    /// <summary>Die Zeile über dem Block sagt, was die Entscheidung bedeutet.</summary>
    [Theory]
    [InlineData(TaskKind.None, "", "nur ablegen")]
    [InlineData(TaskKind.None, "2027-01-31", "nur ablegen")]
    [InlineData(TaskKind.Pay, "", "bezahlen · ohne Frist")]
    [InlineData(TaskKind.Pay, "2027-01-31", "bezahlen · bis 31.01.2027")]
    [InlineData(TaskKind.Cancel, "unsinn", "kündigen · ohne Frist")]
    public void Die_Zeile_darueber_sagt_die_Entscheidung(
        TaskKind art, string frist, string erwartet)
        => Assert.Equal(erwartet, ScanTriage.Tunliste(art, frist));

    /// <summary>
    /// Der Hinweis nennt den Kalender — denn genau daran liegt es.
    /// </summary>
    /// <remarks>
    /// Dass ein Vorgang mit Frist dort steht und einer ohne nicht, ist die Regel, an der im
    /// Bestand fast jeder offene Vorgang vorbeilief. Sie stand nirgends am Schirm, wo die
    /// Entscheidung fällt.
    /// </remarks>
    [Fact]
    public void Ohne_Frist_sagt_der_Hinweis_dass_kein_Kalender_ihn_kennt()
    {
        var satz = ScanTriage.Fristhinweis(null, null);

        Assert.Contains("Ohne Frist", satz);
        Assert.Contains("Kalender", satz);
    }

    /// <summary>Mit Frist nennt der Hinweis den Tag.</summary>
    [Fact]
    public void Mit_Frist_nennt_der_Hinweis_den_Tag()
    {
        var satz = ScanTriage.Fristhinweis(new DateOnly(2027, 1, 31), null);

        Assert.Contains("31.01.2027", satz);
        Assert.Contains("Kalender", satz);
    }

    /// <summary>Mit Vorlauf nennt der Hinweis auch den Tag, ab dem erinnert wird.</summary>
    /// <remarks>
    /// Die Zahl allein sagt wenig. „Sieben Tage vorher“ ist eine Rechnung, die niemand im Kopf
    /// macht, während er auf ein Datumsfeld sieht.
    /// </remarks>
    [Theory]
    [InlineData(7, "24.01.2027")]
    [InlineData(1, "30.01.2027")]
    [InlineData(31, "31.12.2026")]
    public void Mit_Vorlauf_nennt_der_Hinweis_den_ersten_Tag(int vorlauf, string erwartet)
        => Assert.Contains(erwartet, ScanTriage.Fristhinweis(new DateOnly(2027, 1, 31), vorlauf));

    /// <summary>Ein Vorlauf von null erinnert am Tag der Frist, und sagt das auch.</summary>
    [Fact]
    public void Ein_Vorlauf_von_null_erinnert_am_selben_Tag()
        => Assert.Contains(
            "am selben Tag", ScanTriage.Fristhinweis(new DateOnly(2027, 1, 31), 0));

    /// <summary>Ein Tag heißt Tag und nicht Tage.</summary>
    [Fact]
    public void Ein_Tag_heisst_Tag()
    {
        var satz = ScanTriage.Fristhinweis(new DateOnly(2027, 1, 31), 1);

        Assert.Contains("1 Tag ", satz);
        Assert.DoesNotContain("1 Tage", satz);
    }

    // ── In der Vorgangsliste ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Art steht in der Zeile — und „nur merken“ steht nicht da.
    /// </summary>
    /// <remarks>
    /// Stünde es an jeder zweiten Zeile, sähe man die anderen nicht mehr. Nur was vom
    /// Normalfall abweicht, verdient Platz.
    /// </remarks>
    [Theory]
    [InlineData(TaskKind.None, null)]
    [InlineData(TaskKind.Pay, "bezahlen")]
    [InlineData(TaskKind.Reply, "antworten")]
    [InlineData(TaskKind.Cancel, "kündigen")]
    public void In_der_Zeile_steht_was_zu_tun_ist(TaskKind art, string? erwartet)
        => Assert.Equal(erwartet, Tasks.Artname(art));

    /// <summary>Die Art steht ganz vorn — sie ist die wichtigste Auskunft der Zeile.</summary>
    [Fact]
    public void Die_Art_steht_vorn_in_der_Zeile()
    {
        var zeile = Tasks.Describe(
            new TaskItemDto
            {
                Id = 1,
                Title = "Rechnung vom Dachdecker",
                Detail = "Eine Beschreibung",
                HasMail = false,
                CreatedOn = new DateOnly(2026, 12, 19),
                State = TaskState.Open,
                Source = TaskSource.Manual,
                Kind = TaskKind.Pay,
                DaysOverdue = 0,
            },
            new DateOnly(2026, 12, 19));

        Assert.StartsWith("bezahlen", zeile, StringComparison.Ordinal);
        Assert.Contains("Eine Beschreibung", zeile);
    }

    // ── Gerüst ────────────────────────────────────────────────────────────────────────────

    private TaskService Dienst(FinanzAppDbContext context)
        => new(context, clock, new ObjectLabelService(context));

    public void Dispose() => database.Dispose();
}
