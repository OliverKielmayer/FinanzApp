namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Ein Dokumenttyp mit seinem Verwendungsnachweis.
/// </summary>
/// <remarks>
/// Ein Typ ist keine Dekoration: er bestimmt den Vorschlag für den Ablagepfad und steuert, was
/// die Beleganalyse zu erkennen versucht. Wer ihn umbenennt oder löscht, greift darum in beides
/// ein — und muss sehen, wie viel daran hängt.
/// </remarks>
public sealed record DocumentTypeUsageDto
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required DocumentArea Area { get; init; }

    /// <summary>Wie viele abgelegte Dokumente diesen Typ tragen.</summary>
    public required int DocumentCount { get; init; }

    public bool IsUsed => DocumentCount > 0;
}

/// <summary>Ein Bereich mit der Zahl seiner Typen — die Chipreihe über der Liste.</summary>
public sealed record DocumentAreaCountDto(DocumentArea? Area, string Label, int Count);

public sealed record DocumentTypeOverviewDto
{
    public required int TotalCount { get; init; }
    public required IReadOnlyList<DocumentAreaCountDto> Areas { get; init; }
    public required IReadOnlyList<DocumentTypeUsageDto> Types { get; init; }
}

/// <param name="Name">Der Name des Typs.</param>
/// <param name="Area">
/// Der Bereich. Beim Anlegen setzt ihn der aktive Filter; steht der auf „Alle“, gibt es keinen
/// gewählten Bereich und der Typ landet unter „Sonstiges“.
/// </param>
public sealed record DocumentTypeNameRequest(string Name, DocumentArea Area = DocumentArea.Other);

/// <summary>
/// Der Bereich eines Typs, nachträglich.
/// </summary>
/// <remarks>
/// Eigener Vertrag und nicht der Name-Vertrag mit gesetztem Bereich: Dessen <c>Area</c> hat eine
/// Vorgabe, und ein Umbenennen, das sie mitschickt, schöbe den Typ stillschweigend nach
/// „Sonstiges“. Zwei Absichten, zwei Verträge.
/// </remarks>
/// <param name="Area">Der Bereich, den die Art künftig vorschlägt.</param>
/// <param name="MoveDocuments">
/// Ob die Belege dieser Art mitziehen sollen — Eintrag und Datei.
/// </param>
/// <remarks>
/// <para><b>Zwei Dinge und darum zwei Angaben.</b> Bis zum 02.01.2027 war es eines: Der
/// Bereich einer Art zu ändern verschob jeden Beleg, den sie trug. Das war richtig, solange
/// die Art den Bereich bestimmte; seit er am Beleg gewählt wird, ist es falsch — die Art
/// schlägt nur noch vor, und einen Vorschlag zu ändern darf keine Datei anfassen.</para>
/// <para><b>Vorgabe <c>false</c>.</b> Das Verschieben ist der schwerer rückgängig zu machende
/// der beiden Wege; wer ihn will, sagt es. Ein vergessenes Feld soll nicht Dateien bewegen.
/// </para>
/// </remarks>
public sealed record DocumentTypeAreaRequest(DocumentArea Area, bool MoveDocuments = false);

/// <summary>Was eine Änderung angerichtet hat — die Meldung nennt die Zahl.</summary>
/// <param name="Name">Der betroffene Typ, nach der Änderung.</param>
/// <param name="DocumentCount">Wie viele Dokumente ihn tragen.</param>
public sealed record DocumentTypeChangeResultDto(string Name, int DocumentCount);
