using System.Globalization;
using System.Text.RegularExpressions;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Infrastructure;

/// <summary>Wie ein gelesener Wert zu verstehen ist.</summary>
public enum DocumentValueKind
{
    Text,
    Money,

    /// <summary>Stückzahl — ganzzahlig oder mit Bruchteilen, aber ohne Währung.</summary>
    Quantity,

    /// <summary>Wertpapierkurs. Mehr Nachkommastellen als Geld, deshalb eigen.</summary>
    Price,
    Date,
}

/// <summary>Wo ein Feld im Text steht.</summary>
public enum DocumentLocator
{
    /// <summary>Beschriftung links, Wert rechts in derselben Zeile.</summary>
    Label,

    /// <summary>Der Wert steckt in einer Zeile und wird per Muster herausgeschnitten.</summary>
    Pattern,

    /// <summary>Der Wert steht in der Zeile <em>nach</em> einer Beschriftung.</summary>
    NextLine,

    /// <summary>
    /// Der Wert steht in derselben Spalte, ein oder zwei Zeilen unter der Spaltenüberschrift.
    /// </summary>
    /// <remarks>
    /// <para>Für die Tabelle, die nicht als Tabelle ankommt. Ein PDF mit eigener Textebene
    /// setzt Kopf und Wert in <em>eine</em> Zeile; eine Texterkennung am Foto bricht dieselbe
    /// Tabelle anders um — erst die Reihe der Überschriften, darunter die Reihe der Beträge.
    /// Ein Muster, das beides in einer Zeile erwartet, findet dort nichts.</para>
    /// <para>Gesucht wird die Zeile, deren <b>letzte</b> Zelle auf die Beschriftung <em>endet</em>.
    /// Beides trägt, und jedes etwas anderes.</para>
    /// <para><em>Enden</em> statt enthalten: In der echten Ablage steht dasselbe Wort auch mitten
    /// in einem Satz („Der Auszahlungsbetrag wird mit der Abrechnung verrechnet“). Das ist keine
    /// Spaltenüberschrift.</para>
    /// <para><em>Letzte</em> Zelle, weil der Wert aus der letzten Zelle der Wertzeile kommt:
    /// Beide müssen in derselben Spalte stehen. Steht die Beschriftung in der Mitte und eine
    /// weitere dahinter, gehört der Betrag ganz rechts jener anderen.</para>
    /// <para>Genommen wird die letzte Zelle der Wertzeile, und sie muss <em>ganz</em> eine Zahl
    /// sein. Ein Bruchstück aus einer zerlesenen Zelle wäre ein falscher Betrag, der sich als
    /// sicherer Wert ausgibt.</para>
    /// </remarks>
    ColumnBelow,
}

/// <summary>Womit eine Rechenprobe prüft.</summary>
public enum DocumentCheckKind
{
    /// <summary>Ergebnis = Summe der Teile.</summary>
    Sum,

    /// <summary>Ergebnis = Produkt der Teile.</summary>
    Product,
}

/// <summary>
/// Ein Feld eines Dokumenttyps.
/// </summary>
/// <remarks>
/// <see cref="Lead"/> und <see cref="Soft"/> sind die beiden Kennzeichen aus Abschnitt 14.2 des
/// Handoffs: das erste sagt, dass der Wert ins Objekt übernommen wird, das zweite, dass er nicht
/// garantiert ist. Ein <c>soft</c>-Wert darf nie <c>lead</c> sein — Bewertungsreserven gehören in
/// keine Vermögenssumme.
/// </remarks>
public sealed record DocumentFieldRule
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required DocumentValueKind Kind { get; init; }
    public DocumentLocator Locator { get; init; } = DocumentLocator.Label;

    /// <summary>
    /// Abschnitte, in denen gesucht wird — leer heißt: im ganzen Dokument.
    /// </summary>
    /// <remarks>
    /// <para>Der Anker, ohne den der Statusreport nicht auszulesen wäre: „Gesamtleistung“ steht
    /// dort dreimal mit drei verschiedenen Beträgen, je einmal unter Ablauf, Beitragsfreistellung
    /// und Todesfall. Ohne Abschnitt träfe die Suche den erstbesten.</para>
    /// <para><b>Mehrere, weil dieselbe Stelle über die Jahre anders heißt.</b> Derselbe
    /// Versicherer schrieb bis 2018 „Leistung im Erlebensfall“ und schreibt seit 2019 „Leistung
    /// im Erlebensfall zum Ablauf“. Gesucht wird im ersten Abschnitt, den das Dokument
    /// tatsächlich führt — die Reihenfolge hier ist die Rangfolge.</para>
    /// </remarks>
    public string[] Sections { get; init; } = [];

    /// <summary>Beschriftungen, unter denen der Wert steht. Der erste Treffer gewinnt.</summary>
    public string[] Labels { get; init; } = [];

    /// <summary>Muster mit genau einer Fanggruppe.</summary>
    public string? Pattern { get; init; }

    /// <summary>Wird ins Zielobjekt übernommen.</summary>
    public bool Lead { get; init; }

    /// <summary>
    /// Darf fehlen, ohne die Übernahme zu blockieren — nur zusammen mit <see cref="Lead"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>„Übernommen“ und „Pflicht“ sind zwei Dinge</b>, und bis hierher trug
    /// <see cref="Lead"/> beide. Für einen Statusreport stimmt das: Ohne erreichten Wert gibt
    /// es nichts zu übernehmen. Eine Gehaltsabrechnung nennt dagegen drei Beträge, von denen
    /// nur einer die Bedingung ist — Netto und Auszahlungsbetrag wandern mit, wo die
    /// Texterkennung sie hergibt, und fehlen sonst.</para>
    /// <para>Der Fall kam aus der echten Ablage: Ein Beleg der echten Ablage gibt sein
    /// Netto nicht lesbar her, und die Pflichtprüfung wies sie deshalb ganz ab — obwohl
    /// Brutto, Monat und Auszahlungsbetrag dastanden.</para>
    /// </remarks>
    public bool Optional { get; init; }

    /// <summary>
    /// Beschädigte Trennzeichen dürfen berichtigt werden.
    /// </summary>
    /// <remarks>
    /// <para>Eingescannte Tabellen verlieren Punkt und Komma: aus <c>5.135,57</c> wird
    /// <c>4.220^35</c>, aus <c>2.776,40</c> kommt der Tausenderpunkt als zweites Komma zurück,
    /// und <c>14.791,94</c> erscheint als <c>12,480.75</c>. Ist das gesetzt, gilt <b>das letzte
    /// Trennzeichen als Dezimaltrenner</b>, und alle übrigen fallen weg.</para>
    /// <para><b>Nur dort setzen, wo das Papier die Probe mitliefert.</b> Die Berichtigung ist
    /// eine Vermutung; sie darf nur stehen bleiben, wenn eine Rechnung sie bestätigt. In der
    /// Fondstabelle tut das der ausgewiesene Gesamtwert — geht die Summe nicht auf, wird der
    /// Wert als zweifelhaft ausgewiesen und niemand übernimmt ihn blind. An einem einzelnen
    /// Feld ohne Gegenprobe wäre dieselbe Vermutung eine Behauptung: die Beitragssumme
    /// <c>39 415.80</c> aus dem Scan von 2023 bleibt deshalb ungelesen.</para>
    /// </remarks>
    public bool ScanRepair { get; init; }

    /// <summary>Ohne Garantie — nie Teil einer Vermögenssumme.</summary>
    public bool Soft { get; init; }

    /// <summary>Der zweite Weg, wenn der erste nichts findet.</summary>
    /// <remarks>
    /// Dasselbe Feld steht je nach Herkunft des Belegs anders auf dem Blatt. Ein Weg mehr ist
    /// kein Ersatz für den ersten: In der echten Ablage liest jeder der beiden Belege, die der
    /// andere nicht findet.
    /// </remarks>
    public DocumentLocator? Fallback { get; init; }

    /// <summary>
    /// Der Schlüssel eines Feldes, gegen das dieser Wert auf Plausibilität geprüft wird.
    /// </summary>
    /// <remarks>
    /// <para>Ein Riegel gegen die Zahl aus der falschen Spalte. Er greift nur nach <em>unten</em>
    /// und mit reichlich Luft: Was deutlich kleiner ist als ein Zehntel des Bezugswerts, war nie
    /// der gesuchte Betrag, sondern stammt von nebenan oder ist zerlesen.</para>
    /// <para><b>Verhältnis statt Grenze.</b> Eine feste Untergrenze in Euro wäre eine Zahl aus
    /// einem bestimmten Bestand und würde anderswo falsch liegen. Das Verhältnis zwischen
    /// Auszahlung und Brutto ist dagegen eine Eigenschaft der Lohnabrechnung selbst.</para>
    /// <para>Das Bezugsfeld muss <b>vor</b> diesem stehen, sonst ist es beim Lesen noch nicht da.
    /// Fehlt es, greift der Riegel nicht — er soll nichts verwerfen, was er nicht prüfen kann.</para>
    /// </remarks>
    public string? PlausibleAgainst { get; init; }

    /// <summary>
    /// Eine nackte Jahreszahl gilt als Datum — der letzte Tag dieses Jahres.
    /// </summary>
    /// <remarks>
    /// <para><b>Nur wo die Regel es sagt</b>, und das ist der Punkt: „2026“ ist sonst jede
    /// beliebige Zahl. Stünde die Lesart allgemein im Datumsleser, machte jede vierstellige
    /// Zahl neben einer Datumsbeschriftung still einen Jahrestag daraus — eine Belegnummer,
    /// eine Postleitzahl, ein Betrag ohne Komma.</para>
    /// <para><b>Der letzte Tag und nicht der erste.</b> Dieselbe Entscheidung wie bei den
    /// Statusberichten: Ein Papier, das über einen abgeschlossenen Zeitraum berichtet, trägt
    /// dessen Ende und nicht seinen Anfang. Die Lohnsteuerbescheinigung für ein Jahr gehört
    /// neben die Dezemberabrechnung und nicht vor die vom Januar.</para>
    /// </remarks>
    public bool YearEnd { get; init; }


    /// <summary>
    /// Ein zweites Feld, das in derselben Zeile mit angezeigt wird.
    /// </summary>
    /// <remarks>
    /// „ISIN · WKN“ ist für den Menschen eine Angabe und für die Ablage zwei. Gespeichert werden
    /// beide getrennt, gezeigt wird eine Zeile — sonst zählte der Nutzer zehn Felder, wo der
    /// Handoff acht nennt.
    /// </remarks>
    public string? PairedWith { get; init; }
}

/// <summary>
/// Eine Rechenprobe über gelesene Werte.
/// </summary>
/// <remarks>
/// <para>Der eigentliche Schutz gegen falsch zugeordnete Beträge. Ein Formular verrät nicht, ob
/// eine Zahl in der richtigen Zeile gelandet ist — seine eigene Arithmetik schon: passt
/// Rückkaufswert + Ansammlungsguthaben zur ausgewiesenen Gesamtleistung, stimmt die Zuordnung.
/// Passt sie nicht, ist etwas verrutscht, und das gehört gesagt statt gespeichert.</para>
/// <para>Fehlt das Ergebnisfeld im Dokument, wird es aus den Teilen <em>abgeleitet</em>. Ein
/// gerechneter Wert ist besser als ein leeres Feld — solange dransteht, dass er gerechnet ist.</para>
/// </remarks>
public sealed record DocumentCheck
{
    public required string Result { get; init; }
    public required string[] Parts { get; init; }

    /// <summary>
    /// Teile, die <em>abgezogen</em> werden.
    /// </summary>
    /// <remarks>
    /// <para>Eine Vorsorgeabrechnung addiert nicht nur, sie behält ein: „Kapital zum
    /// Jahresbeginn + Beiträge + Zulagen + Wertentwicklung − Kosten = Kapital zum Jahresende“ ist
    /// die Rechnung, die das Papier selbst vorführt. Ohne Abzug ließe sie sich nicht
    /// aufschreiben, und die einzige Probe eines Riester-Berichts fiele aus.</para>
    /// <para><b>Ein Abzug darf fehlen und zählt dann als null</b> — anders als ein Teil aus
    /// <see cref="Parts"/>, ohne den die Probe ganz ausfällt. Der Grund ist die Richtung des
    /// Irrtums: was nicht ausgewiesen ist, wurde meist nicht einbehalten (bis 2017 gab es keine
    /// Zeile „Fondskosten“), und ein Abzug, der auf dem Papier steht und ungelesen bleibt, lässt
    /// die Probe <em>scheitern</em>. Beides ist die sichere Seite.</para>
    /// <para>Nur bei <see cref="DocumentCheckKind.Sum"/>. Ein Produkt hat keine Abzüge.</para>
    /// </remarks>
    public string[] Minus { get; init; } = [];

    /// <summary>
    /// Ein Teil, dessen <em>Vorzeichen</em> das Papier nicht hergibt.
    /// </summary>
    /// <remarks>
    /// <para>Der Riester-Bericht weist das Ergebnis des Jahres mit einem Zeichen davor aus, und
    /// die Texterkennung setzt dieses Zeichen auf eine eigene Zeile: aus „+ 941,97 EUR“ wird
    /// eine Zeile mit dem Betrag und eine mit dem Plus. Am Betrag selbst ist nicht zu erkennen,
    /// ob das Jahr gewonnen oder verloren hat — 2018 sind es <em>minus</em> 41,20 EUR.</para>
    /// <para>Die Probe versucht deshalb beide Richtungen. Geht eine auf, ist das Vorzeichen
    /// damit <b>bewiesen</b> und nicht geraten: die Rechnung des Papiers lässt nur eine zu. Der
    /// gelesene Wert bekommt es danach mitgeteilt, und der Prüfschritt zeigt einen Verlust als
    /// Verlust.</para>
    /// <para>Gehen beide nicht auf, gilt die Probe als gescheitert — gemeldet mit der Richtung,
    /// die das Papier anzeigt.</para>
    /// </remarks>
    public string? Unsigned { get; init; }

    public required DocumentCheckKind Kind { get; init; }

    /// <summary>Wie die Probe im Klartext heißt, etwa „Rückkaufswert + Ansammlungsguthaben“.</summary>
    public required string Note { get; init; }

    /// <summary>
    /// Warum diese Probe gemacht wird — im Klartext, für die Anzeige vor der Übernahme.
    /// </summary>
    public required string Why { get; init; }

    /// <summary>Erlaubte Abweichung. Banken runden je Position, das ist keine Unstimmigkeit.</summary>
    public decimal Tolerance { get; init; } = 0.01m;
}

/// <summary>
/// Eine Gruppe gleichartiger Zeilen in einem Dokument — v5-Handoff, Abschnitt 17.2.
/// </summary>
/// <remarks>
/// <para>Ohne sie las der Extraktor je Feld den ersten Treffer, und eine Aufstellung mit drei
/// Fonds ergab eine Position. Die Gruppe zerlegt das Dokument an einem <see cref="Anchor"/> in
/// Blöcke und liest die Felder <em>innerhalb</em> eines Blocks — dieselbe Zuordnung wie sonst,
/// nur auf einem Ausschnitt.</para>
/// <para>Ein Block ist keine Zeile: in der realen Aufstellung stehen Stückzahl, ISIN,
/// Bezeichnung und Verwahrart auf sechs Zeilen untereinander. Der Anker eröffnet den Block, die
/// nächste Ankerzeile beendet ihn.</para>
/// </remarks>
public sealed record DocumentRepeatRule
{
    /// <summary>Wie die Gruppe im Prüfschritt überschrieben ist.</summary>
    public required string Title { get; init; }

    /// <summary>Muster, das einen Block eröffnet.</summary>
    public required string Anchor { get; init; }

    /// <summary>Die Felder je Block.</summary>
    public required IReadOnlyList<DocumentFieldRule> Fields { get; init; }

    /// <summary>Feldschlüssel des Werts, den eine Zeile beiträgt.</summary>
    public required string ValueField { get; init; }

    /// <summary>Feldschlüssel, unter dem der Zeilenname steht.</summary>
    public required string NameField { get; init; }

    /// <summary>
    /// Feld im Kopf, das die Summe aller Zeilen ausweist.
    /// </summary>
    /// <remarks>
    /// Gegen sie wird die zweite Stufe der Rechenprobe geführt: stimmt die Summe der Zeilen mit
    /// dem ausgewiesenen Gesamtwert, sitzt jede Zeile richtig.
    /// </remarks>
    public string? TotalField { get; init; }

    /// <summary>
    /// Erlaubte Abweichung der Summe vom ausgewiesenen Gesamtwert.
    /// </summary>
    /// <remarks>
    /// Ein Cent voreingestellt: das deckt die Rundung <em>einer</em> Zeile. Wo der Absender die
    /// ungerundeten Zeilenwerte summiert und die gerundeten ausweist, braucht die Probe je Zeile
    /// einen halben Cent mehr — sonst meldet sie eine Unstimmigkeit, die auf dem Papier steht.
    /// </remarks>
    public decimal TotalTolerance { get; init; } = 0.01m;

    /// <summary>Die Probe je Zeile.</summary>
    public DocumentCheck? RowCheck { get; init; }
}

