namespace FinanzApp.Shared.Contracts;

public sealed record DocumentTypeDto
{
    public required int Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Der Bereich, den diese Art vorschlägt — oder keiner.</summary>
    /// <remarks>
    /// <c>null</c> heißt: Die Art sagt über den Bereich nichts. Eine Kündigung, eine Rechnung,
    /// eine Information gehören überallhin; ein Vorschlag, der meistens falsch ist, wird
    /// übersehen und übernommen. Dann wählt der Mensch.
    /// </remarks>
    public DocumentArea? Area { get; init; }
}

/// <summary>Eine Zeile der Dokumentliste.</summary>
public sealed record DocumentListItemDto
{
    public required int Id { get; init; }
    public required string Title { get; init; }
    public required string FileName { get; init; }
    public string? TypeName { get; init; }
    public required DocumentArea Area { get; init; }
    public DateOnly? DocumentDate { get; init; }

    /// <summary>Woran das Dokument hängt, für die Untertitelzeile.</summary>
    public string? LinkedLabel { get; init; }

    /// <summary>Freie Schlagworte. Sie stehen in der Zeile und greifen in der Suche.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>In welchem selbst angelegten Ordner der Beleg liegt. Leer: im Bereich selbst.</summary>
    public int? FolderId { get; init; }

    /// <summary>Wer es sehen darf. Die Zeile trägt ein Zeichen, wenn es privat ist.</summary>
    public DocumentSharing Sharing { get; init; } = DocumentSharing.Household;

    /// <summary>
    /// Ob die Datei am hinterlegten Pfad liegt. Fehlt sie, bleibt die Zeile stehen und wird
    /// markiert — ausblenden wäre der schlechteste aller Auswege.
    /// </summary>
    public required bool FileExists { get; init; }
}

public sealed record DocumentPageDto
{
    /// <summary>
    /// Der Name des Objekts, auf das gefiltert wurde — sonst <c>null</c>.
    /// </summary>
    /// <remarks>
    /// Wie bei der Buchungsliste: Der Name kommt mit derselben Antwort wie die Liste und
    /// nicht aus einem zweiten Abruf. Ein Filter, der „Objekt 7“ anzeigt, ist für den Leser
    /// keiner; und zwei Abrufe könnten auseinanderlaufen.
    /// </remarks>
    public string? PropertyName { get; init; }

    public required IReadOnlyList<DocumentListItemDto> Items { get; init; }

    /// <summary>Die Ordner auf der Ebene, die gerade offen ist.</summary>
    /// <remarks>
    /// Mit derselben Antwort wie die Liste und nicht aus einem zweiten Abruf — wie beim
    /// Objektnamen daneben und aus demselben Grund: Zwei Abrufe könnten auseinanderlaufen,
    /// und dann stünde ein Ordner da, dessen Belege die Liste nicht zeigt.
    /// </remarks>
    public IReadOnlyList<DocumentFolderDto> Folders { get; init; } = [];

    /// <summary>Der Weg vom Bereich bis zum offenen Ordner — der äußerste zuerst.</summary>
    /// <remarks>
    /// Ohne ihn wüsste niemand, wo er steht. Eine Ablage ohne Weg zurück ist eine Falle:
    /// Man kommt hinein und findet nur über den Bereich wieder heraus.
    /// </remarks>
    public IReadOnlyList<DocumentFolderDto> FolderPath { get; init; } = [];

    /// <summary>
    /// Wie viele Belege dieser Ausschnitt zeigt.
    /// </summary>
    /// <remarks>
    /// <para>Neben <see cref="TotalCount"/> und nicht an seiner Stelle: Jener zählt den ganzen
    /// Bestand und muss das auch, denn die Zahl neben „ohne Objekt" sagt, wie viel in der
    /// <em>ganzen</em> Ablage noch unverknüpft ist — ließe sie der Objektfilter mitschrumpfen,
    /// stünde dort beim gefilterten Blick eine Null.</para>
    /// <para>Der Fuß der Liste braucht aber die andere Zahl. Die Bestandszahl unter einem Fach
    /// mit einem einzigen Beleg liest sich als Aussage über das, was man sieht — und ist dann
    /// falsch.</para>
    /// </remarks>
    public int FilteredCount { get; init; }

    public required int TotalCount { get; init; }
    public required int MissingFileCount { get; init; }

    /// <summary>
    /// Wie viele Dokumente noch keinen gelesenen Text haben.
    /// </summary>
    /// <remarks>
    /// Alles, was vor der Suche nach Text abgelegt wurde. Die Zahl steht am Fuß der Liste und
    /// hängt an einem Knopf: Ein Nachlauf ohne Auslöser wäre eine Funktion, die niemand findet.
    /// </remarks>
    public int WithoutTextCount { get; init; }

