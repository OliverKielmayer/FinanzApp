namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Was die Analyse eines eingelesenen Dokuments ergeben hat — Abschnitt 14.5 des v5-Handoffs.
/// </summary>
/// <remarks>
/// Die Datei ist zu diesem Zeitpunkt bereits abgelegt; die <em>Werte</em> sind es nicht. Nichts
/// hier verändert eine Vermögenszahl, bevor ein Mensch bestätigt hat.
/// </remarks>
public sealed record ScanAnalysisDto
{
    public required int DocumentId { get; init; }
    public required string FileName { get; init; }

    /// <summary>Pfad unter dem Dokumentordner — der Vorschlag, der auch schon gilt.</summary>
    public required string RelativePath { get; init; }

    public required int PageCount { get; init; }

    /// <summary>Erkannter Typ. <c>null</c>, wenn keiner passt.</summary>
    public string? KindKey { get; init; }
    public string? KindLabel { get; init; }

    /// <summary>
    /// Wohin es nach dem Text gehören dürfte, wenn keine Leseregel gegriffen hat.
    /// </summary>
    /// <remarks>
    /// <para>Ein <b>Vorschlag</b> und keine Zuordnung: Die Leseregeln tragen Werte in Verträge
    /// ein und müssen genau sein; hier geht es um die Schublade, und ein falscher Griff kostet
    /// einen Klick. Bestätigt wird von Hand, immer.</para>
    /// <para><c>null</c> heißt: Der Text gibt nichts her. Das ist eine gültige Antwort — ein
    /// schlechter Vorschlag ist teurer als keiner, weil man dem nächsten nicht mehr traut.</para>
    /// </remarks>
    public string? SuggestedLabel { get; init; }

    /// <summary>Der vorgeschlagene Bereich, als Ordnername im Klartext.</summary>
    public string? SuggestedArea { get; init; }

    /// <summary>Der vorgeschlagene Dokumenttyp.</summary>
    public string? SuggestedType { get; init; }

    /// <summary>Die Wörter, die den Ausschlag gaben — damit der Vorschlag prüfbar ist.</summary>
    public IReadOnlyList<string> SuggestedHits { get; init; } = [];

    /// <summary>
    /// Beschaffenheit der Datei im Klartext: Textebene, Textebene hinter Bildern, oder nur Bild.
    /// </summary>
    /// <remarks>
    /// Steht im Vorschlag neben der Sicherheit, weil es dieselbe Frage beantwortet: wie sehr darf
    /// man den Werten trauen.
    /// </remarks>
    public required string TextNote { get; init; }
    public required bool HasTextLayer { get; init; }

    /// <summary>Das gefundene Zielobjekt.</summary>
    public string? TargetName { get; init; }
    public string? TargetSub { get; init; }
    public int? TargetId { get; init; }

    /// <summary>
    /// Der gelesene Absender — wer das Schreiben geschickt hat.
    /// </summary>
    /// <remarks>
    /// Nicht dasselbe wie <see cref="TargetName"/>, auch wenn beide oft gleich lauten: Der
    /// Absender steht auf dem Papier, das Zielobjekt ist das, was die Leseregeln daraus
    /// geschlossen haben. Aus dem einen darf gelernt werden, aus dem anderen nicht.
    /// </remarks>
    public string? SenderName { get; init; }

    /// <summary>Wie das Zielobjekt heißt („Vertrag“, „Depot“) und wohin der Knopf führt.</summary>
    public string? TargetNoun { get; init; }
    public string? TargetLink { get; init; }
    public string? TargetHref { get; init; }

    /// <summary>Datum des Schreibens.</summary>
    public DateOnly? DocumentDate { get; init; }

    /// <summary>Fachlicher Stichtag — der maßgebliche der beiden.</summary>
    public DateOnly? AsOf { get; init; }

    /// <summary>
    /// Das Feld, aus dem der Stichtag kommt — und in das eine Eintragung gehört.
    /// </summary>
    /// <remarks>
    /// Je Art ein anderes: <c>stichtag</c> an einem Bericht, <c>monat</c> an einer
    /// Abrechnung, <c>lieferbeginn</c> an einem Liefervertrag. Fest verdrahtet ginge es an
    /// der Hälfte der Arten vorbei — dieselbe Lehre wie bei der Vorgangszeile, die den
    /// Stichtag im Titel trägt.
    /// </remarks>
    public string? AsOfField { get; init; }