/// <summary>
/// Ein Kennzeichen, an dem eine Dokumentart erkannt wird.
/// </summary>
/// <param name="Text">Die Schreibweise, wie sie auf dem heilen Papier steht.</param>
/// <param name="Also">
/// Weitere Schreibweisen desselben Wortes, die ein Scan hergibt.
/// </param>
/// <remarks>
/// Der Grund ist ein einzelner Buchstabe: die Texterkennung eines Jahrgangs schreibt
/// „Anteiisguthaben“ mit i statt l, und daran hing die ganze Art — der Bericht wurde nicht
/// erkannt, obwohl er vollständig lesbar war. Ein Kennzeichen zu kürzen, bis es beide Formen
/// trifft, wäre der schlechtere Weg: „Antei“ steht auch in „Anteile“, der Spaltenüberschrift
/// derselben Tabelle. Die zweite Schreibweise ausdrücklich zu nennen sagt, was sie ist — ein
/// Lesefehler eines bestimmten Scans und keine Regel über die Sprache.
/// </remarks>
public sealed record DocumentMarker(string Text, params string[] Also)
{
    public bool Matches(string text)
        => text.Contains(Text, StringComparison.OrdinalIgnoreCase)
           || Also.Any(a => text.Contains(a, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Worauf ein Dokumenttyp zielt.</summary>
public enum DocumentTargetKind
{
    Policy,
    Depot,

    /// <summary>
    /// Ein Dauerschuldverhältnis — Ziel eines Versorgungsvertrags.
    /// </summary>
    /// <remarks>
    /// Anders als Police und Depot trägt es seine Werte <b>nicht als Felder</b>: Grundpreis und
    /// Arbeitspreis wandern in die Kennzahlen des Vertrags, weil jede Vertragsart andere
    /// führt und weil eine Preisänderung den vorigen Wert nicht überschreiben darf.
    /// </remarks>
    Contract,

    /// <summary>
    /// Das Arbeitsverhältnis — Ziel einer Gehaltsabrechnung.
    /// </summary>
    /// <remarks>
    /// Anders als Police und Depot trägt es <b>keine Nummer</b>, an der sich der Beleg
    /// wiederfinden ließe: Die Personalnummer steht zwar auf dem Papier, aber nirgends im
    /// Bestand. Gesucht wird deshalb das laufende Verhältnis — bei mehreren keines, denn
    /// welches gemeint ist, weiß nur der Inhaber.
    /// </remarks>
    Employment,
}

/// <summary>
/// Ein unterstützter Dokumenttyp — Abschnitt 14.2 des Handoffs.
/// </summary>
/// <remarks>
/// <para>Der Datensatz, aus dem Vorschlag, Werteprüfung, Ablagepfad, Bestätigung und
/// Speicherlogik entstehen. Eine dritte Art — Beitragsrechnung, Steuerbescheid — ist damit ein
/// Eintrag in <see cref="DocumentKindLibrary"/> und kein neuer Bildschirm.</para>
/// <para>Was <em>nicht</em> hier steht: wie gespeichert wird. Der Typ nennt sein Zielobjekt und
/// seine Leitwerte; was ein Vertrag mit einem erreichten Wert anfängt, weiß der Vertrag.</para>
/// </remarks>
public sealed record DocumentKind
{
    /// <summary>
    /// Der Platzhalter im Ablagepfad, solange das Objekt nicht feststeht.
    /// </summary>
    /// <remarks>
    /// Er steht hier und nicht als Zeichenkette in der Ablage, weil eine zweite Stelle ihn
    /// wiedererkennen muss: wird das Objekt später im Scaneingang nachgetragen, wandert die
    /// Datei aus diesem Ordner heraus. Zwei Schreibweisen desselben Wortes hießen, dass sie für
    /// immer unter „Unbekannt“ läge.
    /// </remarks>
    public const string UnknownTarget = "Unbekannt";

    public required string Key { get; init; }
    public required string Label { get; init; }

    /// <summary>
    /// Ob ein Beleg dieser Art berichtet, statt etwas zu verlangen.
    /// </summary>
    /// <remarks>
    /// <para>Ein Statusreport nennt einen Stand, ein Quartalsbericht eine Reihe von Werten.
    /// Beide verlangen nichts: Wer sie liest, hat danach nichts zu tun. Das folgt aus der Art
    /// und ist keine Vermutung — deshalb steht es hier und nicht als Liste von Schlüsseln an
    /// der Stelle, die es gerade braucht.</para>
    /// <para>Es hält das Sprachmodell von ihnen fern. Am 07.11.2026 an der gewachsenen Ablage
    /// gemessen: Von dreiundfünfzig Funden kamen zweiundvierzig aus Statusreporten, und alle
    /// zweiundvierzig waren falsch — „Garantierte finanzielle Leistungen zum Ablauf bei
    /// Beitragsfreistellung zum 01.01.2031“ ist eine Rechengröße und keine Forderung. Die elf
    /// übrigen, alle ohne erkannte Art, waren richtig.</para>
    /// <para><c>false</c> ist die Vorgabe, und mit Absicht: Eine neue Art, die doch etwas
    /// verlangt — eine Rechnung, ein Bescheid —, soll angesehen werden, ohne dass jemand daran
    /// denken muss.</para>
    /// </remarks>
    public bool IsNotice { get; init; }

    /// <summary>
    /// Der Dokumenttyp, unter dem ein Beleg dieser Art abgelegt gehört.
    /// </summary>
    /// <remarks>
    /// <para>Getrennt von <see cref="Label"/>, weil beides verschiedene Fragen beantwortet: die
    /// Bezeichnung sagt, <em>was die Anwendung liest</em> („Statusreport fondsgebundene
    /// Lebensversicherung“), der Typ, <em>wie der Haushalt seine Ablage beschriftet</em>
    /// („Statusreport“). Vorher suchte die Einlieferung einen Typ mit dem Namen der Bezeichnung —
    /// und der klassische und der fondsgebundene Bericht brauchten zwei Typen, die sich nur im
    /// Zusatz unterscheiden.</para>
    /// <para>Mehrere Arten dürfen sich einen Typ teilen. Er ist die Schublade, nicht die
    /// Leseregel.</para>
    /// </remarks>
    public required string TypeName { get; init; }

    /// <summary>Ablagebereich — er bestimmt den obersten Ordner.</summary>
    public required DocumentArea Area { get; init; }

    public required DocumentTargetKind Target { get; init; }

    /// <summary>Wie das Zielobjekt in einem Satz heißt, etwa „Vertrag“ oder „Depot“.</summary>
    public required string TargetNoun { get; init; }

    /// <summary>Beschriftung des Knopfes, der zum Zielobjekt führt.</summary>
    public required string TargetLink { get; init; }

    /// <summary>
    /// Unterordner unter dem Bereichsordner. <c>{ziel}</c> und <c>{jahr}</c> werden eingesetzt.
    /// </summary>
    public required string FolderTemplate { get; init; }

    /// <summary>Dateiname-Vorlage mit <c>{stichtag}</c>.</summary>
    public required string FileTemplate { get; init; }

    /// <summary>Zeichenfolgen, die alle vorkommen müssen, damit der Typ passt.</summary>
    public required IReadOnlyList<DocumentMarker> Markers { get; init; }

    /// <summary>Abschnittsüberschriften, an denen das Dokument zerlegt wird.</summary>
    public IReadOnlyList<string> Sections { get; init; } = [];

    /// <summary>Feld mit dem fachlichen Stichtag.</summary>
    public required string AsOfField { get; init; }

    /// <summary>Feld mit dem Datum des Schreibens.</summary>
    public required string DocumentDateField { get; init; }

    /// <summary>Feld mit der Nummer, über die das Zielobjekt gefunden wird.</summary>
    public required string TargetNumberField { get; init; }

    public required IReadOnlyList<DocumentFieldRule> Fields { get; init; }

    public IReadOnlyList<DocumentCheck> Checks { get; init; } = [];

    /// <summary>Die Wiederholgruppe, wenn der Typ eine hat.</summary>
    public DocumentRepeatRule? Repeat { get; init; }

    /// <summary>
    /// Die Analyseschritte, die der Oberfläche als Kette angezeigt werden.
    /// </summary>
    /// <remarks>
    /// Sichtbare Kette statt Wartesymbol: bricht ein Schritt ab, ist erkennbar welcher. Die
    /// Platzhalter <c>{seiten}</c>, <c>{absender}</c>, <c>{ziel}</c> und <c>{werte}</c> füllt die
    /// Analyse mit dem, was sie tatsächlich gefunden hat.
    /// </remarks>
    public required IReadOnlyList<string> Steps { get; init; }
}

/// <summary>
/// Die unterstützten Dokumenttypen.
/// </summary>
/// <remarks>
/// Beide Datensätze sind an den echten PDFs des Nutzers entstanden, nicht an Beispielen: an
/// einem Statusreport der Musterleben zum 31.07.2025 und an einer Quartalsaufstellung der
/// Baader Bank zum 30.06.2026.
/// </remarks>
public static class DocumentKindLibrary
{
    /// <summary>
    /// Statusreport Lebensversicherung — Abschnitt 14.3.
    /// </summary>
    /// <remarks>
    /// <para>Die drei Leistungsszenarien des Dokuments (Ablauf, Beitragsfreistellung, Todesfall)
    /// tragen teils dieselben Beträge und dürfen nicht vermischt werden. Deshalb hängt jedes
    /// Feld an seinem Abschnitt, und der Vermögenswert kommt aus „Wert der Versicherung“ — nicht
    /// aus „Leistung im Erlebensfall“, die eine Prognose auf 2031 ist.</para>
    /// <para>Bewertungsreserven und Schlussüberschüsse stehen als <c>soft</c> dabei. Das Dokument
    /// erklärt in drei Fußnoten, warum sie nicht garantiert sind; sie in eine Vermögenssumme zu
    /// nehmen hieße, dem Nutzer 566,21 € zu versprechen, die niemand versprochen hat.</para>
    /// </remarks>
    public static readonly DocumentKind Statusreport = new()
    {
        Key = "statusreport-lv",
        IsNotice = true,
        Label = "Statusreport Lebensversicherung",
        TypeName = "Statusreport",
        Area = DocumentArea.Insurance,
        Target = DocumentTargetKind.Policy,
        TargetNoun = "Vertrag",
        TargetLink = "Zum Vertrag",
        FolderTemplate = "Lebensversicherung/{ziel}/{jahr}",
        FileTemplate = "Statusreport_{stichtag}",

        Markers = [new("Statusreport"), new("Wert der Versicherung")],

        // Die Reihenfolge ist die Rangfolge: die genauere Schreibweise zuerst. „Leistung im
        // Erlebensfall“ steht deshalb hinten — sonst schluckte sie in den neueren Berichten die
        // beiden Szenarien, die mit ihr anfangen, und der Ablaufabschnitt käme nie zustande.
        Sections =
        [
            "Leistung im Erlebensfall zum Ablauf",
            "Leistung im Erlebensfall bei Beitragsfreistellung",
            "Leistung im Todesfall",
            "Wert der Versicherung",
            "Leistung bei Berufsunfähigkeit",
            "Leistung im Erlebensfall",
        ],

        AsOfField = "stichtag",
        DocumentDateField = "dokumentdatum",
        TargetNumberField = "vertragsnummer",

        Fields =
        [
            new()
            {
                Key = "rueckkauf", Label = "Rückkaufswert", Kind = DocumentValueKind.Money,
                Sections = ["Wert der Versicherung"], Labels = ["Rückkaufswert"],

                // Berichtigt werden darf hier, weil das Papier die Gegenprobe mitliefert:
                // Rückkaufswert + Ansammlungsguthaben = Gesamtleistung. Der Scan von 2023
                // schreibt „24.310.55“ mit Punkt statt Komma, und ohne Berichtigung bliebe der
                // Wert ungelesen — die Probe hätte nichts zu prüfen.
                ScanRepair = true,
            },
            new()
            {
                Key = "ansammlung", Label = "Ansammlungsguthaben", Kind = DocumentValueKind.Money,
                Sections = ["Wert der Versicherung"],
                Labels = ["erreichter Wert der Überschussbeteiligung"],
            },

            // Der Vermögenswert. Nicht der Rückkaufswert allein und nicht die Ablaufleistung.
            new()
            {
                Key = "gesamt", Label = "Erreichter Wert gesamt", Kind = DocumentValueKind.Money,
                Sections = ["Wert der Versicherung"],

                // „Gesam“ als zweite Beschriftung: der Scan von 2023 schreibt
                // „Gesamileistung“, und ein verlesenes t nimmt dem Bericht sonst seinen
                // Leitwert. Kurz genug, um beides zu treffen, und im Abschnitt „Wert der
                // Versicherung“ eindeutig — dort beginnt keine andere Zeile so.
                Labels = ["Gesamtleistung", "Gesam"],
                Lead = true, ScanRepair = true,
            },

            new()
            {
                Key = "garantie", Label = "Garantierte Erlebensfallleistung", Kind = DocumentValueKind.Money,
                Sections = ["Leistung im Erlebensfall zum Ablauf", "Leistung im Erlebensfall"],
                Labels = ["garantierte Erlebensfallleistung"],
            },
            new()
            {
                Key = "ablaufwert", Label = "Gesamtleistung bei Ablauf", Kind = DocumentValueKind.Money,
                Sections = ["Leistung im Erlebensfall zum Ablauf", "Leistung im Erlebensfall"],
                Labels = ["Gesamtleistung"],
            },

            // Das Ablaufdatum steht in der Abschnittsüberschrift selbst, nicht in einer Zeile
            // darunter: „Leistung im Erlebensfall zum Ablauf 01.08.2031“.
            new()
            {
                Key = "ablauf", Label = "Ablauf", Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"zum Ablauf\s+(\d{1,2}\.\d{1,2}\.\d{4})",
            },

            new()
            {
                Key = "todesfall", Label = "Todesfallleistung", Kind = DocumentValueKind.Money,
                Sections = ["Leistung im Todesfall"], Labels = ["Gesamtleistung"],
            },
            new()
            {
                Key = "bu", Label = "Monatliche BU-Rente", Kind = DocumentValueKind.Money,
                Sections = ["Leistung bei Berufsunfähigkeit"],

                // Beide Schreibweisen desselben Absenders: bis 2021 stand „garantierte“ mit im
                // Namen der Zeile.
                Labels = ["monatliche Berufsunfähigkeitsrente", "monatliche garantierte Berufsunfähigkeitsrente"],
            },

            // Eigenes Feld und nicht dasselbe: mehrere Jahrgänge weisen die Rente **jährlich**
            // aus. Sie in das Monatsfeld zu lesen wäre eine falsche Zahl in einem richtigen Feld
            // — zwölfmal zu hoch, und niemand sähe es der Zeile an.
            new()
            {
                Key = "bujahr", Label = "Jährliche BU-Rente", Kind = DocumentValueKind.Money,
                Sections = ["Leistung bei Berufsunfähigkeit"],
                Labels = ["jährliche Berufsunfähigkeitsrente", "jährliche garantierte Berufsunfähigkeitsrente"],
            },

            new()
            {
                Key = "reserven", Label = "Bewertungsreserven", Kind = DocumentValueKind.Money,
                Sections = ["Wert der Versicherung"],
                Labels = ["Für die Zukunft nicht garantierte Bewertungsreserven"], Soft = true,
            },
            new()
            {
                Key = "schluss", Label = "Schlussüberschüsse", Kind = DocumentValueKind.Money,
                Sections = ["Wert der Versicherung"],
                Labels = ["Für die Zukunft nicht garantierte Schlussüberschüsse"], Soft = true,
            },

            // Kopfdaten. Sie stehen nicht in der Werteliste, tragen aber Vorschlag und Ablage.
            new()
            {
                Key = "stichtag", Label = "Stichtag", Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,

                // Beide Schreibweisen: „zum 31.07.2025“ und „zum 31. Juli 2014“ — der ältere
                // Jahrgang schreibt den Monat aus, und manchmal fehlt das Leerzeichen dahinter.
                // Ohne den Stichtag wird kein Wert übernommen; er ist die Pflichtangabe.
                //
                // Drei Zugeständnisse an eingescannte Jahrgänge, alle drei an echten Berichten
                // gelernt: „Vertragsstandzum 31.10.2023“ ohne Leerzeichen (2023); und ein
                // Umbruch mitten im Satz, der das Datum allein auf eine Zeile stellt — dann
                // beginnt sie mit „zum“ (2012). Das „zum“ muss dabei die Zeile <em>eröffnen</em>:
                // „Leistung im Erlebensfall zum Ablauf 01.11.2036“ ist kein Stichtag, und ein
                // freies „zum“ träfe irgendwann genau das.
                Pattern = @"(?:Vertragsstand\s*zum|^zum)\s+"
                          + @"(\d{1,2}\.\s*(?:\d{1,2}\.|[A-Za-zÄÖÜäöüß]+\s+)\d{4})",
            },
            new()
            {
                Key = "dokumentdatum", Label = "Dokumentdatum", Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^[A-Za-zÄÖÜäöüß.\- ]+,\s+(\d{1,2}\.\d{1,2}\.\d{4})$",
            },
            new()
            {
                Key = "vertragsnummer", Label = "Versicherungsnummer", Kind = DocumentValueKind.Text,
                Labels = ["Versicherungsnummer"],
            },
            new()
            {
                Key = "absender", Label = "Absender", Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern,
                // Kein Zeilenende erzwingen: in den älteren Berichten klebt die Anschrift
                // ohne Leerzeichen hinter der Firma („… AG•Postfach103969“).
                Pattern = @"^([A-ZÄÖÜ][\w.\-äöüß]*(?: [\w.\-äöüß]+)*? (?:Lebensversicherung|Leben) AG)\b",
            },
        ],

        // Das Dokument rechnet selbst vor: 16.420,30 + 1.880,20 = 18.300,50. Stimmt die Probe,
        // sitzt jeder Betrag in seiner Zeile.
        Checks =
        [
            new()
            {
                Result = "gesamt", Parts = ["rueckkauf", "ansammlung"], Kind = DocumentCheckKind.Sum,
                Note = "Rückkaufswert + Ansammlungsguthaben",
                Why = "Rückkaufswert plus Ansammlungsguthaben muss die ausgewiesene "
                      + "Gesamtleistung ergeben. Die Probe fängt Zeilenversatz in der Textebene "
                      + "ab — dort steht die Wertspalte stellenweise um eine Zeile verschoben.",
            },
        ],

        Steps =
        [
            "Text gelesen ({seiten} Seiten)",
            "Absender: {absender}",
            "Typ: Statusreport",
            "{ziel}",
            "{werte} Werte gelesen",
        ],
    };

    /// <summary>
    /// Statusreport einer fondsgebundenen Lebensversicherung.
    /// </summary>
    /// <remarks>
    /// <para>Derselbe Absender, ein anderes Papier: dieser Vertrag trägt keinen Rückkaufswert und
    /// keine Überschussbeteiligung, sondern <b>Fondsanteile</b>. Sein erreichter Wert ist das
    /// <b>Anteilsguthaben</b> — die Summe der Fondszeilen —, und garantierte Leistungen gibt es
    /// nicht: das Dokument sagt das ausdrücklich in einem Satz. Deshalb eine eigene Art und keine
    /// Felder, die hier leer bleiben müssten.</para>
    /// <para>Entstanden an <b>zwölf Jahresberichten desselben Vertrags, 2012 bis 2025</b>. Sie
    /// zerfallen in zwei Jahrgänge: bis 2017 „Ihr aktueller Vertragsstand“, „Todesfallschutz“ und
    /// Beträge in „Euro“; ab 2018 „Ihr Vertragsstand“, „Mindesttodesfallschutz“ neben „Aktuelle
    /// Leistung im Todesfall“ und „EUR“. Beide Schreibweisen stehen deshalb nebeneinander in den
    /// Beschriftungen.</para>
    /// <para>Der Jahrgang 2023 ist ein Scan: dort steht „Vortragsstand“, „31,12.2023“ und
    /// „39 415.80“. Der Stichtag kommt in dem Fall aus der Betreffzeile — deshalb nennt das
    /// Muster beide Überschriften. Die verunglückten Beträge werden <em>nicht</em> geraten; das
    /// Anteilsguthaben selbst steht dort unbeschädigt.</para>
    /// </remarks>
    public static readonly DocumentKind FundStatusreport = new()
    {
        Key = "statusreport-fonds-lv",
        IsNotice = true,
        Label = "Statusreport fondsgebundene Lebensversicherung",

        // Derselbe Typ wie beim klassischen Bericht: für die Ablage ist beides ein Statusreport,
        // gelesen wird es verschieden.
        TypeName = "Statusreport",
        Area = DocumentArea.Insurance,
        Target = DocumentTargetKind.Policy,
        TargetNoun = "Vertrag",
        TargetLink = "Zum Vertrag",
        FolderTemplate = "Lebensversicherung/{ziel}/{jahr}",
        FileTemplate = "Statusreport_{stichtag}",

        // „Anteilsguthaben“ trennt diese Art von der klassischen: dort steht „Wert der
        // Versicherung“, hier eine Fondstabelle. Beide Kennzeichen stehen in allen zwölf
        // Berichten.
        Markers = [new("Statusreport"), new("Anteilsguthaben", "Anteiisguthaben")],

        AsOfField = "stichtag",
        DocumentDateField = "dokumentdatum",
        TargetNumberField = "vertragsnummer",

        // Je Fonds eine Zeile: WKN, Bezeichnung, Anteile, Anteilspreis, Wert. Der ältere
        // Jahrgang trägt dazwischen noch die Fondswährung — die Muster greifen die Zahlen
        // deshalb der Reihe nach ab und nicht nach Spaltennummer.
        Repeat = new DocumentRepeatRule
        {
            Title = "Fonds in diesem Statusreport",

            // Ein Kennzeichen am Zeilenanfang, dann ein Name, dann Anteile und Anteilspreis.
            //
            // Das Kennzeichen ist die WKN — aber nicht auf sechs Großbuchstaben festgenagelt:
            // der Scan von 2016 liest „120547“ als „12054;r“, und die ganze Zeile fiel heraus.
            // Ihre 705,40 EUR fehlten danach in der Summe, ohne dass die Meldung sagen konnte,
            // warum.
            //
            // Erkannt wird die Zeile an <b>zwei durch Leerraum getrennten Dezimalzahlen</b> und
            // nicht am Betrag am Ende. Der Betrag ist genau das, was ein beschädigter Scan
            // verliert: im Jahrgang 2023 steht dort „1 845 60“, und hinge die Zeile daran, wäre
            // sie unsichtbar — nicht einmal von Hand nachzutragen, weil nichts dastünde, das
            // man antippen könnte. Anteile und Preis überstehen dieselbe Beschädigung meist.
            //
            // Zwei Zahlen mit Leerraum dazwischen, nicht bloß zwei Zahlen: „22.340,70“ trägt
            // sonst beide in sich („25.1“ und „15,92“), und der Satz „reichten Anteilsguthabens
            // 22.340,70 EUR ggf. reduziert …“ eröffnete einen Block ohne Wert. Die Fußzeile
            // „665463 · Fax: +49 40 21995 6999 · … · 5014“ trägt gar keine Dezimalzahl.
            Anchor = @"^[0-9A-Za-z;:.]{5,8}\s+\D.*?\d+[.,^]\d+\s+.*\d+[.,^]\d+",
            ValueField = "fondswert",
            NameField = "fonds",
            TotalField = "anteilsguthaben",

            // Fünf Cent Luft: der Bericht summiert die ungerundeten Zeilenwerte, ausgewiesen sind
            // die gerundeten. Bei sechs Fonds gehen so zwei Cent Unterschied auf das Papier
            // (Jahrgang 2024) — eine fehlende Zeile dagegen fehlt in Hunderten.
            TotalTolerance = 0.05m,

            Fields =
            [
                new()
                {
                    Key = "wkn", Label = "WKN", Kind = DocumentValueKind.Text,
                    Locator = DocumentLocator.Pattern, Pattern = @"^([0-9A-Za-z;:.]{5,8})\s",
                },
                new()
                {
                    Key = "fonds", Label = "Fonds", Kind = DocumentValueKind.Text,
                    Locator = DocumentLocator.Pattern,
                    Pattern = @"^[0-9A-Za-z;:.]{5,8}\s+(.+?)\s+\d+[.,^]\d+\s",
                },
                new()
                {
                    Key = "anteile", Label = "Anteile", Kind = DocumentValueKind.Quantity,
                    Locator = DocumentLocator.Pattern, ScanRepair = true,
                    Pattern = @"^[0-9A-Za-z;:.]{5,8}\s+.+?\s(\d+[.,^]\d+)\s",
                },
                new()
                {
                    Key = "anteilspreis", Label = "Anteilspreis", Kind = DocumentValueKind.Price,
                    Locator = DocumentLocator.Pattern, ScanRepair = true,
                    Pattern = @"^[0-9A-Za-z;:.]{5,8}\s+.+?\s\d+[.,^]\d+\s+(\d+[.,^]\d+)\b",
                },
                new()
                {
                    Key = "fondswert", Label = "Wert der Anteile", Kind = DocumentValueKind.Money,
                    Locator = DocumentLocator.Pattern,
                    Pattern = @"^[0-9A-Za-z;:.]{5,8}\s.*?(\d{1,3}(?:[.,^]\d{3})*[.,^]\d{2})$",
                    Lead = true, ScanRepair = true,
                },
            ],

            // Keine Probe je Zeile: der ältere Jahrgang weist den Anteilspreis auf zwei Stellen
            // aus, und Anteile × Preis weicht dann um Cent ab. Das wäre eine Probe über die
            // Rundung und nicht über die Zuordnung. Geprüft wird die Summe — sie steht im
            // Dokument selbst.
        },

        Fields =
        [
            // Der erreichte Wert. Er ist der Lead: aus ihm entsteht der Stand im Vertrag.
            new()
            {
                Key = "anteilsguthaben", Label = "Anteilsguthaben", Kind = DocumentValueKind.Money,

                // Beide Schreibweisen, aus demselben Grund wie beim Kennzeichen: ein Jahrgang
                // schreibt „Anteiisguthaben“. Ohne die zweite bliebe der Bericht erkannt und
                // ohne Wert — schlimmer als gar nicht erkannt.
                Labels = ["Anteilsguthaben", "Anteiisguthaben"],
                Lead = true,
            },

            // Die Beschriftung bricht im älteren Jahrgang um: „Beitragssumme“ steht allein in
            // einer Zeile, der Betrag hinter der Klammer in der nächsten. Beide Anfänge stehen
            // deshalb hier.
            new()
            {
                Key = "beitragssumme", Label = "Beitragssumme", Kind = DocumentValueKind.Money,
                Labels = ["Beitragssumme", "(entspricht den über die Laufzeit"],
            },

            // Zwei Größen, zwei Felder: der Mindestschutz entspricht der Beitragssumme, die
            // aktuelle Leistung im Todesfall wächst mit dem Vertragskapital. Sie in ein Feld zu
            // legen hieße, im einen Jahrgang das eine und im anderen das andere zu zeigen.
            new()
            {
                Key = "mindesttodesfall", Label = "Mindesttodesfallschutz",
                Kind = DocumentValueKind.Money, Labels = ["Mindesttodesfallschutz"],
            },
            new()
            {
                Key = "todesfall", Label = "Leistung im Todesfall", Kind = DocumentValueKind.Money,
                Labels = ["Aktuelle Leistung im Todesfall", "Todesfallschutz"],
            },

            // Kein Betrag, sondern eine Auskunft: der Vertrag befreit im Fall der
            // Berufsunfähigkeit von den Beiträgen und zahlt keine Rente. Als Geldfeld bliebe es
            // leer, und niemand wüsste, ob die Angabe fehlt oder keine ist.
            new()
            {
                Key = "bu", Label = "Leistungen bei Berufsunfähigkeit",
                Kind = DocumentValueKind.Text, Labels = ["Leistungen bei Berufsunfähigkeit"],
            },

            // Kopfdaten wie beim klassischen Statusreport — mit einem Unterschied: als zweite
            // Quelle für den Stichtag zählt die Betreffzeile. Im Scan von 2023 ist die
            // Vertragsstandzeile verlesen, die Betreffzeile aber nicht.
            new()
            {
                Key = "stichtag", Label = "Stichtag", Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"(?:Vertragsstand|Statusreport) zum\s+(\d{1,2}[.,]\s*(?:\d{1,2}[.,]|[A-Za-zÄÖÜäöüß]+\s+)\d{4})",
            },
            new()
            {
                Key = "dokumentdatum", Label = "Dokumentdatum", Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^[A-Za-zÄÖÜäöüß.\- ]+,\s+(\d{1,2}\.\d{1,2}\.\d{4})$",
            },
            new()
            {
                Key = "vertragsnummer", Label = "Versicherungsnummer", Kind = DocumentValueKind.Text,
                Labels = ["Versicherungsnummer"],
            },
            new()
            {
                Key = "absender", Label = "Absender", Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^([A-ZÄÖÜ][\w.\-äöüß]*(?: [\w.\-äöüß]+)*? (?:Lebensversicherung|Leben) AG)\b",
            },
        ],

        Steps =
        [
            "Text gelesen ({seiten} Seiten)",
            "Absender: {absender}",
            "Typ: Statusreport (fondsgebunden)",
            "{ziel}",
            "{werte} Werte gelesen",
        ],
    };

    /// <summary>
    /// Statusreport einer staatlich geförderten Altersvorsorge (Riester).
    /// </summary>
    /// <remarks>
    /// <para>Ein anderer Bericht als die beiden Lebensversicherungen, obwohl derselbe Absender
    /// ihn schickt: er rechnet ein <b>Jahr</b> vor statt einen Stand aufzuschlüsseln — Kapital
    /// zum Jahresbeginn, Beiträge, Zulagen, Kosten, Wertentwicklung, Kapital zum Jahresende.
    /// Damit bringt er seine Rechenprobe selbst mit, und sogar zwei: die Jahresbewegung und die
    /// Aufteilung des Endkapitals in garantiertes Deckungskapital und Anteilsguthaben.</para>
    /// <para><b>Der erreichte Wert ist „Kapital zum Jahresende“</b> und nicht „Gebildetes
    /// Kapital zum Jahresende“, das im neueren Jahrgang darunter steht: letzteres enthält
    /// Bewertungsreserven und Schlussüberschüsse, und die weist das Papier selbst als nicht
    /// garantiert aus. Dieselbe Entscheidung wie beim klassischen Statusreport — in einer
    /// Vermögenssumme steht nur, was jemand versprochen hat. Im älteren Jahrgang (bis 2016) gibt
    /// es nur die eine Zeile; sie trägt dort dieselbe Bedeutung.</para>
    /// <para><b>Fast alles über Muster statt über Beschriftungen.</b> Die Berichte sind
    /// eingescannt, und die Texterkennung zerlegt die Wörter links: „Einbehal ene
    /// Verwaltungskosten“, „Insgesannt zugeflossene“, „Gebildet?js Kapital“,
    /// „Verstehendngsnummer“. Was durchhält, ist der <em>hintere</em> Teil der Zeile — deshalb
    /// hängen die Muster dort und nicht am Anfang der Beschriftung. Gelernt an zwölf echten
    /// Berichten, 2012 bis 2025.</para>
    /// </remarks>
    public static readonly DocumentKind RiesterStatusreport = new()
    {
        Key = "statusreport-riester",
        IsNotice = true,
        Label = "Statusreport staatlich geförderte Altersvorsorge",

        // Dieselbe Schublade wie die anderen beiden: für die Ablage ist es ein Statusreport.
        TypeName = "Statusreport",
        Area = DocumentArea.Insurance,
        Target = DocumentTargetKind.Policy,
        TargetNoun = "Vertrag",
        TargetLink = "Zum Vertrag",
        FolderTemplate = "Lebensversicherung/{ziel}/{jahr}",
        FileTemplate = "Statusreport_{stichtag}",

        // „Kapital zum Jahresende“ trennt diese Art von den beiden anderen — es ist die Zeile,
        // die es dort nicht gibt. Der Produktname wäre die naheliegende Wahl und die schlechtere:
        // er bindet die Regel an einen Vertrag statt an einen Aufbau.
        //
        // Nicht „staatlich geförderte Altersvorsorge“: im Jahrgang 2015 bricht die Zeile
        // zwischen „staatlich“ und „geförderten“ um, und der Vergleich läuft über den Text mit
        // Zeilenumbrüchen.
        Markers = [new("Statusreport"), new("Kapital zum Jahresende")],

        AsOfField = "stichtag",
        DocumentDateField = "dokumentdatum",
        TargetNumberField = "vertragsnummer",

        Fields =
        [
            // Der erreichte Wert. Das Muster greift beide Schreibweisen — „Kapital zum
            // Jahresende“ und „Gebildetes Kapital zum Jahresende“ —, und im neueren Jahrgang
            // gewinnt die erste Zeile, weil sie oben steht. Genau die ist gemeint.
            //
            // Kein Treffer im Fließtext: „Das Kapital zum Jahresende setzt sich zusammen aus …“
            // trägt hinter „Jahresende“ kein Betrag, und das Muster verlangt einen.
            new()
            {
                Key = "kapitalEnde", Label = "Kapital zum Jahresende",
                Kind = DocumentValueKind.Money, Lead = true,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Kapital zum Jahresende\s*=?\s*([\d.]+,\d{2})",
            },

            new()
            {
                Key = "kapitalAnfang", Label = "Kapital zum Jahresbeginn",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Kapital zum Jahresbeginn\s*([\d.]+,\d{2})",
            },

            // Der Betrag steht meist in derselben Zeile, im Jahrgang 2014 in der nächsten („+
            // 787,56 EUR“ allein darunter). Beide Wege stehen deshalb bereit — erst der Blick
            // in die Zeile, dann der in die folgende.
            new()
            {
                Key = "eigenbeitraege", Label = "Eigenbeiträge im Jahr",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Eigenbeitr[äa]ge [Ii]m abgelaufenen Jahr\s*\+?\s*([\d.]+,\d{2})",
            },
            // Zweites Feld für dieselbe Größe, und kein Schönheitsfehler: im Jahrgang 2014
            // steht der Betrag eine Zeile tiefer („+ 787,56 EUR“ allein darunter). Ein Feld
            // kann nur einen Weg gehen, und beide Wege schließen sich aus — wo der eine trifft,
            // findet der andere nichts. Die Jahresprobe steht deshalb in zwei Fassungen da.
            new()
            {
                Key = "eigenbeitraegeZeileTiefer", Label = "Eigenbeiträge im Jahr",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.NextLine,
                Labels = ["Gezahlte Eigenbeiträge", "Geleistete Eigenbeiträge"],
            },

            // Die Zulagen: das Muster hängt am hinteren Teil der Zeile. Vorn steht je nach
            // Jahrgang „Insgesamt zugeflossene“, „insgesamt zugefiossene“ oder „Insgesannt
            // zugeflossene“ — die Texterkennung trifft dort nichts zuverlässig.
            new()
            {
                Key = "zulagen", Label = "Staatliche Zulagen im Jahr",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"staatliche Zulagen im abgelaufenen Jahr\s*\+?\s*([\d.]+,\d{2})",
            },

            // Die drei Abzüge. Jedes Muster verlangt einen Betrag <em>direkt</em> hinter dem
            // Wort — die Fußnoten nennen dieselben Wörter im Fließtext („Die Betrachtung der
            // Höhe der Kosten …“, „Die Fondskosten haben wir mit den …“) und tragen dort keine
            // Zahl. Ohne diese Bedingung läse der Bericht seine eigene Fußnote als Kosten.
            new()
            {
                Key = "abschlusskosten", Label = "Einbehaltene Abschluss- und Vertriebskosten",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Vertriebskosten\*?\s+([\d.]+,\d{2})",
            },
            new()
            {
                Key = "verwaltungskosten", Label = "Einbehaltene Verwaltungskosten",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Verwaltungskosten\*{0,2}\s+([\d.]+,\d{2})",
            },
            new()
            {
                Key = "fondskosten", Label = "Fondskosten",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Fondskosten\*?\s+([\d.]+,\d{2})",
            },

            // Zwei Zeilen, die es nur in einem Jahr gibt: was der Versorgungsausgleich aus dem
            // Vertrag genommen hat, und was er gekostet hat. Gefunden hat sie die Rechenprobe —
            // sie fiel im Jahrgang 2024 um genau 9.420,50 EUR auseinander, und das ist die
            // Summe dieser beiden. Ohne sie hätte der Bericht als fehlerhaft dagestanden,
            // obwohl er stimmt.
            new()
            {
                Key = "entnahme", Label = "Entnahme Versorgungsausgleich",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Entnahme Versorgungsausgleich[^\d]*([\d.]+,\d{2})",
            },
            new()
            {
                Key = "entnahmekosten", Label = "Kosten Versorgungsausgleich",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Kosten Versorgungsausgleich[^\d]*([\d.]+,\d{2})",
            },

            // Bis 2016 „Ergebnis im abgelaufenen Jahr inkl. Fondsentwicklung“, ab 2017
            // „Wertentwicklung des Anteilsguthabens und Erträge im klassischen Deckungskapital“.
            // Dieselbe Größe, zwei Namen — ein Feld, denn die Probe braucht sie an einer Stelle.
            new()
            {
                Key = "wertentwicklung", Label = "Ergebnis im Jahr",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"(?:Ergebnis im abgelaufenen Jahr|Wertentwicklung des Anteilsguthabens)"
                          + @"[^\d]*([\d.]+,\d{2})",
            },

            // Nicht garantiert — und deshalb nie Teil des erreichten Werts. Das Papier erklärt
            // es selbst in einem eigenen Absatz.
            new()
            {
                Key = "bewertungsreserven", Label = "Bewertungsreserven",
                Kind = DocumentValueKind.Money, Soft = true,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Beteiligung an den Bewertungsreserven\s*\+?\s*([\d.]+,\d{2})",
            },
            new()
            {
                Key = "schlussueberschuesse", Label = "Schlussüberschüsse",
                Kind = DocumentValueKind.Money, Soft = true,
                Locator = DocumentLocator.Pattern,

                // „Schlussüberschüsse“ und „Schfussüberschüsse“ — der Scan von 2023 verliert das
                // l. Gesucht wird deshalb um die Bruchstelle herum.
                Pattern = @"Nicht garantierte Sch\w*bersch[üu]sse[^\d]*([\d.]+,\d{2})",
            },

            // Das gebildete Kapital: erreichter Wert plus die beiden nicht garantierten Posten.
            // Es steht hier, weil das Papier es ausweist und die zweite Probe es prüft — aber es
            // ist nicht der Wert, der ins Vermögen geht.
            new()
            {
                Key = "gebildetesKapital", Label = "Gebildetes Kapital zum Jahresende",
                Kind = DocumentValueKind.Money, Soft = true,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Gebildet.{0,4} Kapital zum Jahresende\s*=?\s*([\d.]+,\d{2})",
            },

            // Die beiden Bestandteile des Endkapitals. Sie stehen im Fließtext („… setzt sich
            // zusammen aus dem garantierten Deckungskapital von 10.205,30 EUR und einem
            // Anteilsguthaben von 10.210,30 EUR“) und im Jahrgang 2016 mitten im Wort
            // umgebrochen — „einem An“ / „teilsguthaben von …“. Das Muster fängt deshalb hinten
            // an.
            new()
            {
                Key = "deckungskapital", Label = "Garantiertes Deckungskapital",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"(?:Deckungskapital|Garantiekapital)\s+(?:von\s+)?([\d.]+,\d{2})",
            },
            new()
            {
                Key = "anteilsguthaben", Label = "Anteilsguthaben",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"(?:teilsguthaben von|Gesamtwert aller Anteile:)\s+([\d.]+,\d{2})",
            },

            // Kopfdaten.
            new()
            {
                Key = "stichtag", Label = "Stichtag", Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,

                // Die Betreffzeile, nicht der Fließtext: „Ihr Statusreport zum 31.12.2020“. Sie
                // steht in jedem Jahrgang und trägt beide Schreibweisen des Datums — der ältere
                // schreibt den Monat aus.
                Pattern = @"Statusreport zum\s+(\d{1,2}[.,]\s*(?:\d{1,2}[.,]|[A-Za-zÄÖÜäöüß]+\s+)\d{4})",
            },
            new()
            {
                Key = "dokumentdatum", Label = "Dokumentdatum", Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^(?:[A-Za-zÄÖÜäöüß.\- ]+,\s+)?(\d{1,2}\.\d{1,2}\.\d{4})$",
            },

            // Über das Muster und nicht über die Beschriftung: der Scan von 2023 schreibt
            // „Verstehendngsnummer“. Die Nummer selbst ist unversehrt, und ihre Gestalt ist
            // eindeutig — das R vorweg trägt jeder Riester-Vertrag dieses Hauses.
            new()
            {
                Key = "vertragsnummer", Label = "Versicherungsnummer",
                Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern,
                Pattern = @"\b(R-[0-9A-Z]{6,12}-[0-9]{2})\b",
            },
            new()
            {
                Key = "absender", Label = "Absender", Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^([A-ZÄÖÜ][\w.\-äöüß]*(?: [\w.\-äöüß]+)*? (?:Lebensversicherung|Leben) AG)\b",
            },
        ],

        // Zwei Proben, die das Papier selbst vorrechnet.
        Checks =
        [
            new()
            {
                Result = "kapitalEnde",
                Parts = ["kapitalAnfang", "eigenbeitraege", "zulagen", "wertentwicklung"],
                Minus =
                [
                    "abschlusskosten", "verwaltungskosten", "fondskosten",
                    "entnahme", "entnahmekosten",
                ],
                Unsigned = "wertentwicklung",
                Kind = DocumentCheckKind.Sum,
                Note = "Jahresbeginn + Beiträge + Zulagen + Ergebnis − Kosten − Entnahmen",
                Why = "Der Bericht rechnet das Jahr vor. Geht die Zeile nicht auf, sitzt ein "
                      + "Betrag in der falschen Zeile — oder es fehlt eine Bewegung, die das "
                      + "Papier nicht als solche ausweist.",
            },
            new()
            {
                // Dieselbe Probe für den Jahrgang, dessen Beitrag eine Zeile tiefer steht. Es
                // erscheint immer nur eine der beiden: das jeweils andere Feld bleibt leer.
                Result = "kapitalEnde",
                Parts = ["kapitalAnfang", "eigenbeitraegeZeileTiefer", "zulagen", "wertentwicklung"],
                Minus =
                [
                    "abschlusskosten", "verwaltungskosten", "fondskosten",
                    "entnahme", "entnahmekosten",
                ],
                Unsigned = "wertentwicklung",
                Kind = DocumentCheckKind.Sum,
                Note = "Jahresbeginn + Beiträge + Zulagen + Ergebnis − Kosten − Entnahmen",
                Why = "Der Bericht rechnet das Jahr vor. Geht die Zeile nicht auf, sitzt ein "
                      + "Betrag in der falschen Zeile — oder es fehlt eine Bewegung, die das "
                      + "Papier nicht als solche ausweist.",
            },
            new()
            {
                Result = "kapitalEnde",
                Parts = ["deckungskapital", "anteilsguthaben"],
                Kind = DocumentCheckKind.Sum,
                Note = "Deckungskapital + Anteilsguthaben",
                Why = "Das Endkapital besteht aus dem garantierten Deckungskapital und dem "
                      + "Anteilsguthaben. Die zweite Probe hängt an anderen Zeilen als die erste "
                      + "— stimmen beide, steht der Wert doppelt geprüft da.",
            },
            new()
            {
                Result = "gebildetesKapital",
                Parts = ["kapitalEnde", "bewertungsreserven", "schlussueberschuesse"],
                Kind = DocumentCheckKind.Sum,
                Note = "Kapital zum Jahresende + Bewertungsreserven + Schlussüberschüsse",
                Why = "Sie zeigt, dass der erreichte Wert und die nicht garantierten Posten "
                      + "richtig getrennt sind. Was hier oben steht, geht ins Vermögen; was "
                      + "dazukommt, nicht.",
            },
        ],

        Steps =
        [
            "Text gelesen ({seiten} Seiten)",
            "Absender: {absender}",
            "Typ: Statusreport Altersvorsorge",
            "{ziel}",
            "{werte} Werte gelesen",
        ],
    };

    /// <summary>
    /// Quartalsaufstellung MiFID II — Abschnitt 14.4, acht Felder.
    /// </summary>
    /// <remarks>
    /// <para>Sie <em>belegt</em> den Depotbestand zum Stichtag und ersetzt ihn nicht: der
    /// Depotwert entsteht weiter aus den importierten Ausführungen. Die Aufstellung geht in den
    /// Bestandsabgleich aus Abschnitt 11.3, der beide Seiten je ISIN gegenüberstellt.</para>
    /// <para><b>Eine Position je Aufstellung.</b> Die Feldliste beschreibt eine Bestandszeile,
    /// und der Extraktor nimmt je Feld den ersten Treffer — ein Depot mit drei Fonds läse nur
    /// den ersten. Für mehrere Positionen bräuchte der Typ eine Wiederholgruppe; das ist
    /// vorgesehen, aber nicht gebaut, weil das reale Beispiel eine Position führt. Bis dahin
    /// bleibt die Erfassung von Hand aus Abschnitt 11.2 der Weg für Aufstellungen mit
    /// mehreren Werten.</para>
    /// </remarks>
    public static readonly DocumentKind QuarterlyStatement = new()
    {
        Key = "quartalsaufstellung",
        IsNotice = true,
        Label = "Quartalsaufstellung MiFID II",
        TypeName = "Quartalsaufstellung",
        Area = DocumentArea.Finance,
        Target = DocumentTargetKind.Depot,
        TargetNoun = "Depot",
        TargetLink = "Zum Depot",
        FolderTemplate = "Depot/{ziel}/{jahr}",
        FileTemplate = "Quartalsaufstellung_{stichtag}",

        Markers = [new("Quartalsaufstellung"), new("MIFID II")],

        AsOfField = "stichtag",
        DocumentDateField = "dokumentdatum",
        TargetNumberField = "depotnummer",

        // Je Bestandszeile ein Block: Stückzahl, ISIN, Bezeichnung und Verwahrart stehen im
        // realen Dokument auf sechs Zeilen untereinander, und ein Depot mit drei Fonds
        // wiederholt das dreimal.
        Repeat = new DocumentRepeatRule
        {
            Title = "Positionen in dieser Aufstellung",
            Anchor = @"^Stück\s+[\d.]+(?:,\d+)?\b",
            ValueField = "kurswert",
            NameField = "papier",
            TotalField = "depotwert",

            Fields =
            [
                // Die Bestandszeile ist eine Tabellenzeile, keine Beschriftung mit Wert:
                // „Stück · 425 · WKN: A1MUST · EUR 108,120 · 72.340,55 · EUR“.
                new()
                {
                    Key = "nominale", Label = "Nominale", Kind = DocumentValueKind.Quantity,
                    Locator = DocumentLocator.Pattern, Pattern = @"^Stück\s+([\d.]+(?:,\d+)?)\b",
                    Lead = true,
                },
                new()
                {
                    Key = "kurs", Label = "Kurs", Kind = DocumentValueKind.Price,
                    Locator = DocumentLocator.Pattern, Pattern = @"^Stück\s.*?\bEUR\s+([\d.]+,\d+)",
                },
                new()
                {
                    Key = "kurswert", Label = "Kurswert", Kind = DocumentValueKind.Money,
                    Locator = DocumentLocator.Pattern, Pattern = @"^Stück\s.*?([\d.]+,\d{2})\s+EUR$",
                    Lead = true,
                },

                new()
                {
                    Key = "isin", Label = "ISIN · WKN", Kind = DocumentValueKind.Text,
                    Labels = ["ISIN"], PairedWith = "wkn",
                },
                new()
                {
                    Key = "wkn", Label = "WKN", Kind = DocumentValueKind.Text,
                    Locator = DocumentLocator.Pattern, Pattern = @"\bWKN:\s*([A-Z0-9]{6})\b",
                },

                // Die Bezeichnung trägt keine Beschriftung; sie steht unter der ISIN.
                new()
                {
                    Key = "papier", Label = "Wertpapier", Kind = DocumentValueKind.Text,
                    Locator = DocumentLocator.NextLine, Labels = ["ISIN"],
                },

                new()
                {
                    Key = "verwahrart", Label = "Verwahrart · Lagerland", Kind = DocumentValueKind.Text,
                    Labels = ["Verwahrart"], PairedWith = "lagerland",
                },
                new()
                {
                    Key = "lagerland", Label = "Lagerland", Kind = DocumentValueKind.Text,
                    Labels = ["Lagerland"],
                },
                new()
                {
                    Key = "lagerstelle", Label = "Lagerstelle", Kind = DocumentValueKind.Text,
                    Labels = ["Lagerstelle"],
                },
            ],

            // Erste Stufe der Probe: je Zeile. Bei einer verrutschten Wertspalte fällt genau
            // eine Zeile heraus — in der Summe allein bliebe das unsichtbar.
            RowCheck = new DocumentCheck
            {
                Result = "kurswert", Parts = ["nominale", "kurs"], Kind = DocumentCheckKind.Product,
                Note = "Nominale × Kurs",
                Why = "Nominale mal Kurs muss den ausgewiesenen Kurswert dieser Zeile ergeben. "
                      + "Stück, Kurs und Kurswert stehen ohne Beschriftung nebeneinander.",
            },
        },

        Fields =
        [
            // Zweite Stufe der Probe: die Summe der Zeilen gegen diesen Wert.
            new()
            {
                Key = "depotwert", Label = "Depotwert gesamt", Kind = DocumentValueKind.Money,
                Labels = ["Depotwert"], Lead = true,
            },

            new()
            {
                Key = "referenz", Label = "Referenz-Nr.", Kind = DocumentValueKind.Text,
                Labels = ["Referenz-Nr."],
            },

            new()
            {
                Key = "stichtag", Label = "Stichtag", Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern, Pattern = @"per\s+(\d{1,2}\.\d{1,2}\.\d{4})",
            },

            // Das Schreiben datiert im Briefkopf, allein auf einer Zeile unter dem Absendeort.
            new()
            {
                Key = "dokumentdatum", Label = "Dokumentdatum", Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern, Pattern = @"^(\d{1,2}\.\d{1,2}\.\d{4})$",
            },
            new()
            {
                Key = "depotnummer", Label = "Depot-Nr.", Kind = DocumentValueKind.Text,
                Labels = ["Depot-Nr."],
            },
            new()
            {
                Key = "absender", Label = "Absender", Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern, Pattern = @"^([\w.\-äöüß ]+ Bank AG)\b",
            },
        ],

        Steps =
        [
            "Text gelesen ({seiten} Seiten)",
            "Absender: {absender}",
            "Typ: Quartalsaufstellung",
            "{ziel}",
            "{werte} Werte gelesen",
        ],
    };

    /// <summary>
    /// Jede Fassung, in der ein Monat auf dem Papier stehen kann, mit ihrer Nummer.
    /// </summary>
    /// <remarks>
    /// <para><b>Eine Liste und nicht zwei.</b> Aus ihr wird das Lesemuster gebaut
    /// (<see cref="Monatsnamen"/>) <em>und</em> der Name wieder zur Zahl gemacht. Lägen die
    /// beiden getrennt, liefen sie auseinander — und zwar lautlos: Ein Muster, das „Jan“
    /// erkennt, während das Verstehen nur „Januar“ kennt, liest den Monat und wirft ihn
    /// wieder weg. Der Wert stünde gelesen da und wäre nicht zu gebrauchen.</para>
    /// <para><c>Marz</c> und <c>Mar</c> ohne Umlaut, weil die Texterkennung ihn gelegentlich
    /// fallen lässt — derselbe Grund, aus dem die Geldregeln daneben ihre <c>[uü]</c>
    /// tragen. <c>Sept</c> als dritte Fassung zwischen <c>Sep</c> und <c>September</c>.</para>
    /// <para><b>Die Kurzformen, seit dem 15.12.2026.</b> Eine Abrechnung schreibt im Kopf
    /// <c>Jan 2025</c> statt <c>Januar 2025</c>. Der Monat ist der Stichtag dieses Belegs,
    /// und ohne Stichtag wird nichts übernommen — Brutto und Auszahlung standen gelesen da
    /// und waren nicht zu gebrauchen, und der Vorgang „Werte übernehmen“ dazu war nicht
    /// abzuschließen. Am Bestand gemessen: eine Abrechnung mehr gelesen, keine einzige
    /// abweichende Lesung dort, wo beide Formen greifen, und kein Treffer auf einem Beleg,
    /// der keine Abrechnung ist.</para>
    /// <para><b>Was diese Liste wirklich schützt.</b> Jede Fassung steht einzeln da statt
    /// als <c>Jan[a-zä]*</c>. Das <em>Muster</em> allein hielte ein offenes Ende auch aus:
    /// Gemessen bricht nichts, wenn man es loslässt, denn was das Muster findet, muss
    /// anschließend <em>hier</em> wiedergefunden werden — und <c>Junior</c> steht nicht
    /// drin. Die Aufzählung ist also der Gürtel, die Rückfrage an diese Liste sind die
    /// Hosenträger. Beides zu haben kostet nichts; das eine wegzulassen hieße, sich auf das
    /// andere zu verlassen, ohne es je gesagt zu haben.</para>
    /// </remarks>
    internal static readonly (string Fassung, int Nummer)[] Monate =
    [
        ("Januar", 1), ("Jan", 1),
        ("Februar", 2), ("Feb", 2),
        ("März", 3), ("Marz", 3), ("Mär", 3), ("Mar", 3),
        ("April", 4), ("Apr", 4),
        ("Mai", 5),
        ("Juni", 6), ("Jun", 6),
        ("Juli", 7), ("Jul", 7),
        ("August", 8), ("Aug", 8),
        ("September", 9), ("Sept", 9), ("Sep", 9),
        ("Oktober", 10), ("Okt", 10),
        ("November", 11), ("Nov", 11),
        ("Dezember", 12), ("Dez", 12),
    ];

    /// <summary>
    /// Die Monatsfassungen als Regelteil, längste zuerst.
    /// </summary>
    /// <remarks>
    /// <para>Die Sortierung ist <em>nicht</em> nötig, damit es stimmt: Eine Alternative
    /// springt zurück. Stünde <c>Sep</c> vor <c>September</c>, scheiterte „Sep“ vor dem
    /// Leerzeichen, und der Ausdruck versuchte die nächste Fassung — „September 2025“ wird
    /// so oder so getroffen.</para>
    /// <para>Sie steht da, damit das gebaute Muster nicht davon abhängt, in welcher
    /// Reihenfolge jemand die Liste darüber pflegt. Ein Muster, das sich beim Umsortieren
    /// einer Liste ändert, ändert sich eines Tages, ohne dass jemand es wollte.</para>
    /// </remarks>
    internal static readonly string Monatsnamen =
        "(?:" + string.Join("|", Monate.Select(m => m.Fassung).OrderByDescending(f => f.Length))
        + ")\\.?";

    /// <summary>
    /// Gehaltsabrechnung (DATEV-Formular).
    /// </summary>
    /// <remarks>
    /// <para><b>Diese Belege kommen nur als Scan.</b> Die PDFs des Arbeitgebers tragen keine
    /// Textebene — kein <c>/Font</c>, ein einzelnes JPEG —, und was hier gelesen wird, kommt
    /// deshalb immer aus der Texterkennung. Das enge Tabellenformular verliert dabei
    /// Zeichen: „Gesamt-Brutto“ erscheint als „Ges amt-B r utt0“, „SV-Brutto“ als „sv rutto“,
    /// „PV-Beitrag“ als „PV-Boitrag“. An zehn echten Abrechnungen gemessen, bevor diese Regel
    /// entstand.</para>
    /// <para><b>Deshalb hängt kein Feld an einer Beschriftung, die zerfallen kann.</b> Beide
    /// Leitwerte kommen aus Zeilen, die in allen zehn Belegen unverändert dastehen: der
    /// Monatsbrutto aus „Steuer/Sozialversicherung“, der Auszahlungsbetrag aus der Zeile mit
    /// der IBAN. Die Beschriftungen „Gesamt-Brutto“ und „Auszahlungsbetrag“ stehen zwar
    /// daneben — aber in sechs verschiedenen Schreibweisen, und einmal gar nicht.</para>
    /// <para><b>Die Falle: „Gesamt-Brutto“ steht zweimal im Papier.</b> Einmal oben für den
    /// Monat, einmal unten in der Verdienstbescheinigung — dort aber <em>aufgelaufen übers
    /// Jahr</em>. Im Juni stehen beide Zahlen untereinander, und die untere ist ein
    /// Vielfaches der oberen. Eine Regel, die nach der Beschriftung sucht, trifft die falsche
    /// und schreibt ein Jahresbrutto als Monatsgehalt fort. Das Muster hier greift die
    /// Monatszeile, weil nur sie „Steuer/Sozialversicherung“ voransteht.</para>
    /// <para><b>Keine Berichtigung beschädigter Trennzeichen</b> (<c>ScanRepair</c>): Dieses
    /// Papier liefert keine Gegenprobe mit. Brutto minus Steuern minus Sozialabgaben ergäbe
    /// den Auszahlungsbetrag — aber Steuern und Abgaben stehen in einem Zahlenblock ohne
    /// zuverlässige Zuordnung, und eine Probe, die selbst raten muss, prüft nichts. Ohne Probe
    /// bleibt eine Berichtigung eine Behauptung.</para>
    /// <para><b>Was nicht gelesen wird, bleibt leer.</b> Von zehn Belegen gibt einer weder
    /// Brutto noch Netto her und ein zweiter kein Netto: Dort hat die Erkennung die Zahl
    /// schlicht verloren — hinter „Steuer/Sozialversicherung“ steht nichts, die IBAN-Zeile
    /// bricht ab. Kein Muster holt das zurück, und geraten wird nichts.</para>
    /// </remarks>
    public static readonly DocumentKind Payslip = new()
    {
        Key = "gehaltsabrechnung",

        // Sie berichtet, sie verlangt nichts: Wer eine Abrechnung liest, hat danach nichts zu
        // tun. Das hält auch das Sprachmodell davon fern, in ihr eine Forderung zu sehen.
        IsNotice = true,
        Label = "Gehaltsabrechnung",
        TypeName = "Gehaltsabrechnung",
        Area = DocumentArea.Work,
        Target = DocumentTargetKind.Employment,
        TargetNoun = "Arbeitsverhältnis",
        TargetLink = "Zur Arbeit",
        FolderTemplate = "Gehalt/{jahr}",
        FileTemplate = "Gehaltsabrechnung_{stichtag}",

        // Am 16.12.2026 gegen den ganzen Bestand gemessen: Beide zusammen treffen jede
        // Abrechnung darin und keinen einzigen der übrigen Belege mit Text. „Lohnsteuer“ allein
        // träfe auch die Lohnsteuerbescheinigung und die Einkommensteuer-Voransicht;
        // „Brutto/Netto“ ist die Überschrift des Formulars — „Abrechnung der
        // Brutto/Netto-Bezüge für <Monat>“.
        //
        // Hier stand „Netto-Verdienst“, und es verfehlte sieben Blätter: Die Erkennung schrieb
        // „Notto-Verdienst“, „Netto-Vordienst“, „Netto-Vordionst“, einmal „Netto.Verdienst“ mit
        // einem Punkt statt des Trennstrichs. Die Verschreibungen aufzuzählen hülfe bis zur
        // nächsten; „Brutto/Netto“ hat die Erkennung auf keinem Blatt zerschlagen.
        //
        // Geratene Schreibweisen stehen bewusst nicht daneben: „Brutto / Netto“ mit
        // Leerzeichen und „Brutto-Netto“ mit Strich wurden mitgemessen und trafen nichts. Ein
        // Kennzeichen, für das es keinen Beleg gibt, weitet nur das Netz.
        Markers = [new("Brutto/Netto"), new("Lohnsteuer")],

        // Der Stichtag ist der abgerechnete MONAT, nicht der Tag der Abrechnung: Die
        // Lohnabrechnungstabelle fuehrt eine Zeile je Monat, und zwei Belege desselben Monats
        // sind eine Dublette. Das Datum daneben sagt nur, wann gerechnet wurde.
        AsOfField = "monat",
        DocumentDateField = "abgerechnet",

        // Das Papier nennt eine Personalnummer, der Bestand kennt sie nicht. Es gibt also
        // nichts zu vergleichen — das Ziel findet sich über das laufende Verhältnis, nicht
        // über eine Nummer. Der Feldname zeigt bewusst ins Leere.
        TargetNumberField = "personalnummer",

        Fields =
        [
            new()
            {
                Key = "brutto", Label = "Gesamt-Brutto im Monat",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,

                // Der Betrag steht hinter „Steuer/Sozialversicherung“ — der Zeile unter der
                // Beschriftung „Gesamt-Brutto“. Das Leerzeichen um den Schrägstrich ist
                // zugelassen, weil die Erkennung es manchmal einfügt.
                //
                // Beide Wörter werden nur an ihrer Form genommen, nicht an ihrer
                // Rechtschreibung. Dasselbe wie beim Netto eine Stelle tiefer, aus
                // demselben Grund: Die Beschriftung kommt aus einer Texterkennung, und die
                // verliest sich. In der ganzen Ablage steht sie fünfundzwanzigmal, davon
                // dreimal falsch — „Sozlalversicherung“ (i als l), „Stouer“ (e als o), und
                // einmal beides zugleich. Jeder dieser Belege stand ohne Brutto da, und das
                // Brutto ist der Leitwert: Fehlt er, wird gar nichts übernommen.
                //
                // Gemessen am echten Bestand: drei Beschriftungen mehr getroffen, kein Wert
                // verändert, kein einziger Treffer außerhalb der Abrechnungen. Was die
                // weitere Fassung nicht löst: Zwei dieser Belege tragen die Kennzeichen des
                // Dokumenttyps nicht und gelten deshalb gar nicht als Abrechnung. Das ist
                // eine eigene Frage an die Kennzeichen oben, keine an dieses Muster.
                Pattern = @"St\w\wer\s?/\s?Soz\w*\s+(\d{1,3}(?:[.\s]\d{3})*,\d{2})",
                Lead = true,
            },
            new()
            {
                Key = "auszahlung", Label = "Auszahlungsbetrag",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,

                // Die letzte Zahl der Zeile, die die IBAN trägt. Daneben steht nur noch die
                // Kontonummer des Arbeitgebers, und die trägt keine Nachkommastellen.
                Pattern = @"DE\d\d[\d\s]{8,}.*?(\d{1,3}(?:[.\s]\d{3})*,\d{2})\s*$",
                // Der zweite Weg, für die Abrechnung, die als Foto hereinkommt. Die
                // Texterkennung bricht dieselbe Tabelle anders um: erst die Reihe der
                // Spaltenüberschriften, darunter die Reihe der Beträge, und die Kontozeile
                // trägt dann gar keine Zahl mehr. Das Muster oben findet dort nichts.
                //
                // Beide Wege stehen nebeneinander, weil jeder eine Abrechnung liest, die der
                // andere nicht findet. An allen Abrechnungen des echten Bestands gemessen:
                // zwei mehr gelesen, und keine einzige Zahl verändert, die vorher schon
                // dastand.
                //
                // Der Riegel gegen das Brutto fängt drei Belege ab, an denen die zweite
                // Lesart sonst eine Zahl aus der Nachbarspalte genommen hätte — darunter
                // einer, dessen Auszahlung laut eigenem Satz mit einem anderen Monat
                // verrechnet wurde und der deshalb gar keine nennt.
                Fallback = DocumentLocator.ColumnBelow,
                Labels = ["Auszahlungsbetrag"],
                PlausibleAgainst = "brutto",

                Lead = true, Optional = true,
            },
            new()
            {
                Key = "netto", Label = "Netto-Verdienst",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,

                // Aus der Verdienstbescheinigung. Nicht dasselbe wie der Auszahlungsbetrag:
                // Dazwischen stehen Vorschuesse, Pfaendungen und vermoegenswirksame
                // Leistungen, und in der echten Ablage gehen beide regelmaessig auseinander.
                //
                // Gegriffen wird die FORM der Zeile und nicht ihre Schreibweise: zweimal
                // „Nett.“, dazwischen „Bez…“, danach „Abz…“, dann der Betrag. An zehn echten
                // Abrechnungen gemessen zerlegt die Erkennung diese eine Beschriftung in
                // fuenf Fassungen — „Nett0•Abzüge“, „NettO•Abzüge“, „Netto—Bezuge“,
                // „NettO-Abzüge“, „Netto.Abz0ge“. Ein Muster, das den Buchstaben o und den
                // Bindestrich woertlich nimmt, faellt an jeder zweiten davon durch: Es fand
                // vier von zehn Belegen, dieses findet zehn. Fremdtreffer in der ganzen
                // uebrigen Ablage: keiner.
                //
                // Das ist dieselbe Lehre wie oben bei den Leitwerten, eine Stufe feiner —
                // nicht nur „haeng nicht an der Beschriftung“, sondern auch „haeng nicht an
                // ihrer Rechtschreibung“.
                //
                // Nachgemessen an der ganzen Ablage statt an zehn Belegen: die Erkennung
                // verliest noch zwei weitere Stellen derselben Zeile. Erstens das e in
                // „Netto“ — „Notto-Bezuege“ kommt vor, und zwar in beiden Haelften
                // unabhaengig voneinander. Zweitens den Schraegstrich zwischen den Haelften:
                // aus „Bezuege/Netto“ wird „BezuegeiNetto“, ein Buchstabe statt eines
                // Trennzeichens. Ein Beleg traegt beide Fehler zugleich.
                //
                // Darum „N\wtt.“ statt „Nett.“ und ein Trenner, der auch fehlen darf. Das
                // findet vier Belege mehr; in den uebrigen sechshundert der Ablage kein
                // Fremdtreffer, und an keinem vorher gelesenen Beleg ein anderer Wert.
                //
                // Was es weiter NICHT liest: eine Zeile, in der das Komma des Betrags zum
                // Leerzeichen geworden ist. Das Fangmuster liesse sich dafuer weiten, der
                // Wert fiele danach trotzdem durch — siehe den Gegenbeweis bei
                // <see cref="Trennzeichen"/>, wo das Leerzeichen aus gemessenem Grund fehlt.
                // Eine Regel, die einen kaputten Beleg rettet und einen heilen zerstoert,
                // ist keine; dieser eine Monat wird von Hand eingetragen.
                Pattern = @"N\wtt.\W{0,2}Bez\w*\s*\W?\s*N\wtt.\W{0,3}Abz\w*\s+"
                          + @"(\d{1,3}(?:[.\s]\d{3})*,\d{2})",
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "monat", Label = "Abgerechneter Monat",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,

                // „... der Brutto/Netto-Bezuege fuer Juni 2026“. Gelesen werden Monat und
                // Jahr; daraus wird der Monatserste, so wie die Lohnabrechnungstabelle ihn
                // fuehrt. Der Tag der Abrechnung steht daneben und ist etwas anderes.
                //
                // Der Anker ist der MONATSNAME, nicht das Woertchen „fuer“ davor. Die
                // Abrechnung 08/2026 hat genau daran gescheitert: Die Texterkennung las
                // „... Bezuege fuer August 2026“ als „e August 2026“ — von „Bezuege fuer“
                // blieb ein einzelnes e uebrig. Mit dem alten Anker fehlte der Stichtag, und
                // ohne Stichtag wird nichts uebernommen; der ganze Beleg lag fest.
                //
                // Erlaubt ist das, weil der Monatsname die Nutzlast IST und nicht die
                // Beschriftung davor. An zehn echten Abrechnungen gemessen steht in jeder
                // genau ein ausgeschriebener Monat samt Jahr — es gibt nichts, womit er sich
                // verwechseln liesse.
                Pattern = $@"({Monatsnamen}\s+\d{{4}})",
            },
            new()
            {
                Key = "sonderzahlung", Label = "Sonstiger Bezug",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,

                // Eine Lohnart, die als SONSTIGER Bezug gekennzeichnet ist — „S“ statt „L“ in
                // der Spalte hinter der Bezeichnung. Das Papier erklaert es in seiner eigenen
                // Legende: „L Laufender Bezug, S Sonstiger Bezug“. Daran haengt die Antwort
                // darauf, warum ein Monatsbrutto ploetzlich springt — und sie steht im Beleg,
                // statt aus einem Vergleich mit anderen Monaten geraten zu werden.
                //
                // Nicht Lead: Die Lohnabrechnungstabelle hat keine Spalte dafuer. Der Wert
                // wird gelesen und gezeigt, damit der Sprung erklaert ist.
                Pattern = @"^\s*\d{3}\s+[A-Za-zÄÖÜäöü/. ]+?\s+[sS]\s+[A-Za-z]\s+[A-Za-z]\s+"
                          + @"(\d{1,3}(?:[.\s]\d{3})*,\d{2})",
            },
            new()
            {
                Key = "abgerechnet", Label = "Abgerechnet am",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,

                // „… der Brutto/Netto-Bezüge für Juni 2026 25.06.2026“. Der Monatsname steht
                // davor und wird nicht gelesen: Die Anwendung kennt kein Textfeld am Beleg,
                // und erfunden würde daraus sonst ein Datum, das nirgends steht.
                //
                // Derselbe Anker wie beim Monat, aus demselben Grund — siehe dort. Das
                // Datum bleibt dabei an den Monatsnamen gebunden und steht nicht allein:
                // Auf einer Abrechnung stehen mehrere Datumsangaben (Eintritt, Geburtstag,
                // Steuerfreibetrag), und die erstbeste davon wäre nicht der Abrechnungstag.
                Pattern = $@"{Monatsnamen}\s+\d{{4}}\s+(\d{{1,2}}\.\d{{1,2}}\.\d{{4}})",
            },
        ],

        Steps =
        [
            "Text gelesen ({seiten} Seiten)",
            "Absender: {absender}",
            "Typ: Gehaltsabrechnung",
            "{ziel}",
            "{werte} Werte gelesen",
        ],
    };

    /// <summary>
    /// Ausdruck der elektronischen Lohnsteuerbescheinigung.
    /// </summary>
    /// <remarks>
    /// <para><b>Sie liest ein Jahr und sonst nichts — und das ist gemessen, nicht gespart.</b>
    /// Das amtliche Formular setzt jeden Betrag in eine schmale Spalte am rechten Blattrand,
    /// Euro und Cent in getrennten Kästchen. Von dieser Spalte gibt die Texterkennung nichts
    /// her: Über die Bescheinigungen der Ablage gerechnet — zwei Flachbettscans und eine
    /// Handyaufnahme — stand auf keiner einzigen auch nur ein geldförmiger Betrag. Nicht ein
    /// verlesener, sondern gar keiner. Ein Feld für den Bruttoarbeitslohn wäre deshalb ein
    /// Versprechen, das die Regel nie einlöst.</para>
    /// <para><b>Was sie dafür leistet.</b> Ohne sie liegt so ein Blatt unter „Sonstiges“, heißt
    /// nach seiner Datei und trägt den Tag seines Einlesens. Mit ihr heißt es nach seinem Jahr,
    /// liegt bei den Steuerunterlagen und hängt an der Stelle, von der es kommt. Das ist der
    /// ganze Unterschied zwischen einem Beleg, den man wiederfindet, und einem, den man hat.</para>
    /// <para><b>Der Bereich ist Finanzen und nicht Arbeit.</b> Die beiden Bescheinigungen, die
    /// schon in der Ablage lagen, hat der Inhaber selbst dorthin gelegt — zu den
    /// Steuerunterlagen, wo sie gebraucht werden. Eine Leseregel, die sie nach „Arbeit“
    /// räumte, zerschlüge eine Entscheidung, die jemand bewusst getroffen hat.</para>
    /// <para><b>Die Kennzeichen sind gegen den ganzen Bestand gemessen.</b> Beide zusammen
    /// treffen genau die Bescheinigungen darin und keinen anderen Beleg. „Bescheinigungszeitraum“
    /// steht dabei nicht zum Schmück: Eine Steuererklärung der Ablage führt ebenfalls das Wort
    /// „Lohnsteuerbescheinigung“ samt einem Bruttoarbeitslohn und wäre ohne das zweite
    /// Kennzeichen hier hereingelaufen — samt Betrag, samt falschem Bereich.</para>
    /// <para><b>Gegen die Gehaltsabrechnung entscheidet die Reihenfolge nichts.</b> Deren
    /// Kennzeichen sind „Brutto/Netto“ und „Lohnsteuer“; das erste steht auf keiner
    /// Bescheinigung, „Bescheinigungszeitraum“ auf keiner Abrechnung. Die beiden Arten können
    /// einander nichts wegnehmen.</para>
    /// </remarks>
    public static readonly DocumentKind IncomeTaxCertificate = new()
    {
        Key = "lohnsteuerbescheinigung",

        // Sie berichtet über ein abgelaufenes Jahr und verlangt nichts. Dasselbe wie bei der
        // Gehaltsabrechnung, und aus demselben Grund: Das hält auch das Sprachmodell davon ab,
        // in ihr eine Forderung zu sehen.
        IsNotice = true,
        Label = "Lohnsteuerbescheinigung",
        TypeName = "Lohnsteuerbescheinigung",
        Area = DocumentArea.Finance,
        Target = DocumentTargetKind.Employment,
        TargetNoun = "Arbeitsverhältnis",
        TargetLink = "Zur Arbeit",

        // Ein Blatt im Jahr — ein Ordner je Jahr trüge jeweils genau eine Datei. Der Name
        // nennt das Jahr, und damit liegt die Reihe von selbst in der richtigen Ordnung.
        FolderTemplate = "Lohnsteuer",
        FileTemplate = "Lohnsteuerbescheinigung_{jahr}",

        Markers = [new("Lohnsteuerbescheinigung"), new("Bescheinigungszeitraum")],

        AsOfField = "jahr",
        DocumentDateField = "jahr",

        // Wie bei der Gehaltsabrechnung: Das Papier nennt eine Personalnummer, der Bestand
        // kennt sie nicht. Der Feldname zeigt bewusst ins Leere — gesucht wird das laufende
        // Verhältnis.
        TargetNumberField = "personalnummer",

        Fields =
        [
            new()
            {
                Key = "jahr", Label = "Bescheinigtes Jahr",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                YearEnd = true,

                // Aus der Überschrift: „Ausdruck der elektronischen Lohnsteuerbescheinigung
                // für 2026“. Das ist die einzige Jahresangabe, die das Blatt lesbar hergibt —
                // der Bescheinigungszeitraum darunter steht als „01.01.-31.12.“ ohne Jahr da,
                // und das Datum des Ausdrucks fällt ins FOLGENDE Jahr. Wer danach ginge,
                // legte die Bescheinigung für ein Jahr unter das nächste.
                //
                // Das Wörtchen davor wird nur an seiner Form genommen und nicht an seiner
                // Rechtschreibung — dieselbe Lehre wie bei den Beschriftungen der
                // Gehaltsabrechnung. Der Anker ist ohnehin das lange Wort davor.
                //
                // Was es NICHT liest: eine Überschrift, die die Erkennung hinter „für“
                // umgebrochen hat. Das kommt in der Ablage vor, und dann bleibt das Jahr leer;
                // die Datei heißt dann „ohne-Jahr“ und wartet auf eine Hand. Ein Muster über
                // die Zeilengrenze hinweg gibt es hier nicht, und eines zu erfinden hieße,
                // die zweite Zeile zu lesen, ohne zu wissen, was darin steht.
                Pattern = @"Lohnsteuerbescheinigung\s+f\wr\s+((?:19|20)\d{2})",
            },
        ],

        Steps =
        [
            "Text gelesen ({seiten} Seiten)",
            "Typ: Lohnsteuerbescheinigung",
            "{ziel}",
            "{werte} Werte gelesen",
        ],
    };

    /// <summary>Die Zahl eines Preises, deutsch geschrieben.</summary>
    /// <remarks>
    /// Nachkommastellen dürfen fehlen und dürfen bis zu vier sein: Ein Grundpreis steht mit
    /// zweien da, ein Arbeitspreis in Euro mit vieren.
    /// </remarks>
    private const string Preiszahl = @"(\d{1,3}(?:[.\s]\d{3})*(?:,\d{1,4})?)";

    /// <summary>„Grundpreis Euro/Monat 12,00“ — Beschriftung, Einheit, Wert.</summary>
    private static string Grundpreis(string zeitraum)
        => @"Grundpreis\s+(?:Euro|EUR|€)\s?/\s?" + zeitraum + @"\s+" + Preiszahl;

    /// <summary>„Verbrauchspreis Cent/kWh 24,00“ — dieselbe Form, andere Wörter.</summary>
    private static string Arbeitspreis(string einheit)
        => @"(?:Verbrauchspreis|Arbeitspreis)\s+(?:" + einheit + @")\s?/\s?kWh\s+" + Preiszahl;

    /// <summary>Ein Betrag, deutsch geschrieben, ohne Fanggruppe.</summary>
    /// <remarks>
    /// <see cref="Preiszahl"/> bringt seine Klammer mit. Wo zwei Beträge nebeneinander stehen
    /// und nur der zweite gemeint ist, braucht es die Form ohne — <c>ByPattern</c> liest die
    /// <em>erste</em> Gruppe, und eine Klammer zu viel läse die falsche Spalte.
    /// </remarks>
    private const string Betrag = @"\d{1,3}(?:[.\s]\d{3})*,\d{2}";

    /// <summary>Ein Preis je Kilowattstunde in Cent.</summary>
    private const string Centpreis = @"\d{1,3},\d{2}";

    /// <summary>
    /// Die Vertragszusammenfassung eines Versorgers, der sein Papier anders setzt.
    /// </summary>
    /// <remarks>
    /// <para><b>Dieselben Kennzahlen, ein anderes Blatt.</b> Jeder Schlüssel hier kommt auch in
    /// <see cref="PowerContract"/> vor — <c>grundpreis</c>, <c>arbeitspreis</c>,
    /// <c>abschlag</c>, <c>tarif</c>. Das ist die Bedingung und nicht der Zufall: Der Sinn der
    /// Kennzahlen ist der Vergleich zweier Verträge, und der zerbricht, sobald zwei Absender
    /// dieselbe Größe unter verschiedenen Namen ablegen.</para>
    /// <para><b>Eine eigene Art und keine erweiterte Regel</b>, weil nicht die Wörter anders
    /// sind, sondern der Aufbau: Dort steht der Grundpreis <em>neben</em> seiner Einheit, hier
    /// <em>unter</em> ihr. Ein Muster, das beides trifft, träfe irgendwann auch das Falsche.
    /// Die alte Regel bleibt deshalb unangetastet — gemessen am 16.12.2026: Der eine Beleg, der
    /// seine neun Werte bereits übernommen hat, liest nach dieser Änderung dieselben neun.</para>
    /// <para><b>Die Kennzeichen sind gemessen</b>, gegen 609 Belege mit Text:
    /// „Vertragszusammenfassung“ steht in genau zwei — und das sind die beiden, um die es geht.
    /// „Stromlieferung“ steht daneben, damit die Gaszusammenfassung desselben Absenders nicht
    /// später still hier hereinläuft; dieselbe Betreffzeile nennt dort ihre eigene Lieferung.</para>
    /// <para><b>Brutto, und das steht auf dem Papier.</b> Die Preistafel führt zwei Spalten,
    /// überschrieben mit „Nettopreis“ und „Endpreis inkl. 19 % USt.“; gelesen wird die zweite.
    /// So hält es auch das Schreiben des anderen Versorgers („Preise inklusive Steuern“), und
    /// nur so sind die beiden Verträge vergleichbar. Dass die Rechnung desselben Absenders
    /// <em>netto</em> abrechnet, ändert daran nichts — sie weist ihre Umsatzsteuer eigens aus.</para>
    /// <para><b>Zwei Tarife, zwei Kennzahlen.</b> Das Wärmestromblatt nennt Hoch- und
    /// Niedertarif getrennt. Einen davon als „den“ Arbeitspreis abzulegen wäre still falsch;
    /// deshalb steht der Niedertarif in einem eigenen Feld, und die Beschriftung des Hochtarifs
    /// sagt es, sobald es zwei gibt.</para>
    /// <para><b>Ohne Rechenprobe</b>, und das ist gemessen statt versäumt: Jede der drei
    /// Preiszeilen trägt ihr Netto und ihr Brutto nebeneinander — aber der einzige Satz, der
    /// sich daraus prüfen ließe, ist die Multiplikation mit dem Steuersatz, und
    /// <see cref="DocumentCheck"/> kennt nur Summe und Produkt <em>zweier gelesener Felder</em>.
    /// Die Abschlagstabelle trüge eine echte Summe (netto + Steuer = brutto), zerfällt aber je
    /// nach Erkennung anders in Zeilen: In derselben Datei standen die drei Beträge einmal
    /// beieinander und einmal über zwei Zeilen verteilt. Eine Probe, die am Zeilenschnitt der
    /// Texterkennung scheitert, prüft nicht die Werte, sondern das Wetter.
    /// </para>
    /// </remarks>
    public static readonly DocumentKind PowerContractSummary = new()
    {
        Key = "stromvertrag-zusammenfassung",
        Label = "Stromvertrag",
        TypeName = "Vertrag",
        Area = DocumentArea.Housing,
        Target = DocumentTargetKind.Contract,
        TargetNoun = "Vertrag",
        TargetLink = "Zum Vertrag",
        // Ohne den Bereich davor: Den setzt die Ablage selbst.
        //
        // Bis zum 18.12.2026 stand hier "Wohnen/Strom", und StoreAsync baute daraus
        // Wohnen/Wohnen/Strom. Daneben wuchs ein zweiter Ordner Wohnen/Strom, und
        // dieselbe Sache lag an zwei Stellen. Keine andere Vorlage nennt ihren
        // eigenen Bereich - Lebensversicherung/{ziel}/{jahr}, Depot/{ziel}/{jahr},
        // Gehalt/{jahr} -, diese drei waren die Ausnahme.
        FolderTemplate = "Strom",
        FileTemplate = "Stromvertrag_{stichtag}",

        Markers =
        [
            // Beide stehen in der Betreffzeile — „Ihre Vertragszusammenfassung für Ihre
            // Stromlieferung“ —, und darauf kommt es an: Ein Kennzeichen aus dem
            // Kleingedruckten hängt an einem Satz, den der Absender jederzeit umschreibt.
            // „Lieferstelle“ stand zuerst hier und kommt in einem der beiden Schreiben genau
            // einmal vor, in einem Nebensatz über § 14a EnWG.
            new("Vertragszusammenfassung"),
            new("Stromlieferung"),
        ],

        AsOfField = "lieferbeginn",
        DocumentDateField = "briefdatum",
        TargetNumberField = "vertragskonto",

        // Die Preistafel nennt den Grundpreis je Monat oder je Jahr, und <b>welches</b> davon
        // steht eine Zeile über dem Betrag. Ein Muster reicht über keine Zeilengrenze; der
        // Abschnitt tut es. Führt ein Blatt den einen Titel nicht, bleibt das Feld leer — genau
        // das ist hier gewollt, denn jedes Blatt nennt nur eine der beiden Einheiten.
        Sections = ["Grundpreis pro Monat", "Grundpreis pro Jahr"],

        Fields =
        [
            new()
            {
                Key = "vertragskonto", Label = "Vertragskonto",
                Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern,

                // <b>Vier Dreiergruppen und keine kürzere Zahl.</b> Im Briefkopf zerreißt die
                // Texterkennung die Nummer: Aus «Ihr Vertragskonto: 111 222 333 444» wird
                // „Vertragskonto:111“ und eine Zeile weiter „Ihr 222 333 444“. Eine
                // Beschriftung las davon „111“ und trug es als Vertragskonto ein — eine Nummer,
                // die es nicht gibt, in einem Feld, über das der Vertrag gefunden wird.
                // Die Mindestlänge wirft diesen Rest weg und findet dafür die heile Nummer im
                // Datenteil des Schreibens.
                Pattern = @"Vertragskonto(?:nummer)?:?\s*(\d{3}(?:\s\d{3}){2,4})",
            },

            new()
            {
                Key = "tarif", Label = "Tarif",
                Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern,

                // „Ihr Produkt: LEW Strom Fix Natur“ — der andere Absender schreibt „Tarif:“.
                Pattern = @"Ihr Produkt:\s*(.+?)\s*$",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "lieferbeginn", Label = "Lieferbeginn",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,

                // Das Leerzeichen hinter dem Doppelpunkt ist keines, auf das man sich verlassen
                // kann: Dieselbe Datei kam aus zwei Erkennungen einmal als
                // „Lieferbeginn:01.03.“ und einmal als „Lieferbeginn: 01.03.“ heraus.
                Pattern = @"Lieferbeginn:\s*(\d{1,2}\.\d{1,2}\.\d{4})",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "zaehlernummer", Label = "Zählernummer",
                Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern,

                // Ziffern dahinter, und sonst nichts. Dasselbe Wort steht im Kleingedruckten
                // noch mehrmals — in Sätzen über Datenschutz und Umzug —, aber ohne Nummer; und
                // die Tabellenzeile steht Hunderte Zeilen davor, der erste Treffer gewinnt also
                // ohnehin. Gemessen über die ganze Ablage: fünfundzwanzig Vorkommen, davon neun
                // mitten in einer Zeile und **keines** davon mit einer lesbaren Nummer dahinter.
                //
                // Deshalb ohne Anker auf den Zeilenanfang. Der hätte nichts gewonnen und hätte
                // verlieren können: Wenn die Erkennung der Beschriftung einmal etwas voranstellt —
                // wie sie es beim Vertragskonto im Briefkopf tut —, bliebe das Feld leer.
                Pattern = @"Zählernummer\s+(\d[\d ]*\d)",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "kuendbar_zum", Label = "Nächstmöglich kündbar",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"erstmals zum (\d{1,2}\.\d{1,2}\.\d{4}) gek",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "preisgarantie_bis", Label = "Preisgarantie bis",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,

                // Der Satz vorn im Schreiben, mit dem der Absender die Zusage gibt. Das
                // Kleingedruckte wiederholt sie weiter unten als „läuft bis zum …“ — derselbe
                // Tag, und der erste Treffer gewinnt ohnehin. Die Form ohne „zum“ ist deshalb
                // keine Schranke, sondern nur der Satz, der gemeint ist.
                Pattern = @"Preisgarantie bis (\d{1,2}\.\d{1,2}\.\d{4})",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "abschlag", Label = "Abschlag je Monat",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,

                // Die Abschlagstabelle führt je Monat drei Beträge: netto, Steuer, brutto. Der
                // Steuersatz davor ist der Anker — nach ihm stehen noch genau zwei Beträge, und
                // der zweite ist der, den der Nutzer überweist.
                //
                // <b>Nicht jede Zeile gibt ihn her.</b> Die Texterkennung bricht die Tabelle
                // uneinheitlich um; in einer Fassung endete jede Zeile hinter der Steuer. Dann
                // bleibt das Feld leer, und das ist richtig so: Der Nettoabschlag wäre neunzehn
                // Prozent zu wenig, und niemand sähe es der Zahl an.
                Pattern = @"19\s*%\s*" + Betrag + @"\s*€\s+(" + Betrag + @")\s*€",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "grundpreis_monat", Label = "Grundpreis",
                Kind = DocumentValueKind.Money,
                Sections = ["Grundpreis pro Monat"],
                Locator = DocumentLocator.Pattern,
                Pattern = @"Messeinrichtung\s+" + Betrag + @"\s*€\s+(" + Betrag + @")\s*€",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "grundpreis_jahr", Label = "Grundpreis je Jahr",
                Kind = DocumentValueKind.Money,
                Sections = ["Grundpreis pro Jahr"],
                Locator = DocumentLocator.Pattern,
                Pattern = @"Messeinrichtung\s+" + Betrag + @"\s*€\s+(" + Betrag + @")\s*€",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "arbeitspreis_cent", Label = "Arbeitspreis in Cent",
                Kind = DocumentValueKind.Price,
                Locator = DocumentLocator.Pattern,

                // Ein Tarif oder zwei: Das Stromblatt setzt den Preis neben seine Überschrift,
                // das Wärmestromblatt listet darunter Nieder- und Hochtarif. Der Hochtarif ist
                // hier der Hauptwert — das Blatt sagt selbst, dass ein Eintarifzähler immer zu
                // ihm abgerechnet wird.
                Pattern = @"(?:Verbrauchspreis pro kWh|Hochtarifzeit[^\d]*)\s*"
                          + Centpreis + @"\.?\s*Ct\s+(" + Centpreis + @")\s*Ct",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "arbeitspreis_nt_cent", Label = "Arbeitspreis Niedertarif in Cent",
                Kind = DocumentValueKind.Price,
                Locator = DocumentLocator.Pattern,

                // Der Punkt hinter den Nachkommastellen ist keiner: Die Erkennung setzte in
                // einer Centangabe wie „20,00 Ct“ einen dahinter. Mitten zwischen Zahl und
                // Einheit kann er nichts anderes sein als ein Fund der Erkennung.
                Pattern = @"Niedertarifzeit[^\d]*"
                          + Centpreis + @"\.?\s*Ct\s+(" + Centpreis + @")\s*Ct",
                Lead = true, Optional = true,
            },

            new()
            {
                Key = "briefdatum", Label = "Datum des Schreibens",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^\s*(\d{1,2}\.\d{1,2}\.\d{4})\s*$",
            },
        ],

        Steps =
        [
            "Text gelesen ({seiten} Seiten)",
            "Absender: {absender}",
            "Typ: Stromvertrag",
            "{ziel}",
            "{werte} Werte gelesen",
        ],
    };

    /// <summary>
    /// Ein Stromliefervertrag — das Schreiben, mit dem ein Versorger die Lieferung bestätigt.
    /// </summary>
    /// <remarks>
    /// <para><b>Die erste Art, die auf einen Vertrag zielt</b>, und sie legt ihre Werte anders
    /// ab als alle vorigen: nicht in Felder des Objekts, sondern in seine Kennzahlen. Der
    /// Grund steht dort — jede Vertragsart führt andere Zahlen, und eine Preisänderung darf
    /// den vorigen Wert nicht löschen, sondern nur beenden.</para>
    /// <para><b>Die Kennzeichen sind gemessen</b>, am 20.11.2026 gegen 125 Belege mit Text aus
    /// der gewachsenen Ablage. „Lieferstelle“ steht in genau einem, „Grundpreis“ in zwei (das
    /// zweite ist ein Schreiben des Bundesfinanzministeriums zum Ladestrom, das keine
    /// Lieferstelle kennt). Zusammen mit „Strom“ treffen sie den Vertrag und sonst nichts.</para>
    /// <para><b>Eine Stromrechnung trägt dieselben drei Wörter</b> — dagegen steht hier keine
    /// Schranke, und das ist bewusst: Sie führt denselben Grundpreis und denselben
    /// Arbeitspreis, und die gehören ohnehin an den Vertrag. Falsch wäre nur die Beschriftung.
    /// Deshalb bleibt <see cref="DocumentKind.IsNotice"/> auf <c>false</c>: Eine Rechnung
    /// verlangt etwas, und das soll niemand verschweigen.</para>
    /// <para><b>Der Preis steht in zwei Einheiten auf dem Markt.</b> Das gemessene Schreiben
    /// weist „Verbrauchspreis Cent/kWh“ aus, andere Versorger rechnen in Euro. Beide Felder
    /// stehen deshalb da, beide dürfen fehlen; welches getroffen hat, entscheidet die
    /// Übernahme. Geraten wird nichts — wo keines greift, bleibt die Kennzahl leer.</para>
    /// </remarks>
    public static readonly DocumentKind PowerContract = new()
    {
        Key = "stromvertrag",
        Label = "Stromvertrag",
        TypeName = "Vertrag",
        Area = DocumentArea.Housing,
        Target = DocumentTargetKind.Contract,
        TargetNoun = "Vertrag",
        TargetLink = "Zum Vertrag",
        // Ohne den Bereich davor: Den setzt die Ablage selbst.
        //
        // Bis zum 18.12.2026 stand hier "Wohnen/Strom", und StoreAsync baute daraus
        // Wohnen/Wohnen/Strom. Daneben wuchs ein zweiter Ordner Wohnen/Strom, und
        // dieselbe Sache lag an zwei Stellen. Keine andere Vorlage nennt ihren
        // eigenen Bereich - Lebensversicherung/{ziel}/{jahr}, Depot/{ziel}/{jahr},
        // Gehalt/{jahr} -, diese drei waren die Ausnahme.
        FolderTemplate = "Strom",
        FileTemplate = "Stromvertrag_{stichtag}",

        Markers =
        [
            // Jedes mit seiner eigenen Aufgabe: „Lieferstelle“ macht es zu einem
            // Versorgungsvertrag, „Grundpreis“ zu einem mit Preisen (und nicht zu einem
            // Begleitschreiben), „Strom“ zu einem über Strom und nicht über Gas.
            new("Lieferstelle"),
            new("Grundpreis"),
            new("Strom"),
        ],

        // Der fachliche Stichtag ist der Tag, ab dem geliefert wird — nicht der Briefkopf.
        // Zwei Schreiben desselben Versorgers zum selben Lieferbeginn sind dieselbe Sache.
        AsOfField = "lieferbeginn",
        DocumentDateField = "briefdatum",

        // Die Nummer, über die der Vertrag gefunden wird. Das gemessene Schreiben führt zwei
        // — Vertragskonto und Geschäftspartnernummer —, und die erste ist die, die es selbst
        // für den Schriftverkehr verlangt.
        TargetNumberField = "vertragskonto",

        Fields =
        [
            new()
            {
                Key = "grundpreis_monat", Label = "Grundpreis",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,

                // „Grundpreis Euro/Monat 12,00“ — und das sind <b>drei Zellen</b>: die
                // Beschriftung, die Einheit, der Wert. Am abgelegten Schreiben gemessen.
                //
                // Deshalb ein Muster über die ganze Zeile und keine Beschriftung: „Grundpreis“
                // allein träfe auch den Jahresgrundpreis, und „Grundpreis Euro/Monat“ träfe
                // keine Zelle, weil es zwei sind. Das Muster liest die Einheit mit und
                // entscheidet damit, welches der beiden Felder gilt.
                Pattern = Grundpreis("Monat"),
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "grundpreis_jahr", Label = "Grundpreis je Jahr",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = Grundpreis("Jahr"),
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "arbeitspreis_cent", Label = "Arbeitspreis in Cent",
                Kind = DocumentValueKind.Price,
                Locator = DocumentLocator.Pattern,
                Pattern = Arbeitspreis("Cent|ct"),
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "arbeitspreis_euro", Label = "Arbeitspreis in Euro",
                Kind = DocumentValueKind.Price,
                Locator = DocumentLocator.Pattern,
                Pattern = Arbeitspreis("Euro|EUR|€"),
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "tarif", Label = "Tarif",
                Kind = DocumentValueKind.Text,
                Labels = ["Tarif:"],
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "abschlag", Label = "Abschlag je Monat",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,

                // „Ihr Abschlag: 88,00 Euro/Monat (inklusive 19 % Umsatzsteuer)“. Als
                // Beschriftung gelesen käme die 19 zurück — sie steht weiter rechts in
                // derselben Zelle, und von rechts nach links gewinnt sie.
                Pattern = @"Abschlag:?\s+(\d{1,3}(?:[.\s]\d{3})*,\d{2})\s*(?:Euro|EUR|€)",
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "lieferbeginn", Label = "Lieferbeginn",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,

                // „Ab dem 10.09.2026 liefern wir Ihnen …“. Der Anker ist das Verb und nicht
                // das „Ab dem“ davor: Ein Schreiben nennt ein halbes Dutzend Daten, und das
                // erstbeste wäre der Briefkopf.
                Pattern = @"[Aa]b dem (\d{1,2}\.\d{1,2}\.\d{4}) liefern",
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "kuendbar_zum", Label = "Nächstmöglich kündbar",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,

                // „Der Vertrag ist nächstmöglich zum 13.02.2027 … kündbar.“
                Pattern = @"nächstmöglich zum (\d{1,2}\.\d{1,2}\.\d{4})",
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "zaehlernummer", Label = "Zählernummer",
                Kind = DocumentValueKind.Text,
                Labels = ["Zählernummer"],
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "vertragskonto", Label = "Vertragskonto",
                Kind = DocumentValueKind.Text,
                Labels = ["Vertragskonto:"],
            },
            new()
            {
                Key = "briefdatum", Label = "Datum des Schreibens",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^\s*(\d{1,2}\.\d{1,2}\.\d{4})\s*$",
            },
        ],

        Steps =
        [
            "Text gelesen ({seiten} Seiten)",
            "Absender: {absender}",
            "Typ: Stromvertrag",
            "{ziel}",
            "{werte} Werte gelesen",
        ],
    };

    /// <summary>Eine Abrechnungszeile: Verbrauchspreis, sein Nachlass oder der Grundpreis.</summary>
    /// <remarks>
    /// Die drei Wörter, mit denen eine Zeile unter „Abrechnung aus Messwerten“ beginnt. Sie
    /// stehen hier einmal und werden dreimal gebraucht — als Anker der Wiederholgruppe und in
    /// den beiden Feldern, die sich an den Zeilenanfang hängen müssen, damit kein Feld die
    /// Nachbarzeile liest.
    /// </remarks>
    private const string Abrechnungszeile = @"(?:Verbrauchspreis|Preisnachlass|Grundpreis)";

    /// <summary>
    /// Eine Stromrechnung — die Abrechnung eines Lieferzeitraums.
    /// </summary>
    /// <remarks>
    /// <para><b>Sie steht vor dem Stromvertrag, und hier entscheidet die Reihenfolge wirklich
    /// etwas.</b> Eine Rechnung trägt alle drei Kennzeichen des Vertragsschreibens: Lieferstelle,
    /// Grundpreis und Strom stehen auf beiden. Umgekehrt gilt es nicht — am 16.12.2026 gegen 535
    /// Belege mit Text gemessen, steht „Rechnungsnummer“ in keinem der abgelegten
    /// Vertragsschreiben und in jeder Rechnung. Stünde sie hinten, läse der Vertrag die Rechnung
    /// zuerst; so nimmt die Rechnung dem Vertrag nichts weg.</para>
    /// <para><b>Die drei Kennzeichen zusammen treffen genau die vier abgelegten Rechnungen</b>
    /// und sonst keinen der 535. Jedes hat seine Aufgabe: „Lieferstelle“ macht es zu einer Sache
    /// des Versorgers, „Rechnungsnummer“ zu einer Rechnung statt zu einem Vertrag, „Strom“ zu
    /// einer über Strom.</para>
    /// <para><b>Der Verbrauch steht auf keiner Zeile als eine Zahl.</b> Eine Rechnung führt ein
    /// bis vier Preiszeilen — Hoch- und Niedertarif getrennt, und bei einer Preisänderung mitten
    /// im Jahr jeder Abschnitt noch einmal. Die Mengen daraus ergeben ihn erst zusammen. Die
    /// Wiederholgruppe liest sie und die Übernahme summiert, aber nur wenn die Rechnung selbst
    /// aufgeht: Die Summe der Zeilenbeträge muss den ausgewiesenen Abrechnungsbetrag netto
    /// treffen. Das ist die Probe gegen die <em>fehlende</em> Zeile, und genau die wäre an einer
    /// Mengensumme nicht zu sehen.</para>
    /// <para><b>Grund- und Arbeitspreis schreibt sie nicht.</b> Sie stehen aus demselben Grund
    /// mehrfach da, und welcher der vier „der“ Arbeitspreis wäre, entscheidet kein Papier — das
    /// bliebe eine Erfindung. Der Vertrag bekommt seine Preise vom Vertragsschreiben.</para>
    /// <para><b>Ein anderer Versorger schreibt anders.</b> Eine EnBW-Schlussrechnung liegt in
    /// derselben Ablage und sagt „Lieferadresse“ statt „Lieferstelle“ und „Rechnungs-Nr.“ statt
    /// „Rechnungsnummer“; ihre Verbrauchstabelle ist anders gebaut. Diese Regel erfasst sie
    /// nicht, und das ist Absicht: eine Regel aus je einem Muster zweier Versorger wäre an
    /// beiden entstanden und an keinem geprüft.</para>
    /// </remarks>
    public static readonly DocumentKind PowerInvoice = new()
    {
        Key = "stromrechnung",
        Label = "Stromrechnung",
        TypeName = "Stromrechnung",
        Area = DocumentArea.Housing,
        Target = DocumentTargetKind.Contract,
        TargetNoun = "Vertrag",
        TargetLink = "Zum Vertrag",
        // Derselbe Ordner wie beim Vertragsschreiben, damit nicht zwei Ablagen „Strom“
        // nebeneinander entstehen.
        // Ohne den Bereich davor: Den setzt die Ablage selbst.
        //
        // Bis zum 18.12.2026 stand hier "Wohnen/Strom", und StoreAsync baute daraus
        // Wohnen/Wohnen/Strom. Daneben wuchs ein zweiter Ordner Wohnen/Strom, und
        // dieselbe Sache lag an zwei Stellen. Keine andere Vorlage nennt ihren
        // eigenen Bereich - Lebensversicherung/{ziel}/{jahr}, Depot/{ziel}/{jahr},
        // Gehalt/{jahr} -, diese drei waren die Ausnahme.
        FolderTemplate = "Strom",
        FileTemplate = "Stromrechnung_{stichtag}",

        Markers =
        [
            new("Lieferstelle"),
            new("Rechnungsnummer"),
            new("Strom"),
        ],

        // Der Beginn des abgerechneten Zeitraums und nicht sein Ende: Die Kennzahlen, die aus
        // diesem Blatt entstehen, gelten <em>ab</em> dem Tag, an dem der Zeitraum anfängt. Ein
        // Verbrauch „ab dem 31.12.“ wäre schlicht falsch herum.
        AsOfField = "zeitraum_von",
        DocumentDateField = "rechnungsdatum",
        TargetNumberField = "vertragskonto",

        Fields =
        [
            new()
            {
                Key = "vertragskonto", Label = "Vertragskonto",
                Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern,

                // Am Zeilenende verankert, und das ist der Punkt: Auf Seite eins folgt der
                // Nummer noch ein Druckcode («111» · «Y32»), und ein offenes Ziffernmuster
                // schleppte dessen erste Gruppe mit. Der Seitenkopf ab Seite zwei endet mit der
                // Nummer — dort steht sie allein.
                Pattern = @"Ihr Vertragskonto\s+(\d[\d ]*\d)\s*$",
            },
            new()
            {
                Key = "rechnungsnummer", Label = "Rechnungsnummer",
                Kind = DocumentValueKind.Text,
                Locator = DocumentLocator.Pattern,

                // «Rechnungsnummer 4711000815, Abrechnungszeitraum 01.01.2020 bis
                // 31.12.2020» steht als <b>eine</b> Zelle da — Nummer und Zeitraum zusammen.
                // Deshalb ein Muster über die Zeile und keine Beschriftung: Die läse den
                // ganzen Rest der Zelle als Nummer.
                Pattern = @"Rechnungsnummer\s+(\d+),",
            },
            new()
            {
                Key = "zeitraum_von", Label = "Abgerechnet ab",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Abrechnungszeitraum\s+(\d{1,2}\.\d{1,2}\.\d{4})\s+bis\b",
            },
            new()
            {
                Key = "zeitraum_bis", Label = "Abgerechnet bis",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,
                Pattern = @"Abrechnungszeitraum\s+\d{1,2}\.\d{1,2}\.\d{4}\s+bis\s+(\d{1,2}\.\d{1,2}\.\d{4})",
            },
            new()
            {
                Key = "zaehlernummer", Label = "Zählernummer",
                Kind = DocumentValueKind.Text,

                // «Zähler: 99887766» — die Rechnung schreibt es kürzer als das
                // Vertragsschreiben, das „Zählernummer“ sagt. Wieder eine Zelle für beides.
                Labels = ["Zähler:"],
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "tarif", Label = "Abrechnungsgrundlage",
                Kind = DocumentValueKind.Text,

                // Beschriftung und Wert stehen in <b>einer</b> Zelle:
                // «Abrechnungsgrundlage: Musterstrom Fix Natur». ByLabel gibt dann den Rest der
                // Zelle zurück. Der Doppelpunkt gehört zur Beschriftung wie beim Stromvertrag
                // auch — er grenzt sie gegen den Hinweistext ab, der weiter unten von den
                // „Abrechnungsgrundlagen“ im Plural spricht.
                Labels = ["Abrechnungsgrundlage:"],
                Lead = true, Optional = true,
            },
            new()
            {
                Key = "betrag_netto", Label = "Abrechnungsbetrag netto",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^Abrechnungsbetrag netto\s+(-?[\d.]+,\d{2})\s*€",
            },
            new()
            {
                Key = "umsatzsteuer", Label = "Umsatzsteuer",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^[\d,]+\s*% Umsatzsteuer\s+(-?[\d.]+,\d{2})\s*€",
            },
            new()
            {
                Key = "betrag_brutto", Label = "Abrechnungsbetrag brutto",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^Abrechnungsbetrag brutto\s+(-?[\d.]+,\d{2})\s*€",
            },
            new()
            {
                Key = "forderung", Label = "Forderung",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,

                // Forderung und Guthaben schließen einander aus — die Rechnung trägt eines von
                // beiden. Beide Felder stehen deshalb da, und keines ist Pflicht.
                Pattern = @"^Forderung\s+(-?[\d.]+,\d{2})\s*€",
            },
            new()
            {
                Key = "guthaben", Label = "Guthaben",
                Kind = DocumentValueKind.Money,
                Locator = DocumentLocator.Pattern,
                Pattern = @"^Guthaben\s+(-?[\d.]+,\d{2})\s*€",
            },
            new()
            {
                Key = "rechnungsdatum", Label = "Datum der Rechnung",
                Kind = DocumentValueKind.Date,
                Locator = DocumentLocator.Pattern,

                // Der Anker ist „Rechnung vom“ und nicht das erstbeste Datum: Seite eins nennt
                // obenauf das Briefdatum, dann den Abrechnungszeitraum, dann ein Fälligkeits-
                // datum. Der Berechnungsnachweis ab Seite zwei schreibt es noch einmal aus.
                Pattern = @"Rechnung vom (\d{1,2}\.\d{1,2}\.\d{4})",
            },
        ],

        Checks =
        [
            new()
            {
                Result = "betrag_brutto", Parts = ["betrag_netto", "umsatzsteuer"],
                Kind = DocumentCheckKind.Sum,
                Note = "netto + Umsatzsteuer",
                Why = "Die drei Beträge stehen untereinander ohne Währung dazwischen. Geht die "
                      + "Rechnung auf, sitzt jeder in seiner Zeile.",
            },
        ],

        Repeat = new DocumentRepeatRule
        {
            Title = "Abgerechnete Posten — ihre Mengen ergeben den Verbrauch",

            // Jede Zeile der Abrechnung eröffnet einen Block. Die Felder darin hängen sich
            // selbst noch einmal an den Zeilenanfang: Ein Block läuft bis zur nächsten
            // Ankerzeile, und der letzte bis zum Ende des Dokuments.
            Anchor = "^" + Abrechnungszeile + @"\b",

            ValueField = "betrag",
            NameField = "posten",
            TotalField = "betrag_netto",

            Fields =
            [
                new()
                {
                    Key = "posten", Label = "Posten", Kind = DocumentValueKind.Text,
                    Locator = DocumentLocator.Pattern,

                    // Der Name samt seinem Zeitraum in der Klammer — „Verbrauchspreis HT
                    // (01.07.20 bis 31.12.20)“. Ohne ihn hießen vier Zeilen gleich.
                    Pattern = "^(" + Abrechnungszeile + @"[^()]*\([^)]*\))",
                },
                new()
                {
                    Key = "menge", Label = "Menge", Kind = DocumentValueKind.Quantity,
                    Locator = DocumentLocator.Pattern,

                    // <b>Nur die Verbrauchspreiszeile.</b> Der Preisnachlass nennt dieselbe
                    // Menge noch einmal — mitgezählt stünde der Verbrauch doppelt da. Der
                    // Grundpreis rechnet in Tagen und bringt gar keine Kilowattstunden mit.
                    Pattern = @"^Verbrauchspreis\b.*?\bx\s+([\d.]+(?:,\d+)?)\s+kWh",
                    Lead = true,
                },
                new()
                {
                    Key = "betrag", Label = "Betrag", Kind = DocumentValueKind.Money,
                    Locator = DocumentLocator.Pattern,

                    // <b>Das Währungszeichen trennt, nicht die Stellung in der Zeile.</b> Die
                    // Grundpreiszeile führt vor ihrem Betrag den Jahrespreis mit — „120,00
                    // EUR/Jahr : 365 Tage x 30 Tage“ · „9,86 €“ —, und der erstbeste Treffer
                    // wäre der Jahrespreis. Er steht aber mit „EUR“ da und der abgerechnete
                    // Betrag mit „€“; das genügt.
                    //
                    // Am Zeilenende verankert war es zuerst, und das war nachweislich nutzlos:
                    // Eine Mutation ohne den Anker machte keine Prüfung rot. Schlimmer noch,
                    // der Anker wäre die falsche Wahl — klebte eine Nachbarspalte einen
                    // zweiten Betrag hinten an, gewänne bei „letzter in der Zeile“ der fremde.
                    Pattern = "^" + Abrechnungszeile + @"\b.*?(-?[\d.]+,\d{2})\s*€",
                    Lead = true,
                },
            ],
        },

        Steps =
        [
            "Text gelesen ({seiten} Seiten)",
            "Absender: {absender}",
            "Typ: Stromrechnung",
            "{ziel}",
            "{werte} Werte gelesen",
        ],
    };

    /// <summary>Alle Arten in der Rangfolge, in der die Zuordnung sie probiert.</summary>
    /// <remarks>
    /// Die klassische Art steht vor der fondsgebundenen: beide führen „Statusreport“, und der
    /// klassische Bericht verlangt zusätzlich „Wert der Versicherung“, den der fondsgebundene
    /// nicht kennt. Die Kennzeichen schließen sich also aus — die Reihenfolge ist trotzdem
    /// festgelegt, damit die Zuordnung nicht davon abhängt, welche Art zufällig zuerst steht.
    /// </remarks>
    public static readonly IReadOnlyList<DocumentKind> All =
    [
        // Die Reihenfolge ist die Rangfolge. Der Riester-Bericht nennt in einem Nebensatz auch
        // ein „Anteilsguthaben“ und trüge damit das Kennzeichen der fondsgebundenen
        // Lebensversicherung; er steht deshalb vor ihr. Umgekehrt fehlt jener die Zeile „Kapital
        // zum Jahresende“, sodass er ihm nichts wegnehmen kann.
        RiesterStatusreport,
        Statusreport,
        FundStatusreport,
        QuarterlyStatement,

        // Steht hinten und kann niemandem etwas wegnehmen: Ihre beiden Kennzeichen kommen in
        // keinem der Berichte vor.
        Payslip,

        // Und gleich dahinter die Jahresbescheinigung derselben Stelle. Die Reihenfolge
        // entscheidet auch hier nichts: Gemessen am ganzen Bestand trägt keine Abrechnung das
        // Wort „Bescheinigungszeitraum“ und keine Bescheinigung die Überschrift
        // „Brutto/Netto“. Sie steht trotzdem an einer festen Stelle, damit die Zuordnung nicht
        // davon abhängt, welche Art zufällig zuerst dasteht.
        IncomeTaxCertificate,

        // Dasselbe gilt hier: „Lieferstelle“ steht in keinem Bericht und in keiner
        // Gehaltsabrechnung. Gegen die Berichte entscheidet die Reihenfolge also nichts.
        //
        // Gegen die Stromrechnung entscheidet sie alles: Die trägt alle drei Kennzeichen des
        // Vertragsschreibens und muss deshalb davor stehen. Umgekehrt nimmt sie ihm nichts
        // weg — „Rechnungsnummer“ steht auf keinem Vertragsschreiben der Ablage.
        PowerInvoice,

        // Und davor die Zusammenfassung des anderen Absenders: Sie trägt alle drei Kennzeichen
        // der alten Regel. Umgekehrt nimmt sie ihr nichts weg — „Vertragszusammenfassung“ steht
        // auf keinem Schreiben, das die alte Regel heute liest.
        PowerContractSummary,
        PowerContract,
    ];

    /// <summary>
    /// Welcher Typ zu einem gelesenen Text passt.
    /// </summary>
    /// <remarks>
    /// Aus dem Inhalt, nie aus dem Dateinamen — die echte Datei des Nutzers heißt „statusreport
    /// 2024“ und meint den Stand zum 31.07.2025. Passt nichts, ist das Ergebnis <c>null</c>: die
    /// Datei wird trotzdem abgelegt, die Werte trägt ein Mensch ein.
    /// </remarks>
    public static DocumentKind? Detect(PdfContent content)
        => Detect(content.PlainText);

    /// <summary>
    /// Dieselbe Entscheidung über gelesenen Text statt über die Datei.
    /// </summary>
    /// <remarks>
    /// <para>Für die Frage, ob ein <em>abgelegter</em> Beleg heute eine Art bekäme — ohne ihn
    /// dafür zu öffnen. Ein Beleg, der hereinkam, bevor es eine Leseregel für ihn gab, trägt
    /// keine Art; und ohne Art führte bisher kein Weg zum Prüfschritt, der ihm eine geben
    /// könnte. Diese Frage bricht den Kreis auf, und sie kostet nur einen Blick in eine
    /// Spalte.</para>
    /// <para><b>Ein Rumpf für beide Wege</b>, und das ist kein Sparen: Die Kennzeichen prüfen
    /// ohnehin den zusammengefügten Zeilentext. Stünde die Entscheidung zweimal da, träfe ein
    /// neues Kennzeichen eines Tages nur an einer der beiden Stellen zu — und der Beleg hieße
    /// im Eingang anders als auf seiner eigenen Seite.</para>
    /// </remarks>
    public static DocumentKind? Detect(string text)
        => All.FirstOrDefault(art => art.Markers.All(m => m.Matches(text)));
}

/// <summary>
/// Das Ergebnis einer Rechenprobe, wie es der Prüfschritt zeigt.
/// </summary>
/// <remarks>
/// Sie steht sichtbar vor der Übernahme und nicht nur im Protokoll — v5-Handoff, Abschnitt
/// 15.6. Wer eine Zahl in sein Vermögen übernimmt, soll sehen, woran sie geprüft wurde.
/// </remarks>
public sealed record ProofResult
{
    /// <summary>Die Rechnung im Klartext: „16.420,30 EUR + 1.880,20 EUR = 18.300,50 EUR“.</summary>
    public required string Line { get; init; }

    /// <summary>Warum diese Probe überhaupt gemacht wird.</summary>
    public required string Why { get; init; }

    /// <summary>Ob sie aufgeht.</summary>
    public required bool Passed { get; init; }
}

/// <summary>Ein gelesener Wert mit seiner Herkunft.</summary>
public sealed record ReadValue
{
    public required DocumentFieldRule Rule { get; init; }

    /// <summary>Der Text, wie er im Dokument steht.</summary>
    public required string Raw { get; init; }

    public decimal? Number { get; init; }
    public DateOnly? Date { get; init; }

    public int? Page { get; init; }
    public double Confidence { get; init; }

    /// <summary>Nicht gelesen, sondern aus anderen Feldern gerechnet.</summary>
    public bool Derived { get; init; }

    /// <summary>
    /// Nicht gelesen, sondern von einem Menschen eingetragen.
    /// </summary>
    /// <remarks>
    /// Der Unterschied zu <see cref="Derived"/> ist nicht kosmetisch: ein gerechneter Wert lässt
    /// sich herleiten, ein eingetragener steht für sich. Er darf in einer Rechenprobe mitzählen —
    /// aber die Probe muss dann sagen, dass sie ihn nicht vom Papier hat, sonst bestätigt sie
    /// scheinbar eine Lesung, die es nie gab.
    /// </remarks>
    public bool ByHand { get; init; }

    /// <summary>Wenn etwas nicht stimmt: was.</summary>
    public string? Warning { get; init; }
}

/// <summary>Eine gelesene Zeile einer Wiederholgruppe.</summary>
public sealed record ReadRow
{
    /// <summary>Die Felder dieser Zeile, in der Reihenfolge des Typs.</summary>
    public required IReadOnlyList<ReadValue> Values { get; init; }

    public ReadValue? this[string key] => Values.FirstOrDefault(v => v.Rule.Key == key);
}

/// <summary>Was aus einem Dokument herauskam.</summary>
public sealed record ExtractionResult
{
    public required IReadOnlyList<ReadValue> Values { get; init; }
    public required IReadOnlyList<ProofResult> Proofs { get; init; }

    /// <summary>Die Zeilen der Wiederholgruppe. Leer, wenn der Typ keine hat.</summary>
    public IReadOnlyList<ReadRow> Rows { get; init; } = [];
}

/// <summary>
/// Zieht die Felder eines Dokumenttyps aus gelesenem Text.
/// </summary>
/// <remarks>
/// <para>Eine Zuordnung je Typ, ein Mechanismus für alle — Abschnitt 14.6. Der Extraktor kennt
/// keinen einzigen Feldnamen; er kennt Abschnitte, Beschriftungen, Muster und Rechenproben.</para>
/// <para>Wörtlich am echten Dokument entwickelt: der Statusreport verschiebt in seiner
/// Textebene stellenweise die Wertspalte um eine Zeile gegen die Beschriftungen. Wer Zeilen
/// zählt, liest dort den Rückkaufswert als Überschrift. Deshalb zählt hier nichts Zeilen — es
/// gilt der Abschnitt, die Beschriftung und am Ende die Rechenprobe.</para>
/// </remarks>
public sealed class DocumentFieldExtractor
{
    /// <summary>Textebene sichtbar: der Wert steht so auf dem Papier.</summary>
    private const double Sure = 1.0;

    /// <summary>Textebene hinter Seitenbildern: lesbar, aber nicht das Sichtbare.</summary>
    private const double Behind = 0.85;

    /// <summary>Gerechnet statt gelesen.</summary>
    private const double Calculated = 0.9;

    /// <summary>Die Rechenprobe geht nicht auf — hier muss jemand hinsehen.</summary>
    private const double Doubtful = 0.4;

    public IReadOnlyList<ReadValue> Extract(DocumentKind kind, PdfContent content)
        => Read(kind, content).Values;

    /// <summary>
    /// Die gelesenen Werte samt ihren Rechenproben.
    /// </summary>
    /// <remarks>
    /// Die Proben gehen mit hinaus, weil sie vor der Übernahme sichtbar sein müssen. Eine
    /// Prüfung, die nur im Verborgenen stattfindet, überzeugt niemanden von einer Zahl.
    /// </remarks>
    /// <param name="rowValues">
    /// Von Hand berichtigte Zeilenwerte, nach Zeilennummer ab null. Für den Fall, dass die
    /// Textebene eine Zeile nicht hergibt: aus einem beschädigten Scan wird sonst nie eine
    /// aufgehende Probe, und der ausgewiesene Wert bliebe für immer zweifelhaft. Gerechnet wird
    /// mit den berichtigten Zeilen — und die Probe sagt, wie viele davon von Hand kamen.
    /// </param>
    /// <param name="values">
    /// Von Hand eingetragene Einzelwerte, nach Feldschlüssel. Sie ersetzen den gelesenen Wert —
    /// und die Rechenproben rechnen mit ihnen. Sonst stünde unter berichtigten Zahlen eine Probe
    /// über die alten, und niemand wüsste, welche der beiden gilt.
    /// </param>
    public ExtractionResult Read(
        DocumentKind kind,
        PdfContent content,
        IReadOnlyDictionary<int, string>? rowValues = null,
        IReadOnlyDictionary<string, string>? values = null)
    {
        var basis = content.TextIsInvisible ? Behind : Sure;
        var abschnitte = Sections(kind, content);

        var werte = new Dictionary<string, ReadValue>();

        foreach (var regel in kind.Fields)
        {
            // Was ein Mensch eingetragen hat, gilt vor dem, was auf dem Papier steht. Gelesen
            // wird es mit derselben Regel: sonst hieße „1.845,60“ je nach Weg etwas anderes.
            // Ohne ScanRepair — was jemand tippt, ist nicht beschädigt.
            if (values?.TryGetValue(regel.Key, out var eingetragen) == true
                && eingetragen is { Length: > 0 })
            {
                werte[regel.Key] = (Read(regel with { ScanRepair = false }, eingetragen)
                                    ?? new ReadValue { Rule = regel, Raw = eingetragen.Trim() })
                    with
                    {
                        Confidence = basis,
                        ByHand = true,

                        // Eine Eingabe, aus der keine Zahl wird, verschwindet nicht: sie steht
                        // da und sagt, was ihr fehlt. Verschluckt wäre sie das Schlimmste — der
                        // Nutzer hätte etwas eingetragen und sähe wieder den alten Wert.
                        Warning = Read(regel with { ScanRepair = false }, eingetragen) is null
                                  && regel.Kind != DocumentValueKind.Text
                            ? "keine Zahl — bitte so eintragen, wie es auf dem Beleg steht"
                            : null,
                    };

                continue;
            }

            if (Find(regel, abschnitte, content, basis, werte) is { } wert)
            {
                werte[regel.Key] = wert;
            }
        }

        var proben = new List<ProofResult>();

        foreach (var probe in kind.Checks)
        {
            if (Verify(probe, kind, werte, basis) is { } ergebnis)
            {
                proben.Add(ergebnis);
            }
        }

        var zeilen = kind.Repeat is { } gruppe
            ? Repeat(gruppe, content, basis, proben, rowValues)
            : [];

        if (kind.Repeat is { } summe)
        {
            Total(summe, kind, zeilen, werte, proben);
        }

        return new ExtractionResult
        {
            Values = [.. kind.Fields.Where(f => werte.ContainsKey(f.Key)).Select(f => werte[f.Key])],
            Proofs = proben,
            Rows = zeilen,
        };
    }

    // ── Wiederholgruppe ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Zerlegt das Dokument an den Ankerzeilen und liest jeden Block für sich.
    /// </summary>
    /// <remarks>
    /// Ein Block läuft von seiner Ankerzeile bis zur nächsten. Die Feldzuordnung darin ist
    /// dieselbe wie sonst — nur auf einem Ausschnitt statt auf dem ganzen Dokument. Genau das
    /// fehlte vorher: der Extraktor nahm je Feld den ersten Treffer im ganzen Text, und drei
    /// Fonds wurden zu einer Position.
    /// </remarks>
    private List<ReadRow> Repeat(
        DocumentRepeatRule gruppe, PdfContent content, double basis, List<ProofResult> proben,
        IReadOnlyDictionary<int, string>? rowValues = null)
    {
        var anker = new Regex(gruppe.Anchor, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        var starts = content.Lines
            .Select((zeile, i) => (Index: i, Treffer: anker.IsMatch(zeile.Text)))
            .Where(x => x.Treffer)
            .Select(x => x.Index)
            .ToList();

        var zeilen = new List<ReadRow>();

        for (var i = 0; i < starts.Count; i++)
        {
            var bis = i + 1 < starts.Count ? starts[i + 1] : content.Lines.Count;
            var block = content.Lines.Skip(starts[i]).Take(bis - starts[i]).ToList();

            var werte = new Dictionary<string, ReadValue>();

            foreach (var regel in gruppe.Fields)
            {
                if (Find(regel, [], BlockOf(block), basis, werte) is { } wert)
                {
                    werte[regel.Key] = wert;
                }
            }

            if (gruppe.RowCheck is { } probe && Verify(probe, gruppe.Fields, werte, basis) is { } ergebnis)
            {
                // Je Zeile eine Probe, benannt nach ihrem Papier — sonst wüsste niemand,
                // welche der drei Zeilen nicht aufgeht.
                var name = werte.GetValueOrDefault(gruppe.NameField)?.Raw;
                proben.Add(ergebnis with
                {
                    Line = (name is { Length: > 0 } ? name + ": " : null) + ergebnis.Line,
                });
            }

            // Von Hand eingetragen: der Wert ersetzt den gelesenen — oder tritt an seine Stelle,
            // wo die Textebene gar keinen hergab. Die Zeilenprobe darüber bleibt unberührt: sie
            // hat geprüft, was auf dem Papier stand, und das ändert eine Eingabe nicht.
            if (rowValues?.TryGetValue(i, out var eingetragen) == true
                && Read(ValueRule(gruppe), eingetragen) is { } vonHand)
            {
                werte[gruppe.ValueField] = vonHand with { Confidence = basis, ByHand = true };
            }

            zeilen.Add(new ReadRow
            {
                Values = [.. gruppe.Fields.Where(f => werte.ContainsKey(f.Key)).Select(f => werte[f.Key])],
            });
        }

        return zeilen;
    }

    /// <summary>
    /// Die Feldregel, nach der der Wert einer Zeile gelesen wird.
    /// </summary>
    /// <remarks>
    /// Eine von Hand eingetragene Zahl geht durch dieselbe Regel wie eine gelesene. Sonst hinge
    /// an der Eingabe eine zweite Vorstellung davon, was ein Betrag ist — und „1.845,60“ hieße
    /// je nach Weg etwas anderes. Ohne <see cref="DocumentFieldRule.ScanRepair"/>: was ein Mensch
    /// tippt, ist nicht beschädigt.
    /// </remarks>
    private static DocumentFieldRule ValueRule(DocumentRepeatRule gruppe)
        => gruppe.Fields.First(f => f.Key == gruppe.ValueField) with { ScanRepair = false };

    /// <summary>Ein Block, so verpackt, dass die vorhandene Suche darauf läuft.</summary>
    private static PdfContent BlockOf(List<PdfLine> block) => new()
    {
        PageCount = block.Count == 0 ? 0 : block.Max(z => z.Page),
        Lines = block,
        TextIsInvisible = false,
        ImageCount = 0,
    };

    /// <summary>
    /// Die zweite Stufe der Probe: die Summe der Zeilen gegen den ausgewiesenen Gesamtwert.
    /// </summary>
    /// <remarks>
    /// Je Zeile allein genügt nicht — eine fehlende Zeile ginge durch, weil die vorhandenen für
    /// sich stimmen. Erst die Summe zeigt, ob alle da sind.
    /// </remarks>
    private static void Total(
        DocumentRepeatRule gruppe,
        DocumentKind kind,
        List<ReadRow> zeilen,
        Dictionary<string, ReadValue> werte,
        List<ProofResult> proben)
    {
        if (gruppe.TotalField is not { } schluessel
            || !werte.TryGetValue(schluessel, out var gesamt)
            || gesamt.Number is not { } ausgewiesen
            || zeilen.Count == 0)
        {
            return;
        }

        var teile = zeilen.Select(z => z[gruppe.ValueField]?.Number).ToList();

        // Zeilen ohne lesbaren Betrag. Vorher fiel die Probe dann ganz aus — und über einem
        // beschädigten Scan stand gar nichts, wo eine Auskunft am nötigsten ist. Jetzt zählt
        // sie die Zeile mit, sagt, dass ihr Betrag fehlt, und macht damit den Weg auf: eintragen
        // und noch einmal rechnen.
        var stumm = teile.Count(t => t is null);

        var summe = decimal.Round(teile.Where(t => t is not null).Sum(t => t!.Value), 2);
        var stimmt = stumm == 0 && Math.Abs(summe - ausgewiesen) <= gruppe.TotalTolerance;

        // Wie viele Zeilen ein Mensch beigesteuert hat. Ohne diesen Zusatz stünde unter einem
        // beschädigten Scan eine Probe, die aussieht, als hätte das Papier sie getragen.
        var vonHand = zeilen.Count(z => z[gruppe.ValueField]?.ByHand == true);

        var zusatz = vonHand == 0
            ? string.Empty
            : $" ({(vonHand == 1 ? "eine Zeile" : $"{vonHand} Zeilen")} von Hand eingetragen)";

        var fehlt = stumm == 0
            ? string.Empty
            : $" ({(stumm == 1 ? "eine Zeile trägt" : $"{stumm} Zeilen tragen")} keinen lesbaren "
              + "Betrag — bitte eintragen)";

        if (!stimmt)
        {
            werte[schluessel] = gesamt with
            {
                Confidence = Doubtful,
                Warning = stumm > 0
                    ? $"{(stumm == 1 ? "Eine Zeile trägt" : $"{stumm} Zeilen tragen")} keinen "
                      + "lesbaren Betrag — bitte eintragen"
                    : $"Die {zeilen.Count} {(zeilen.Count == 1 ? "Zeile ergibt" : "Zeilen ergeben")} "
                      + $"{Format(gesamt.Rule, summe)} — bitte prüfen",
            };
        }

        proben.Add(new ProofResult
        {
            Line = $"{zeilen.Count} {(zeilen.Count == 1 ? "Zeile" : "Zeilen")} = {Format(gesamt.Rule, summe)}"
                   + zusatz
                   + fehlt
                   + (stimmt
                       ? " — entspricht dem ausgewiesenen Gesamtwert."
                       : $" — ausgewiesen sind {Format(gesamt.Rule, ausgewiesen)}."),
            Why = "Die Summe der Zeilen muss den ausgewiesenen Gesamtwert ergeben. Je Zeile "
                  + "allein genügt nicht: eine fehlende Zeile ginge durch, weil die übrigen für "
                  + "sich stimmen.",
            Passed = stimmt,
        });
    }

    // ── Abschnitte ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Das Dokument in seine Abschnitte zerlegt.
    /// </summary>
    /// <remarks>
    /// Ein Abschnitt läuft von seiner Überschrift bis zur nächsten. Kennt der Typ keine
    /// Überschriften, ist das ganze Dokument ein Abschnitt.
    /// </remarks>
    private static Dictionary<string, List<PdfLine>> Sections(DocumentKind kind, PdfContent content)
    {
        var abschnitte = new Dictionary<string, List<PdfLine>>(StringComparer.OrdinalIgnoreCase);
        List<PdfLine>? laufend = null;

        foreach (var zeile in content.Lines)
        {
            // Nicht nur am Zeilenanfang: die älteren Berichte tragen links eine Druckmarke, und
            // aus „Leistung im Todesfall“ wird in der Textebene „06 · Leistung im Todesfall“.
            // Ohne diesen Blick auf jede Zelle beginnt der Abschnitt nie, und jedes Feld darin
            // bleibt leer.
            var ueberschrift = kind.Sections.FirstOrDefault(
                s => zeile.Cells.Any(z => z.StartsWith(s, StringComparison.OrdinalIgnoreCase)));

            if (ueberschrift is not null)
            {
                // Kommt eine Überschrift zweimal vor, gewinnt der erste Auftritt: eine
                // Wiederholung ist im Briefverkehr fast immer eine Zusammenfassung.
                if (!abschnitte.TryGetValue(ueberschrift, out laufend))
                {
                    laufend = [];
                    abschnitte[ueberschrift] = laufend;
                }
                else
                {
                    laufend = null;
                }

                continue;
            }

            laufend?.Add(zeile);
        }

        return abschnitte;
    }

    // ── Suchen ─────────────────────────────────────────────────────────────────────────────

    private ReadValue? Find(
        DocumentFieldRule regel,
        Dictionary<string, List<PdfLine>> abschnitte,
        PdfContent content,
        double basis,
        IReadOnlyDictionary<string, ReadValue> gelesen)
    {
        var zeilen = Zeilen(regel, abschnitte, content);

        var wert = Suchen(regel, regel.Locator, zeilen, basis)
                   ?? (regel.Fallback is { } zweiter ? Suchen(regel, zweiter, zeilen, basis) : null);

        return Plausibel(regel, wert, gelesen) ? wert : null;
    }

    private ReadValue? Suchen(
        DocumentFieldRule regel,
        DocumentLocator ort,
        IReadOnlyList<PdfLine> zeilen,
        double basis)
        => ort switch
        {
            DocumentLocator.Label => ByLabel(regel, zeilen, basis),
            DocumentLocator.Pattern => ByPattern(regel, zeilen, basis),
            DocumentLocator.NextLine => ByNextLine(regel, zeilen, basis),
            DocumentLocator.ColumnBelow => ByColumnBelow(regel, zeilen, basis),
            _ => null,
        };

    /// <summary>Wie viel kleiner als sein Bezugswert ein Wert noch sein darf.</summary>
    /// <remarks>
    /// Reichlich Luft mit Absicht. Der Riegel soll die Zahl aus der Nachbarspalte abfangen, und
    /// die liegt um Größenordnungen daneben, nicht um ein Viertel. Ein knapper Wert wäre eine
    /// Behauptung darüber, wie ein Beleg auszusehen hat.
    /// </remarks>
    private const decimal Mindestanteil = 0.1m;

    /// <summary>Ob ein Wert neben seinem Bezugsfeld bestehen kann.</summary>
    private static bool Plausibel(
        DocumentFieldRule regel,
        ReadValue? wert,
        IReadOnlyDictionary<string, ReadValue> gelesen)
    {
        if (wert?.Number is not { } zahl || regel.PlausibleAgainst is not { } schluessel)
        {
            return true;
        }

        // Ohne Bezugswert wird nicht geprüft und nichts verworfen: Ein Riegel, der mangels
        // Vergleich zuschlägt, nimmt mehr weg als er abhält.
        return !gelesen.TryGetValue(schluessel, out var bezug)
               || bezug.Number is not { } grundlage
               || grundlage <= 0
               || zahl >= grundlage * Mindestanteil;
    }

    /// <summary>
    /// Der Wert steht in derselben Spalte, ein oder zwei Zeilen unter der Überschrift.
    /// </summary>
    private ReadValue? ByColumnBelow(
        DocumentFieldRule regel, IReadOnlyList<PdfLine> zeilen, double basis)
    {
        for (var i = 0; i < zeilen.Count - 1; i++)
        {
            // Die LETZTE Zelle muss auf die Beschriftung enden. Eine, die das Wort nur
            // enthält, steht mitten in einem Satz — und darunter beginnt keine Wertspalte.
            if (zeilen[i].Cells is not [.., var kopf]
                || !regel.Labels.Any(
                    l => kopf.TrimEnd().EndsWith(l, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            // Eine Zeile weiter, höchstens zwei: Dazwischen steht mitunter eine Zeile, die
            // die Texterkennung aus der Nachbarspalte eingeschoben hat.
            for (var n = 1; n <= Spaltentiefe && i + n < zeilen.Count; n++)
            {
                if (zeilen[i + n].Cells is [.., var zelle] && Read(regel, zelle) is { } wert)
                {
                    return wert with { Page = zeilen[i + n].Page, Confidence = basis };
                }
            }
        }

        return null;
    }

    /// <summary>Wie viele Zeilen unter der Überschrift noch als ihre Wertzeile gelten.</summary>
    private const int Spaltentiefe = 2;

    /// <summary>
    /// Die Zeilen, in denen ein Feld gesucht wird.
    /// </summary>
    /// <remarks>
    /// Nennt die Regel Abschnitte, gewinnt der erste, den das Dokument führt. Führt es keinen
    /// davon, bleibt die Liste leer — dann wird nicht ersatzweise im ganzen Dokument gesucht:
    /// „Gesamtleistung“ steht im Statusreport dreimal, und der erstbeste Treffer wäre eine
    /// falsche Zahl in einem richtigen Feld.
    /// </remarks>
    private static IReadOnlyList<PdfLine> Zeilen(
        DocumentFieldRule regel,
        Dictionary<string, List<PdfLine>> abschnitte,
        PdfContent content)
    {
        if (regel.Sections.Length == 0)
        {
            return content.Lines;
        }

        foreach (var abschnitt in regel.Sections)
        {
            if (abschnitte.TryGetValue(abschnitt, out var treffer))
            {
                return treffer;
            }
        }

        return [];
    }

    /// <summary>
    /// Beschriftung links, Wert rechts.
    /// </summary>
    /// <remarks>
    /// <para>Die Beschriftung muss eine Zelle <em>beginnen</em> — nicht die Zeile. Das schließt
    /// Fließtext aus, in dem dasselbe Wort mitten im Satz vorkommt („Die Gesamtleistung Ihrer
    /// Versicherung setzt sich…“ ist keine Wertzeile), lässt aber die Druckmarke links davor
    /// zu: die älteren Berichte setzen dort eine Nummer, und aus „garantierte
    /// Erlebensfallleistung · 22.550,00 Euro“ wird „01191591 · garantierte
    /// Erlebensfallleistung · 22.550,00 Euro“.</para>
    /// <para>Der Wert steht dann <em>rechts von der Beschriftung</em> und nie links davon.</para>
    /// </remarks>
    private ReadValue? ByLabel(DocumentFieldRule regel, IReadOnlyList<PdfLine> zeilen, double basis)
    {
        for (var z = 0; z < zeilen.Count; z++)
        {
            var zeile = zeilen[z];

            foreach (var beschriftung in regel.Labels)
            {
                var stelle = -1;

                for (var i = 0; i < zeile.Cells.Count; i++)
                {
                    if (zeile.Cells[i].StartsWith(beschriftung, StringComparison.OrdinalIgnoreCase))
                    {
                        stelle = i;
                        break;
                    }
                }

                if (stelle < 0)
                {
                    continue;
                }

                // Steht die Beschriftung in der letzten Zelle, ist der Wert der Rest dahinter.
                if (stelle == zeile.Cells.Count - 1)
                {
                    var rest = zeile.Cells[stelle][beschriftung.Length..].TrimStart(':', ' ');

                    if (Read(regel, rest) is { } einzeln)
                    {
                        return einzeln with { Page = zeile.Page, Confidence = basis };
                    }

                    // Nichts dahinter, und die Beschriftung steht allein in ihrer Zeile: dann
                    // liegt der Wert daneben. Im Scan von 2017 kippt die Wertspalte gegen die
                    // Beschriftungen — „erreichter Wert der“ / „18.120,65 Euro“ /
                    // „Gesamtleistung“, der Betrag also eine Zeile <em>über</em> seinem Namen.
                    //
                    // Erst die Zeile danach, dann die davor, und nur solange keine von beiden
                    // eine Zahl hergibt. Weiter reicht die Suche nicht: eine Beschriftung, deren
                    // Wert zwei Zeilen entfernt steht, ist keine Zuordnung mehr, sondern Raten.
                    if (zeile.Cells.Count == 1)
                    {
                        foreach (var versatz in (int[])[1, -1])
                        {
                            var nachbar = z + versatz;

                            if (nachbar < 0 || nachbar >= zeilen.Count)
                            {
                                continue;
                            }

                            if (Read(regel, zeilen[nachbar].Text) is { } daneben)
                            {
                                return daneben with
                                {
                                    Page = zeilen[nachbar].Page,
                                    Confidence = basis,
                                };
                            }
                        }
                    }

                    continue;
                }

                // Sonst die erste Zelle neben der Beschriftung, die sich lesen lässt — und die
                // Richtung hängt daran, was gesucht wird.
                //
                // <b>Zahlen von rechts.</b> Die letzte Zelle ist nicht immer der Wert:
                // „Depotwert · 72.340,55 · EUR“ trägt hinten die Währung, und wer stur die letzte
                // nimmt, findet dort keinen Betrag. Von rechts gelesen fällt sie durch, weil
                // sie keine Zahl ist.
                //
                // <b>Text von links.</b> Denselben Kniff gibt es hier nicht: Jede Zelle ist
                // lesbarer Text, auch die aus der Nachbarspalte. Am Versorgerschreiben
                // gemessen steht da „Zählernummer:“ · „1B QQ0 …“ · „BIC“ — von rechts
                // gelesen wäre die Zählernummer „BIC“, die Überschrift der Bankspalte. Ein
                // Textwert steht neben seiner Beschriftung; was weiter rechts folgt, gehört
                // einer anderen Spalte.
                var vonLinks = regel.Kind == DocumentValueKind.Text;

                for (var n = 1; n <= zeile.Cells.Count - 1 - stelle; n++)
                {
                    var i = vonLinks ? stelle + n : zeile.Cells.Count - n;

                    if (Read(regel, zeile.Cells[i]) is { } wert)
                    {
                        return wert with { Page = zeile.Page, Confidence = basis };
                    }
                }
            }
        }

        return null;
    }

    private ReadValue? ByPattern(DocumentFieldRule regel, IReadOnlyList<PdfLine> zeilen, double basis)
    {
        if (regel.Pattern is not { } muster)
        {
            return null;
        }

        var regex = new Regex(muster, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        foreach (var zeile in zeilen)
        {
            var treffer = regex.Match(zeile.Text);
            if (treffer.Success && Read(regel, treffer.Groups[1].Value) is { } wert)
            {
                return wert with { Page = zeile.Page, Confidence = basis };
            }
        }

        return null;
    }

    /// <summary>
    /// Der Wert steht in der Zeile nach der Beschriftung.
    /// </summary>
    /// <remarks>
    /// Die Beschriftung muss eine <em>Zelle</em> beginnen und nicht die Zeile — dieselbe Regel
    /// wie bei <see cref="ByLabel"/>, und aus demselben Grund: die älteren Berichte setzen links
    /// eine Druckmarke davor. „06 · Gezahlte Eigenbeiträge im abgelaufenen Jahr“ mit dem Betrag
    /// in der Zeile darunter wurde deshalb nicht gefunden.
    /// </remarks>
    private ReadValue? ByNextLine(DocumentFieldRule regel, IReadOnlyList<PdfLine> zeilen, double basis)
    {
        for (var i = 0; i < zeilen.Count - 1; i++)
        {
            if (!regel.Labels.Any(
                    l => zeilen[i].Cells.Any(c => c.StartsWith(l, StringComparison.OrdinalIgnoreCase))))
            {
                continue;
            }

            if (Read(regel, zeilen[i + 1].Text) is { } wert)
            {
                return wert with { Page = zeilen[i + 1].Page, Confidence = basis };
            }
        }

        return null;
    }

    // ── Rechenprobe ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Prüft eine Rechenprobe und leitet das Ergebnis ab, wo das Dokument es nicht nennt.
    /// </summary>
    private static ProofResult? Verify(
        DocumentCheck probe, DocumentKind kind, Dictionary<string, ReadValue> werte, double basis)
        => Verify(probe, kind.Fields, werte, basis);

    private static ProofResult? Verify(
        DocumentCheck probe,
        IReadOnlyList<DocumentFieldRule> felder,
        Dictionary<string, ReadValue> werte,
        double basis)
    {
        var teile = probe.Parts.Select(p => werte.TryGetValue(p, out var w) ? w.Number : null).ToList();
        if (teile.Any(t => t is null))
        {
            return null;
        }

        // Fehlende Abzüge zählen als null: bis 2017 wies der Bericht keine Fondskosten aus,
        // und eine Probe, die daran ausfällt, prüft die Jahrgänge nie, um die es geht.
        var abzug = probe.Minus.Sum(m => werte.TryGetValue(m, out var w) ? w.Number ?? 0m : 0m);

        var soll = probe.Kind == DocumentCheckKind.Sum
            ? teile.Sum(t => t!.Value) - abzug
            : teile.Aggregate(1m, (a, t) => a * t!.Value);

        // Ein Teil ohne lesbares Vorzeichen: geht die Rechnung nur mit dem anderen auf, war es
        // das andere. Der gelesene Wert bekommt es mitgeteilt, damit ein Verlust als Verlust
        // dasteht — im Prüfschritt und in der Probe.
        if (probe.Unsigned is { } offen
            && werte.TryGetValue(offen, out var ohneZeichen)
            && ohneZeichen.Number is { } betrag
            && werte.TryGetValue(probe.Result, out var ziel)
            && ziel.Number is { } steht0
            && Math.Abs(steht0 - soll) > probe.Tolerance
            && Math.Abs(steht0 - (soll - 2 * betrag)) <= probe.Tolerance)
        {
            werte[offen] = ohneZeichen with { Number = -betrag };
            soll -= 2 * betrag;
        }

        if (!werte.TryGetValue(probe.Result, out var ergebnis))
        {
            // Das Dokument nennt den Wert nicht. Dann rechnen wir ihn — und sagen es.
            var regel = felder.FirstOrDefault(f => f.Key == probe.Result);
            if (regel is null)
            {
                return null;
            }

            var gerundet = decimal.Round(soll, 2);
            werte[probe.Result] = new ReadValue
            {
                Rule = regel,
                Raw = Format(regel, gerundet),
                Number = gerundet,
                Page = werte[probe.Parts[0]].Page,
                Confidence = Math.Min(Calculated, basis),
                Derived = true,
                Warning = $"gerechnet: {probe.Note}",
            };

            return new ProofResult
            {
                Line = Sentence(probe, felder, werte, gerundet)
                       + " — das Dokument nennt die Summe selbst nicht, sie ist gerechnet.",
                Why = probe.Why,
                Passed = true,
            };
        }

        if (ergebnis.Number is not { } steht)
        {
            return null;
        }

        var satz = Sentence(probe, felder, werte, decimal.Round(soll, 2));

        if (Math.Abs(steht - soll) <= probe.Tolerance)
        {
            return new ProofResult
            {
                Line = satz + " — stimmt mit dem ausgewiesenen Wert überein.",
                Why = probe.Why,
                Passed = true,
            };
        }

        // Die Zuordnung ist verrutscht — genau der Fall, für den die Probe da ist.
        werte[probe.Result] = ergebnis with
        {
            Confidence = Doubtful,
            Warning = $"{probe.Note} ergibt {Format(ergebnis.Rule, decimal.Round(soll, 2))} — bitte prüfen",
        };

        return new ProofResult
        {
            Line = satz + $" — ausgewiesen sind {Format(ergebnis.Rule, steht)}.",
            Why = probe.Why,
            Passed = false,
        };
    }

    /// <summary>
    /// Die Rechnung als Satz, mit den Zahlen, die tatsächlich gelesen wurden.
    /// </summary>
    /// <remarks>
    /// Aus den gelesenen Rohtexten und nicht neu formatiert: der Nutzer soll die Zahlen
    /// wiedererkennen, die er auf dem Blatt vor sich hat.
    /// </remarks>
    private static string Sentence(
        DocumentCheck probe,
        IReadOnlyList<DocumentFieldRule> felder,
        Dictionary<string, ReadValue> werte,
        decimal ergebnis)
    {
        var zeichen = probe.Kind == DocumentCheckKind.Sum ? " + " : " \u00D7 ";
        var regel = felder.First(f => f.Key == probe.Result);

        // Beträge einheitlich geschrieben statt im Rohtext des Papiers: der ältere Jahrgang
        // schreibt „5.432,10 Euro“ und setzt stellenweise ein Leerzeichen als Tausenderpunkt.
        // Alles andere bleibt, wie es dort steht — bei einem Kurs trägt die Schreibweise die
        // Genauigkeit („100,500“ sind drei Stellen und keine zwei).
        var teile = probe.Parts.Select(p =>
        {
            var teil = felder.FirstOrDefault(f => f.Key == p);

            return teil?.Kind == DocumentValueKind.Money && werte[p].Number is { } zahl
                ? Format(teil, zahl)
                : werte[p].Raw;
        });

        // Die Abzüge hinten, mit Minus davor. „a + b − c = d“ liest sich wie die Zeile auf dem
        // Papier; eine Probe, die ihre Abzüge verschweigt, wäre eine Rechnung ohne Rechenweg.
        var abzuege = probe.Minus
            .Where(werte.ContainsKey)
            .Select(m =>
            {
                var teil = felder.FirstOrDefault(f => f.Key == m);

                return " \u2212 " + (teil?.Kind == DocumentValueKind.Money && werte[m].Number is { } zahl
                    ? Format(teil, zahl)
                    : werte[m].Raw);
            });

        return string.Join(zeichen, teile) + string.Concat(abzuege) + " = " + Format(regel, ergebnis);
    }

    // ── Werte lesen ────────────────────────────────────────────────────────────────────────

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>
    /// Wie ein Datum im Papier stehen kann.
    /// </summary>
    /// <remarks>
    /// Ausdrücklich und nicht über die nachsichtige Prüfung der Kultur: <c>d.M.yyyy</c> ist die
    /// heutige Schreibweise, <c>d. MMMM yyyy</c> die des älteren Jahrgangs — und der schreibt das
    /// Leerzeichen nach dem Punkt manchmal nicht.
    /// </remarks>
    private static readonly string[] Datumsformate =
        ["d.M.yyyy", "dd.MM.yyyy", "d. MMMM yyyy", "d.MMMM yyyy"];

    /// <summary>Nur Monat und Jahr — <c>Juni 2026</c>, <c>Jan 2025</c>, <c>Sept 2025</c>.</summary>
    /// <remarks>
    /// Steht hier und nicht in <see cref="Datumsformate"/>: Die Kultur kennt von den Fassungen
    /// in <see cref="Monate"/> nur die ausgeschriebenen. Gelesen wird aber, was auf dem Papier
    /// steht.
    /// </remarks>
    private static readonly Regex MonatUndJahr = new(
        $@"^({DocumentKindLibrary.Monatsnamen})\s+(\d{{4}})$", RegexOptions.Compiled);

    /// <summary>Eine nackte Jahreszahl — nur diese beiden Jahrhunderte.</summary>
    /// <remarks>
    /// Die Eingrenzung hält Belegnummern und Beträge ohne Komma heraus. Ein Papier aus dem
    /// Jahr 1899 oder 2100 liest diese Anwendung nicht; eine vierstellige Zahl, die keines von
    /// beiden ist, liest sie dafür auch nicht versehentlich als Jahr.
    /// </remarks>
    private static readonly Regex Jahreszahl = new(@"^(?:19|20)\d{2}$", RegexOptions.Compiled);

    /// <summary>
    /// Macht aus dem Rohtext einen Wert der erwarteten Art — oder nichts.
    /// </summary>
    /// <remarks>
    /// <para>Öffentlich, weil die Übernahme dieselbe Regel braucht: ein von Hand berichtigter
    /// Betrag muss genauso gelesen werden wie ein erkannter, sonst hinge das Ergebnis daran, wer
    /// ihn eingetragen hat.</para>
    /// <para>Dass eine Zahl auch als Zahl lesbar sein muss, ist die zweite Sicherung neben der
    /// Rechenprobe: eine Beschriftung, hinter der Fließtext steht, liefert keinen Betrag und
    /// damit auch keinen falschen.</para>
    /// </remarks>
    public static ReadValue? Read(DocumentFieldRule regel, string roh)
    {
        var text = roh.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (regel.Kind == DocumentValueKind.Text)
        {
            return new ReadValue { Rule = regel, Raw = text };
        }

        if (regel.Kind == DocumentValueKind.Date)
        {
            // „31,12.2023“ aus dem Scan: ein Komma steht in einem deutschen Datum nie, und die
            // Stelle, an der es steht, lässt keine zweite Lesart zu. Der Rohtext bleibt, wie er
            // auf dem Papier steht — geprüft wird das berichtigte Datum.
            var datum = text.Replace(',', '.');

            // „Juni 2026“ wird der erste des Monats. Eine Gehaltsabrechnung gilt für einen
            // Monat, nicht für einen Tag — und genau so führt die Lohnabrechnungstabelle ihn
            // auch. Die Fassung kommt aus derselben Liste, aus der das Lesemuster gebaut ist.
            if (MonatUndJahr.Match(datum) is { Success: true } monatJahr)
            {
                var fassung = monatJahr.Groups[1].Value.TrimEnd('.');

                var monat = DocumentKindLibrary.Monate.FirstOrDefault(
                    m => string.Equals(m.Fassung, fassung, StringComparison.OrdinalIgnoreCase));

                return monat.Nummer == 0
                    ? null
                    : new ReadValue
                    {
                        Rule = regel,
                        Raw = text,
                        Date = new DateOnly(int.Parse(monatJahr.Groups[2].Value, German), monat.Nummer, 1),
                    };
            }

            // Eine nackte Jahreszahl — aber nur, wo die Regel sie ausdrücklich erwartet.
            if (regel.YearEnd && Jahreszahl.Match(datum) is { Success: true } jahr)
            {
                return new ReadValue
                {
                    Rule = regel,
                    Raw = text,
                    Date = new DateOnly(int.Parse(jahr.Value, German), 12, 31),
                };
            }

            return DateOnly.TryParseExact(datum, Datumsformate, German, DateTimeStyles.None, out var tag)
                ? new ReadValue { Rule = regel, Raw = text, Date = tag }
                : null;
        }

        // „Euro“ vor „EUR“: umgekehrt bliebe von „5.432,10 Euro“ ein „5.432,10 o“ übrig, und der
        // ganze Jahrgang bis 2018 wäre unlesbar — er schreibt die Währung aus. Genau daran ist es
        // gescheitert.
        var zahl = text.Replace("Euro", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("€", string.Empty, StringComparison.Ordinal)
            .Replace("Stück", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();

        // Ein beschädigter Scan, aber nur wo die Regel es zulässt — und dort steht eine
        // Rechenprobe dahinter, die die Vermutung bestätigt oder verwirft.
        if (regel.ScanRepair)
        {
            zahl = RepairScan(zahl);
        }

        // Leerzeichen innerhalb der Zahl fallen weg: die Textebene setzt stellenweise ein
        // Leerzeichen als Tausenderpunkt („24 782,58“). Ein Betrag trägt nie eines.
        zahl = zahl.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("\u00a0", string.Empty, StringComparison.Ordinal);

        if (!IsGermanNumber(zahl))
        {
            return null;
        }

        return decimal.TryParse(zahl, NumberStyles.Number, German, out var wert)
            ? new ReadValue { Rule = regel, Raw = text, Number = wert }
            : null;
    }

    /// <summary>Was in einer Zahl als Trennzeichen durchgehen kann.</summary>
    /// <remarks>
    /// <para>Das Dach kommt aus der Texterkennung: sie liest ein Komma mitunter als <c>^</c>. Es
    /// steht hier, weil es an dieser Stelle nichts anderes sein <em>kann</em> — mitten in einer
    /// Zahl gibt es kein Dach.</para>
    /// <para>Das Leerzeichen steht <b>nicht</b> hier, obwohl der Scan von 2023 auch <c>1 845 60</c>
    /// schreibt. Am Rand desselben Papiers stehen verirrte Zahlen aus dem Briefkopf: aus
    /// „<c>152,4300 300 870,45</c>“ würde mit Leerzeichen der Betrag 300.870,45 statt 870,45, und
    /// der Jahrgang 2020 läse sich um zweihunderttausend Euro zu hoch. Eine Regel, die einen
    /// kaputten Beleg rettet und einen heilen zerstört, ist keine.</para>
    /// </remarks>
    private static readonly char[] Trennzeichen = ['.', ',', '^'];

    /// <summary>
    /// Eine Zahl aus einem beschädigten Scan: das letzte Trennzeichen trennt die Nachkommastellen.
    /// </summary>
    /// <remarks>
    /// <para>Aus <c>4.220^35</c> wird <c>5135,57</c>, aus <c>3,145,60</c> ein <c>2776,40</c>,
    /// aus <c>12,480.75</c> ein <c>14791,94</c> und aus <c>29.1198</c> die Stückzahl
    /// <c>32,6050</c>. Die Regel ist derselbe Satz für alle vier Fälle: <em>hinten steht der
    /// Rest, davor die ganze Zahl</em> — welches Zeichen die Texterkennung dazwischengesetzt
    /// hat, ist gleichgültig.</para>
    /// <para>Was das Muster durchgelassen hat, hat die Gestalt eines Betrags. Ob die gelesene
    /// Zahl auch die richtige ist, entscheidet nicht diese Stelle, sondern die Summenprobe gegen
    /// den ausgewiesenen Gesamtwert.</para>
    /// </remarks>
    private static string RepairScan(string roh)
    {
        // Nur Ziffern und Trennzeichen. Ohne diesen Riegel wird aus jedem Text mit einer Zahl
        // darin eine Zahl: „Überschussbeteiligung 1.180,40“ ergäbe 1.180,40, und im Scan von
        // 2017 stand dieser Betrag danach als Rückkaufswert da — die Beschriftung eine Zeile
        // weiter, der Wert im falschen Feld. In der Fondstabelle fiel das nie auf, weil dort ein
        // Muster den Betrag schon herausgeschnitten hatte; über eine Beschriftung kommt die
        // ganze Zelle herein.
        if (roh.Any(c => !char.IsAsciiDigit(c) && !Trennzeichen.Contains(c)))
        {
            return roh;
        }

        var trenner = roh.LastIndexOfAny(Trennzeichen);
        if (trenner < 0)
        {
            return roh;
        }

        var ganz = new string([.. roh[..trenner].Where(char.IsAsciiDigit)]);
        var rest = new string([.. roh[(trenner + 1)..].Where(char.IsAsciiDigit)]);

        return ganz.Length == 0 || rest.Length == 0 ? roh : ganz + "," + rest;
    }

    /// <summary>
    /// Ob die Zeichenfolge im Deutschen überhaupt eine Zahl ist.
    /// </summary>
    /// <remarks>
    /// <para>Ein Punkt mit einer oder zwei Stellen dahinter ist keine: als Tausenderpunkt
    /// bräuchte er drei Stellen, als Dezimaltrenner ein Komma. Die deutsche Kultur liest ihn
    /// trotzden — sie prüft die Gruppengröße nicht — und macht aus dem eingescannten
    /// „39 415.80“ den Betrag <b>3.941.580</b>, also das Hundertfache.</para>
    /// <para>Gefunden am Scan von 2023: dort hat die Texterkennung Punkt und Komma vertauscht.
    /// Lieber kein Wert als der hundertfache — die Übernahme verlangt ihn dann von Hand.</para>
    /// </remarks>
    private static bool IsGermanNumber(string zahl)
    {
        if (zahl.Contains(',', StringComparison.Ordinal))
        {
            return true;
        }

        var punkt = zahl.LastIndexOf('.');

        // Ohne Punkt bleibt nichts zu prüfen; mit Punkt müssen genau drei Stellen folgen.
        return punkt < 0 || zahl.Length - punkt - 1 == 3;
    }

    /// <summary>Wie ein Wert dieser Art im Dokument aussähe.</summary>
    private static string Format(DocumentFieldRule regel, decimal wert) => regel.Kind switch
    {
        DocumentValueKind.Money => wert.ToString("N2", German) + " EUR",
        DocumentValueKind.Price => wert.ToString("0.00##", German),
        DocumentValueKind.Quantity => wert.ToString("0.####", German),
        _ => wert.ToString(German),
    };
}