    /// <summary>
    /// Wie viele Dokumente an keinem Objekt hängen.
    /// </summary>
    /// <remarks>
    /// Abgelegt, aber noch nicht eingeordnet. Die Zahl ist kein Mangel — manche Post hängt an
    /// nichts und wird es nie —, sondern die Liste der Belege, bei denen noch etwas offen sein
    /// <em>könnte</em>. Ohne sie verschwänden sie zwischen den anderen, und genau das war der
    /// Grund, warum früher niemand ohne Objekt ablegen durfte.
    /// </remarks>
    public int WithoutLinkCount { get; init; }

    /// <summary>
    /// Wie viele Dokumente keine Art tragen.
    /// </summary>
    /// <remarks>
    /// <para>Eigene Zahl neben <see cref="WithoutLinkCount"/>, weil es zwei verschiedene
    /// Lücken sind: Ein Beleg kann an einem Objekt hängen und trotzdem keine Art haben, und
    /// umgekehrt. Zusammengezählt wäre keine der beiden mehr zu sehen.</para>
    /// <para>Anders als die Objektlücke ist diese fast immer zu schließen: Die Art sagt, was
    /// für ein Blatt es ist, und das weiß man am Beleg. Hängt an ihr doch der Bereich — und
    /// damit, wo die Datei liegt —, ist sie die Angabe, die am meisten nach sich zieht.</para>
    /// </remarks>
    public int WithoutTypeCount { get; init; }
}

public sealed record DocumentDetailDto
{
    public required int Id { get; init; }
    public required string Title { get; init; }
    public required string FileName { get; init; }
    public required string RelativePath { get; init; }

    /// <summary>
    /// Wohin die Vorlage dieser Belegart den Beleg legen würde — falls woandershin.
    /// </summary>
    /// <remarks>
    /// Steht im Vertrag und nicht erst im Knopf, damit der Schirm das Ziel <em>nennen</em>
    /// kann, bevor jemand drückt. Ein Knopf, der eine Datei bewegt, ohne vorher zu sagen
    /// wohin, ist eine Zusage ins Blaue — und gerade beim Verschieben möchte man vorher
    /// wissen, ob man es wirklich will.
    ///
    /// <c>null</c> ist der Normalfall: Der Beleg liegt da, wo seine Art ihn haben will.
    /// </remarks>
    public string? RefileTarget { get; init; }

    /// <summary>In welchem selbst angelegten Fach der Beleg liegt. <c>null</c>: im Bereich selbst.</summary>
    public int? FolderId { get; init; }

    /// <summary>
    /// Der Weg zu diesem Fach, von außen nach innen — ohne den Bereich.
    /// </summary>
    /// <remarks>
    /// Steht im Vertrag und wird nicht am Schirm zusammengesucht: Sonst müsste jede Maske, die
    /// den Beleg zeigt, die ganze Ordnerliste des Bereichs holen, nur um drei Wörter zu
    /// schreiben. Leer heißt: Der Beleg liegt unmittelbar im Bereich.
    /// </remarks>
    public IReadOnlyList<string> FolderPath { get; init; } = [];

    public string? Extension { get; init; }
    public int? DocumentTypeId { get; init; }
    public string? TypeName { get; init; }
    public required DocumentArea Area { get; init; }
    public string? Description { get; init; }
    public DateOnly? DocumentDate { get; init; }
    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidUntil { get; init; }
    public required DocumentStatus Status { get; init; }
    public required IReadOnlyList<string> Tags { get; init; }

    /// <summary>Wer es sehen darf — Haushalt oder nur der Eigentümer.</summary>
    public DocumentSharing Sharing { get; init; } = DocumentSharing.Household;

    public required bool FileExists { get; init; }
    public required IReadOnlyList<DocumentLinkDto> Links { get; init; }

    /// <summary>
    /// Objekte, deren Nummer im Text dieses Belegs steht und die noch nicht daran hängen.
    /// </summary>
    /// <remarks>
    /// <para>Ein Vorschlag, keine Zuordnung — gedrückt wird von Hand. Die Nummer, an der er
    /// hängt, steht an <see cref="LinkSuggestionDto.MatchedNumber"/> und gehört an den Schirm:
    /// Ein Vorschlag ohne seinen Grund wäre eine Behauptung, die sich nicht nachsehen lässt.</para>
    /// <para>Leer ist der Normalfall. Ein Beleg ohne gelesenen Text kann gar nichts tragen, und
    /// ein längst verknüpfter trägt nichts Neues.</para>
    /// </remarks>
    public IReadOnlyList<LinkSuggestionDto> LinkSuggestions { get; init; } = [];

    /// <summary>
    /// Gelesene Werte, die noch niemand übernommen hat.
    /// </summary>
    /// <remarks>
    /// <para>Ein Beleg kann eingelesen, abgelegt und verknüpft sein, ohne dass je ein Wert in
    /// seinem Objekt gelandet ist — wer ihn im Scaneingang <em>wegräumt</em>, tut genau das. Von
    /// außen sah so ein Beleg danach aus wie ein übernommener; dreizehn Statusreporte eines
    /// Vertrags standen so da, und am Vertrag stand eine Null.</para>
    /// <para>Null heißt: nichts offen. Das ist auch der Normalfall für alles, was gar keine
    /// gelesenen Werte trägt — ein Foto, ein Schreiben ohne Leseregel.</para>
    /// </remarks>
    public int UnconfirmedValues { get; init; }