    /// <summary>Wie dieses Feld auf dem Beleg heißt — „Stichtag", „Abgerechneter Monat".</summary>
    public string? AsOfLabel { get; init; }

    /// <summary>
    /// Der Stichtag steht nicht auf dem Papier, sondern hat ihn jemand eingetragen.
    /// </summary>
    /// <remarks>
    /// Gehört sichtbar dazu. Ein Datum, das ein Mensch getippt hat, und eines, das auf dem
    /// Papier steht, sehen in der Kachel gleich aus — und nur eines von beiden lässt sich am
    /// Beleg nachprüfen.
    /// </remarks>
    public bool AsOfByHand { get; init; }

    /// <summary>Die Analyseschritte, wie sie gelaufen sind.</summary>
    public required IReadOnlyList<string> Steps { get; init; }

    /// <summary>
    /// Die Rechenproben, die vor der Übernahme sichtbar sind — Abschnitt 15.6.
    /// </summary>
    /// <remarks>
    /// Sie stehen im Prüfschritt mit ihrer Begründung. Wer eine Zahl in sein Vermögen übernimmt,
    /// soll sehen, woran sie geprüft wurde — eine stille Prüfung überzeugt niemanden.
    /// </remarks>
    public required IReadOnlyList<ScanProofDto> Proofs { get; init; }

    public required IReadOnlyList<ScanFieldDto> Fields { get; init; }

    /// <summary>
    /// Die Zeilen der Wiederholgruppe — Abschnitt 17.2. <c>null</c>, wenn der Typ keine hat.
    /// </summary>
    /// <remarks>
    /// Sie stehen im Prüfschritt <em>vor</em> den Einzelfeldern: eine Aufstellung ist zuerst
    /// eine Liste von Positionen und erst danach ein Kopf mit Nummern.
    /// </remarks>
    public ScanRepeatDto? Repeat { get; init; }

    /// <summary>Was der Übernahme im Weg steht — <c>null</c>, wenn nichts.</summary>
    public string? Blocker { get; init; }

    /// <summary>Wenn nichts erkannt wurde: warum.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// Der Beleg, der diese Datei schon <em>ist</em> — <c>null</c>, wenn sie neu ist.
    /// </summary>
    /// <remarks>
    /// Steht er hier, ist nichts abgelegt worden und nichts gelesen: <see cref="DocumentId"/>
    /// nennt dann das vorhandene Dokument, damit der Weg zum Beleg nicht ins Leere zeigt.
    /// </remarks>
    public int? DuplicateOfDocumentId { get; init; }

    /// <summary>
    /// Ein <em>anderer</em> Beleg unter demselben Ablagenamen — <c>null</c>, wenn keiner da ist.
    /// </summary>
    /// <remarks>
    /// Der Verdacht, den der Abdruck nicht trifft: dasselbe Schreiben ein zweites Mal
    /// eingescannt ergibt andere Bytes und ist derselbe Beleg. Er hält nichts auf — eine
    /// berichtigte Fassung bekäme denselben Namen — und steht darum neben dem Vorschlag und
    /// nicht im <see cref="Blocker"/>.
    /// </remarks>
    public int? SameFilingDocumentId { get; init; }

    /// <summary>Derselbe Verdacht im Klartext — für den Schirm und den Eingang.</summary>
    public string? SameFilingNote { get; init; }

    /// <summary>
    /// Was die Übernahme <em>ersetzen</em> würde — <c>null</c>, wenn nichts dasteht.
    /// </summary>
    /// <remarks>
    /// <para>Wie der <see cref="SameFilingNote"/> und aus demselben Grund neben dem Vorschlag
    /// statt im <see cref="Blocker"/>: Er hält nichts auf. Eine Aufstellung, die aus einer
    /// älteren und schlechteren Lesung stammt, gehört ersetzt — das ist der Normalfall und
    /// kein Fehler.</para>
    /// <para><b>Vorher gesagt statt hinterher.</b> Bisher merkte das erst die Übernahme
    /// selbst, und zwar mit einer Ablehnung: „Zum … gibt es schon eine Aufstellung." Ein
    /// Mensch stand damit vor einem Knopf, der bereitstand und nicht durchging, ohne zu
    /// erfahren, was dort steht oder wie er weiterkommt.</para>
    /// </remarks>
    public string? ReplacesNote { get; init; }
}

/// <summary>Eine wiederholte Zeile — eine Position einer Aufstellung.</summary>
public sealed record ScanRowDto
{
    public required string Name { get; init; }

