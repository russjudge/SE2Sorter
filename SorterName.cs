using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace SE2Sorter;

/// <summary>
/// The sorter's name without its "(No Functionality)" note. Every language puts that note in brackets: ASCII ones
/// ("Conveyor Sorter (No Functionality)", "Fördersortierer (ohne Funktion)") or full-width ones in Chinese
/// ("传送分拣器（无功能）组件块"), so the first bracketed part is removed whatever the language.
/// </summary>
internal static class SorterName
{
    private static readonly Regex Note = new(@"\s*[\(（][^\)）]*[\)）]", RegexOptions.CultureInvariant);
    private static readonly ConcurrentDictionary<string, string> Done = new();

    public static string Clean(string text) => Done.GetOrAdd(text, t =>
    {
        string clean = Note.Replace(t, "", 1).Trim();
        return clean.Length > 0 ? clean : t;
    });
}