    /// <summary>Wohin der Prüfschritt führt, an dem sie sich übernehmen lassen.</summary>
    public string? ValuesHref { get; init; }

    /// <summary>
    /// Wohin es geht, um diesen Beleg mit den heutigen Regeln noch einmal zu lesen.
    /// </summary>
    /// <remarks>
    /// <para>Gesetzt nur, wo nichts mehr offen ist und die Art feststeht — sonst steht hier
    /// <c>null</c>. Wo etwas offen ist, führt <see cref="ValuesHref"/> längst zur selben
    /// Fläche, und zwei Schalter für denselben Weg sind einer zu viel.</para>
    /// <para>Wozu überhaupt: Eine Leseregel wird besser, der Beleg, der sie bräuchte, ist aber
    /// längst übernommen. Ohne diesen Weg bliebe er für immer so gelesen, wie er an dem Tag
    /// gelesen wurde, an dem er hereinkam.</para>
    /// </remarks>
    public string? RereadHref { get; init; }

    /// <summary>
    /// Die Zeile, in der dieses Schreiben etwas verlangt.
    /// </summary>
    /// <remarks>
    /// Drei Zustände, wie am Beleg selbst: <c>null</c> heißt, niemand hat ihn daraufhin
    /// durchgesehen; leer heißt, durchgesehen und nichts gefunden; ein Satz ist die Fundstelle
    /// — wörtlich aus dem Beleg und nicht zusammengefasst, damit sich in zwei Sekunden prüfen
    /// lässt, ob richtig gelesen wurde.
    /// </remarks>
    public string? ActionLine { get; init; }

    /// <summary>Die Frist aus dieser Zeile, wenn sie eine nennt.</summary>
    public DateOnly? ActionDueDate { get; init; }

    /// <summary>
    /// Ob diese Frist gerechnet ist statt abgelesen.
    /// </summary>
    /// <remarks>
    /// „Innerhalb von 14 Tagen“ setzt eine Frist, nennt aber keinen Tag; der Tag entsteht erst
    /// aus dem Datum des Belegs. Wer ihn angezeigt bekommt, soll das wissen — am Papier steht
    /// er nicht, und eine Spanne beginnt im Zweifel beim Zugang und nicht beim Ausstellen.
    /// </remarks>
    public bool ActionDueComputed { get; init; }

    /// <summary>
    /// Ob die Zeile vom Sprachmodell stammt und nicht von einer Leseregel.
    /// </summary>
    /// <remarks>
    /// Die Zeile ist in beiden Fällen gleich geprüft — sie kommt wörtlich aus dem Beleg.
    /// Schwächer ist nur der Grund, sie für eine Forderung zu halten, und wer sie liest, soll
    /// das wissen.
    /// </remarks>
    public bool ActionFromModel { get; init; }

    /// <summary>Welches Modell den Beleg durchgesehen hat, falls eines.</summary>
    public string? ActionModel { get; init; }

    /// <summary>Wann es das tat.</summary>
    public DateTime? ActionCheckedAt { get; init; }
}

public sealed record DocumentLinkDto
{
    public required int Id { get; init; }
    public required LinkTargetType TargetType { get; init; }
    public required int TargetId { get; init; }

    /// <summary>Was die Verknüpfung bedeutet. <c>Plain</c> heißt: nichts Näheres.</summary>
    public DocumentLinkRole Role { get; init; }

    /// <summary>Name des verknüpften Objekts.</summary>
    public required string Label { get; init; }

    /// <summary>Art des Objekts im Klartext, etwa „Versicherung“.</summary>
    public required string TargetLabel { get; init; }
}

/// <summary>
/// Ergebnis der Dokumentsuche. Sie trifft ausdrücklich <em>auch Objekte</em> — wer „hausrat“ sucht,
/// meint meist den Vertrag und nicht nur den Dateinamen.
/// </summary>
public sealed record DocumentSearchResultDto
{
    public required IReadOnlyList<DocumentListItemDto> Documents { get; init; }
    public required IReadOnlyList<ObjectHitDto> Objects { get; init; }
}

public sealed record ObjectHitDto
{
    public required LinkTargetType TargetType { get; init; }
    public required int TargetId { get; init; }
    public required string Label { get; init; }
    public required string Subtitle { get; init; }

    /// <summary>Art des Objekts im Klartext, für die Kennzeichnung des Treffers.</summary>
    public required string TargetLabel { get; init; }
}

