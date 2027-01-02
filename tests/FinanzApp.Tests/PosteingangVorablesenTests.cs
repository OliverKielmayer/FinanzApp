using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Client.Pages;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Das Vorablesen im Posteingang — bevor jemand den Beleg aufschlägt.
/// </summary>
/// <remarks>
/// <para><b>Warum es das gibt.</b> Die Erkennung bestand aus einer Handvoll von Hand
/// geschriebener Leseregeln. Der Haushalt führt ein Vielfaches an Arten, und die deutliche
/// Mehrheit der abgelegten Belege trägt eine, die keine Regel je vorschlagen könnte — sie
/// fielen alle in die Auffangregel „Rechnung“. Eine Kündigungsbestätigung stand deshalb als
/// Rechnung da, und das war kein Einzelfall, sondern der Regelfall.</para>
/// <para><b>Was sich dadurch ändert und was nicht.</b> Der Vorschlag kommt jetzt aus der
/// Lesung. Abgelegt wird nach wie vor nichts ohne einen Menschen, und gelernt wird daraus
/// nichts: Wer aus einer Vermutung eine Regel macht, befestigt den ersten Irrtum.</para>
/// </remarks>
public sealed class PosteingangVorablesenTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2027, 1, 1);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    // ── Was das Modell sagt ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein gelesenes Wort, das eine geführte Art genau trifft, steht an der Zeile.
    /// </summary>
    [Fact]
    public async Task Eine_getroffene_Art_steht_an_der_Eingangszeile()
    {
        using var context = database.Context();
        Art(context, "Kündigung", DocumentArea.Insurance);
        var eingang = Wartend(context);

        Assert.Equal("Kündigung", await Dienst(context, "Kündigung").VorablesenAsync(eingang));

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        Assert.Equal("Kündigung", zeile.ReadType);
        Assert.NotNull(zeile.ReadAt);
    }

    /// <summary>
    /// Ein Wort, das auf keine geführte Art zeigt, wird verworfen.
    /// </summary>
    /// <remarks>
    /// Es als Vorschlag stehen zu lassen hieße, einen Namen anzubieten, den kein Kästchen
    /// trägt — eine Auskunft zum Abtippen und kein Vorschlag.
    /// </remarks>
    [Fact]
    public async Task Ein_Wort_ohne_gefuehrte_Art_wird_verworfen()
    {
        using var context = database.Context();
        Art(context, "Kündigung", DocumentArea.Insurance);
        var eingang = Wartend(context);

        Assert.Null(await Dienst(context, "Kündigungsbestätigung").VorablesenAsync(eingang));
        Assert.Null(context.ScanInbox.Single(x => x.Id == eingang).ReadType);
    }

    /// <summary>
    /// Auch ohne Befund gilt der Beleg als angesehen.
    /// </summary>
    /// <remarks>
    /// <b>Die Prüfung gegen den endlosen Leser.</b> Ohne gesetzten Zeitpunkt nähme sich der
    /// Dienst in jeder Runde dieselben Belege wieder vor, bei denen er nichts zu sagen hat —
    /// und jeder davon belegt das Modell für eine Minute, in der ein anderer Beleg an der
    /// Reihe gewesen wäre. Der Stapel käme nie durch.
    /// </remarks>
    [Fact]
    public async Task Auch_ohne_Befund_gilt_der_Beleg_als_angesehen()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        await Dienst(context, kind: null).VorablesenAsync(eingang);

        Assert.Equal(clock.Now, context.ScanInbox.Single(x => x.Id == eingang).ReadAt);
    }

    /// <summary>
    /// Ein Fehlschlag des Modells hält den Dienst nicht an.
    /// </summary>
    /// <remarks>
    /// Das Modell läuft als fremder Dienst auf einem anderen Rechner. Flöge der Fehler hier
    /// hinaus, stünde der Hintergrunddienst bei der ersten Störung still — und alles, was
    /// danach hereinkommt, bliebe ungelesen liegen, ohne dass es jemand merkt.
    /// </remarks>
    [Fact]
    public async Task Ein_Fehlschlag_des_Modells_haelt_den_Dienst_nicht_an()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        Assert.Null(await Dienst(context, new LauterLeser()).VorablesenAsync(eingang));
        Assert.NotNull(context.ScanInbox.Single(x => x.Id == eingang).ReadAt);
    }

    // ── Der Absender ───────────────────────────────────────────────────────────────────────

    /// <summary>Wo kein Absender steht, trägt die Lesung ihren ein.</summary>
    [Fact]
    public async Task Ein_leerer_Absender_wird_gefuellt()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        Assert.Equal(
            "Musterversicherung AG", context.ScanInbox.Single(x => x.Id == eingang).Sender);
    }

    /// <summary>
    /// Ein vorhandener Absender bleibt stehen.
    /// </summary>
    /// <remarks>
    /// Der stammt aus den Leseregeln und damit von einer Zeile des Blattes. Ihn durch eine
    /// Vermutung zu ersetzen hieße, eine Tatsache gegen eine Annahme zu tauschen — und aus
    /// dem Absender wird später eine Ablageregel gelernt.
    /// </remarks>
    [Fact]
    public async Task Ein_vorhandener_Absender_bleibt_stehen()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.Sender = "Musterwerke";
        context.SaveChanges();

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        Assert.Equal("Musterwerke", context.ScanInbox.Single(x => x.Id == eingang).Sender);
    }

    /// <summary>Ein abgelegter Beleg wird nicht mehr angefasst.</summary>
    [Fact]
    public async Task Ein_abgelegter_Beleg_wird_nicht_gelesen()
    {
        using var context = database.Context();
        Art(context, "Kündigung", DocumentArea.Insurance);
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.FiledAt = clock.Now;
        context.SaveChanges();

        Assert.Null(await Dienst(context, "Kündigung").VorablesenAsync(eingang));
        Assert.Null(context.ScanInbox.Single(x => x.Id == eingang).ReadAt);
    }

    // ── Wer den Namen sagt ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Gegen die Auffangregel gewinnt die Lesung.
    /// </summary>
    /// <remarks>
    /// <b>Der Fall, um den es geht.</b> Die Auffangregel greift per Bauart genau dann, wenn
    /// nichts Genaueres passte — sie sagt nicht „das ist eine Rechnung“, sondern „ich weiß
    /// es nicht“. Eine Kündigungsbestätigung stand deshalb als Rechnung da, obwohl das Wort
    /// Kündigung im Dateinamen stand.
    /// </remarks>
    [Fact]
    public async Task Gegen_die_Auffangregel_gewinnt_die_Lesung()
    {
        using var context = database.Context();
        Art(context, "Kündigung", DocumentArea.Insurance);
        Art(context, "Rechnung", DocumentArea.Other);

        var eingang = Wartend(context, "Rechnungsnummer 4711, zahlbar bis, MwSt, Gesamtbetrag");
        await Dienst(context, "Kündigung").VorablesenAsync(eingang);

        var zeile = Zeile(context, eingang);
        Assert.Equal("Kündigung", zeile.SuggestedType);
        Assert.Equal(DocumentArea.Insurance, Bereich(context, zeile));
        Assert.True(zeile.SuggestedByReading);
    }

    /// <summary>
    /// Wo eine eigene Regel spricht, steht keine Lesung an der Zeile.
    /// </summary>
    /// <remarks>
    /// Die Herkunft gehört zu dem Namen, der gewonnen hat. Würde sie nur sagen, dass überhaupt
    /// gelesen wurde, stünde „gelesen“ neben einem Namen, den die Regel beigesteuert hat — und
    /// die Zeile spräche die Unwahrheit über sich selbst.
    /// </remarks>
    [Fact]
    public async Task Die_Herkunft_gehoert_zum_Namen_der_gewonnen_hat()
    {
        using var context = database.Context();
        Art(context, "Gehaltsabrechnung", DocumentArea.Work);
        Art(context, "Kündigung", DocumentArea.Insurance);

        var eingang = Wartend(context, "Entgeltabrechnung: Lohnsteuer, Sozialversicherung");
        await Dienst(context, "Kündigung").VorablesenAsync(eingang);

        Assert.False(Zeile(context, eingang).SuggestedByReading);
    }

    /// <summary>Ohne Lesung keine Herkunft.</summary>
    [Fact]
    public void Ohne_Lesung_steht_keine_Herkunft_da()
    {
        using var context = database.Context();
        Art(context, "Rechnung", DocumentArea.Other);

        var eingang = Wartend(context, "Rechnungsnummer 4711, zahlbar bis, MwSt, Gesamtbetrag");

        Assert.False(Zeile(context, eingang).SuggestedByReading);
    }

    /// <summary>
    /// Gegen eine eigene Leseregel gewinnt die Lesung nicht.
    /// </summary>
    /// <remarks>
    /// Jede der eigenen Regeln ist an echten Blättern geeicht, und ihre Wörter stehen auf dem
    /// Blatt. Das Modell ist ein Ratender mit guter Trefferquote — wo eine geprüfte Regel
    /// spricht, tritt es zurück.
    /// </remarks>
    [Fact]
    public async Task Gegen_eine_eigene_Leseregel_gewinnt_die_Lesung_nicht()
    {
        using var context = database.Context();
        Art(context, "Gehaltsabrechnung", DocumentArea.Work);
        Art(context, "Kündigung", DocumentArea.Insurance);

        var eingang = Wartend(context, "Entgeltabrechnung: Lohnsteuer, Sozialversicherung");
        await Dienst(context, "Kündigung").VorablesenAsync(eingang);

        Assert.Equal("Gehaltsabrechnung", Zeile(context, eingang).SuggestedType);
    }

    /// <summary>
    /// Ohne Lesung und ohne eigene Regel bleibt die Auffangregel stehen.
    /// </summary>
    /// <remarks>
    /// Sie ist schwach, aber sie ist das Einzige, was da ist. Sie wegzunehmen hieße, beim
    /// ungelesenen Beleg ein leeres Feld zu zeigen, wo vorher wenigstens etwas stand.
    /// </remarks>
    [Fact]
    public void Ohne_Lesung_bleibt_die_Auffangregel_stehen()
    {
        using var context = database.Context();
        Art(context, "Rechnung", DocumentArea.Other);

        var eingang = Wartend(context, "Rechnungsnummer 4711, zahlbar bis, MwSt, Gesamtbetrag");

        Assert.Equal("Rechnung", Zeile(context, eingang).SuggestedType);
    }

    // ── Gerüst ─────────────────────────────────────────────────────────────────────────────


    // ── Der gelesene Absender findet sein Objekt ───────────────────────────────────────────

    /// <summary>
    /// Der gelesene Absender wird gegen die Objektsuche gehalten.
    /// </summary>
    /// <remarks>
    /// <para>Bis zum 02.01.2027 wurde er hingeschrieben und von niemandem mehr angesehen. Es
    /// gab drei Wege von einem Beleg zu seinem Objekt, und alle drei waren für einen Beleg
    /// ohne passende Leseregel zu: Die Einlieferung braucht eine erkannte Belegart, die
    /// Ablageregeln brauchen eine gelernte Regel, und der dritte läuft nur, wenn ein Mensch
    /// den Leseknopf drückt.</para>
    /// </remarks>
    [Fact]
    public async Task Der_gelesene_Absender_findet_sein_Objekt()
    {
        using var context = database.Context();
        var police = Police(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        var zeile = context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang);
        Assert.Equal(LinkTargetType.Policy, zeile.ReadTargetType);
        Assert.Equal(police, zeile.ReadTargetId);
    }

    /// <summary>
    /// Zwei Treffer sind keine Auskunft, sondern eine Frage.
    /// </summary>
    /// <remarks>
    /// Hier wird ohne Menschen geschrieben, und was ohne Aufsicht schreibt, hält sich an das
    /// engere Maß — dieselbe Regel wie bei der gelesenen Belegart.
    /// </remarks>
    [Fact]
    public async Task Zwei_Treffer_sind_keine_Auskunft()
    {
        using var context = database.Context();
        Police(context, "Musterversicherung AG");
        Police(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        var zeile = context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang);
        Assert.Null(zeile.ReadTargetType);
        Assert.Null(zeile.ReadTargetId);
    }

    /// <summary>Ohne Absender wird nicht gesucht.</summary>
    [Fact]
    public async Task Ohne_Absender_wird_nicht_gesucht()
    {
        using var context = database.Context();
        Police(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        await Dienst(context, kind: null, sender: null).VorablesenAsync(eingang);

        Assert.Null(context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang).ReadTargetType);
    }

    /// <summary>
    /// Ein gemerktes Ziel wird nicht überschrieben.
    /// </summary>
    /// <remarks>
    /// Das Lesen kann sich wiederholen, und der Mensch dazwischen kann etwas getan haben.
    /// </remarks>
    [Fact]
    public async Task Ein_gemerktes_Ziel_wird_nicht_ueberschrieben()
    {
        using var context = database.Context();
        Police(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        context.ScanInbox.Single(x => x.Id == eingang).ReadTargetType = LinkTargetType.Property;
        context.ScanInbox.Single(x => x.Id == eingang).ReadTargetId = 4711;
        context.SaveChanges();

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        var zeile = context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang);
        Assert.Equal(LinkTargetType.Property, zeile.ReadTargetType);
        Assert.Equal(4711, zeile.ReadTargetId);
    }

    // ── Was der Posteingang daraus macht ───────────────────────────────────────────────────

    /// <summary>Die Zeile schlägt das gelesene Ziel vor — und sagt, woher es kommt.</summary>
    [Fact]
    public async Task Die_Zeile_schlaegt_das_gelesene_Ziel_vor()
    {
        using var context = database.Context();
        var police = Police(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        var vorschlag = Zeile(context, eingang).SuggestedTarget;

        Assert.NotNull(vorschlag);
        Assert.Equal(LinkTargetType.Policy, vorschlag.TargetType);
        Assert.Equal(police, vorschlag.TargetId);
        Assert.Equal("Musterversicherung AG", vorschlag.ReadSender);
        Assert.Null(vorschlag.LearnedOn);
    }

    /// <summary>
    /// Ein Objekt, das es nicht mehr gibt, wird nicht vorgeschlagen.
    /// </summary>
    /// <remarks>
    /// Eine Zeile, die ein Objekt nennt, das es nicht gibt, ist schlimmer als eine ohne
    /// Vorschlag: Wer darauf drückt, hat etwas bestaetigt, das ins Leere zeigt.
    /// </remarks>
    [Fact]
    public void Ein_geloeschtes_Objekt_wird_nicht_vorgeschlagen()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.Sender = "Musterversicherung AG";
        zeile.ReadTargetType = LinkTargetType.Policy;
        zeile.ReadTargetId = 4711;
        context.SaveChanges();

        Assert.Null(Zeile(context, eingang).SuggestedTarget);
    }

    /// <summary>
    /// Eine gelernte Regel schlägt den gelesenen Absender.
    /// </summary>
    /// <remarks>
    /// Eine Regel ist eine Entscheidung, die ein Mensch schon einmal getroffen hat. Der
    /// gelesene Absender sagt nur, dass ein Name in der Ablage genau ein Objekt trifft — das
    /// ist eine Aussage über den Bestand und keine über diesen Beleg.
    /// </remarks>
    [Fact]
    public void Eine_gelernte_Regel_schlaegt_den_gelesenen_Absender()
    {
        using var context = database.Context();
        var police = Police(context, "Musterversicherung AG");
        var zweite = Police(context, "Musterleben Lebensversicherung AG");
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.Sender = "Musterversicherung AG";
        zeile.ReadTargetType = LinkTargetType.Policy;
        zeile.ReadTargetId = police;

        context.FilingRules.Add(new FilingRule
        {
            SenderPattern = "Musterversicherung AG",
            TargetType = LinkTargetType.Policy,
            TargetId = zweite,
            LearnedAt = clock.Now,
        });

        context.SaveChanges();

        var vorschlag = Zeile(context, eingang).SuggestedTarget;

        Assert.NotNull(vorschlag);
        Assert.Equal(zweite, vorschlag.TargetId);
        Assert.NotNull(vorschlag.LearnedOn);
        Assert.Null(vorschlag.ReadSender);
    }

    /// <summary>Die Begründung nennt den gelesenen Namen.</summary>
    /// <remarks>
    /// Ohne ihn hieße es nur „trifft nur dieses“, und wer nachsehen will, ob der Name
    /// überhaupt zum Blatt passt, müsste raten, welcher gemeint ist.
    /// </remarks>
    [Fact]
    public void Die_Begruendung_nennt_den_gelesenen_Namen()
    {
        var satz = ScanTriage.Begruendung(new SuggestedTargetDto
        {
            TargetType = LinkTargetType.Policy,
            TargetId = 4711,
            Label = "Musterversicherung AG",
            TargetLabel = "Versicherung",
            ReadSender = "Musterwerke GmbH",
        });

        Assert.Contains("Musterwerke GmbH", satz, StringComparison.Ordinal);
        Assert.StartsWith("vorgeschlagen · ", satz, StringComparison.Ordinal);
    }


    /// <summary>
    /// Eine Buchung zählt nicht mit, wenn der Name gezählt wird.
    /// </summary>
    /// <remarks>
    /// <para>Am echten Bestand gemessen, nicht vermutet: Zählten Buchungen mit, trafen die
    /// meisten Anbieternamen mehr als ein Objekt, und der Vorschlag blieb aus. Ohne sie fasst
    /// die Regel bei mehr als doppelt so vielen.</para>
    /// <para>Der Grund, der schwerer wiegt als die Zahl: Die Zahl gleichnamiger Buchungen
    /// wächst mit jedem Monat Kontoauszug. Würden sie mitzählen, würde die Regel umso
    /// seltener fassen, je länger der Haushalt die Anwendung benutzt.</para>
    /// </remarks>
    [Fact]
    public async Task Eine_Buchung_zaehlt_nicht_mit()
    {
        using var context = database.Context();
        var police = Police(context, "Musterversicherung AG");
        Abbuchung(context, "Musterversicherung AG");
        Abbuchung(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        var zeile = context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang);
        Assert.Equal(LinkTargetType.Policy, zeile.ReadTargetType);
        Assert.Equal(police, zeile.ReadTargetId);
    }

    /// <summary>
    /// Treffen nur Buchungen, bleibt es bei nichts.
    /// </summary>
    /// <remarks>
    /// Wo ein Beleg wirklich an eine Buchung gehört, findet sie die Bestellnummer, die auf
    /// beiden steht — ein Beweis und kein Namenstreffer.
    /// </remarks>
    [Fact]
    public async Task Treffen_nur_Buchungen_bleibt_es_bei_nichts()
    {
        using var context = database.Context();
        Abbuchung(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        Assert.Null(context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang).ReadTargetType);
    }


    /// <summary>Die Eingangsliste nennt das gefundene Objekt und seine Herkunft.</summary>
    /// <remarks>
    /// Ein Vorschlag, den man nur im Prüfschirm sieht, spart nichts: Wer wissen will, ob
    /// etwas gefunden wurde, muss dann jeden Beleg einzeln aufschlagen.
    /// </remarks>
    [Fact]
    public void Die_Eingangsliste_nennt_das_gefundene_Objekt()
    {
        var maske = File.ReadAllText(Path.Combine("Bildschirme", "Pages", "ScanInbox.razor"));

        var block = maske[maske.IndexOf("item.SuggestedTarget is { } ziel", StringComparison.Ordinal)..];
        block = block[..block.IndexOf("</div>", StringComparison.Ordinal)];

        Assert.Contains("ziel.Label", block, StringComparison.Ordinal);
        Assert.Contains("ziel.TargetLabel", block, StringComparison.Ordinal);

        // Derselbe Satz wie am Pruefschirm, nicht ein zweiter danebengeschriebener.
        Assert.Contains("ScanTriage.Begruendung(ziel)", block, StringComparison.Ordinal);
    }


    // ── Der Nachtrag, fuer Belege die laengst gelesen sind ─────────────────────────────────

    /// <summary>
    /// Ein Beleg, der schon gelesen ist, bekommt sein Objekt nachgetragen.
    /// </summary>
    /// <remarks>
    /// <para>Ohne diesen Weg hätte die Objektsuche nur neuen Belegen geholfen. Der
    /// Hintergrunddienst greift beim Lesen nur Zeilen ohne Lesezeitpunkt — ein Beleg, der
    /// vorher gelesen wurde, trägt seinen Absender längst und wird nie wieder gelesen.</para>
    /// <para>Am echten Bestand geprüft: Jeder wartende Beleg war bereits gelesen. Die
    /// Neuerung hätte für genau die Belege nichts getan, um die es ging.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_gelesener_Beleg_bekommt_sein_Objekt_nachgetragen()
    {
        using var context = database.Context();
        var police = Police(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.Sender = "Musterversicherung AG";
        zeile.ReadAt = clock.Now;
        context.SaveChanges();

        Assert.True(await Dienst(context, kind: null).ZielNachtragenAsync(eingang));

        var danach = context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang);
        Assert.Equal(LinkTargetType.Policy, danach.ReadTargetType);
        Assert.Equal(police, danach.ReadTargetId);
    }

    /// <summary>
    /// Auch wo nichts herauskommt, ist der Beleg danach angesehen.
    /// </summary>
    /// <remarks>
    /// Der Riegel gegen den Dauerlauf. Ohne den Zeitpunkt wären „nie gesucht“ und „gesucht
    /// und nichts Eindeutiges gefunden“ nicht zu unterscheiden, und der Hintergrunddienst
    /// liefe in jeder Runde erneut über dieselben Belege — jede dieser Suchen kostet
    /// spürbar Zeit.
    /// </remarks>
    [Fact]
    public async Task Auch_ohne_Treffer_ist_der_Beleg_danach_angesehen()
    {
        using var context = database.Context();
        Police(context, "Musterversicherung AG");
        Police(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.Sender = "Musterversicherung AG";
        context.SaveChanges();

        Assert.False(await Dienst(context, kind: null).ZielNachtragenAsync(eingang));

        var danach = context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang);
        Assert.Null(danach.ReadTargetType);
        Assert.NotNull(danach.ReadTargetAt);
    }

    /// <summary>Ein zweiter Nachtrag sucht nicht noch einmal.</summary>
    [Fact]
    public async Task Ein_zweiter_Nachtrag_sucht_nicht_noch_einmal()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.Sender = "Musterversicherung AG";
        context.SaveChanges();

        await Dienst(context, kind: null).ZielNachtragenAsync(eingang);

        // Erst jetzt gaebe es etwas zu finden. Wer trotzdem sucht, hat den Riegel nicht.
        Police(context, "Musterversicherung AG");

        Assert.False(await Dienst(context, kind: null).ZielNachtragenAsync(eingang));
        Assert.Null(context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang).ReadTargetType);
    }

    /// <summary>Ein abgelegter Beleg wird nicht mehr nachgetragen.</summary>
    [Fact]
    public async Task Ein_abgelegter_Beleg_wird_nicht_nachgetragen()
    {
        using var context = database.Context();
        Police(context, "Musterversicherung AG");
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.Sender = "Musterversicherung AG";
        zeile.FiledAt = clock.Now;
        context.SaveChanges();

        Assert.False(await Dienst(context, kind: null).ZielNachtragenAsync(eingang));
        Assert.Null(context.ScanInbox.AsNoTracking().Single(x => x.Id == eingang).ReadTargetAt);
    }

    /// <summary>Der Hintergrunddienst hat den zweiten Durchgang.</summary>
    /// <remarks>
    /// <para>Die Bedingung entscheidet alles: Er muss Zeilen greifen, die schon gelesen
    /// sind. Stuende dort <c>ReadAt == null</c> wie im ersten Durchgang, liefe er auf
    /// derselben Menge und traegt nie etwas nach.</para>
    /// <para><b>Gefragt ist die Rufstelle, nicht die Methode.</b> Bis zum 02.01.2027 stand
    /// hier der blosse Name: Ein Eichlauf, der den Aufruf herausnahm, lief gruen durch, weil
    /// die Methode ja noch dastand — sie wurde nur von niemandem mehr gerufen. Eine
    /// Pruefung, die das nicht trennt, belegt, dass etwas existiert, und nicht, dass es
    /// laeuft.</para>
    /// </remarks>
    [Fact]
    public void Der_Hintergrunddienst_traegt_Ziele_nach()
    {
        var quelle = File.ReadAllText(Path.Combine("Quelltext", "InboxReadWorker.cs"));

        Assert.Contains(
            "await ZieleNachtragenAsync(db, dienst, haushalt, ct);",
            quelle, StringComparison.Ordinal);

        Assert.Contains(
            "x.FiledAt == null && x.ReadTargetAt == null && x.Sender != null",
            quelle, StringComparison.Ordinal);
    }

    /// <summary>Eine Police, die die Objektsuche findet.</summary>
    private static int Police(FinanzAppDbContext context, string anbieter)
    {
        var police = new Policy
        {
            Name = "Muster bestpartner classic",
            Provider = anbieter,
            Kind = PolicyKind.Liability,
            PolicyNumber = "10020030-01",
        };

        context.Policies.Add(police);
        context.SaveChanges();
        return police.Id;
    }