    /// <summary>Die Zeile in Worten: „763 Stück × 125,24 € · IE00MUSTER17“.</summary>
    public required string Meta { get; init; }

    /// <summary>Der Wert, den diese Zeile beiträgt.</summary>
    public required decimal? Value { get; init; }

    /// <summary>
    /// Der Wert steht nicht auf dem Papier, sondern hat ihn jemand eingetragen.
    /// </summary>
    /// <remarks>
    /// Der Schirm zeigt es an der Zeile, und die Rechenprobe sagt es im Satz. Eine Probe, die
    /// aufgeht, weil ein Mensch die fehlende Zahl beigesteuert hat, ist etwas anderes als eine,
    /// die das Papier trägt — und der Unterschied gehört dorthin, wo jemand entscheidet.
    /// </remarks>
    public bool ByHand { get; init; }
}

/// <summary>Die Wiederholgruppe eines Dokuments.</summary>
public sealed record ScanRepeatDto
{
    public required string Title { get; init; }
    public required IReadOnlyList<ScanRowDto> Rows { get; init; }

    /// <summary>Die Summe der Zeilen.</summary>
    public required decimal Total { get; init; }

    /// <summary>Ob sie zum ausgewiesenen Gesamtwert passt.</summary>
    public required bool Matches { get; init; }

    /// <summary>Der Satz unter der Liste.</summary>
    public required string Note { get; init; }
}

/// <summary>Eine Rechenprobe mit ihrer Begründung.</summary>
public sealed record ScanProofDto
{
    /// <summary>Die Rechnung im Klartext.</summary>
    public required string Line { get; init; }

    /// <summary>Warum sie gemacht wird.</summary>
    public required string Why { get; init; }

    public required bool Passed { get; init; }
}

/// <summary>Ein gelesener Wert mit seiner Herkunft.</summary>
public sealed record ScanFieldDto
{
    public required string Key { get; init; }
    public required string Label { get; init; }

    /// <summary>
    /// Der Wert als Text — für alles, was kein Geld ist: ISIN, Wertpapiername, Datum, Stückzahl.
    /// </summary>
    /// <remarks>
    /// Beträge stehen <em>nicht</em> hier, sondern in <see cref="Number"/> mit
    /// <see cref="IsMoney"/>. Ein fertig formatierter Euro-Betrag aus dem Server ließe sich von
    /// „Beträge verbergen“ nicht mehr maskieren — die Maske greift nur, wo die Oberfläche selbst
    /// formatiert.
    /// </remarks>
    public required string Display { get; init; }

    /// <summary>Zahlwert, wo es einen gibt.</summary>
    public decimal? Number { get; init; }

    /// <summary>Der Zahlwert ist ein Geldbetrag und wird maskierbar dargestellt.</summary>
    public bool IsMoney { get; init; }

    /// <summary>Seite, auf der er stand.</summary>
    public int? SourcePage { get; init; }

    public double Confidence { get; init; }

    /// <summary>Wird ins Zielobjekt übernommen.</summary>
    public bool Lead { get; init; }

    /// <summary>Angabe ohne Garantie — nie Teil einer Vermögenssumme.</summary>
    public bool Soft { get; init; }

    /// <summary>
    /// Der Wert steht nicht auf dem Papier, sondern hat ihn jemand eingetragen.
    /// </summary>
    /// <remarks>
    /// Er steht dann anstelle der Herkunftsseite in der Zeile darunter. „Seite 1“ über einer
    /// Zahl, die ein Mensch getippt hat, wäre eine Herkunftsangabe, die nicht stimmt.
    /// </remarks>
    public bool ByHand { get; init; }

    /// <summary>Was an diesem Wert auffällt.</summary>
    public string? Warning { get; init; }

    /// <summary>
    /// Auf dem Papier war nichts zu finden — die Zeile steht zum Eintragen da.
    /// </summary>
    /// <remarks>
    /// <para>Ein Leitwert, den keine Regel hergibt, fiel bisher aus der Liste. Die Folge war
    /// nicht „kein Wert", sondern ein <em>anderer</em>: Wo das Netto fehlt, schätzt die
    /// Übernahme es aus dem Brutto — und eine Schätzung sieht aus wie eine Lesung. Wer den
    /// Beleg vor sich hat, liest die Zahl in einer Sekunde; er bekam nur keine Stelle, sie
    /// hinzuschreiben.</para>
    /// <para>Nur <see cref="Lead"/>-Werte stehen so da. Ein nicht gelesenes Nebenfeld ist
    /// meist keines, das fehlt, sondern eines, das dieser Beleg nicht hat — eine Sonderzahlung
    /// gibt es in den meisten Monaten nicht, und eine Zeile „nicht gelesen" lüde dazu ein, eine
    /// zu erfinden.</para>
    /// </remarks>
    public bool Missing { get; init; }

