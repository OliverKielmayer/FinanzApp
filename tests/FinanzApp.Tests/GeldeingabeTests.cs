using FinanzApp.Shared.Formatting;

namespace FinanzApp.Tests;

/// <summary>
/// Das Lesen eines getippten Geldbetrags.
/// </summary>
/// <remarks>
/// <para><b>Woher diese Prüfungen kommen.</b> Beim Probelauf zur Steuerakte am 09.12.2026 wurde
/// eine Erstattung als „412,50" eingetippt und gespeichert. Danach stand in der Akte nichts —
/// das Feld war ein <c>type="number"</c>, und ein solches weist das deutsche Komma ab und
/// meldet einen leeren Wert. Die Zahl war weg, ohne Meldung, ohne Spur.</para>
/// <para>Der naheliegende Ausweg — mit <c>NumberStyles.Any</c> lesen — ist schlimmer: Dann
/// stünde dort vierhunderttausend. Ein verschwundener Wert fällt irgendwann auf; ein falscher,
/// der aussieht wie ein richtiger, nicht.</para>
/// <para>Darum liegt das Lesen seit dem 09.12.2026 an einer Stelle und wird hier gemessen.</para>
/// </remarks>
public sealed class GeldeingabeTests
{
    /// <summary>Deutsch getippt — der Fall, der die Erstattung verschluckte.</summary>
    [Theory]
    [InlineData("412,50", 412.50)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("-412,50", -412.50)]
    [InlineData("0,99", 0.99)]
    [InlineData("1.000.000,01", 1000000.01)]
    public void Ein_deutsch_getippter_Betrag_wird_gelesen(string eingabe, double erwartet)
        => Assert.Equal((decimal)erwartet, GermanFormat.Read(eingabe));

    /// <summary>
    /// Mit Punkt getippt — und der Punkt trennt dann die Stellen, nicht die Tausender.
    /// </summary>
    /// <remarks>
    /// Wer von einer Tastatur ohne Komma kommt oder aus einer englischen Quelle kopiert, tippt
    /// „412.50". Das als vierhundertzwölf zu lesen wäre dieselbe stille Verfälschung wie
    /// umgekehrt.
    /// </remarks>
    [Theory]
    [InlineData("412.50", 412.50)]
    [InlineData("1234.56", 1234.56)]
    [InlineData("400", 400)]
    public void Ein_mit_Punkt_getippter_Betrag_wird_gelesen(string eingabe, double erwartet)
        => Assert.Equal((decimal)erwartet, GermanFormat.Read(eingabe));

    /// <summary>Beiwerk stört nicht: Eurozeichen, Leerzeichen, typografisches Minus.</summary>
    /// <remarks>
    /// Das Minus ist nicht Zierde: <see cref="GermanFormat.Euro"/> schreibt U+2212 und nicht
    /// den Bindestrich. Wer einen Betrag aus der Anwendung heraus kopiert und wieder einfügt,
    /// bringt es mit.
    /// </remarks>
    [Theory]
    [InlineData("412,50 €", 412.50)]
    [InlineData("  412,50  ", 412.50)]
    [InlineData("−412,50", -412.50)]
    [InlineData("412,50 €", 412.50)]
    public void Beiwerk_stoert_das_Lesen_nicht(string eingabe, double erwartet)
        => Assert.Equal((decimal)erwartet, GermanFormat.Read(eingabe));

    /// <summary>
    /// Leer heißt null — und null heißt „nichts eingetragen", nicht „null Euro".
    /// </summary>
    /// <remarks>
    /// Ein Bescheid über null Euro und ein Jahr ohne Bescheid sind zwei Dinge. Gäbe diese
    /// Stelle für ein leeres Feld die Zahl null zurück, behauptete jede nicht ausgefüllte Akte
    /// eine Erstattung von null Euro.
    /// </remarks>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("€")]
    [InlineData("keine Ahnung")]
    [InlineData("4,2,3")]
    public void Was_kein_Betrag_ist_wird_nicht_zu_einer_Zahl(string? eingabe)
        => Assert.Null(GermanFormat.Read(eingabe));

    /// <summary>
    /// Was die Anwendung schreibt, liest sie zurück.
    /// </summary>
    /// <remarks>
    /// <para>Die Prüfung, die die anderen zusammenhält. Ein Eingabefeld wird mit dem
    /// gespeicherten Betrag vorbelegt — über <see cref="GermanFormat.Decimal2"/>, damit dort
    /// steht, was auch in der Zeile darüber steht. Liest <see cref="GermanFormat.Read"/> das
    /// nicht zurück, dann ändert sich der Betrag, sobald jemand eine Akte aufschlägt und
    /// speichert, ohne das Feld anzurühren.</para>
    /// <para>Die Tausendergrenze ist dabei der gefährliche Fall: <c>Decimal2</c> schreibt
    /// „1.234,56", und ein Leser, der den Punkt für ein Dezimaltrennzeichen hält, macht daraus
    /// eins Komma zwei drei.</para>
    /// </remarks>
    [Theory]
    [InlineData(412.50)]
    [InlineData(-412.50)]
    [InlineData(0)]
    [InlineData(1234.56)]
    [InlineData(-1234.56)]
    [InlineData(1000000.01)]
    [InlineData(0.01)]
    public void Was_die_Anwendung_schreibt_liest_sie_zurueck(double wert)
    {
        var geschrieben = GermanFormat.Decimal2((decimal)wert);

        Assert.Equal((decimal)wert, GermanFormat.Read(geschrieben));
    }
}
