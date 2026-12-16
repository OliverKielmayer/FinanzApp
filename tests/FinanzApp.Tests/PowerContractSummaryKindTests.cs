using FinanzApp.Api.Infrastructure;

namespace FinanzApp.Tests;

/// <summary>
/// Die Leseregel für die Vertragszusammenfassung.
/// </summary>
/// <remarks>
/// <para><b>Dieselben Kennzahlen wie beim Vertragsschreiben, ein anderes Blatt.</b> Was hier
/// geprüft wird, ist nicht, <em>ob</em> ein Grundpreis gelesen wird, sondern ob der richtige
/// gelesen wird: Die Preistafel führt jede Zahl zweimal — netto und als Endpreis mit
/// Umsatzsteuer —, und zwischen beiden liegen neunzehn Prozent, die niemand der Zahl ansieht.
/// </para>
/// <para><b>Die Einheit des Grundpreises steht eine Zeile über ihm.</b> Deshalb die
/// Abschnitte: „Grundpreis pro Monat“ und „Grundpreis pro Jahr“ sind Überschriften, und das
/// Blatt führt immer nur eine davon. Vier Prüfungen stehen gegen die Verwechslung.</para>
/// <para>Zahlen und Namen sind erfunden; Aufbau und <b>Zellenschnitt</b> sind den beiden
/// abgelegten Schreiben nachgebaut — durch die Texterkennung gesehen, nicht geraten.</para>
/// </remarks>
public sealed class PowerContractSummaryKindTests
{
    private readonly DocumentFieldExtractor extractor = new();

    // ── Die Vorlage ────────────────────────────────────────────────────────────────────

    /// <summary>Die Preistafel eines Eintarifvertrags: ein Verbrauchspreis, Grundpreis je Monat.</summary>
    private static IReadOnlyList<PdfLine> Eintarif() =>
    [
        Line(4, "Verbrauchspreis pro kWh", "20,00 Ct", "23,80 Ct"),
        Line(4, "Preisnachlass auf den jeweiligen Verbrauchspreis"),
        Line(4, "pro kWh bis zum 31.12.2021", "2,00 Ct", "2,38 Ct"),
        Line(4, "Grundpreis pro Monat"),
        Line(4, "bei konventioneller/moderner Messeinrichtung", "10,00 €", "11,90 €"),
        Line(4, "bei intelligentem Messsystem"),
        Line(4, "nach Verbrauch p.a.**"),
        Line(4, "0-2.000 kWh", "10,00 €", "11,90 €"),
    ];

    /// <summary>Die Preistafel eines Wärmestromvertrags: zwei Tarife, Grundpreis je Jahr.</summary>
    private static IReadOnlyList<PdfLine> Zweitarif() =>
    [
        Line(4, "Verbrauchspreis pro kWh"),

        // Der Punkt hinter „20,00“ ist kein Tippfehler der Vorlage, sondern der Fund: Die
        // Erkennung setzt dort gelegentlich einen.
        Line(4, "Niedertarifzeit (Nachtaufladung)", "20,00. Ct", "23,80 Ct"),
        Line(4, "Hochtarifzeit (Tagnachladung)", "30,00 Ct", "35,70 Ct"),
        Line(4, "Wärmepumpenkunden mit Eintarifzähler werden immer zum Verbrauchspreis "
                + "Hochtarifzeit (Tagnachladung) abgerechnet!"),
        Line(4, "Grundpreis pro Jahr"),
        Line(4, "bei konventioneller/moderner Messeinrichtung", "100,00 €", "119,00 €"),
        // Das Pfundzeichen ist Absicht: Die Erkennung macht aus dem Eurozeichen dieser
        // Zelle wirklich eines. Diese Zeile wird von keinem Feld gelesen — sie steht hier,
        // damit die Vorlage nicht sauberer aussieht als das Papier.
        Line(4, "bei intelligentem", "110,00 £", "130,90 €"),
    ];