    /// <summary>Unsicher — die Zeile gehört angesehen.</summary>
    public bool IsUncertain => Confidence < 0.8;

    /// <summary>Die Herkunftszeile, wie sie unter der Beschriftung steht.</summary>
    public string Source
    {
        get
        {
            var teile = new List<string>();

            if (ByHand)
            {
                teile.Add("von Hand eingetragen");
            }
            else if (SourcePage is { } seite)
            {
                teile.Add($"Seite {seite}");
            }
            else if (Missing)
            {
                teile.Add("nicht gelesen — antippen zum Eintragen");
            }

            if (Warning is { Length: > 0 } hinweis)
            {
                teile.Add(hinweis);
            }
            else if (Soft)
            {
                teile.Add("nicht garantiert");
            }
            else if (Lead)
            {
                teile.Add("wird übernommen");
            }

            return string.Join(" · ", teile);
        }
    }
}

/// <summary>
/// Das Ergebnis einer Übernahme.
/// </summary>
/// <remarks>
/// <see cref="Effect"/> nennt die <b>Wirkung</b>, nicht den Vorgang — „18.300,50 € übernommen ·
/// +521,38 € gegenüber dem Stand vom 31.07.2024“ statt „Werte gespeichert“. Wer eine Zahl in
/// sein Vermögen schreibt, will wissen, was sich dadurch ändert.
/// </remarks>
public sealed record ScanResultDto
{
    public required bool Saved { get; init; }

    /// <summary>Überschrift der Bestätigungsseite.</summary>
    public required string Title { get; init; }
    public required string Subtitle { get; init; }

    /// <summary>Der übernommene Leitwert, beschriftet.</summary>
    public string? LeadLabel { get; init; }
    public decimal? LeadNumber { get; init; }
    public bool LeadIsMoney { get; init; }

    /// <summary>
    /// Die Wirkung, in Bausteinen statt als fertiger Satz.
    /// </summary>
    /// <remarks>
    /// Der Satz entsteht je Dokumenttyp im Dienst — welche Bausteine in welcher Reihenfolge
    /// kommen, ist Fachwissen und gehört nicht in die Oberfläche. Formatiert wird trotzdem dort,
    /// sonst entkäme jeder Betrag darin der Maske „Beträge verbergen“.
    /// </remarks>
    public required IReadOnlyList<ScanEffectPart> Effect { get; init; }

    /// <summary>Die gelernte Ablageregel.</summary>
    public string? Rule { get; init; }

    public string? TargetLink { get; init; }
    public string? TargetHref { get; init; }

    /// <summary>Wenn nichts gespeichert wurde: warum.</summary>
    public string? Problem { get; init; }

    /// <summary>
    /// Was die Übernahme ersetzen würde — leer, wenn nichts dasteht.
    /// </summary>
    /// <remarks>
    /// <para>Gesetzt zusammen mit <see cref="Problem"/> und <c>Saved = false</c>: Die Übernahme
    /// hat <b>nichts</b> geschrieben, weil an diesen Punkten schon etwas steht. Der Schirm zeigt
    /// die Liste und bietet an, sie zu ersetzen.</para>
    /// <para><b>Eine Liste und kein Satz.</b> Ein Vertragsschreiben trägt bis zu elf Kennzahlen,
    /// und von denen können mehrere belegt sein. Ein Satz je Punkt wäre eine Frage je Punkt —
    /// nach der dritten klickt sie niemand mehr aufmerksam weg.</para>
    /// <para>Bei Erfolg steht hier, was tatsächlich gewichen ist. Daran hängt die Rolle an der
    /// Verknüpfung: Ohne zu wissen, <em>welchen</em> Beleg dieser hier verdrängt hat, ließe
    /// sich nicht vermerken, dass er ihn korrigiert.</para>
    /// </remarks>
    public IReadOnlyList<ScanReplacement> Replaces { get; init; } = [];
}

