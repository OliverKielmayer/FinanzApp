using FinanzApp.Shared.Formatting;

namespace FinanzApp.Client.Services;

/// <summary>
/// Zustand, der über alle Screens hinweg gilt. Derzeit nur die Beträge-Maske: ein Schalter
/// im Kopf verdeckt alle Geldbeträge der Anwendung gleichzeitig. Prozentwerte bleiben sichtbar.
/// </summary>
public sealed class AppState
{
    public bool AmountsHidden { get; private set; }

    public event Action? Changed;

    public string ToggleLabel => AmountsHidden ? "Beträge zeigen" : "Beträge verbergen";

    /// <summary>Dieselbe Umschaltung in einem Wort — für die Kopfzeile.</summary>
    /// <remarks>
    /// Gemessen auf dem Telefon: Der volle Satz belegte in der Kopfzeile 127 Pixel, der
    /// Seitentitel bekam 74. Ein Nebenschalter wog damit fast doppelt so schwer wie der Name
    /// der Seite, und „Einstellungen" brach mitten im Wort. Sichtbar steht jetzt nur das Verb;
    /// <see cref="ToggleLabel"/> bleibt als aria-label, damit ein Vorleser den Gegenstand
    /// weiterhin nennt.
    /// </remarks>
    public string ToggleLabelShort => AmountsHidden ? "Zeigen" : "Verbergen";

    public void ToggleAmounts()
    {
        AmountsHidden = !AmountsHidden;
        Changed?.Invoke();
    }

    /// <summary>Betrag mit zwei Nachkommastellen, maskiert wenn die Maske aktiv ist.</summary>
    public string Euro(decimal value, bool withPlusSign = false)
        => AmountsHidden ? GermanFormat.Masked : GermanFormat.Euro(value, withPlusSign);

    /// <summary>Betrag ohne Nachkommastellen, maskiert wenn die Maske aktiv ist.</summary>
    public string Euro0(decimal value, bool withPlusSign = false)
        => AmountsHidden ? GermanFormat.Masked : GermanFormat.EuroRounded(value, withPlusSign);
}