/// <summary>
/// Ein Objekt, dessen Nummer auf dem Beleg steht.
/// </summary>
/// <remarks>
/// <para>Wie <see cref="ObjectHitDto"/>, aber mit der Nummer statt des Untertitels: Am Beleg
/// ist der <em>Grund</em> die wichtigere Angabe. Wer „Haftpflicht · Allianz" liest, weiß nicht,
/// warum ausgerechnet diese vorgeschlagen wird; wer die Nummer liest, sieht sie auf dem Papier
/// vor sich wieder.</para>
/// <para>Kein gemeinsamer Grundtyp mit dem Suchtreffer: Ein Treffer entsteht, weil jemand
/// getippt hat, ein Vorschlag, weil die Anwendung gelesen hat. Ein gemeinsamer Typ zwänge die
/// nächste Erweiterung des einen in den anderen.</para>
/// </remarks>
public sealed record LinkSuggestionDto
{
    public required LinkTargetType TargetType { get; init; }
    public required int TargetId { get; init; }
    public required string Label { get; init; }
    public required string TargetLabel { get; init; }

    /// <summary>Die Nummer, die den Vorschlag trägt — so, wie sie am Objekt gepflegt ist.</summary>
    /// <remarks>
    /// Nicht die Schreibweise aus dem Beleg. Dort steht sie gruppiert und manchmal über zwei
    /// Zeilen; die gepflegte Form ist die, gegen die jemand sie vergleichen kann.
    /// </remarks>
    public required string MatchedNumber { get; init; }
}

/// <summary>
/// Ein abgelegter Beleg, der ein Objekt bei seiner Nummer nennt, samt den Objekten.
/// </summary>
/// <remarks>
/// Für die Nacharbeit über viele Belege. Die Vorschläge stehen als Liste darin und nicht
/// als ein einzelner: Ein Beleg kann mehrere Objekte nennen — eine Vermögensübersicht nennt
/// jede Police —, und sich für eines zu entscheiden hieße raten.
/// </remarks>
public sealed record DocumentSuggestionDto
{
    public required int DocumentId { get; init; }
    public required string Title { get; init; }

    /// <summary>Das Datum auf dem Beleg. <c>null</c>: Der Beleg trägt keines.</summary>
    public DateOnly? DocumentDate { get; init; }

    public required IReadOnlyList<LinkSuggestionDto> Suggestions { get; init; }
}

/// <summary>Eine Art und wie oft sie beim Nachtragen käme.</summary>
/// <remarks>
/// Die Aufstellung steht vor dem Knopf und nicht hinter ihm. Eine Gesamtzahl sagt den Umfang,
/// aber nicht, ob der Vorschlag taugt; wie oft welche Art käme, sagt beides — und wer dann
/// nicht drückt, hat gute Gründe gehabt.
/// </remarks>
public sealed record TypeTallyDto
{
    public required string TypeName { get; init; }
    public required int Count { get; init; }
}

/// <summary>
/// Ein Beleg, dessen Papier in einen anderen Bereich zeigt als den, in dem er liegt.
/// </summary>
/// <remarks>
/// Der Streitfall. Er kommt nicht in den Sammellauf, weil dort eine getroffene Einordnung
/// durch eine geratene ersetzt würde — am eigenen Bestand war unter einem Dutzend solcher
/// Zeilen eine nachweislich falsch. Die Trefferwörter stehen dabei: Wer „Versicherungsschein“
/// als Grund liest, erkennt sein Papier wieder; wer nur „Versicherung“ als Ziel liest, nicht.
/// </remarks>
public sealed record AreaConflictDto
{
    public required int DocumentId { get; init; }
    public required string Title { get; init; }

    /// <summary>Das Datum auf dem Beleg. <c>null</c>: Der Beleg trägt keines.</summary>
    public DateOnly? DocumentDate { get; init; }

    public required DocumentArea CurrentArea { get; init; }
    public required DocumentArea SuggestedArea { get; init; }
    public required string TypeName { get; init; }

    /// <summary>Die Wörter, die den Vorschlag tragen — höchstens drei.</summary>
    public required IReadOnlyList<string> Hits { get; init; }
}

/// <summary>Was ein Lauf eingetragen hat.</summary>
public sealed record TypeSuggestionResultDto
{
    public required int Applied { get; init; }
}

/// <summary>Die Nacharbeit an der Art: was ohne Rückfrage ginge, und was nicht.</summary>
public sealed record TypeSuggestionsDto
{
    /// <summary>Wie viele Belege der Sammellauf einträgt.</summary>
    public required int Ready { get; init; }

    /// <summary>
    /// Wie viele davon dabei den Bereich wechseln — und mit ihm den Ordner auf der Platte.
    /// </summary>
    /// <remarks>
    /// Eine eigene Zahl, weil es eine andere Handlung ist. Eine fehlende Art einzutragen nimmt
    /// nichts weg; einen Beleg aus „Sonstiges“ herauszuholen verschiebt seine Datei, und wer
    /// im Dateimanager danach sucht, findet sie woanders. Das gehört vor den Klick.
    /// </remarks>
    public required int Moves { get; init; }

    public required IReadOnlyList<TypeTallyDto> Tally { get; init; }
    public required IReadOnlyList<AreaConflictDto> Conflicts { get; init; }
}

