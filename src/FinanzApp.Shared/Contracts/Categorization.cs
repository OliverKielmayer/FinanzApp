namespace FinanzApp.Shared.Contracts;

/// <summary>Regeln der Kategorisierung, die Client und Server gleich sehen müssen.</summary>
public static class Categorization
{
    /// <summary>
    /// Präfix, auf das eine gemerkte Regel greift — das erste Wort des Empfängers.
    /// Der Client zeigt es im Bottom-Sheet an („Regel für ... merken“), der Server legt die
    /// Regel darauf an. Beide müssen zum selben Ergebnis kommen.
    /// </summary>
    public static string RulePatternFor(string payee)
    {
        var head = payee.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrEmpty(head) ? payee : head;
    }

    /// <summary>
    /// Ob eine Regel auf einen Empfänger greift.
    /// </summary>
    /// <remarks>
    /// Verglichen wird normalisiert: Groß- und Kleinschreibung, Mehrfachleerzeichen und
    /// Satzzeichen fallen weg. Bankdaten schreiben denselben Empfänger je nach Zahlungsweg
    /// unterschiedlich — „REWE Markt“, „REWE  MARKT“, „REWE-Markt“ —, und ein Vergleich, der
    /// daran scheitert, fragt beim nächsten Import wieder nach derselben Zuordnung.
    ///
    /// Der Präfix ist die Untergrenze, kein Endzustand: Verwendungszwecke variieren stärker,
    /// als ein erstes Wort abbilden kann.
    /// </remarks>
    public static bool Matches(string payee, string pattern)
    {
        var muster = Normalize(pattern);
        var wer = Normalize(payee);

        if (muster.Length == 0 || !wer.StartsWith(muster, StringComparison.Ordinal))
        {
            return false;
        }

        // An der Wortgrenze, nicht mitten im Wort. „R + V Lebensversicherung“ ergibt das Muster
        // „R“; ohne diese Prüfung finge es Rundfunk, REWE, Restaurant und die Musterbank
        // gleich mit ein — an echten Bankdaten sofort nachweisbar.
        return wer.Length == muster.Length || wer[muster.Length] == ' ';
    }

    /// <summary>
    /// Welche Art eine Buchung ist, wenn nur der Betrag es sagt.
    /// </summary>
    /// <remarks>
    /// <para>Die Grenze steht bei <c>&gt;= 0</c>: Null zählt als Einnahme. Das ist eine Setzung
    /// und keine Wahrheit — null Euro sind weder das eine noch das andere —, aber sie muss
    /// überall dieselbe sein. Der Import stuft so ein, und eine Umbuchung, der jemand eine
    /// Kategorie gibt, wird so wieder Einnahme oder Ausgabe.</para>
    /// <para>Sie steht deshalb hier und nur hier. Abgeschrieben stand sie an zwei Stellen der
    /// Oberfläche mit <c>&gt; 0</c>, und zwei Schreibweisen derselben Regel widersprechen sich
    /// genau an dem Wert, den niemand prüft.</para>
    /// </remarks>
    public static TransactionKind KindOf(decimal amount)
        => amount >= 0 ? TransactionKind.Income : TransactionKind.Expense;

    /// <summary>
    /// Die Richtung, die ein Betrag allein meint — wo es keine Buchungsart gibt.
    /// </summary>
    /// <remarks>
    /// Beim Import gibt es sie noch nicht: Dort steht eine Gruppe gleichnamiger Zeilen mit ihrer
    /// Summe, und was daraus wird, entscheidet sich erst beim Übernehmen. Dieselbe Grenze wie
    /// überall sonst, damit die Kategorie, die der Import anlegt, zu der Art passt, die er
    /// gleich daraus macht.
    /// </remarks>
    public static CategoryDirection DirectionOf(decimal amount)
        => KindOf(amount) == TransactionKind.Income
            ? CategoryDirection.Income
            : CategoryDirection.Expense;

    /// <summary>
    /// Welche Richtung eine Kategorie haben muss, damit sie zu dieser Buchung passt.
    /// </summary>
    /// <remarks>
    /// <para>Die <em>Art</em> entscheidet, nicht das Vorzeichen. Eine Ausgabe mit positivem
    /// Betrag ist eine Erstattung und bleibt eine Ausgabe; eine Einnahme, die zurückgeht, bleibt
    /// eine Einnahme. Wer nach dem Vorzeichen ginge, böte beiden die Kategorien der Gegenseite
    /// an — und bei einem Betrag von null träfe es jede gewöhnliche Einnahme.</para>
    /// <para>Nur wo die Art nichts aussagt — Umbuchung, Einlage —, entscheidet der Betrag. Dort
    /// ist das richtig und nicht ersatzweise: Eine zugeordnete Kategorie hebt die Umbuchung auf,
    /// und welche Art daraus wird, bestimmt <see cref="KindOf"/>. Angeboten werden also die
    /// Kategorien der Art, die die Buchung gleich sein wird.</para>
    /// </remarks>
    public static CategoryDirection DirectionFor(TransactionKind kind, decimal amount)
        => kind switch
        {
            TransactionKind.Income => CategoryDirection.Income,
            TransactionKind.Expense => CategoryDirection.Expense,
            _ => DirectionOf(amount),
        };

    /// <summary>
    /// Die Richtung, auf die sich mehrere Buchungen einigen — <c>null</c>, wenn sie es nicht tun.
    /// </summary>
    /// <remarks>
    /// <para>Für die Stapelvergabe, und dort gilt der Betrag <em>nicht</em>: Umbuchungen und
    /// Einlagen werden im Stapel nicht umgewandelt, sondern übergangen und gezählt. Sie haben
    /// hier also keine Stimme — ein Stapel aus Ausgaben und einer Umbuchung ist ein Stapel aus
    /// Ausgaben.</para>
    /// <para><c>null</c> heißt nicht „keine Kategorie“, sondern „keine Vorauswahl möglich“: Dann
    /// müssen alle angeboten werden. Und dann müssen die doppelt vergebenen Namen ihre Richtung
    /// tragen, sonst stehen zwei Knöpfe mit demselben Wort nebeneinander.</para>
    /// </remarks>
    public static CategoryDirection? CommonDirection(IEnumerable<TransactionKind> kinds)
    {
        var einnahme = false;
        var ausgabe = false;

        foreach (var art in kinds)
        {
            einnahme |= art == TransactionKind.Income;
            ausgabe |= art == TransactionKind.Expense;
        }

        return (einnahme, ausgabe) switch
        {
            (true, false) => CategoryDirection.Income,
            (false, true) => CategoryDirection.Expense,
            _ => null,
        };
    }

    /// <summary>Kleinschreibung, ein Leerzeichen, keine Satzzeichen.</summary>
    public static string Normalize(string text)
    {
        var raus = new System.Text.StringBuilder(text.Length);
        var luecke = false;

        foreach (var zeichen in text)
        {
            if (char.IsLetterOrDigit(zeichen))
            {
                if (luecke && raus.Length > 0)
                {
                    raus.Append(' ');
                }

                raus.Append(char.ToLowerInvariant(zeichen));
                luecke = false;
            }
            else
            {
                // Leerzeichen, Bindestrich, Punkt — alles dasselbe: eine Fuge.
                luecke = true;
            }
        }

        return raus.ToString();
    }
}