    /// <summary>
    /// Eine Vertragszusammenfassung im Aufbau des Originals.
    /// </summary>
    /// <param name="preise">Die Preistafel. Voreingestellt der Eintarifvertrag.</param>
    /// <param name="abschlagszeile">
    /// Die Zeile, in der Steuer und Bruttoabschlag stehen. Die Texterkennung bricht diese
    /// Tabelle uneinheitlich um — in einer Fassung endete jede Zeile hinter der Steuer.
    /// </param>
    private static PdfContent Zusammenfassung(
        IReadOnlyList<PdfLine>? preise = null,
        PdfLine? abschlagszeile = null,
        bool mitBetreff = true,
        bool mitStromlieferung = true)
    {
        List<PdfLine> zeilen =
        [
            // Der Briefkopf, so zerrissen wie er aus der Erkennung kommt: die Nummer bricht
            // mitten entzwei, und ihr erster Block bleibt am Wort „Vertragskonto“ hängen.
            Line(1, "Musterstrom AG | Musterstraße 1 | 11111 Musterstadt", "Vertragskonto:111"),
            Line(1, "Ihr 222 333 444"),
            Line(1, "111- KSL222"),
            Line(1, "Frau"),
            Line(1, "Erika Mustermann"),
            Line(1, "05.03.2020"),

            mitBetreff
                ? Line(1, "Ihre Vertragszusammenfassung für Ihre "
                          + (mitStromlieferung ? "Stromlieferung" : "Gaslieferung"))
                : Line(1, "Ihr Vertrag für Ihre "
                          + (mitStromlieferung ? "Stromlieferung" : "Gaslieferung")),

            Line(1, "Sehr geehrte Frau Mustermann,"),
            Line(1, "herzlich willkommen. Gerne bestätigen wir Ihnen hiermit Ihren "
                    + "Vertragsabschluss. Wir"),
            Line(1, "freuen uns sehr, Sie ab dem 01.03.2020 in Ihrer Verbrauchsstelle "
                    + "Musterstraße 1 in 11111"),
            Line(1, "Musterstadt mit Musterstrom Fix Natur zu beliefern."),

            Line(2, "Angaben zu Ihrem Vertrag"),
            Line(2, "Vertragskontonummer", "111 222 333 444"),
            Line(2, "Angaben zu Ihrer Verbrauchsstelle"),
            Line(2, "Zählernummer", "99887766"),
            Line(2, "Zählerstand (HT)", "48150 kWh"),
            Line(2, "Zählerart", "konventionelle Messeinrichtung"),

            // Ohne Leerzeichen hinter dem Doppelpunkt — in der zweiten Erkennung derselben
            // Datei stand dort eines.
            Line(3, "Ihr voraussichtlicher Lieferbeginn:01.03.2020"),
            Line(3, "Ihr Produkt: Musterstrom Fix Natur"),
            Line(3, "Sie haben eine eingeschränkte Preisgarantie bis 31.12.2021."),
            Line(3, "Der Vertrag kann unter Einhaltung einer Frist von 1 Monat erstmals zum "
                    + "01.09.2021 gekündigt wer-"),
            Line(3, "den. Die Kündigung bedarf jeweils der Textform."),

            Line(3, "Zeitraum", "fällig am", "Netto-Abschlag", "Umsatzsteuer", "Brutto-Abschlag"),
            Line(3, "Juli", "31.07.2020", "300,00 €"),
            abschlagszeile ?? Line(3, "19% 57,00 €", "357,00 €"),
            Line(3, "August", "29.08.2020", "300,00 €", "19% 57,00 €"),

            Line(4, "Stand:30.01.2020", "Nettopreis", "Endpreis inkl.19 % USt.*"),
            .. preise ?? Eintarif(),
            Line(4, "*Die Endpreise sind kaufmännisch gerundete Bruttowerte inkl. 19 % USt."),

            // Das Kleingedruckte. Es nennt dieselben Wörter ohne ihre Werte — und einen
            // Grundpreis, der keiner ist.
            // „Lieferstelle“ steht in den echten Schreiben <b>nur</b> hier unten, in einem
            // Nebensatz — und genau daran hängt die alte Vertragsregel. Ohne diese Zeile
            // träfe sie die Vorlage nie, und die Rangfolge der beiden Regeln wäre ungeprüft.
            Line(5, "aufgrund einer neuen Lieferstelle zu den bisherigen Bedingungen weiter "
                    + "versorgt wird."),
            Line(5, "künftigen Entnahmestelle (Zählernummer) mit. Der Versorger wird den Kunden"),
            Line(5, "Verbrauchspreises sowie ca.16% des Grundpreises. Als „staatliche "
                    + "Komponenten“ gelten auch"),
            Line(5, "Die Preisgarantie läuft bis zum 31.12.2021."),
            Line(5, "Verbrauch, Zählerstammdaten, Zählernummer Unseren Datenschutzhinweisen"),
        ];

        return Content(zeilen);
    }

    private static PdfLine Line(int seite, params string[] zellen) => new(seite, zellen);

    private static PdfContent Content(IReadOnlyList<PdfLine> zeilen) => new()
    {
        PageCount = 5,
        ImageCount = 1,
        TextIsInvisible = false,
        Lines = zeilen,
    };

    private Dictionary<string, ReadValue> Werte(PdfContent inhalt)
        => extractor.Read(DocumentKindLibrary.PowerContractSummary, inhalt)
            .Values.ToDictionary(w => w.Rule.Key, w => w);

