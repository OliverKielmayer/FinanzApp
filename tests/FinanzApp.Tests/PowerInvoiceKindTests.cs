using FinanzApp.Api.Infrastructure;

namespace FinanzApp.Tests;

/// <summary>
/// Die Leseregel für die Stromrechnung.
/// </summary>
/// <remarks>
/// <para><b>Die Rangfolge ist hier keine Formsache.</b> Eine Stromrechnung trägt alle drei
/// Kennzeichen des Vertragsschreibens — Lieferstelle, Grundpreis und Strom stehen auf beiden.
/// Stünde die Rechnung hinter dem Vertrag, läse der Vertrag sie zuerst und fände nichts.</para>
/// <para><b>Der Verbrauch ist nicht eine Zahl.</b> Eine Rechnung führt ein bis vier
/// Preiszeilen: Hoch- und Niedertarif getrennt, bei einer Preisänderung mitten im Jahr jeder
/// Abschnitt noch einmal. Die Hälfte der Prüfungen hier steht gegen die beiden Arten, auf die
/// eine Mengensumme still falsch wird — eine Zeile doppelt gezählt, eine Zeile übersehen.</para>
/// <para>Zahlen und Namen sind erfunden; Aufbau und <b>Zellenschnitt</b> sind den vier
/// abgelegten Rechnungen nachgebaut, durch den echten Leser gesehen.</para>
/// </remarks>
public sealed class PowerInvoiceKindTests
{
    private readonly DocumentFieldExtractor extractor = new();

    // ── Die Vorlage ────────────────────────────────────────────────────────────────────

    /// <summary>Eine Jahresabrechnung im Aufbau des Originals, samt ihrem Zellenschnitt.</summary>
    /// <param name="posten">
    /// Die Zeilen unter „Abrechnung aus Messwerten“. Voreingestellt eine Verbrauchs- und eine
    /// Grundpreiszeile, zusammen der ausgewiesene Nettobetrag.
    /// </param>
    /// <param name="abschluss">Was unter dem Strich steht — Forderung oder Guthaben.</param>
    /// <param name="netto">
    /// Der ausgewiesene Abrechnungsbetrag netto. Gegen ihn läuft die Summenprobe; eine Vorlage,
    /// die ihn verstellt, ist eine Rechnung mit einer übersehenen Zeile.
    /// </param>
    private static PdfContent Rechnung(
        IReadOnlyList<PdfLine>? posten = null,
        PdfLine? abschluss = null,
        string netto = "420,00",
        bool mitRechnungsnummer = true,
        bool mitLieferstelle = true)
    {
        List<PdfLine> zeilen =
        [
            Line(1, "Musterstrom AG | Musterstraße 1 | 11111 Musterstadt", "Ihre Rechnung"),
            Line(1, "111222333444"),

            // Drei Zellen: die Nummer und rechts daneben ein Druckcode. Genau so steht es auf
            // Seite eins der abgelegten Rechnungen.
            Line(1, "Ihr Vertragskonto 111 222 333 444", "203", "Y32"),
            Line(1, "Frau"),
            Line(1, "Erika Mustermann"),
            Line(1, "05.03.2026"),
            Line(1, "danke, dass Sie Dienstleistungen nutzen. Für die Zeit vom 01.01.2025 bis "
                    + "31.12.2025 haben wir fol-"),
            Line(1, "gende Abrechnung für Sie erstellt."),
            Line(1, "Jahresabrechnung", "Nettobetrag", "Umsatzsteuer", "Bruttobetrag"),
            Line(1, "Strom", "420,00 € (19,0 %)", "79,80 €", "499,80 €"),
            Line(1, "abzüglich bezahlte Abschläge", "-400,00 € (19,0 %)", "-76,00 €", "-476,00 €"),
            abschluss ?? Line(1, "Forderung", "23,80 €"),
            Line(1, "Sie nehmen am SEPA-Basis-Lastschriftverfahren teil."),

            // Ab Seite zwei: der Seitenkopf endet mit dem Vertragskonto, ohne Druckcode.
            Line(2, "Seite 2, 05.03.2026 Ihr Vertragskonto 111 222 333 444"),
            Line(2, "Berechnungsnachweis zur Rechnung vom 05.03.2026"),
        ];

        if (mitRechnungsnummer)
        {
            // Nummer und Zeitraum stehen in <b>einer</b> Zelle, durch ein Komma getrennt.
            zeilen.Add(Line(2, "Rechnungsnummer 111222333444, Abrechnungszeitraum 01.01.2025 "
                               + "bis 31.12.2025"));
        }
        else
        {
            zeilen.Add(Line(2, "Abrechnungszeitraum 01.01.2025 bis 31.12.2025"));
        }

        zeilen.AddRange(
        [
            Line(2, (mitLieferstelle ? "Lieferstelle: " : "Abnahmestelle: ")
                    + "Musterweg 3, 12345 Musterstadt, Mustermann Erika"),
            Line(2, "Daten aus Messung und Ablesung Berechnungsgrundlagen für Strom"),
            Line(2, "Zähler: 99887766"),
            Line(2, "Art*) Zeitraum", "Tage", "Zählerstand alt / neu", "Differenz",
                "= Menge kWh **)"),
            Line(2, "3", "01.01.25 bis 31.12.25", "365", "010000 / 011000", "1.000", "=", "1.000"),
            Line(2, "Abrechnung aus Messwerten"),
            Line(2, "Abrechnungsgrundlage: Musterstrom Fix Natur"),
        ]);

        zeilen.AddRange(posten ?? [Verbrauchspreis(), Grundpreis()]);

        zeilen.AddRange(
        [
            Line(2, "Abrechnungsbetrag netto", netto + " €"),
            Line(2, "19,0 % Umsatzsteuer", "79,80 €"),
            Line(2, "Abrechnungsbetrag brutto", "499,80 €"),
            Line(2, "Information zur Abrechnung:"),

            // Unter der Abrechnung geht das Papier weiter — Hinweistext und Beträge, die nicht
            // zur Rechnung gehören. Abgeschrieben, weil der letzte Block einer Wiederholgruppe
            // bis zum Ende des Dokuments läuft und diese Zeilen also mit im Block liegen.
            Line(2, "Abrechnungszeitraum: Die Abrechnungsgrundlagen können sich ändern."),
            Line(2, "Nicht abgerechnet", "999,99 €"),
        ]);

        return Content(zeilen);
    }