/// <summary>
/// Ein Punkt einer Reihe, an dem schon etwas steht.
/// </summary>
/// <remarks>
/// Alle vier Übernahmeziele schreiben in eine nach einem Datum geordnete Reihe: der Bericht an
/// seinen Stichtag, die Aufstellung an ihren, die Abrechnung an ihren Monat, die Kennzahl an
/// ihren Gültigkeitstag. Dies ist ein besetzter Punkt — gleich, welches der vier Ziele ihn hält.
/// </remarks>
public sealed record ScanReplacement
{
    /// <summary>Wie der Punkt heißt — „Grundpreis“, „Bericht zum Stichtag“.</summary>
    public required string Label { get; init; }

    /// <summary>
    /// Was dort heute steht — in Bausteinen, nicht als fertiger Satz.
    /// </summary>
    /// <remarks>
    /// Aus demselben Grund wie bei <see cref="ScanResultDto.Effect"/>: Ein hier schon
    /// formatierter Betrag entkäme der Maske „Beträge verbergen“. Zusammengesetzt wird in der
    /// Oberfläche, wo <c>AppState.Euro</c> greift.
    /// </remarks>
    public IReadOnlyList<ScanEffectPart> Current { get; init; } = [];

    /// <summary>Aus welchem Beleg es stammt, wenn einer vermerkt ist.</summary>
    public int? DocumentId { get; init; }

    /// <summary>Wie dieser Beleg heißt.</summary>
    public string? DocumentTitle { get; init; }
}

/// <summary>
/// Ein Stück des Wirkungssatzes. Genau eines der Felder ist gesetzt.
/// </summary>
public sealed record ScanEffectPart
{
    /// <summary>Unveränderlicher Text — Wörter, Trennzeichen, Daten.</summary>
    public string? Text { get; init; }

    /// <summary>Ein Geldbetrag. Wird von der Oberfläche formatiert und maskiert.</summary>
    public decimal? Money { get; init; }

    /// <summary>Eine Stückzahl.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>Ein Wertpapierkurs.</summary>
    public decimal? Price { get; init; }

    /// <summary>Mit Vorzeichen zeigen — für Veränderungen gegenüber einem früheren Stand.</summary>
    public bool Signed { get; init; }
}

/// <summary>Welche Werte übernommen werden sollen.</summary>
/// <remarks>
/// Die Oberfläche schickt zurück, was der Mensch gesehen und gegebenenfalls berichtigt hat. Leer
/// heißt: die gelesenen Werte unverändert übernehmen.
/// </remarks>
public sealed record ConfirmScanRequest
{
    public required int DocumentId { get; init; }
    public IReadOnlyDictionary<string, string>? Values { get; init; }

    /// <summary>
    /// Von Hand eingetragene Zeilenwerte einer Wiederholgruppe, nach Zeilennummer ab null.
    /// </summary>
    /// <remarks>
    /// Sie gehören mitgeschickt und nicht nur in den Schirm: bei einer Aufstellung wandern die
    /// Zeilen in Bestände, und eine Berichtigung, die nur die Anzeige beruhigt, verschwiegen
    /// beim Speichern.
    /// </remarks>
    public IReadOnlyDictionary<int, string>? RowValues { get; init; }

    /// <summary>
    /// Was zum selben Stichtag schon dasteht, darf weichen.
    /// </summary>
    /// <remarks>
    /// Gesetzt wird es nur von einem Schirm, der den Hinweis gezeigt hat
    /// (<see cref="ScanAnalysisDto.ReplacesNote"/>). Ungesetzt bleibt die Ablehnung, und das
    /// ist die sichere Richtung — siehe dort.
    /// </remarks>
    public bool Replace { get; init; }

    /// <summary>
    /// Vermerken, dass dieser Beleg den verdrängten korrigiert.
    /// </summary>
    /// <remarks>
    /// <para>Nur zusammen mit <see cref="Replace"/> sinnvoll und nur dort gesetzt, wo der Schirm
    /// die verdrängten Punkte gezeigt hat. Angelegt wird daraus eine Verknüpfung von diesem
    /// Beleg auf jeden verdrängten, mit der Rolle <c>Korrektur</c>.</para>
    /// <para><b>Nicht erraten.</b> Eine Nachberechnung steht auf dem Papier oft als „1. NB“ oder
    /// „Korrektur“ da, aber eine Regel, die daran hängt, bricht beim ersten Absender, der es
    /// anders schreibt. Den Vermerk setzt der Mensch, in dem Augenblick, in dem er ohnehin über
    /// das Verhältnis zweier Belege nachdenkt.</para>
    /// </remarks>
    public bool Corrects { get; init; }
}

