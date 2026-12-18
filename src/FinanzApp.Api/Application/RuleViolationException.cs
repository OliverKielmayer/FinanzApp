namespace FinanzApp.Api.Application;

/// <summary>
/// Eine Eingabe verstößt gegen eine fachliche Regel. Die Meldung geht an den Benutzer.
/// </summary>
/// <remarks>
/// Nicht <see cref="ArgumentException"/>: die hängt an ihre Meldung den Parameternamen an
/// („… (Parameter 'name')“). Das ist eine Auskunft für den Aufrufer, nicht für den Menschen davor
/// — und genau so stand es zwischenzeitlich in der Oberfläche. Ein doppelter Kategoriename ist
/// auch kein Programmierfehler, sondern eine Entscheidung, die der Fachcode zurückweist.
/// </remarks>
public sealed class RuleViolationException(string message) : Exception(message);

/// <summary>
/// Die Übernahme hält an, weil an mindestens einem Punkt schon etwas steht.
/// </summary>
/// <remarks>
/// <para>Eine eigene Ausnahme und keine <see cref="RuleViolationException"/>, weil sie etwas
/// mitbringt: die Liste dessen, was weichen würde. Ohne sie bliebe nur eine Ablehnung, und ein
/// Mensch stünde vor einem Knopf, der bereitsteht und nicht durchgeht, ohne zu erfahren, was
/// dort steht oder wie er weiterkommt.</para>
/// <para><b>Geworfen wird vor jedem Seiteneffekt</b> — vor dem Verknüpfen, vor dem Verschieben
/// der Datei, vor dem einen <c>SaveChanges</c> am Ende. Was die Übernahme bis dahin in den
/// Zusammenhang geschrieben hat, wird nie gespeichert und mit ihm verworfen. Wer hier eine
/// Prüfung einfügt, prüfe diese Reihenfolge mit.</para>
/// </remarks>
public sealed class ReplaceRequiredException(
    string message, IReadOnlyList<FinanzApp.Shared.Contracts.ScanReplacement> replaces)
    : Exception(message)
{
    /// <summary>Die besetzten Punkte, in der Reihenfolge, in der sie geschrieben würden.</summary>
    public IReadOnlyList<FinanzApp.Shared.Contracts.ScanReplacement> Replaces { get; } = replaces;
}
