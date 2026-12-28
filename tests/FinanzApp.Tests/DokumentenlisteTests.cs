using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Deckel auf der Dokumentenliste und die Spalten, die fuer sich scrollen.
/// </summary>
/// <remarks>
/// <para>Gemessen am echten Bestand waren das hundertneunundsiebzig Zeilen und zwoelftausend
/// Bildpunkte — der laengste Bildschirm der Anwendung. Zwei Dinge halten das jetzt klein,
/// und beide sind still: Faellt eines aus, sieht die Seite genauso aus wie vorher, nur
/// laenger. Niemand bemerkt das an einem Tag mit zwanzig Belegen.</para>
/// <para>Beim Bauen ist genau das zweimal passiert — einmal fehlte dem Raster die eigene
/// Hoehe, einmal nahm eine spezifischere Regel der Spalte ihre Flex-Form zurueck, sobald ein
/// Beleg offen war. Beides sah bei fluechtigem Blick richtig aus.</para>
/// </remarks>
public sealed class DokumentenlisteTests
{
    private static string Maske()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "Documents.razor"));

    private static string Stilblatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    /// <summary>Der Block ab Tabletbreite, in dem die Spalten ihre Hoehe bekommen.</summary>
    private static string AbTablet()
    {
        var text = Stilblatt();
        var anfang = text.IndexOf("@media (min-width: 768px)", StringComparison.Ordinal);
        Assert.True(anfang >= 0, "Den Block ab Tabletbreite gibt es nicht mehr.");

        var naechster = text.IndexOf("@media", anfang + 10, StringComparison.Ordinal);
        return naechster < 0 ? text[anfang..] : text[anfang..naechster];
    }

    // ── Der Deckel ─────────────────────────────────────────────────────────────────────

    /// <summary>Die Liste zeigt nur einen Ausschnitt.</summary>
    /// <remarks>
    /// Ohne das stehen alle Belege untereinander. Das faellt erst auf, wenn es viele sind —
    /// und dann ist es laengst so.
    /// </remarks>
    [Fact]
    public void Die_Liste_zeigt_nur_einen_Ausschnitt()
    {
        Assert.Contains("documents.Take(gezeigt)", Maske(), StringComparison.Ordinal);
    }

    /// <summary>Unter dem Ausschnitt steht ein Knopf, der nachlegt.</summary>
    /// <remarks>
    /// Ein Deckel ohne Knopf ist kein Deckel, sondern ein Verlust: Die uebrigen Belege waeren
    /// ueber die Maske gar nicht mehr erreichbar.
    /// </remarks>
    [Fact]
    public void Unter_dem_Ausschnitt_steht_ein_Knopf()
    {
        var maske = Maske();

        Assert.Contains("documents.Count > gezeigt", maske, StringComparison.Ordinal);
        Assert.Contains("MehrZeigen", maske, StringComparison.Ordinal);
        Assert.Contains("gezeigt += Nachschlag", maske, StringComparison.Ordinal);
    }

    /// <summary>Der Knopf sagt, wie viele es insgesamt sind.</summary>
    /// <remarks>
    /// Sonst verschweigt der Deckel, wie viel er zudeckt — und wer fuenfzig Zeilen sieht,
    /// haelt fuenfzig fuer alles.
    /// </remarks>
    [Fact]
    public void Der_Knopf_nennt_die_Gesamtzahl()
    {
        Assert.Contains("@gezeigt von @documents.Count", Maske(), StringComparison.Ordinal);
    }

    /// <summary>Jeder neue Blick faengt wieder oben an.</summary>
    /// <remarks>
    /// Bliebe der Deckel offen, stuenden nach einer Suche mit drei Treffern immer noch
    /// hundertfuenfzig Zeilen bereit — und beim naechsten Filter waere nicht mehr zu sagen,
    /// warum gerade so viele.
    /// </remarks>
    [Fact]
    public void Jeder_neue_Blick_faengt_oben_an()
    {
        var maske = Maske();
        var laden = maske.IndexOf("protected override async Task LoadAsync()", StringComparison.Ordinal);
        Assert.True(laden >= 0, "LoadAsync gibt es nicht mehr.");

        var ende = maske.IndexOf("\n    }", laden, StringComparison.Ordinal);
        Assert.Contains("gezeigt = Nachschlag;", maske[laden..ende], StringComparison.Ordinal);
    }

    /// <summary>Die Zahl unter der Liste nennt den Ausschnitt neben dem Bestand.</summary>
    /// <remarks>
    /// <para><b>Hier stand bis zum 19.12.2026 das Gegenteil</b>, mit dieser Begruendung: „Sie
    /// zaehlt den Bestand und nicht den Ausschnitt. Zeigte sie den Ausschnitt, haette man zwei
    /// Zahlen, die dasselbe zu sagen scheinen und es nicht tun." Die Sorge war richtig — zwei
    /// lose Zahlen nebeneinander sind nicht zu lesen.</para>
    /// <para>Mit den Faechern wurde der Preis dafuer sichtbar: Unter einem Fach mit einem
    /// einzigen Beleg stand die volle Bestandszahl. Das ist keine Aussage ueber den Bestand,
    /// sondern eine falsche ueber das, was man sieht.</para>
    /// <para>Die Form „eins von vielen" loest beides: Es sind keine zwei Behauptungen, sondern eine.
    /// Sie ist dieselbe wie bei den Konten (<c>FilteredCount von TotalCount</c>) — ein zweiter
    /// Satzbau fuer dieselbe Aussage waere eine Sprache mehr, die niemand gelernt hat. Sind
    /// beide Zahlen gleich, steht weiterhin nur eine.</para>
    /// <para>Die Bestandszahl selbst bleibt unangetastet: Sie traegt die Uebersicht und die
    /// Zahl neben „ohne Objekt". Siehe
    /// <c>PropertyDocumentFilterTests.Die_Zahlen_am_Kopf_zaehlen_den_ganzen_Bestand</c>.</para>
    /// </remarks>
    [Fact]
    public void Der_Fuss_nennt_den_Ausschnitt_neben_dem_Bestand()
    {
        Assert.Contains("@Fusszeile(gefiltert, total)", Maske(), StringComparison.Ordinal);

        // Nicht mehr die alte Form -- sonst stuenden beide da und niemand wuesste, welche gilt.
        Assert.DoesNotContain("@total @(total == 1 ?", Maske(), StringComparison.Ordinal);
    }

    // ── Die Spalten, die fuer sich scrollen ────────────────────────────────────────────

    /// <summary>Die Liste steht in einem eigenen Rahmen.</summary>
    [Fact]
    public void Die_Liste_steht_in_einem_eigenen_Rahmen()
    {
        var maske = Maske();

        Assert.Contains("<div class=\"doc-list\">", maske, StringComparison.Ordinal);

        // Der Rahmen umschliesst die Liste und nicht die Suche: Stuende die Suche darin,
        // scrollte sie mit aus dem Bild — und genau das soll er verhindern.
        var rahmen = maske.IndexOf("<div class=\"doc-list\">", StringComparison.Ordinal);
        var suche = maske.IndexOf("class=\"searchbar\"", StringComparison.Ordinal);
        var filter = maske.IndexOf("class=\"filter-chips\"", StringComparison.Ordinal);

        Assert.True(suche < rahmen, "Das Suchfeld steht im Rahmen und scrollt mit.");
        Assert.True(filter < rahmen, "Die Filterreihe steht im Rahmen und scrollt mit.");
    }

    /// <summary>
    /// Das Raster hat eine eigene Hoehe — ohne sie erben die Spalten keine.
    /// </summary>
    /// <remarks>
    /// Daran ist der erste Versuch gescheitert: Alle Regeln waren da, die Spalte trug
    /// <c>height: 100%</c>, und die Seite blieb trotzdem zwoelftausend Bildpunkte lang. Ein
    /// Prozentsatz von nichts ist nichts.
    /// </remarks>
    [Fact]
    public void Das_Raster_hat_eine_eigene_Hoehe()
    {
        var block = AbTablet();
        var regel = Regex.Match(block, @"\.doc-split \{[^}]*\}", RegexOptions.Singleline);

        Assert.True(regel.Success, "Das Raster hat ab Tabletbreite keine eigene Regel mehr.");
        Assert.Contains("height: 100%", regel.Value, StringComparison.Ordinal);
        Assert.Contains("align-items: stretch", regel.Value, StringComparison.Ordinal);
    }

    /// <summary>Der Rahmen scrollt fuer sich, die Seite nicht.</summary>
    [Fact]
    public void Der_Rahmen_scrollt_fuer_sich()
    {
        var block = AbTablet();

        Assert.Contains(".app-main:has(.doc-split)", block, StringComparison.Ordinal);
        Assert.Contains(".app-content:has(.doc-split)", block, StringComparison.Ordinal);

        var liste = Regex.Match(block, @"\.doc-list \{[^}]*\}", RegexOptions.Singleline);
        Assert.True(liste.Success, "Der Rahmen hat ab Tabletbreite keine Regel.");
        Assert.Contains("overflow-y: auto", liste.Value, StringComparison.Ordinal);

        // Ohne das streckt sich der Rahmen auf seinen Inhalt, statt zu scrollen.
        Assert.Contains("min-height: 0", liste.Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Spalte behaelt ihre Flex-Form auch mit geoeffnetem Beleg.
    /// </summary>
    /// <remarks>
    /// Die Regel, die das Verstecken vom Telefon wieder aufhebt, ist spezifischer als die
    /// Spalte selbst. Stand dort <c>display: block</c>, nahm sie der Spalte beim Anklicken
    /// eines Belegs ihre Form zurueck — die Liste hoerte auf zu scrollen und die Seite wuchs
    /// von achthundert auf siebentausend Bildpunkte. Am Bildschirm gemessen; im Quelltext
    /// sah beides richtig aus.
    /// </remarks>
    [Fact]
    public void Die_Spalte_behaelt_ihre_Form_mit_geoeffnetem_Beleg()
    {
        var block = AbTablet();
        var regel = Regex.Match(
            block, @"\.doc-split\.detail-open \.doc-master \{[^}]*\}", RegexOptions.Singleline);

        Assert.True(regel.Success, "Die Regel fuer die Spalte mit offenem Beleg fehlt.");
        Assert.Contains("display: flex", regel.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("display: block", regel.Value, StringComparison.Ordinal);
    }

    // ── Der Haken fuer alles ───────────────────────────────────────────────────────────

    /// <summary>
    /// Der Haken oben nimmt jeden Treffer des Filters, nicht jede gezeichnete Zeile.
    /// </summary>
    /// <remarks>
    /// <para>Der Deckel begrenzt, was gezeichnet wird. Naehme der Haken nur die gezeichneten,
    /// haetten „alle" und „alle" zwei Bedeutungen -- eine davon abhaengig von der
    /// Fenstergroesse. Wer siebzig Treffer vor sich hat und fuenfzig gezeichnet sieht, haengt
    /// dann fuenfzig Belege an ein Objekt und glaubt, es waeren alle.</para>
    /// <para><b>Das faellt niemandem auf.</b> Die Meldung des Servers nennt die Zahl, die
    /// angekommen ist, und fuenfzig klingt nicht falsch. Die zwanzig fehlen erst Wochen
    /// spaeter, wenn jemand sie sucht.</para>
    /// <para>Der naheliegende Rueckbau ist <c>documents.Take(gezeigt)</c> -- er sieht
    /// sparsamer aus und waere genau der Fehler. Danach wird hier gesucht.</para>
    /// </remarks>
    [Fact]
    public void Der_Haken_oben_nimmt_jeden_Treffer()
    {
        var maske = Maske();
        var start = maske.IndexOf("private void AlleUmschalten(", StringComparison.Ordinal);
        Assert.True(start >= 0, "AlleUmschalten gibt es nicht mehr.");

        var ende = maske.IndexOf("\n    }", start, StringComparison.Ordinal);
        var rumpf = maske[start..ende];

        Assert.Contains("documents.Select(", rumpf, StringComparison.Ordinal);
        Assert.DoesNotContain("gezeigt", rumpf, StringComparison.Ordinal);
        Assert.DoesNotContain("Take(", rumpf, StringComparison.Ordinal);
    }

    /// <summary>Die Zahl steht vor dem Klick, nicht erst danach in der Leiste.</summary>
    /// <remarks>
    /// „Alle waehlen" allein ist eine Zusage ohne Groesse. Neben fuenfzig sichtbaren Zeilen
    /// liest sie sich als fuenfzig, und die Leiste nennt hinterher siebzig -- da ist der
    /// Haken schon gesetzt.
    /// </remarks>
    [Fact]
    public void Die_Kopfzeile_nennt_die_Zahl_vor_dem_Klick()
    {
        Assert.Contains("Alle @documents.Count ", Maske(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Was der Deckel zurueckhaelt, steht nur da, wo er ueberhaupt etwas zurueckhaelt.
    /// </summary>
    /// <remarks>
    /// Die Folge gehoert an die Stelle, an der sie eintreten kann -- sonst ist sie
    /// Erklaerung. Steht die Zeile ausserhalb ihrer Bedingung, meldet sie bei dreiundzwanzig
    /// Treffern „0 davon stehen noch nicht in der Liste".
    /// </remarks>
    [Fact]
    public void Die_zurueckgehaltenen_stehen_nur_wo_es_welche_gibt()
    {
        var maske = Maske();
        var satz = maske.IndexOf("davon stehen noch nicht in der Liste", StringComparison.Ordinal);
        Assert.True(satz >= 0, "Den Hinweis auf die zurueckgehaltenen Belege gibt es nicht mehr.");

        // Die letzte Bedingung davor muss die des Deckels sein.
        var davor = maske[..satz];
        var bedingung = davor.LastIndexOf("@if (", StringComparison.Ordinal);
        Assert.True(bedingung >= 0, "Der Hinweis steht unter keiner Bedingung.");

        Assert.Contains(
            "documents.Count > gezeigt",
            davor[bedingung..],
            StringComparison.Ordinal);
    }

    // ── Der Loeschknopf der Auswahl ────────────────────────────────────────────────────

    /// <summary>Der scharfe Knopf nennt die Zahl, die er wegwirft.</summary>
    /// <remarks>
    /// <para>„Wirklich löschen" allein ist eine Zusage ohne Groesse. Zwischen dem
    /// Scharfstellen und dem zweiten Tipp kann die Auswahl sich geaendert haben, und wer
    /// vierzig angehakt hat, aber einundvierzig loescht, merkt es nie.</para>
    /// <para>Dieselbe Regel wie beim Haken oben: Eine Zahl, die einen Schreibvorgang
    /// bestimmt, steht VOR dem Klick da — nicht hinterher in der Meldung.</para>
    /// </remarks>
    [Fact]
    public void Der_Loeschknopf_nennt_die_Zahl_vor_dem_Klick()
    {
        var knopf = Regex.Match(
            Maske(), @"<button[^>]*\bbtn-danger\b.*?</button>", RegexOptions.Singleline);

        Assert.True(knopf.Success, "Den scharfen Loeschknopf gibt es nicht mehr.");
        Assert.Contains("@selected.Count", knopf.Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// Beschneidet der Filter die Auswahl, geht der scharfe Knopf in den Ruhezustand.
    /// </summary>
    /// <remarks>
    /// Der Knopf traegt die Zahl, die er loeschen wuerde. Wer bei „Wohnen" vierzig anhakt,
    /// scharf stellt und dann auf „Gesundheit" umschaltet, haette sonst einen scharfen
    /// Knopf vor sich, der inzwischen etwas ganz anderes meint — und das einzige, was sich
    /// sichtbar aendert, ist eine Zahl in seiner Beschriftung.
    /// </remarks>
    [Fact]
    public void Der_scharfe_Zustand_geht_beim_Beschneiden_zurueck()
    {
        var maske = Maske();
        var start = maske.IndexOf("private void AuswahlBeschneiden(", StringComparison.Ordinal);
        Assert.True(start >= 0, "AuswahlBeschneiden gibt es nicht mehr.");

        var ende = maske.IndexOf("\n    }", start, StringComparison.Ordinal);

        Assert.Contains("scharf = ScharferKnopf.Keiner", maske[start..ende], StringComparison.Ordinal);
    }

    /// <summary>Die Folge steht nur da, wo sie eintreten kann.</summary>
    /// <remarks>
    /// Dass die Dateien liegen bleiben, ist die Folge des Loeschens und keine Erklaerung
    /// der Maske. Ausserhalb des scharfen Zustands stuende sie ueber einer Leiste, in der
    /// gerade gar nichts geloescht wird — und waere damit genau das: Erklaerung.
    /// </remarks>
    [Fact]
    public void Die_Folge_des_Loeschens_steht_nur_im_scharfen_Zustand()
    {
        var maske = Maske();
        var satz = maske.IndexOf(
            "die Dateien bleiben im Dokumentordner", StringComparison.Ordinal);
        Assert.True(satz >= 0, "Die Folge des Stapelloeschens gibt es nicht mehr.");

        var davor = maske[..satz];
        var bedingung = davor.LastIndexOf("@if (", StringComparison.Ordinal);
        Assert.True(bedingung >= 0, "Die Folge steht unter keiner Bedingung.");

        Assert.Contains("ScharferKnopf.Loeschen", davor[bedingung..], StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Leiste kennt höchstens einen scharfen Knopf.
    /// </summary>
    /// <remarks>
    /// <para>Mit je einem Wahrheitswert pro Knopf konnten zwei zugleich scharf stehen. Dann
    /// standen in derselben Leiste zwei Knöpfe namens „Behalten", von denen keiner sagte,
    /// wozu er gehört — und daneben zwei scharfe, von denen der eine Belege wegwirft und der
    /// andere nur ein Datum setzt.</para>
    /// <para>Geprüft wird der Zustand und nicht die Zeichnung: Ein Feld, das nur einen Wert
    /// zugleich trägt, macht den Fall unmöglich. Käme je ein zweiter Wahrheitswert dazu,
    /// fällt diese Prüfung, bevor jemand die Leiste zu Gesicht bekommt.</para>
    /// </remarks>
    [Fact]
    public void Die_Auswahlleiste_kennt_hoechstens_einen_scharfen_Knopf()
    {
        var maske = Maske();

        Assert.Contains("private ScharferKnopf scharf;", maske, StringComparison.Ordinal);
        Assert.DoesNotContain("Scharf;", maske.Replace("ScharferKnopf scharf;", string.Empty),
            StringComparison.Ordinal);

        // Jeder Rueckweg setzt denselben Zustand zurueck — es gibt keinen zweiten.
        var rueckwege = maske.Split("ScharferKnopf.Keiner").Length - 1;
        Assert.True(rueckwege >= 4,
            $"Nur {rueckwege} Stellen setzen den scharfen Zustand zurueck.");
    }
}

/// <summary>
/// Der Weg zu den aelteren Buchungen in der Kontenmaske.
/// </summary>
/// <remarks>
/// Am Bildschirm gemessen nannte der Kopf eine Zahl, und die Liste endete nach hundert
/// Zeilen. Alles darueber hinaus war ueber diese Maske <em>gar nicht erreichbar</em> — kein
/// Knopf, kein Blaettern, kein Nachladen beim Scrollen. Die Zahl im Kopf verschwieg das,
/// weil sie etwas anderes zaehlt als das, was dasteht.
/// </remarks>
public sealed class BuchungslisteTests
{
    private static string Maske()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "Accounts.razor"));

    /// <summary>Die Maske sagt, wie viele Zeilen sie holt.</summary>
    /// <remarks>
    /// Ohne das entscheidet die Voreinstellung des Endpunkts, und die Maske kaeme nie
    /// darueber hinaus.
    /// </remarks>
    [Fact]
    public void Die_Maske_bestimmt_selbst_wie_viele_Zeilen_sie_holt()
    {
        var maske = Maske();

        Assert.Contains("private int gezeigt = Nachschlag;", maske, StringComparison.Ordinal);
        Assert.Contains("onlyOpen, propertyFilter,\r\n            gezeigt, ct);", maske.ReplaceLineEndings("\r\n"), StringComparison.Ordinal);
    }

    /// <summary>Unter der Liste steht ein Knopf, der nachlegt.</summary>
    [Fact]
    public void Unter_der_Liste_steht_ein_Knopf()
    {
        var maske = Maske();

        Assert.Contains("list.FilteredCount > list.Items.Count", maske, StringComparison.Ordinal);
        Assert.Contains("MehrZeigenAsync", maske, StringComparison.Ordinal);
        Assert.Contains("gezeigt += Nachschlag;", maske, StringComparison.Ordinal);
    }

    /// <summary>Der Knopf sagt, wie viele dastehen und wie viele es sind.</summary>
    /// <remarks>
    /// Die Zahl im Kopf zaehlt, wie viele zum Filter passen; diese hier, wie viele
    /// gerendert sind. Erst beide zusammen sind eine Aussage — und genau das fehlte.
    /// </remarks>
    [Fact]
    public void Der_Knopf_nennt_beides()
    {
        Assert.Contains("@list.Items.Count von @list.FilteredCount", Maske(), StringComparison.Ordinal);
    }

    /// <summary>Jeder Filterwechsel faengt wieder bei hundert an, das Nachlegen nicht.</summary>
    /// <remarks>
    /// Beides noetig. Ohne das Zuruecksetzen bekaeme ein Suchbegriff seine Treffer in einer
    /// Liste, deren Laenge aus dem Blick davor stammt. Setzte dagegen auch das Nachlegen
    /// zurueck, haengte der Knopf fest: Er holte hundert, zeigte hundert und meldete
    /// weiterhin, dass mehr da sind.
    /// </remarks>
    [Fact]
    public void Der_Deckel_klappt_beim_Filterwechsel_zu_und_beim_Nachlegen_nicht()
    {
        var maske = Maske().ReplaceLineEndings("\r\n");

        Assert.Contains("ReloadListAsync(vonVorn: false)", maske, StringComparison.Ordinal);
        Assert.Contains("bool vonVorn = true)", maske, StringComparison.Ordinal);
        Assert.Contains("if (vonVorn)\r\n        {\r\n            gezeigt = Nachschlag;\r\n        }",
            maske, StringComparison.Ordinal);
    }

    /// <summary>Die Obergrenze des Endpunkts traegt den echten Bestand.</summary>
    /// <remarks>
    /// Sie lag unter dem vorhandenen Bestand — die Maske konnte die aelteren Buchungen
    /// also auch dann nicht erreichen, wenn sie danach fragte. Eine zu enge Grenze reisst
    /// lautlos: Die Liste endet einfach, ohne zu sagen, dass da noch etwas ist.
    /// </remarks>
    [Fact]
    public void Die_Obergrenze_liegt_ueber_dem_Bestand()
    {
        var quelle = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Endpunkte", "ApiEndpoints.cs"));

        var treffer = Regex.Match(quelle, @"const int MostTransactions = (\d+);");
        Assert.True(treffer.Success, "Die Obergrenze hat keinen Namen mehr.");
        Assert.True(int.Parse(treffer.Groups[1].Value) >= 2000,
            "Die Obergrenze traegt keine drei Jahre Zuwachs.");
    }
}