/// <summary>
/// Wohin der Prüfschritt eines bereits abgelegten Belegs führt.
/// </summary>
/// <remarks>
/// Nicht jeder Prüfschritt sieht gleich aus: ein Statusreport trägt einen Wert für einen Vertrag,
/// eine Vermögensübersicht acht Werte für acht Verträge. Die Weiche steht hier und nicht an jeder
/// Fläche, die sie braucht — zwei Fassungen davon liefen auseinander, sobald eine dritte Art
/// dazukommt.
/// </remarks>
public static class ScanReview
{
    /// <param name="neu">
    /// Die Datei noch einmal durch die Texterkennung schicken statt den aufgehobenen Text zu
    /// nehmen. Für Kontoauszug und Vermögensübersicht ohne Wirkung: die haben ihre eigene
    /// Seite, und <see cref="CanReread"/> schließt beide ohnehin aus.
    /// </param>
    public static string Href(string? scanKind, int documentId, bool neu = false) => scanKind switch
    {
        AssetSheetKind.Key => AssetSheetKind.Href(documentId),
        StatementKind.Key => StatementKind.Href(documentId),

        // Auch ohne Leseabdruck: die Nachschau liest die Datei mit den Regeln von heute und
        // erkennt die Art dabei neu.
        _ => neu ? $"/scannen/{documentId}?neu=true" : $"/scannen/{documentId}",
    };

    /// <summary>
    /// Wie der Schalter heißt, der dorthin führt.
    /// </summary>
    /// <remarks>
    /// Aus derselben Hand wie der Weg. „Werte übernehmen“ über einem Kontoauszug wäre falsch —
    /// aus ihm werden Buchungen, keine Werte —, und die Oberfläche soll das nicht aus einem
    /// Kennzeichen selbst zusammenreimen müssen.
    /// </remarks>
    public static string Label(string? scanKind) => scanKind switch
    {
        StatementKind.Key => "Buchungen einlesen",

        // Ohne erkannte Art gibt es nichts zu übernehmen — wohl aber etwas zu lesen: die
        // Nachschau kann den Beleg mit den Regeln von heute erst lesbar machen.
        null or "" => "Werte lesen",

        _ => "Werte übernehmen",
    };

    /// <summary>
    /// Ob sich dieser Beleg sinnvoll <em>noch einmal</em> lesen lässt.
    /// </summary>
    /// <remarks>
    /// <para>Eine andere Frage als <see cref="Href"/>. Dort geht es um den Weg zu einem Beleg,
    /// an dem etwas offen ist; hier um den Weg zurück zu einem, an dem nichts mehr offen ist —
    /// weil eine Leseregel besser geworden ist, nachdem er übernommen wurde.</para>
    /// <para><b>Ohne erkannte Art nicht.</b> Die Nachschau könnte die Art zwar aus der Datei
    /// neu erkennen, aber sie könnte auch scheitern, und ein Schalter, der in eine Meldung
    /// führt, ist kein Weg. Im gewachsenen Bestand wären das die mit Abstand meisten Belege —
    /// Fotos, Schreiben ohne Leseregel, alles ohne Textebene.</para>
    /// <para><b>Kontoauszug und Vermögensübersicht auch nicht.</b> Aus ihnen werden nicht
    /// Werte, sondern Buchungen und Bestände, und beide haben ihren eigenen Weg mit ihrer
    /// eigenen Übernahme. „Noch einmal einlesen“ über einem abgerechneten Kontoauszug läse
    /// sich wie eine Einladung, denselben Monat zweimal zu buchen.</para>
    /// <para>Die Entscheidung steht hier und nicht an der Oberfläche: Zwei Stellen, die sie
    /// je für sich treffen, laufen auseinander, sobald eine Art dazukommt.</para>
    /// </remarks>
    public static bool CanReread(string? scanKind) => scanKind switch
    {
        null or "" => false,
        StatementKind.Key => false,
        AssetSheetKind.Key => false,
        _ => true,
    };