public sealed record UpdateDocumentRequest
{
    public required string Title { get; init; }
    public int? DocumentTypeId { get; init; }
    public required DocumentArea Area { get; init; }
    public string? Description { get; init; }
    public DateOnly? DocumentDate { get; init; }
    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidUntil { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
}

/// <summary>Korrigiert den hinterlegten Pfad eines Dokuments, dessen Datei verschoben wurde.</summary>
public sealed record FixDocumentPathRequest
{
    public required string RelativePath { get; init; }
}

public sealed record CreateDocumentLinkRequest
{
    public required LinkTargetType TargetType { get; init; }
    public required int TargetId { get; init; }
}

/// <summary>Stapelvergabe: ein Objekt für mehrere Belege auf einmal.</summary>
/// <remarks>
/// <para>Die Nacharbeit an einem gewachsenen Bestand geht sonst nicht auf. Siebzig Belege,
/// die alle an dasselbe Haus gehören, wären siebzig Mal öffnen, suchen, anhängen, zurück —
/// und an einem Abend schafft das niemand.</para>
/// <para><b>Nicht zu verwechseln mit der Vorschlagsliste.</b> Dort rät die Anwendung das Ziel
/// aus einer Nummer im Text, und deshalb steht dort bewusst kein Sammelknopf: Was die Maschine
/// errät, darf sie nicht hundertfach auf einmal festschreiben. Hier nennt der Mensch das Ziel
/// und hat die Zeilen, die er gewählt hat, vor sich. Das ist eine andere Sache.</para>
/// </remarks>
public sealed record BatchLinkDocumentsRequest
{
    public required IReadOnlyList<int> DocumentIds { get; init; }

    public required LinkTargetType TargetType { get; init; }

    public required int TargetId { get; init; }
}

/// <summary>Stapelvergabe: eine Art für mehrere Belege auf einmal.</summary>
/// <remarks>
/// <para>Die drei anderen Stapelwege gab es längst — Objekt, Ordner, Datum —, dieser fehlte.
/// Ohne ihn ist jeder Beleg ohne Art ein eigener Vorgang: Liste öffnen, Angaben ändern,
/// Reiter wählen, übernehmen, zurück. Bei dreistelligen Mengen hält das niemand durch.</para>
/// <para>Die Art wird <em>gesetzt</em> und nicht nachgetragen: Wer Belege ankreuzt und eine
/// Art wählt, meint sie für alle. Wie viele vorher eine andere trugen, nennt die Meldung —
/// das ist die Folge, und sie gehört hinterher gesagt, weil niemand sie vorher weiß.</para>
/// </remarks>
public sealed record BatchTypeDocumentsRequest
{
    public required IReadOnlyList<int> DocumentIds { get; init; }

    /// <summary>Die Art, die alle gewählten Belege bekommen.</summary>
    public required int DocumentTypeId { get; init; }
}

/// <summary>Stapelvergabe: ein Ordner für mehrere Belege auf einmal.</summary>
public sealed record BatchFolderDocumentsRequest
{
    public required IReadOnlyList<int> DocumentIds { get; init; }

    /// <summary>In welchen Ordner — oder <c>null</c> zurück in den Bereich selbst.</summary>
    public int? FolderId { get; init; }
}

/// <summary>Stapel: mehrere Belegeinträge auf einmal wegwerfen.</summary>
/// <remarks>
/// <para>Es gibt Sorten von Belegen, die in dieser Anwendung nichts beitragen. Kontoauszüge
/// etwa stehen längst als Buchungen da; als Blatt daneben sind sie nur eine Zeile mehr in
/// einer Liste, die ohnehin zu lang ist. Einzeln wären das Dutzende Male öffnen,
/// scharfstellen, bestätigen, zurück — und dann ist der Abend vorbei.</para>
/// <para><b>Die Datei bleibt liegen</b>, genau wie beim einzelnen Löschen. Ein Stapellauf,
/// der auch Dateien wegräumte, wäre der einzige Griff dieser Anwendung, den niemand mehr
/// zurücknehmen kann — und der erste, bei dem ein Fehlgriff hundertfach zählt.</para>
/// </remarks>
public sealed record BatchDeleteDocumentsRequest
{
    public required IReadOnlyList<int> DocumentIds { get; init; }
}

/// <summary>Welche Belege ihr Datum aus dem Dateinamen nachgetragen bekommen sollen.</summary>
/// <remarks>
/// Ein eigener Vertrag und keine Erweiterung des Löschstapels: Beide nennen nur Nummern, aber
/// der eine wirft weg und der andere trägt nach. Ein gemeinsamer Rumpf mit einem Schalter
/// hätte jeden Aufrufer zwingen müssen, die unbenutzte Hälfte zu setzen.
/// </remarks>
public sealed record BatchDateFromFileNameRequest
{
    public required IReadOnlyList<int> DocumentIds { get; init; }

