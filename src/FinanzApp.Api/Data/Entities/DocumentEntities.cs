using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Art eines Dokuments — Versicherungsschein, Lohnabrechnung, Arztrechnung und so fort.
/// </summary>
/// <remarks>
/// Bewusst eine Tabelle und kein Enum: welche Arten es gibt, entscheidet der Haushalt, nicht der
/// Quelltext. Eine neue Art anzulegen darf keine neue Fassung der Anwendung brauchen.
/// </remarks>
public class DocumentType : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public required string Name { get; set; }

    /// <summary>
    /// Der Bereich, den diese Art beim Ablegen <em>vorschlägt</em> — oder keiner.
    /// </summary>
    /// <remarks>
    /// <para><b>Vorschlag, nicht Bestimmung.</b> Bis zum 02.01.2027 bestimmte die Art, wo ein
    /// Beleg liegt: <c>dokument.Area = typ.Area</c>. Das verschweißte zwei Fragen, die nichts
    /// miteinander zu tun haben — <em>was</em> ein Beleg ist und <em>wo</em> er hingehört.</para>
    /// <para><b>Warum <c>null</c> möglich sein muss.</b> Manche Arten gehören wirklich nur zu
    /// einem Bereich: eine Grundbuchsache zum Wohnen, ein Laborbefund zur Gesundheit. Andere
    /// beschreiben nur die Form des Blattes und sagen über seinen Bereich gar nichts. Die
    /// zwang ein Pflichtfeld in einen Bereich, den sie nicht meinen, und dieser falsche
    /// Bereich stand dann bei jedem Ablegen als Vorschlag da. Ein Vorschlag, der meistens
    /// falsch ist, ist schlechter als keiner: Er wird übersehen und übernommen.</para>
    /// <para><b>Folge für das Ablegen.</b> Trägt die Art keinen Bereich, muss ihn der Mensch
    /// wählen — der Server weist eine Ablage ohne beides ab, statt stillschweigend nach
    /// „Sonstiges“ zu legen. Siehe <c>ScanInboxService.AssignAsync</c>.</para>
    /// </remarks>
    public DocumentArea? Area { get; set; }

    public int SortOrder { get; set; }

    /// <summary>
    /// Nicht mehr gepflegt — der Typ ist aus der Verwaltung verschwunden, seine Zeile nicht.
    /// </summary>
    /// <remarks>
    /// Ein echtes Löschen setzt die Typ-Kennung der Dokumente auf null: die Historie zerreißt,
    /// und ein abgelegter Beleg weiß nicht mehr, was er ist. Er behält sie deshalb, und der Typ
    /// verschwindet nur aus der Pflegeliste.
    /// </remarks>
    public bool IsRetired { get; set; }

    public List<Document> Documents { get; set; } = [];
}