    /// <summary>
    /// Wohin der Prüfschritt <em>zurück</em> führt — der Weg hinaus statt hinein.
    /// </summary>
    /// <remarks>
    /// <para>Wer aus der Ablage kommt, stand nach dem Übernehmen vor „Zum Depot“ und
    /// „Nächster“. „Nächster“ heißt: <em>eine neue Datei hochladen</em> — für jemanden, der eine
    /// Reihe abgelegter Belege durchgeht, der falsche Ausgang. Der richtige ist die Stelle, von
    /// der er kam, samt der Suche, die dort stand.</para>
    /// <para><b>Nur ein Weg innerhalb dieser Anwendung.</b> <paramref name="returnTo"/> steht in
    /// der Adresszeile und kommt damit von außen. Ein <c>https://…</c>, ein mit zwei
    /// Schrägstrichen beginnender Weg — den liest der Browser als fremden Rechner — oder einer
    /// mit einem umgekehrten Schrägstrich führte aus der Anwendung heraus. Ein Knopf mit der
    /// Aufschrift „Zurück zum Beleg“ wäre dann eine Lüge. Das fällt hier heraus und nicht an
    /// jeder Fläche, die den Knopf zeichnet.</para>
    /// <para>Ein bloßer Schrägstrich zählt nicht: Das ist der Startschirm und keine Stelle, von
    /// der jemand in einen Prüfschritt gegangen wäre.</para>
    /// <para>Bleibt nichts übrig, führt der Weg zum Beleg selbst. Das ist immer richtig und nie
    /// genau — die Liste daneben steht dann ungefiltert —, aber besser als ein fehlender Knopf.
    /// Ohne Beleg gibt es keinen Ausgang; dann zeichnet die Fläche keinen.</para>
    /// </remarks>
    public static string? ExitHref(string? returnTo, int? documentId)
    {
        if (returnTo is { Length: > 1 }
            && returnTo[0] == '/'
            && returnTo[1] != '/'
            && !returnTo.Contains('\\'))
        {
            return returnTo;
        }

        return documentId is { } beleg ? $"/dokumente/{beleg}" : null;
    }

    /// <summary>
    /// Hängt den Rückweg an einen Verweis in den Prüfschritt.
    /// </summary>
    /// <remarks>
    /// <para>Das Gegenstück zu <see cref="ExitHref"/>: Dort wird der Weg gelesen, hier
    /// geschrieben.</para>
    /// <para><b>Das Trennzeichen entscheidet sich am Ziel.</b> <see cref="Href"/> hängt bei der
    /// Nachschau schon <c>?neu=true</c> an. Ein zweites Fragezeichen machte den Rückweg zum
    /// Anhängsel dieses Wertes — die Adresse sähe richtig aus, der Knopf am anderen Ende
    /// fehlte, und niemand wüsste warum.</para>
    /// <para><paramref name="returnTo"/> wird verpackt und nicht eingefügt: Es trägt selbst
    /// einen Abfrageteil („…?suche=Quartal“), und dessen Fragezeichen beendete sonst den
    /// Rückweg nach dem ersten Wort.</para>
    /// </remarks>
    public static string WithExit(string href, string returnTo)
        => $"{href}{(href.Contains('?') ? '&' : '?')}zurueck={Uri.EscapeDataString(returnTo)}";
}

/// <summary>Die Nachschau mit berichtigten Zeilen.</summary>
/// <remarks>
/// Gerechnet wird auf dem Server, auch wenn die Zahl aus dem Schirm kommt. Sonst gäbe es zwei
/// Rechenproben — eine im Browser und eine bei der Übernahme —, und die erste würde geglaubt.
/// </remarks>
public sealed record ScanReviewRequest
{
    public IReadOnlyDictionary<int, string>? RowValues { get; init; }

    /// <summary>
    /// Von Hand eingetragene Einzelwerte, nach Feldschlüssel.
    /// </summary>
    /// <remarks>
    /// Sie gehen denselben Weg wie die Zeilen: der Server liest sie mit derselben Regel und
    /// rechnet die Proben neu. Vorher berichtigte der Schirm nur seinen eigenen Merkzettel — die
    /// Anzeige blieb auf dem gelesenen Wert stehen, und über der Zeile stand trotzdem „Was hier
    /// steht, wird übernommen“. Übernommen wurde der berichtigte; zu sehen war der alte.
    /// </remarks>
    public IReadOnlyDictionary<string, string>? Values { get; init; }
}

// ── Einlieferung aus einem überwachten Ordner ───────────────────────────────────────────────

/// <summary>Wie weit eine eingelieferte Datei gekommen ist.</summary>
public enum ScanIntakeOutcome
{
    /// <summary>
    /// Bereich, Typ und Objekt stehen. Der Beleg wartet im Scaneingang nur noch darauf,
    /// dass ein Mensch ihn bestätigt.
    /// </summary>
    Assigned = 0,