    /// <summary>
    /// Auch Belege anfassen, deren Datum nicht mehr auf dem Einlesetag steht.
    /// </summary>
    /// <remarks>
    /// <para>Ohne diesen Schalter bleibt jedes gelesene oder von Hand gesetzte Datum stehen.
    /// Das ist die Schranke, die einen Fehlgriff in der Liste zurücknehmbar hält, und sie ist
    /// die Voreinstellung.</para>
    /// <para>Er gehört dahin, wo jemand <em>gemessen</em> hat, dass der Dateiname denselben
    /// Tag nennt wie das Blatt — und wo er trotzdem beide Felder auf eine Bedeutung bringen
    /// will. Ohne diese Messung schreibt er eine Herleitung über eine Ablesung.</para>
    /// </remarks>
    public bool Overwrite { get; init; }
}

/// <summary>Was die Stapelvergabe getan hat — und was sie liegen ließ.</summary>
/// <remarks>
/// Beide Zahlen stehen da, nicht nur die erste. Wer zwanzig Zeilen wählt und hinterher nur
/// „18 abgelegt“ liest, weiß nicht, dass zwei fehlen, und sucht sie nie wieder. Die Meldung
/// nennt deshalb auch den Grund — er ist das einzige, woran sich etwas ändern lässt.
/// </remarks>
/// <summary>
/// Welche Belege das Sprachmodell datieren soll.
/// </summary>
/// <remarks>
/// <b>Eine Scheibe, nicht der Bestand.</b> Der Aufrufer schneidet selbst zu und ruft
/// mehrfach. Ein Durchgang über hundert Belege stünde Minuten offen und liefe in die
/// Zeitgrenze des Browsers — und dann stünde dort ein Fehler, obwohl alles geklappt hat.
/// </remarks>
public sealed record BatchModelDateRequest
{
    public required IReadOnlyList<int> DocumentIds { get; init; }
}

/// <summary>
/// Was ein Durchgang des Sprachmodells ergeben hat.
/// </summary>
/// <remarks>
/// Vier Zahlen und nicht zwei: „übersprungen" fasste sonst drei verschiedene Gründe
/// zusammen, von denen einer — <see cref="WithoutText"/> — der einzige ist, bei dem
/// überhaupt noch etwas zu tun bleibt.
/// </remarks>
public sealed record ModelDateResultDto
{
    /// <summary>Wie viele ein Datum vom Blatt bekommen haben.</summary>
    public required int Changed { get; init; }

    /// <summary>Wie viele gelesen wurden, ohne dass ein Ausstellungsdatum darauf stand.</summary>
    public required int Silent { get; init; }

    /// <summary>Wie viele keinen Text haben — nicht gelesen und nicht hinausgeschickt.</summary>
    public required int WithoutText { get; init; }

    /// <summary>Wie viele nicht mehr auf dem Einlesetag standen und darum stehen blieben.</summary>
    public required int AlreadyDated { get; init; }
}

public sealed record BatchDocumentResultDto
{
    /// <summary>Wie viele Belege das Ziel bekommen haben.</summary>
    public required int Changed { get; init; }

    /// <summary>Wie viele unberührt blieben.</summary>
    public required int Skipped { get; init; }

    /// <summary>Der Satz für die Meldung, z. B. „68 × Haus · 2 hingen schon daran“.</summary>
    public required string Message { get; init; }
}

/// <summary>Antwort nach dem Hochladen einer Datei.</summary>
public sealed record DocumentUploadResultDto
{
    public required int DocumentId { get; init; }
    public required string RelativePath { get; init; }
}

/// <summary>Die gewünschte Freigabe eines Dokuments.</summary>
public sealed record DocumentSharingRequest
{
    public required DocumentSharing Sharing { get; init; }
}

/// <summary>Wie viele Dokumente beim Nachlauf einen Text bekommen haben.</summary>
public sealed record BackfillResultDto
{
    public required int Gelesen { get; init; }
}

/// <summary>
/// Was ein neuer Erkennungslauf an einem Beleg ergeben hat.
/// </summary>
/// <remarks>
/// <para>Beide Zeichenzahlen stehen da, nicht nur die neue: Ob ein Lauf etwas gebracht hat,
/// sieht man erst am Vergleich. Ein Blatt, das verdreht gelesen wurde, trug vorher auch Text —
/// nur falschen, und ungefähr gleich viel.</para>
/// <para><c>Uebernommen</c> ist nicht dasselbe wie „gelaufen“. Der neue Fang ersetzt den alten
/// nur, wenn überhaupt etwas herauskam; sonst bleibt der alte stehen und der Lauf hat nichts
/// verändert. Ohne diese Unterscheidung sähe ein Fehlschlag aus wie ein Erfolg mit leerem
/// Ergebnis — und der alte Text wäre weg.</para>
/// </remarks>
public sealed record TextRereadResultDto
{
    /// <summary>Ob der neue Fang den alten Text ersetzt hat.</summary>
    public required bool Uebernommen { get; init; }

    /// <summary>Zeichen, die vorher am Beleg standen.</summary>
    public required int ZeichenVorher { get; init; }