    // ── Die Erkennung ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Eine_Vertragszusammenfassung_wird_erkannt()
    {
        Assert.Equal("stromvertrag-zusammenfassung",
            DocumentKindLibrary.Detect(Zusammenfassung())?.Key);
    }

    /// <summary>
    /// Ohne das Wort in der Betreffzeile bleibt es ein Schreiben wie jedes andere.
    /// </summary>
    /// <remarks>
    /// Dann greift keine der beiden Stromregeln: Die alte verlangt „Lieferstelle“ und
    /// „Grundpreis“ als Wörter, und das Blatt führt zwar Preise, nennt die Lieferstelle aber
    /// nur im Kleingedruckten. Genau deshalb hängt diese Regel nicht daran.
    /// </remarks>
    [Fact]
    public void Ohne_den_Betreff_greift_die_Regel_nicht()
    {
        Assert.NotEqual("stromvertrag-zusammenfassung",
            DocumentKindLibrary.Detect(Zusammenfassung(mitBetreff: false))?.Key);
    }

    /// <summary>Dieselbe Zusammenfassung über Gas ist kein Stromvertrag.</summary>
    [Fact]
    public void Eine_Gaszusammenfassung_faellt_nicht_herein()
    {
        Assert.NotEqual("stromvertrag-zusammenfassung",
            DocumentKindLibrary.Detect(Zusammenfassung(mitStromlieferung: false))?.Key);
    }

    // ── Die Kopfangaben ────────────────────────────────────────────────────────────────

    [Fact]
    public void Die_Kopfangaben_werden_gelesen()
    {
        var werte = Werte(Zusammenfassung());

        Assert.Equal("Musterstrom Fix Natur", werte["tarif"].Raw);
        Assert.Equal(new DateOnly(2020, 3, 1), werte["lieferbeginn"].Date);
        Assert.Equal("99887766", werte["zaehlernummer"].Raw);
        Assert.Equal(new DateOnly(2020, 3, 5), werte["briefdatum"].Date);
    }

    /// <summary>
    /// Die zerrissene Nummer im Briefkopf gilt nicht als Vertragskonto.
    /// </summary>
    /// <remarks>
    /// Der Fund, der dieses Muster bestimmt hat: Aus «Ihr Vertragskonto: 111 222 333 444» macht
    /// die Erkennung „Vertragskonto:111“ und eine Zeile weiter „Ihr 222 333 444“. Eine
    /// Beschriftung las davon die drei Ziffern — und über diese Nummer wird der Vertrag
    /// gesucht.
    /// </remarks>
    [Fact]
    public void Das_zerrissene_Vertragskonto_im_Briefkopf_gilt_nicht()
    {
        Assert.Equal("111 222 333 444", Werte(Zusammenfassung())["vertragskonto"].Raw);
    }

    [Fact]
    public void Kuendigungstermin_und_Preisgarantie_werden_gelesen()
    {
        var werte = Werte(Zusammenfassung());

        Assert.Equal(new DateOnly(2021, 9, 1), werte["kuendbar_zum"].Date);
        Assert.Equal(new DateOnly(2021, 12, 31), werte["preisgarantie_bis"].Date);
    }

    /// <summary>Die Zählernummer kommt nicht aus dem Kleingedruckten.</summary>
    /// <remarks>
    /// Dasselbe Wort steht dort noch zweimal, in Sätzen über Umzug und Datenschutz. Diese
    /// Prüfung ist bewusst schwach: Gemessen trägt in der ganzen Ablage <em>keine</em> dieser
    /// Stellen eine Nummer, und die Tabellenzeile steht ohnehin davor. Sie hält fest, was
    /// gemessen wurde — nicht eine Schranke, die es nicht gibt.
    /// </remarks>
    [Fact]
    public void Die_Zaehlernummer_kommt_nicht_aus_dem_Kleingedruckten()
    {
        Assert.Equal("99887766", Werte(Zusammenfassung())["zaehlernummer"].Raw);
    }

    // ── Die Preistafel: netto oder brutto ──────────────────────────────────────────────

    /// <summary>
    /// Gelesen wird der Endpreis und nicht der Nettopreis.
    /// </summary>
    /// <remarks>
    /// Die beiden stehen nebeneinander in einer Zeile, und zwischen ihnen liegen neunzehn
    /// Prozent. Das Vertragsschreiben des anderen Versorgers weist seine Preise ebenfalls
    /// inklusive Steuern aus — zwei Verträge, von denen einer netto abläge, verglichen sich
    /// still falsch.
    /// </remarks>
    [Fact]
    public void Gelesen_wird_der_Endpreis_und_nicht_der_Nettopreis()
    {
        var werte = Werte(Zusammenfassung());

        Assert.Equal(23.80m, werte["arbeitspreis_cent"].Number);
        Assert.Equal(11.90m, werte["grundpreis_monat"].Number);
    }

