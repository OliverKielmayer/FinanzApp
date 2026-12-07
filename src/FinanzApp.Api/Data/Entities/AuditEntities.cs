namespace FinanzApp.Api.Data.Entities;

/// <summary>Was mit der Sache geschehen ist.</summary>
public enum AuditAction
{
    /// <summary>Angelegt.</summary>
    Created = 0,

    /// <summary>Geändert — welche Felder, steht im Detail.</summary>
    Changed = 1,

    /// <summary>Gelöscht.</summary>
    Removed = 2,
}

/// <summary>
/// Eine Zeile im Protokoll: wer wann an welchem Recht etwas geändert hat.
/// </summary>
/// <remarks>
/// <para><b>Warum es das gibt.</b> Am 07.12.2026 ist entschieden worden, dass Gesundheitsdaten
/// freigebbar bleiben — nachvollziehbar statt verhindert, damit im Notfall jemand herankommt.
/// Diese Entscheidung trägt nur, solange es dieses Protokoll gibt. Deshalb steht es <em>vor</em>
/// der Umstellung der Rechte und nicht danach: Nachträglich lässt es sich nicht füllen.</para>
/// <para><b>Was festgehalten wird: Rechteänderungen.</b> Nicht jede Buchung und kein
/// Lesezugriff. Ein Protokoll, in dem jeder Kontoabruf steht, ist nach zwei Wochen unlesbar, und
/// ein unlesbares Protokoll schützt niemanden. Welche Tabellen und Felder beobachtet werden,
/// steht an einer Stelle in <c>Protokoll</c>.</para>
/// <para><b>Es gibt keinen Fremdschlüssel auf den Handelnden</b>, und das ist Absicht. Mit
/// <c>Cascade</c> löschte das Entfernen eines Zugangs die Spuren seiner Handlungen —
/// ausgerechnet. Mit <c>SetNull</c> bliebe die Zeile, aber ohne Namen. Beides wäre falsch: Wer
/// etwas getan hat, hat es getan, auch wenn er später geht. Die Kennung bleibt darum eine blosse
/// Zahl, und wer sie nachschlagen will, findet den Namen so lange, wie es den Zugang gibt.</para>
/// </remarks>
public class AuditEntry : IHouseholdOwned
{
    public int Id { get; set; }

    public int HouseholdId { get; set; }

    /// <summary>Wann. Ortszeit, wie alle Zeitstempel dieser Anwendung.</summary>
    public DateTime At { get; set; }

    /// <summary>
    /// Wer — oder <c>null</c>, wenn niemand angemeldet war.
    /// </summary>
    /// <remarks>
    /// <c>null</c> steht für die Einrichtung, eine Wanderung oder einen Hintergrunddienst. Einen
    /// erfundenen Urheber einzutragen wäre schlimmer als keiner.
    /// </remarks>
    public int? ActorUserId { get; set; }

    public AuditAction Action { get; set; }

    /// <summary>Woran — der Name der Tabelle, etwa <c>AccountShare</c>.</summary>
    public required string Subject { get; set; }

    /// <summary>Welche Zeile.</summary>
    public int SubjectId { get; set; }

    /// <summary>
    /// Was genau, in Worten: bei einer Änderung die betroffenen Felder mit altem und neuem Wert.
    /// </summary>
    public string? Detail { get; set; }
}