    /// <summary>Zeichen nach dem Lauf — bei <c>Uebernommen = false</c> dieselben wie vorher.</summary>
    public required int ZeichenNachher { get; init; }

    /// <summary>
    /// Woher der Text jetzt stammt — <c>null</c>, wo noch nie einer gelesen wurde.
    /// </summary>
    /// <remarks>
    /// Nicht <c>TextSource.PdfTextLayer</c> als Ersatz für „unbekannt“: Die ist der Wert
    /// null im Zahlenraum, und ein Beleg, den nie jemand gelesen hat, sähe damit aus wie
    /// einer mit einer sauberen Textebene.
    /// </remarks>
    public required TextSource? Quelle { get; init; }
}

/// <summary>
/// Was das Durchsehen durch das Sprachmodell ergeben hat.
/// </summary>
/// <remarks>
/// <c>Offen</c> steht dabei, weil in Schüben gearbeitet wird: Jeder Beleg kostet das Modell
/// ein bis zwei Sekunden, und eine Anfrage, die Minuten braucht, bricht unterwegs ab. Die Zahl
/// sagt, ob sich ein zweiter Druck lohnt.
/// </remarks>
public sealed record ActionScanResultDto
{
    /// <summary>Ob überhaupt ein Modell eingerichtet ist.</summary>
    public required bool Verfuegbar { get; init; }

    /// <summary>Belege, die das Modell in diesem Schub angesehen hat.</summary>
    public required int Durchgesehen { get; init; }

    /// <summary>Davon solche, die etwas verlangen.</summary>
    public required int Gefunden { get; init; }

    /// <summary>
    /// Belege, bei denen das Modell nicht antwortete.
    /// </summary>
    /// <remarks>
    /// Sie bleiben offen und kommen wieder dran. Steht hier null und <see cref="Durchgesehen"/>
    /// auch, dann war kein Beleg vorzulegen; steht hier die ganze Zahl des Schubs, antwortet
    /// das Modell gar nicht — und ohne diese Angabe sähe beides gleich aus.
    /// </remarks>
    public int Gescheitert { get; init; }

    /// <summary>Welches Modell gefragt wurde.</summary>
    public string? Modell { get; init; }

    /// <summary>Belege, die danach noch keiner angesehen hat.</summary>
    public required int Offen { get; init; }
}

/// <summary>
/// Was das Nachziehen am Bestand geändert hat.
/// </summary>
/// <remarks>
/// Drei Zahlen und nicht eine, weil drei verschiedene Dinge geschehen sind und der Nutzer
/// wissen soll, welches davon seinen Bestand angefasst hat. <c>Umbenannt</c> ist die einzige,
/// die Dateien auf der Platte bewegt.
/// </remarks>
public sealed record BackfillDatesAndNamesResultDto
{
    /// <summary>Belege, deren Name nachträglich als von der Anwendung vergeben gilt.</summary>
    public required int Gekennzeichnet { get; init; }

    /// <summary>Belege, die das Datum vom Blatt statt den Tag ihrer Ablage tragen.</summary>
    public required int Datiert { get; init; }

    /// <summary>Belege, deren Datei einen neuen Namen bekommen hat.</summary>
    public required int Umbenannt { get; init; }

    /// <summary>Belege, die etwas verlangen, ohne dass es bisher jemand wusste.</summary>
    public int Gefordert { get; init; }

    /// <summary>Ob überhaupt etwas geschehen ist.</summary>
    public bool Nichts => Gekennzeichnet == 0 && Datiert == 0 && Umbenannt == 0 && Gefordert == 0;
}

/// <summary>
/// Was Claude von einem Blatt gelesen hat — ein <em>Vorschlag</em>, kein Befund.
/// </summary>
/// <remarks>
/// <para>Nichts davon ist gespeichert. Der Posteingang zeigt die Felder ausgefüllt an, und
/// abgelegt wird, was bestätigt wird. Ein Modell erfindet Beträge und Daten überzeugend, und
/// ein erfundener Betrag in der Ablage sieht aus wie ein gelesener.</para>
/// <para><see cref="Text"/> ist der eigentliche Gewinn: Für ein abfotografiertes Blatt gibt
/// es im Container keine Texterkennung, und ohne Text greift keine Leseregel und keine Suche.
/// </para>
/// </remarks>
public sealed record DocumentReadingDto
{
    public required int DocumentId { get; init; }

    /// <summary>Der gelesene Text des Blattes.</summary>
    public required string Text { get; init; }

    /// <summary>
    /// Ob dieser Text auch abgelegt wurde.
    /// </summary>
    /// <remarks>
    /// Falsch heisst: Der Beleg hatte schon einen Text, und der bleibt stehen. Die Maske
    /// sagt das, damit niemand glaubt, die Suche finde den Beleg jetzt unter neuen Worten.
    /// </remarks>
    public required bool TextStored { get; init; }

    public DateOnly? DocumentDate { get; init; }
    public decimal? Amount { get; init; }
    public DateOnly? DueDate { get; init; }
    public string? Sender { get; init; }
    public string? Number { get; init; }
    public string? Kind { get; init; }
    public string? Title { get; init; }