    /// <summary>
    /// Etwas fehlt. Die Datei ist abgelegt und liegt im Scaneingang, bis jemand nachträgt,
    /// wozu sie gehört.
    /// </summary>
    Waiting = 1,

    /// <summary>
    /// Byte für Byte dieselbe Datei liegt schon in der Ablage. Nichts ist abgelegt worden,
    /// nichts wartet im Eingang; <see cref="ScanIntakeResultDto.DocumentId"/> nennt das
    /// vorhandene Dokument.
    /// </summary>
    /// <remarks>
    /// Kein Fehler: der überwachte Ordner bekommt dieselbe Datei mitunter zweimal, und wer im
    /// Zweifel noch einmal einliest, tut das Richtige. Der Fehler wäre, sie ein zweites Mal
    /// abzulegen — dann stünde derselbe Beleg zweimal in der Ablage, und beim nächsten Suchen
    /// wüsste niemand, welcher der gültige ist.
    /// </remarks>
    Duplicate = 2,
}

/// <summary>
/// Was aus einer Datei geworden ist, die ein überwachter Ordner hereingereicht hat.
/// </summary>
/// <remarks>
/// <para>Die Antwort auf <c>POST /api/scan/intake</c>. Sie geht an einen Dienst und nicht an
/// einen Bildschirm — deshalb steht in <see cref="Summary"/> ein fertiger Satz fürs Protokoll.
/// Beträge kommen darin nicht vor: die Einlieferung ordnet ein, sie übernimmt keine Werte.</para>
/// <para><b>Nichts hier verändert eine Vermögenszahl.</b> Ein unbeaufsichtigter Dienst kann
/// keinen Menschen ersetzen, der die gelesenen Werte neben ihrer Herkunftsseite gesehen hat —
/// die Übernahme bleibt <c>POST /api/scan/confirm</c> und damit dem Nutzer vorbehalten.</para>
/// </remarks>
public sealed record ScanIntakeResultDto
{
    public required int DocumentId { get; init; }

    /// <summary>
    /// Der Eintrag im Scaneingang, unter dem der Beleg wartet — <c>null</c> bei einer Dublette.
    /// </summary>
    /// <remarks>
    /// Eine abgewiesene Datei wartet nirgends: sie ist nicht abgelegt worden, also gibt es
    /// keinen Eintrag. Eine Null stünde hier für einen Eintrag, den es nicht gibt.
    /// </remarks>
    public int? InboxId { get; init; }

    public required string FileName { get; init; }

    /// <summary>Pfad unter dem Dokumentordner — wo die Datei nun wirklich liegt.</summary>
    public required string RelativePath { get; init; }

    /// <summary>Der Bereich, in den sie eingeordnet wurde.</summary>
    public required DocumentArea Area { get; init; }

    public required ScanIntakeOutcome Outcome { get; init; }

    public required int PageCount { get; init; }

    /// <summary>Erkannte Dokumentart, <c>null</c>, wenn keine passt.</summary>
    public string? KindKey { get; init; }
    public string? KindLabel { get; init; }

    /// <summary>Gesetzter Dokumenttyp aus der Liste des Haushalts.</summary>
    public string? TypeName { get; init; }

    /// <summary>Das verknüpfte Objekt und wie es heißt („Vertrag“, „Depot“).</summary>
    public string? TargetName { get; init; }
    public string? TargetNoun { get; init; }

    /// <summary>Was zur vollständigen Zuordnung noch fehlt — <c>null</c>, wenn nichts.</summary>
    public string? Missing { get; init; }

    /// <summary>
    /// Das Dokument, das denselben Beleg schon trägt.
    /// </summary>
    /// <remarks>
    /// Bei <see cref="ScanIntakeOutcome.Duplicate"/> ist es dieselbe Datei, und dann steht hier
    /// dasselbe wie in <see cref="DocumentId"/>. Sonst ist es ein <em>Verdacht</em>: ein Beleg,
    /// den die Ablage unter denselben Namen gelegt hätte — gleiche Art, gleicher Stichtag,
    /// gleiche Zuordnung. Der ist abgelegt worden und wartet im Eingang; es kann eine berichtigte
    /// Fassung sein, und das entscheidet kein Dienst.
    /// </remarks>
    public int? DuplicateOfDocumentId { get; init; }

    /// <summary>Eine Zeile fürs Protokoll des einliefernden Dienstes.</summary>
    public required string Summary { get; init; }
}