    /// <summary>„Verbrauchspreis (…)“ · „30,00 Ct/kWh x 1.000 kWh“ · „300,00 €“ — drei Zellen.</summary>
    private static PdfLine Verbrauchspreis(
        string tarif = "", string zeitraum = "01.01.25 bis 31.12.25",
        string preis = "30,00", string menge = "1.000", string betrag = "300,00")
        => Line(2, "Verbrauchspreis" + (tarif is { Length: > 0 } ? " " + tarif : string.Empty)
                   + " (" + zeitraum + ")",
            preis + " Ct/kWh x " + menge + " kWh", betrag + " €");

    /// <summary>Der Grundpreis als Jahresbetrag — die einfache der beiden Formen.</summary>
    private static PdfLine Grundpreis(
        string zeitraum = "01.01.25 bis 31.12.25", string betrag = "120,00")
        => Line(2, "Grundpreis (" + zeitraum + ")", "Jahresbetrag", "=", betrag + " €");

    private static PdfLine Line(int seite, params string[] zellen) => new(seite, zellen);

    private static PdfContent Content(IReadOnlyList<PdfLine> zeilen) => new()
    {
        PageCount = 2,
        ImageCount = 0,
        TextIsInvisible = false,
        Lines = zeilen,
    };

    private ExtractionResult Lies(PdfContent inhalt)
        => extractor.Read(DocumentKindLibrary.PowerInvoice, inhalt);

    private Dictionary<string, ReadValue> Werte(PdfContent inhalt)
        => Lies(inhalt).Values.ToDictionary(w => w.Rule.Key, w => w);

    // ── Die Erkennung und ihre Rangfolge ───────────────────────────────────────────────

    [Fact]
    public void Eine_Stromrechnung_wird_als_Rechnung_erkannt()
    {
        Assert.Equal("stromrechnung", DocumentKindLibrary.Detect(Rechnung())?.Key);
    }

    /// <summary>
    /// Ohne Rechnungsnummer bleibt dasselbe Papier ein Vertragsschreiben.
    /// </summary>
    /// <remarks>
    /// <para>Die Prüfung gegen die Rangfolge, und sie läuft in beide Richtungen: Mit der Nummer
    /// gewinnt die Rechnung, ohne sie der Vertrag. Beide Male trägt das Papier Lieferstelle,
    /// Grundpreis und Strom — das allein trennt sie nicht.</para>
    /// <para>Am gewachsenen Bestand gemessen: „Rechnungsnummer“ steht in keinem der vier
    /// abgelegten Vertragsschreiben und in jeder der vier Rechnungen.</para>
    /// </remarks>
    [Fact]
    public void Ohne_Rechnungsnummer_bleibt_es_ein_Vertragsschreiben()
    {
        Assert.Equal(
            "stromvertrag",
            DocumentKindLibrary.Detect(Rechnung(mitRechnungsnummer: false))?.Key);
    }