    /// <summary>Welches Modell geantwortet hat.</summary>
    public required string Model { get; init; }
}

/// <summary>
/// Ein Wert, der zu einem Beleg gehört — gelesen oder eingetragen.
/// </summary>
public sealed record DocumentFieldDto
{
    /// <summary>Der Schlüssel in der Ablage. Zum Löschen, nicht zum Anzeigen.</summary>
    public required string Key { get; init; }

    /// <summary>Wie das Feld heißt.</summary>
    public required string Label { get; init; }

    /// <summary>Was darin steht.</summary>
    public required string Value { get; init; }

    /// <summary>
    /// Ob ein Mensch ihn eingetragen hat.
    /// </summary>
    /// <remarks>
    /// Gehört an die Anzeige. Eine getippte Zahl neben einer gelesenen zu zeigen, ohne zu
    /// sagen welche welche ist, macht aus zwei Angaben eine — und wer später eine Abweichung
    /// sucht, sucht am falschen Ende.
    /// </remarks>
    public required bool ByHand { get; init; }

    /// <summary>Auf welcher Seite der Wert stand, wenn ihn eine Regel las.</summary>
    public int? Page { get; init; }
}

/// <summary>Ein Paar, das ein Mensch zu einem Beleg dazuschreibt.</summary>
/// <remarks>
/// Derselbe Name ein zweites Mal berichtigt das Paar, statt ein zweites danebenzustellen.
/// </remarks>
public sealed record AddDocumentFieldRequest
{
    /// <summary>Wie das Feld heißen soll.</summary>
    public required string Name { get; init; }

    /// <summary>Was darin stehen soll.</summary>
    public required string Value { get; init; }
}

/// <summary>Welches eingetragene Paar wieder weg soll.</summary>
/// <remarks>
/// Der Schlüssel steht im Rumpf und nicht in der Adresse. Er trägt den Namen mit, den ein
/// Mensch getippt hat — und was der lautet, entscheidet dieser Quelltext nicht. Adressen
/// landen in Protokollen, Rümpfe nicht.
/// </remarks>
public sealed record RemoveDocumentFieldRequest
{
    public required string Key { get; init; }
}

/// <summary>Ob ein Lesedienst eingerichtet ist.</summary>
/// <remarks>
/// Die Maske fragt das, bevor sie den Knopf zeigt. Ein Knopf, der sicher scheitert, ist
/// schlimmer als keiner: Er verspricht etwas, was nicht eingerichtet ist.
/// </remarks>
public sealed record DocumentReaderStateDto
{
    public required bool Available { get; init; }

    /// <summary>Welches Modell antwortet — für den Hinweis am Knopf.</summary>
    public required string Model { get; init; }

    /// <summary>
    /// Ob der Beleg dabei auf diesem Rechner bleibt.
    /// </summary>
    /// <remarks>
    /// Kommt vom Leser und nicht aus einer Annahme der Maske. Die Warnung „hier verlässt ein
    /// Blatt das Haus" ist nur richtig, solange sie stimmt; stünde sie fest in der Maske,
    /// bliebe sie beim lokalen Leser stehen und wäre dann eine Unwahrheit — und zwar eine,
    /// die vom Knopf abhält.
    /// </remarks>
    public required bool Local { get; init; }
}

/// <summary>Ein Ordner der Ablage, wie ihn der Schirm zeigt.</summary>
public sealed record DocumentFolderDto
{
    public required int Id { get; init; }
    public required DocumentArea Area { get; init; }
    public int? ParentId { get; init; }
    public required string Name { get; init; }

    /// <summary>Wie viele Belege unmittelbar darin liegen — ohne die der Unterordner.</summary>
    /// <remarks>
    /// Ohne die Zahl sähe ein voller Ordner aus wie ein leerer, und niemand wüsste vor dem
    /// Hineingehen, ob sich das lohnt. Unmittelbar und nicht gesamt, weil sonst ein Ordner,
    /// der selbst nichts enthält, eine Zahl trüge und beim Öffnen leer wäre.
    /// </remarks>
    public required int DocumentCount { get; init; }

    /// <summary>Ob Unterordner darin stehen. Daran hängt, ob er sich löschen lässt.</summary>
    public required bool HasChildren { get; init; }
}

public sealed record CreateDocumentFolderRequest
{
    public required DocumentArea Area { get; init; }
    public int? ParentId { get; init; }
    public required string Name { get; init; }
}

public sealed record RenameDocumentFolderRequest
{
    public required string Name { get; init; }
}

public sealed record MoveDocumentFolderRequest
{
    /// <summary>Der neue Ordner darüber — oder <c>null</c> für die oberste Ebene des Bereichs.</summary>
    public int? ParentId { get; init; }
}

public sealed record SetDocumentFolderRequest
{
    /// <summary>In welchen Ordner das Dokument kommt — oder <c>null</c> für den Bereich selbst.</summary>
    public int? FolderId { get; init; }
}