/// <summary>
/// Ein abgelegtes Dokument. Das zentrale Modell — alle Bereiche hängen ihre Dateien hier an.
/// </summary>
public class Document : IHouseholdOwned, IGeteilteSache
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public required string Title { get; set; }

    public int? DocumentTypeId { get; set; }
    public DocumentType? DocumentType { get; set; }

    public DocumentArea Area { get; set; }
    public string? Description { get; set; }

    /// <summary>Auf welchem Weg der Beleg hereinkam: Ordner, Postfach oder Kamera.</summary>
    /// <remarks>
    /// <para>Nicht dasselbe wie <see cref="Description"/>. Dort steht die Herkunft im Klartext
    /// und für Menschen — bei einer Mail samt Betreff und Absender, beim Ordner samt Pfad. Hier
    /// steht nur der Weg, in einem Wort, damit der Posteingang danach filtern kann.</para>
    /// <para>Getrennt, weil ein Filter sonst an einer Formulierung hinge. Die beiden Dienste
    /// schreiben heute „Aus dem überwachten Ordner: …“ und „Postfach: …“; wer einen dieser Sätze
    /// umformuliert, dürfte dabei nicht stillschweigend den Filter zerbrechen.</para>
    /// <para><c>None</c> bei allem, was vor der Einführung des Feldes hereinkam und sich nicht
    /// nachtragen ließ, und bei allem, was nicht über einen der drei Wege kam. Nicht nullable:
    /// <c>None</c> und <c>null</c> wären zwei Schreibweisen für dasselbe, und ein Filter müsste
    /// dann beide kennen.</para>
    /// </remarks>
    public IntakeSource Source { get; set; }

    /// <summary>
    /// Pfad unterhalb des konfigurierten Dokumentordners, etwa
    /// <c>Versicherungen/Risikoleben/Police_2026.pdf</c>.
    /// </summary>
    /// <remarks>
    /// Bewusst <em>relativ</em>. Ein absoluter Pfad bindet die Datenbank an einen Rechner: nach
    /// einem Umzug oder auf einem zweiten Gerät zeigt er ins Leere. Zusammengesetzt wird erst beim
    /// Öffnen, gegen den aktuell konfigurierten Wurzelordner.
    /// </remarks>
    public required string RelativePath { get; set; }

    public required string FileName { get; set; }

    /// <summary>Kleingeschrieben, mit Punkt: <c>.pdf</c>.</summary>
    public string? Extension { get; set; }

    /// <summary>Datum auf dem Dokument, nicht der Ablagezeitpunkt.</summary>
    public DateOnly? DocumentDate { get; set; }

    /// <summary>
    /// Der Satz, in dem das Schreiben etwas verlangt — wörtlich, wie er im Text steht.
    /// </summary>
    /// <remarks>
    /// <para>Die Antwort auf „verlangt dieses Schreiben eine Handlung?“ ist nicht ja oder
    /// nein, sondern <em>diese Zeile</em>. Ein Kennzeichen ohne Beleg wäre eine Behauptung;
    /// mit der Zeile sieht jeder in zwei Sekunden nach, ob richtig gelesen wurde, ohne das
    /// Papier zu öffnen.</para>
    /// <para>Der Satz steht am Beleg und nicht nur im Vorgang: Ein Vorgang wird erledigt und
    /// verschwindet, der Satz auf dem Papier bleibt stehen und würde beim nächsten Lesen
    /// wieder gefunden.</para>
    /// <para>Drei Zustände, wie bei <see cref="ContentText"/>: <c>null</c> heißt <em>noch
    /// niemand hat nachgesehen</em>, <see cref="string.Empty"/> heißt <em>nachgesehen und
    /// nichts gefunden</em>, alles andere ist der Satz. Die Unterscheidung verhindert, dass
    /// derselbe Beleg bei jedem Durchlauf erneut durch das Sprachmodell geht — und sie sagt,
    /// wie viel noch aussteht.</para>
    /// </remarks>
    public string? ActionLine { get; set; }

    /// <summary>
    /// Der Termin aus <see cref="ActionLine"/>, sofern der Satz einen nennt.
    /// </summary>
    /// <remarks>
    /// <para>Nicht zu verwechseln mit <see cref="ValidUntil"/>: Das ist die Gültigkeit eines
    /// Papiers, dies hier eine Frist, die es setzt. Ein Ausweis läuft ab, ein Bescheid
    /// verlangt.</para>
    /// <para><c>null</c> bei einem Satz ohne Termin — „bitte stellen Sie Ihren Einzug um“
    /// verlangt etwas, nennt aber kein Datum. Der Vorgang entsteht trotzdem, nur ohne
    /// Dringlichkeit. Eine erfundene Frist machte daraus eine, die das Papier nicht hergibt.
    /// </para>
    /// </remarks>
    public DateOnly? DueDate { get; set; }

    /// <summary>
    /// Ob ein Sprachmodell diesen Satz gefunden hat statt einer Leseregel.
    /// </summary>
    /// <remarks>
    /// <para>Beide Wege liefern dieselbe Art Beleg — eine Zeile, die wörtlich im Text steht,
    /// geprüft, nicht geglaubt. Verschieden ist, <em>warum</em> die Zeile als Forderung gilt:
    /// Die Leseregel weiß es an einem Wort wie „fällig“, das Modell an seinem Urteil. Das
    /// zweite ist schwächer, und wer den Vorgang liest, soll das wissen.</para>
    /// <para>Deshalb das Kennzeichen und keine Konfidenzzahl: Eine Zahl zwischen null und eins
    /// gibt vor, messbar zu sein, und niemand könnte sagen, ab welchem Wert er ihr glaubt.
    /// </para>
    /// </remarks>
    public bool ActionFromModel { get; set; }

    /// <summary>
    /// Welches Modell den Beleg durchgesehen hat.
    /// </summary>
    /// <remarks>
    /// <para>Der Name, wie er eingestellt war — <c>qwen2.5:7b</c> und nicht „Ollama". Die Größe
    /// entscheidet über das Ergebnis: Am 06.11.2026 gegen echte Schreiben gemessen, fand ein
    /// Modell mit drei Milliarden Gewichten deutlich weniger als eines mit sieben. Wer auf ein
    /// größeres wechselt, will die Belege des kleineren erneut durchsehen — und ohne diesen
    /// Vermerk weiß niemand, welche das sind.</para>
    /// <para>Steht auch an Belegen, die nichts verlangen: Gerade dort ist die Frage „wer hat
    /// das entschieden?" die wichtigere, denn ein übersehener Satz fällt nicht auf.</para>
    /// <para><c>null</c> heißt: nicht vom Modell angesehen. Das trifft auf alles zu, was vor
    /// dem 09.12.2026 verarbeitet wurde, und auf erkannte Mitteilungen, die gar nicht erst
    /// durch das Modell gehen.</para>
    /// </remarks>
    public string? ActionModel { get; set; }

    /// <summary>
    /// Wann das Modell ihn durchgesehen hat.
    /// </summary>
    /// <remarks>
    /// Zusammen mit <see cref="ActionModel"/> die ganze Herkunft: welches Modell, wann. Der
    /// Zeitpunkt trennt zwei Läufe desselben Modells — nach einer geänderten Frage steht hier,
    /// welche Belege noch die alte gesehen haben.
    /// </remarks>
    public DateTime? ActionCheckedAt { get; set; }

    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }

    public DocumentStatus Status { get; set; }

    /// <summary>Freie Schlagworte, durch Komma getrennt abgelegt.</summary>
    public string? Tags { get; set; }

    /// <summary>
    /// Ob der Dateiname von der Anwendung stammt und verbessert werden darf.
    /// </summary>
    /// <remarks>
    /// <para>Ein Scanner nennt jede Seite „Scannen0007“. Beim Einliefern weiß die Anwendung
    /// schon die vermutete Art und das Datum vom Blatt und macht daraus einen brauchbaren
    /// Namen; beim Zuordnen weiß sie zusätzlich das Objekt und könnte ihn schärfen.</para>
    /// <para>Dafür braucht es dieses Kennzeichen. Bisher erkannte die Umbenennung einen
    /// Gerätenamen am Muster — nach der ersten Verbesserung sieht der Name aber nicht mehr
    /// nach Gerät aus, und die zweite unterbliebe. Am Muster weiterzuraten hieße, einen
    /// gepflegten Namen zu überschreiben, sobald er zufällig so aussieht wie ein erzeugter.</para>
    /// <para><c>false</c> heißt: Ein Mensch hat benannt. Das bleibt, immer. Ein überschriebener
    /// Name ist nicht zurückzuholen, und die Anwendung weiß nicht besser, wie sein Beleg
    /// heißen soll.</para>
    /// </remarks>
    public bool HasGeneratedName { get; set; }

    /// <summary>
    /// Der gelesene Text des Dokuments, für die Suche.
    /// </summary>
    /// <remarks>
    /// <para>Die Anwendung las ihn längst — aus der Textebene eines PDF, seit der Texterkennung
    /// auch aus Fotos und Scans —, zog ihre Werte heraus und warf ihn weg. Wer danach ein
    /// Schreiben suchte, fand es nur über Titel, Dateiname, Typ oder verknüpftes Objekt: über
    /// das, was jemand vorher von Hand gepflegt hatte.</para>
    /// <para>Dass er aus einer Erkennung stammen kann, steht an <see cref="TextSource"/>.
    /// Verlesene Wörter sind in einer Suche kein Schaden — sie finden eben nicht —, aber wer
    /// nichts findet, soll wissen, ob er schlecht gesucht oder die Maschine schlecht gelesen
    /// hat.</para>
    /// <para><c>null</c> heißt: noch nicht gelesen. <see cref="string.Empty"/> heißt: gelesen
    /// und nichts gefunden. Die Unterscheidung verhindert, dass ein bildhaftes PDF bei jedem
    /// Aufruf erneut durch die Erkennung läuft.</para>
    /// </remarks>
    public string? ContentText { get; set; }

    /// <summary>In welchem selbst angelegten Ordner das Dokument liegt. Leer: direkt im Bereich.</summary>
    /// <remarks>
    /// Der Ordner muss im selben Bereich stehen wie das Dokument. Wechselt der Bereich, fällt
    /// die Zuordnung weg — ein Ordner aus „Wohnen" wäre unter „Gesundheit" kein Weg, sondern
    /// eine Zeile, die auf nichts zeigt. Siehe <see cref="DocumentFolder"/>.
    /// </remarks>
    public int? FolderId { get; set; }
    public DocumentFolder? Folder { get; set; }

    /// <summary>Woher der Text stammt — Textebene, Bild ohne Erkennung, oder Erkennung.</summary>
    public TextSource? TextSource { get; set; }

    /// <summary>
    /// Wer das Dokument sehen darf. Vorgabe: der ganze Haushalt.
    /// </summary>
    public DocumentSharing Sharing { get; set; } = DocumentSharing.Household;

    /// <summary>
    /// Wem es gehört — nur bei <see cref="DocumentSharing.Private"/> von Bedeutung.
    /// </summary>
    /// <remarks>
    /// Ohne Eigentümer sähe ein privates Dokument niemand mehr, auch der nicht, der es abgelegt
    /// hat. Wer ein Dokument auf „nur ich“ stellt, wird deshalb im selben Zug sein Eigentümer.
    /// </remarks>
    public int? OwnerUserId { get; set; }

    /// <summary>
    /// Wer namentlich freigegeben ist.
    /// </summary>
    /// <remarks>
    /// Seit 08.12.2026 und bis auf Weiteres leer. <see cref="DocumentSharing"/> bleibt bei zwei
    /// Werten: In der Kaskade steht die ausdrückliche Freigabe vor der Regel für „nur ich“.
    /// </remarks>
    public ICollection<DocumentShare> Shares { get; set; } = [];

    /// <summary>
    /// Dieselbe Freigabe, in der Sprache der anderen sieben Sachen.
    /// </summary>
    /// <remarks>
    /// <para>Ausdrücklich umgesetzt und darum für EF unsichtbar: Gespeichert wird weiter
    /// <see cref="Sharing"/> mit seinen zwei Werten. Ein zweites Feld daneben wäre eine zweite
    /// Wahrheit über denselben Belang.</para>
    /// <para><c>Named</c> wird zu <c>Private</c>, und das ist keine Umdeutung: Die
    /// ausdrückliche Freigabe steht in der Kaskade vor der Regel für „privat“. Wer benannt ist,
    /// steht in <see cref="Shares"/>.</para>
    /// </remarks>
    SharingMode IGeteilteSache.Sharing
    {
        get => Sharing == DocumentSharing.Private ? SharingMode.Private : SharingMode.Household;
        set => Sharing = value == SharingMode.Household
            ? DocumentSharing.Household
            : DocumentSharing.Private;
    }

    /// <summary>
    /// Der beim Einlesen erkannte Dokumenttyp, etwa <c>statusreport-lv</c>.
    /// </summary>
    /// <remarks>
    /// Nicht zu verwechseln mit <see cref="DocumentTypeId"/>: das ist die gepflegte Typenliste
    /// des Nutzers, dies hier die maschinelle Erkennung aus dem Text. Sie steht am Dokument und
    /// nicht am einzelnen gelesenen Wert, weil sie das Dokument beschreibt — und weil die
    /// Übernahme sonst raten müsste, nach welchen Regeln die gespeicherten Werte entstanden sind.
    /// </remarks>
    public string? ScanKind { get; set; }

    /// <summary>
    /// Der Abdruck des Dateiinhalts — SHA-256, klein geschrieben, 64 Zeichen.
    /// </summary>
    /// <remarks>
    /// <para>Er beantwortet genau eine Frage: <em>Ist das Byte für Byte dieselbe Datei?</em> Der
    /// Dateiname beantwortet sie nicht — derselbe Scan heißt beim zweiten Mal anders, weil die
    /// Ablage einem besetzten Namen ausweicht —, der Pfad erst recht nicht, und die gelesenen
    /// Werte sagen nur, dass zwei Belege dasselbe <em>berichten</em>.</para>
    /// <para><c>null</c> bei allem, was vor dieser Spalte abgelegt wurde. Nachgetragen wird der
    /// Abdruck, sobald jemand danach sucht, und nicht in einer Wanderung: die Datenbank kommt an
    /// den Dokumentordner nicht heran — den kennt erst die Anwendung.</para>
    /// </remarks>
    public string? ContentHash { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<DocumentLink> Links { get; set; } = [];
}