    [Fact]
    public void Ohne_Lieferstelle_greift_keine_der_beiden_Regeln()
    {
        Assert.Null(DocumentKindLibrary.Detect(Rechnung(mitLieferstelle: false)));
    }

    // ── Die Kopfangaben ────────────────────────────────────────────────────────────────

    [Fact]
    public void Die_Kopfangaben_werden_gelesen()
    {
        var werte = Werte(Rechnung());

        Assert.Equal("111222333444", werte["rechnungsnummer"].Raw);
        Assert.Equal(new DateOnly(2025, 1, 1), werte["zeitraum_von"].Date);
        Assert.Equal(new DateOnly(2025, 12, 31), werte["zeitraum_bis"].Date);
        Assert.Equal("99887766", werte["zaehlernummer"].Raw);
        Assert.Equal("Musterstrom Fix Natur", werte["tarif"].Raw);
        Assert.Equal(new DateOnly(2026, 3, 5), werte["rechnungsdatum"].Date);
    }

    /// <summary>
    /// Das Vertragskonto und nicht der Druckcode dahinter.
    /// </summary>
    /// <remarks>
    /// Auf Seite eins folgen der Nummer zwei weitere Zellen — ein Druckcode des Versorgers. Ein
    /// offenes Ziffernmuster nähme dessen erste Gruppe mit, und über eine Nummer mit drei
    /// Ziffern zu viel findet sich kein Vertrag. Gelesen wird deshalb der Seitenkopf ab Seite
    /// zwei: dort endet die Zeile mit der Nummer.
    /// </remarks>
    [Fact]
    public void Das_Vertragskonto_schleppt_den_Druckcode_nicht_mit()
    {
        Assert.Equal("111 222 333 444", Werte(Rechnung())["vertragskonto"].Raw);
    }

    // ── Forderung und Guthaben ─────────────────────────────────────────────────────────

    /// <summary>
    /// Eine Rechnung trägt eines von beiden, nie beides.
    /// </summary>
    /// <remarks>
    /// Deshalb ist keines Pflicht. Wäre die Forderung es, bliebe jede Rechnung mit Guthaben
    /// liegen — und das ist die, bei der man am ehesten nachsieht.
    /// </remarks>
    [Fact]
    public void Eine_Forderung_wird_gelesen()
    {
        var werte = Werte(Rechnung());

        Assert.Equal(23.80m, werte["forderung"].Number);
        Assert.False(werte.ContainsKey("guthaben"));
    }

    [Fact]
    public void Ein_Guthaben_wird_mit_seinem_Vorzeichen_gelesen()
    {
        var werte = Werte(Rechnung(abschluss: Line(1, "Guthaben", "-23,80 €")));

        Assert.Equal(-23.80m, werte["guthaben"].Number);
        Assert.False(werte.ContainsKey("forderung"));
    }

    // ── Die Rechenprobe über die Beträge ───────────────────────────────────────────────

    [Fact]
    public void Netto_und_Umsatzsteuer_ergeben_den_Bruttobetrag()
    {
        var gelesen = Lies(Rechnung());

        Assert.Equal(420.00m, gelesen.Values.Single(w => w.Rule.Key == "betrag_netto").Number);
        Assert.Equal(79.80m, gelesen.Values.Single(w => w.Rule.Key == "umsatzsteuer").Number);
        Assert.Equal(499.80m, gelesen.Values.Single(w => w.Rule.Key == "betrag_brutto").Number);
        Assert.Contains(gelesen.Proofs, p => p.Passed && p.Line.Contains("79,80 EUR ="));
    }

    // ── Die Abrechnungszeilen ──────────────────────────────────────────────────────────

    [Fact]
    public void Jede_Abrechnungszeile_wird_einzeln_gelesen()
    {
        var zeilen = Lies(Rechnung()).Rows;

        Assert.Equal(2, zeilen.Count);
        Assert.Equal("Verbrauchspreis (01.01.25 bis 31.12.25)", zeilen[0]["posten"]?.Raw);
        Assert.Equal(300.00m, zeilen[0]["betrag"]?.Number);
        Assert.Equal(1000m, zeilen[0]["menge"]?.Number);
        Assert.Equal("Grundpreis (01.01.25 bis 31.12.25)", zeilen[1]["posten"]?.Raw);
        Assert.Equal(120.00m, zeilen[1]["betrag"]?.Number);
    }

