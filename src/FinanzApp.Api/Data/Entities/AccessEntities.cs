namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Wie weit jemand an eine Sache heran darf.
/// </summary>
/// <remarks>
/// <para><b>Aufsteigend, damit sich Stufen vergleichen lassen.</b> Eine Prüfung fragt
/// <c>stufe >= AccessLevel.Write</c> und nicht nach einer Liste erlaubter Werte — wer eine neue
/// Stufe dazwischenschiebt, bricht damit nichts.</para>
/// <para><b><see cref="None"/> ist eine Stufe und nicht ihr Fehlen.</b> Das ist der Unterschied,
/// an dem das ganze Modell hängt: Nur weil „kein Zugriff“ ausdrücklich eingetragen werden kann,
/// lässt sich jemandem eine Sache entziehen, die er über seine Rolle sonst sähe. Ein fehlender
/// Eintrag bedeutet dagegen „hier steht nichts, frag weiter oben“ — siehe die Kaskade in
/// <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 4.</para>
/// <para>Die Zahlenwerte sind festgeschrieben, weil sie in der Datenbank liegen.</para>
/// </remarks>
public enum AccessLevel
{
    /// <summary>Nichts. Die Sache ist nicht einmal sichtbar.</summary>
    None = 0,

    /// <summary>Sehen, Auswertungen darüber, zugehörige Belege öffnen.</summary>
    Read = 1,

    /// <summary>Ändern, Buchungen anlegen, Belege anhängen.</summary>
    Write = 2,

    /// <summary>Zusätzlich: Freigaben vergeben und löschen.</summary>
    Manage = 3,
}