/// <summary>
/// Verknüpfung eines Dokuments mit einem Fachobjekt.
/// </summary>
/// <remarks>
/// Polymorph über <see cref="TargetType"/> und <see cref="TargetId"/> statt über je einen
/// Fremdschlüssel: ein neuer Zieltyp kostet dann einen Aufzählungswert und keine Schemaänderung.
/// Den Preis — keine Fremdschlüsselprüfung durch die Datenbank — trägt der Anwendungsdienst, der
/// vor dem Anlegen prüft, ob das Ziel im eigenen Haushalt existiert.
/// </remarks>
public class DocumentLink : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int DocumentId { get; set; }
    public Document? Document { get; set; }

    public LinkTargetType TargetType { get; set; }
    public int TargetId { get; set; }

    /// <summary>Was die Verknüpfung bedeutet. Ohne Angabe: nur, dass sie besteht.</summary>
    public DocumentLinkRole Role { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>Ein Ordner der Ablage, den jemand selbst angelegt hat.</summary>
/// <remarks>
/// <para><b>Warum es ihn braucht.</b> Die Anwendung kennt acht Bereiche, und die Dateien liegen
/// auf der Platte in Ordnern, die so heißen. Eine Ebene tiefer gibt es schon etwas — Regeln
/// legen beim Ablegen Unterordner an. Anlegen konnte so einen Ordner bis hierher niemand: Wem
/// die acht Fächer nicht reichten, der hatte keine Antwort.</para>
/// <para><b>Ein Ordner gehört zu genau einem Bereich.</b> Sein Elternteil liegt im selben.
/// Sonst stünde derselbe Ordner unter zwei Bereichen und niemand wüsste, welcher Weg zu ihm
/// führt — und ein Beleg, der den Bereich wechselt, läge plötzlich in einem Ordner, der dort
/// nie stand.</para>
/// <para><b>Er bewegt keine Datei.</b> Der Ordner ist eine Sortierung in der Anwendung; die
/// Datei bleibt, wo sie liegt. Ein Teil des Archivs liegt außerhalb der Anwendung, und ein
/// halb gelungener Verschiebelauf über sechshundert Belege wäre schwer zurückzudrehen.
/// Verschoben wird höchstens die Zeile, nie das Blatt.</para>
/// </remarks>
public class DocumentFolder : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public DocumentArea Area { get; set; }

    /// <summary>Der Ordner darüber — oder <c>null</c>, wenn er direkt im Bereich steht.</summary>
    public int? ParentId { get; set; }
    public DocumentFolder? Parent { get; set; }

    public ICollection<DocumentFolder> Children { get; set; } = [];

    public required string Name { get; set; }

    public DateTime CreatedAt { get; set; }
}