    /// <summary>
    /// Der Preisnachlass bringt keine zweite Menge mit.
    /// </summary>
    /// <remarks>
    /// Er nennt dieselben Kilowattstunden noch einmal — „3,10 Ct/kWh x 3.084 kWh“ —, weil er
    /// auf denselben Verbrauch gerechnet wird. Mitgezählt stünde der Verbrauch doppelt da, und
    /// an der Summe wäre nichts zu sehen: Sie geht ja auf, nur eben mit dem falschen Wert.
    /// </remarks>
    [Fact]
    public void Der_Preisnachlass_bringt_keine_zweite_Menge()
    {
        var zeilen = Lies(Rechnung(
            posten:
            [
                Verbrauchspreis(),
                Line(2, "Preisnachlass auf Verbrauchspreis (01.01.25 bis 31.12.25)",
                    "3,00 Ct/kWh x 1.000 kWh", "-30,00 €"),
                Grundpreis(betrag: "150,00"),
            ])).Rows;

        Assert.Equal(3, zeilen.Count);
        Assert.Equal(-30.00m, zeilen[1]["betrag"]?.Number);
        Assert.Null(zeilen[1]["menge"]);
        Assert.Equal(1000m, zeilen.Sum(z => z["menge"]?.Number ?? 0m));
    }

    /// <summary>
    /// Der Grundpreis bringt gar keine Menge mit — er rechnet in Tagen.
    /// </summary>
    [Fact]
    public void Der_Grundpreis_bringt_keine_Menge()
    {
        Assert.Null(Lies(Rechnung()).Rows[1]["menge"]);
    }

    /// <summary>
    /// Beim tagesanteiligen Grundpreis gilt der letzte Betrag der Zeile.
    /// </summary>
    /// <remarks>
    /// „Grundpreis (01.01.26 bis 13.02.26)“ · „168,00 EUR/Jahr : 365 Tage x 44 Tage“ ·
    /// „20,25 €“ — der Jahrespreis steht in derselben Zeile und <em>davor</em>. Der erstbeste
    /// Treffer wäre er, und die Summenprobe ginge dann nicht auf; vor der Probe stünde aber
    /// eine Zahl, die aussieht, als wäre sie berechnet worden.
    /// </remarks>
    [Fact]
    public void Beim_anteiligen_Grundpreis_gilt_der_letzte_Betrag()
    {
        var zeilen = Lies(Rechnung(
            posten:
            [
                Verbrauchspreis(menge: "1.000", betrag: "399,75"),
                Line(2, "Grundpreis (01.01.25 bis 14.02.25)",
                    "168,00 EUR/Jahr : 365 Tage x 44 Tage", "20,25 €"),
            ])).Rows;

        Assert.Equal(20.25m, zeilen[1]["betrag"]?.Number);
    }

    /// <summary>
    /// Hoch- und Niedertarif sind zwei Zeilen und heißen verschieden.
    /// </summary>
    /// <remarks>
    /// Ein Wärmestromzähler führt zwei Zählwerke. Hießen beide Zeilen gleich, wäre in der
    /// Prüfansicht nicht zu sehen, welche welche ist — und wer eine von Hand nachträgt, träfe
    /// die falsche.
    /// </remarks>
    [Fact]
    public void Hoch_und_Niedertarif_sind_zwei_Zeilen()
    {
        var zeilen = Lies(Rechnung(
            posten:
            [
                Verbrauchspreis(tarif: "HT", menge: "400", betrag: "120,00"),
                Verbrauchspreis(tarif: "NT", menge: "600", betrag: "180,00"),
                Grundpreis(),
            ])).Rows;

        Assert.Equal(3, zeilen.Count);
        Assert.Equal("Verbrauchspreis HT (01.01.25 bis 31.12.25)", zeilen[0]["posten"]?.Raw);
        Assert.Equal("Verbrauchspreis NT (01.01.25 bis 31.12.25)", zeilen[1]["posten"]?.Raw);
        Assert.Equal(1000m, zeilen.Sum(z => z["menge"]?.Number ?? 0m));
    }

    // ── Die Summenprobe ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Zeilen zusammen ergeben den ausgewiesenen Nettobetrag.
    /// </summary>
    /// <remarks>
    /// Das ist die Probe gegen die <em>fehlende</em> Zeile — die einzige Art, auf die eine
    /// Mengensumme still zu klein wird. Je Zeile zu prüfen hilft dagegen nicht: Die
    /// vorhandenen stimmen ja.
    /// </remarks>
    [Fact]
    public void Die_Zeilen_zusammen_ergeben_den_Nettobetrag()
    {
        Assert.Contains(Lies(Rechnung()).Proofs, p => p.Passed && p.Line.Contains("2 Zeilen"));
    }

    [Fact]
    public void Eine_uebersehene_Zeile_laesst_die_Summenprobe_scheitern()
    {
        var proben = Lies(Rechnung(posten: [Verbrauchspreis()], netto: "420,00")).Proofs;

        Assert.Contains(proben, p => !p.Passed && p.Line.Contains("1 Zeile"));
    }
}
