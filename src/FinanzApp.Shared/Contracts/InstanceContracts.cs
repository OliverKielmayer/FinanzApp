namespace FinanzApp.Shared.Contracts;

/// <summary>Welche Aufstellung antwortet — und ob sie wirklich antwortet.</summary>
/// <remarks>
/// <para>Zwei Aufgaben in einem Abruf, und das mit Absicht. Wer wissen will, ob die
/// Anwendung läuft, will meistens auch wissen, <em>welche</em>; und seit es neben dem
/// Betrieb ein Labor gibt, ist das keine rhetorische Frage mehr.</para>
/// <para>Der Abruf geht ohne Anmeldung. Ein Gesundheitstest, der erst eine Sitzung
/// braucht, taugt zum Starten nichts — da ist noch niemand angemeldet.</para>
/// </remarks>
public sealed class InstanceInfoDto
{
    /// <summary>
    /// Der Name dieser Aufstellung, oder leer für den Betrieb.
    /// </summary>
    /// <remarks>
    /// Leer heißt: hier steht nichts auf dem Schirm. Ein Band, das immer da ist, liest
    /// niemand mehr — dieselbe Regel wie beim Verbindungsband.
    /// </remarks>
    public string Label { get; init; } = string.Empty;

    /// <summary>Ob die Datenbank auf eine Frage geantwortet hat.</summary>
    /// <remarks>
    /// Das ist der Unterschied zu einem Abruf, der nur 200 zurückgibt: Bis hierher war
    /// der Weg <c>curl /api/health</c>, und der lieferte die Startseite des Clients aus
    /// der Rückfallregel — mit Erfolgsmeldung, auch wenn außer dem Webserver nichts lief.
    /// </remarks>
    public bool DatabaseReachable { get; init; }
}