/// <summary>Eine Buchung, die die Objektsuche unter demselben Namen findet.</summary>
    private void Abbuchung(FinanzAppDbContext context, string empfaenger)
    {
        var konto = context.Accounts.FirstOrDefault();

        if (konto is null)
        {
            konto = new Account
            {
                Name = "Musterbank",
                ShortName = "Muster",
                BankName = "Musterbank",
                Kind = AccountKind.Checking,
            };
            context.Accounts.Add(konto);
            context.SaveChanges();
        }

        context.Transactions.Add(new Transaction
        {
            AccountId = konto.Id,
            BookingDate = DateOnly.FromDateTime(clock.Now),
            Payee = empfaenger,
            Kind = TransactionKind.Expense,
            Amount = -42m,
            CreatedAt = clock.Now,
        });

        context.SaveChanges();
    }

    private static int Art(FinanzAppDbContext context, string name, DocumentArea bereich)
    {
        var typ = new DocumentType { Name = name, Area = bereich };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();
        return typ.Id;
    }

    /// <summary>Die Eingangszeile, wie sie der Posteingang zeigt.</summary>
    private ScanInboxItemDto Zeile(FinanzAppDbContext context, int eingangId)
        => new ScanInboxService(
                context,
                new DocumentService(
                    context, TestDatabase.PathService(root), new ObjectLabelService(context),
                    clock, new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
                clock)
            .GetAsync().GetAwaiter().GetResult()
            .Items.Single(x => x.Id == eingangId);

    /// <summary>Der Bereich, in den die vorgeschlagene Art führt — wo sie einen nennt.</summary>
    private static DocumentArea? Bereich(FinanzAppDbContext context, ScanInboxItemDto zeile)
        => context.DocumentTypes.Single(t => t.Id == zeile.SuggestedTypeId!.Value).Area;

    private int Wartend(FinanzAppDbContext context, string? text = null)
    {
        var absolut = Path.Combine(root, "Sonstiges", "Scannen0042.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(absolut)!);
        File.WriteAllText(absolut, "Beleg");

        var dokument = new Document
        {
            Title = "Scannen0042",
            RelativePath = "Sonstiges/Scannen0042.pdf",
            FileName = "Scannen0042.pdf",
            Extension = ".pdf",
            Area = DocumentArea.Other,
            ContentText = text ?? "Hiermit bestaetigen wir die Kuendigung.",
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(dokument);
        context.SaveChanges();

        var eingang = new ScanInboxItem { DocumentId = dokument.Id, CreatedAt = clock.Now };
        context.ScanInbox.Add(eingang);
        context.SaveChanges();
        return eingang.Id;
    }

    private InboxReadService Dienst(
        FinanzAppDbContext context, string? kind, string? sender = null)
        => Dienst(context, new FesterLeser(kind, sender));

    private InboxReadService Dienst(FinanzAppDbContext context, IDocumentReader leser)
    {
        // Ein einziger Dokumentdienst fuer beide Stellen: Der Leser braucht ihn zum Lesen,
        // der Leser danach zum Suchen des Objekts. Zwei eigene haetten zwei Zustaende.
        var dokumente = new DocumentService(
            context, TestDatabase.PathService(root), new ObjectLabelService(context),
            clock, new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        return new InboxReadService(
            context,
            new DocumentReadingService(
                context, dokumente, new FesteWahl(leser), new StummerDatumsleser(), clock),
            dokumente,
            clock,
            NullLogger<InboxReadService>.Instance);
    }

    /// <summary>Immer derselbe Leser — die Weiche prüft <see cref="LeserwahlTests"/>.</summary>
    private sealed class FesteWahl(IDocumentReader leser) : IDocumentReaderChoice
    {
        public IDocumentReader For(string? text) => leser;
    }

    /// <summary>
    /// Setzt kein Datum.
    /// </summary>
    /// <remarks>
    /// Der Datumsleser hängt am selben Dienst, hat mit dem Vorablesen aber nichts zu tun.
    /// Spräche er mit, trifft ein Test über die Art nebenbei eine Aussage über das Datum.
    /// </remarks>
    private sealed class StummerDatumsleser : ILocalDateReader
    {
        public bool CanRead(string? text) => false;

        public Task<DateOnly?> DatumAsync(string? text, CancellationToken ct = default)
            => Task.FromResult<DateOnly?>(null);
    }

    /// <summary>Antwortet immer dasselbe — was ein Modell antwortet, prüft kein Test.</summary>
    private sealed class FesterLeser(string? kind, string? sender) : IDocumentReader
    {
        public bool Available => true;

        public string ModelName => "prüfmodell";

        public bool Local => true;

        public Task<DocumentFacts?> ReadAsync(
            byte[] inhalt, string medientyp, string? text = null,
            IReadOnlyList<string>? arten = null, CancellationToken ct = default)
            => Task.FromResult<DocumentFacts?>(
                new DocumentFacts
                {
                    Text = text ?? string.Empty,
                    Kind = kind,
                    Sender = sender,
                    Model = "prüfmodell",
                });
    }

    /// <summary>Ein Leser, der hinausfliegt — der fremde Dienst auf dem anderen Rechner.</summary>
    private sealed class LauterLeser : IDocumentReader
    {
        public bool Available => true;

        public string ModelName => "prüfmodell";

        public bool Local => true;

        public Task<DocumentFacts?> ReadAsync(
            byte[] inhalt, string medientyp, string? text = null,
            IReadOnlyList<string>? arten = null, CancellationToken ct = default)
            => throw new HttpRequestException("Das Modell antwortet nicht.");
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