    [Fact]
    public void Der_Grundpreis_je_Monat_kommt_aus_seinem_Abschnitt()
    {
        var werte = Werte(Zusammenfassung());

        Assert.Equal(11.90m, werte["grundpreis_monat"].Number);
        Assert.False(werte.ContainsKey("grundpreis_jahr"));
    }

    [Fact]
    public void Der_Grundpreis_je_Jahr_kommt_aus_seinem_Abschnitt()
    {
        var werte = Werte(Zusammenfassung(preise: Zweitarif()));

        Assert.Equal(119.00m, werte["grundpreis_jahr"].Number);
        Assert.False(werte.ContainsKey("grundpreis_monat"));
    }

    /// <summary>
    /// Die Verbrauchsstaffel darunter ist kein zweiter Grundpreis.
    /// </summary>
    /// <remarks>
    /// Unter der Zeile mit der Messeinrichtung listet das Blatt denselben Preis noch einmal je
    /// Verbrauchsstufe. Gelesen wird die erste — hinge das Feld an der Staffel, stünde bei
    /// einem Vielverbraucher ein anderer Grundpreis im Vertrag als auf dem Papier.
    /// </remarks>
    [Fact]
    public void Die_Verbrauchsstaffel_ist_kein_zweiter_Grundpreis()
    {
        Assert.Equal(11.90m, Werte(Zusammenfassung())["grundpreis_monat"].Number);
    }

    // ── Ein Tarif oder zwei ────────────────────────────────────────────────────────────

    [Fact]
    public void Beim_Eintarifblatt_steht_der_Preis_neben_seiner_Ueberschrift()
    {
        var werte = Werte(Zusammenfassung());

        Assert.Equal(23.80m, werte["arbeitspreis_cent"].Number);
        Assert.False(werte.ContainsKey("arbeitspreis_nt_cent"));
    }

    /// <summary>
    /// Beim Zweitarifblatt gilt der Hochtarif als der Arbeitspreis.
    /// </summary>
    /// <remarks>
    /// Das Blatt sagt es selbst: Ein Eintarifzähler wird immer zur Hochtarifzeit abgerechnet.
    /// Der Niedertarif steht daneben und nicht an seiner Stelle.
    /// </remarks>
    [Fact]
    public void Beim_Zweitarifblatt_gilt_der_Hochtarif()
    {
        var werte = Werte(Zusammenfassung(preise: Zweitarif()));

        Assert.Equal(35.70m, werte["arbeitspreis_cent"].Number);
        Assert.Equal(23.80m, werte["arbeitspreis_nt_cent"].Number);
    }

    /// <summary>Ein Punkt in der Centangabe stört nicht.</summary>
    /// <remarks>
    /// „20,00. Ct“ stand so im echten Schreiben. Mitten zwischen Zahl und Einheit kann der
    /// Punkt nichts anderes sein als ein Fund der Erkennung.
    /// </remarks>
    [Fact]
    public void Ein_Punkt_in_der_Centangabe_stoert_nicht()
    {
        Assert.Equal(23.80m, Werte(Zusammenfassung(preise: Zweitarif()))["arbeitspreis_nt_cent"].Number);
    }

    // ── Der Abschlag ───────────────────────────────────────────────────────────────────

    /// <summary>Der Abschlag ist der Bruttobetrag, nicht der Nettoabschlag davor.</summary>
    [Fact]
    public void Der_Abschlag_ist_der_Bruttobetrag()
    {
        Assert.Equal(357.00m, Werte(Zusammenfassung())["abschlag"].Number);
    }

    /// <summary>
    /// Eine zerrissene Abschlagszeile liefert gar keinen Abschlag.
    /// </summary>
    /// <remarks>
    /// Zwei Erkennungen derselben Datei brachen die Tabelle verschieden um; in einer endete
    /// jede Zeile hinter der Umsatzsteuer. Dann bleibt das Feld leer — und das ist das
    /// Richtige: Der Nettoabschlag wäre neunzehn Prozent zu niedrig, und niemand sähe es der
    /// Zahl an.
    /// </remarks>
    [Fact]
    public void Eine_zerrissene_Abschlagszeile_liefert_keinen_Abschlag()
    {
        var werte = Werte(Zusammenfassung(abschlagszeile: Line(3, "19% 57,00 €")));

        Assert.False(werte.ContainsKey("abschlag"));
    }
}
