namespace TimeTracker.Core;

/// <summary>
/// Feste Farbzuordnung je Kategorie - gemeinsam für WPF-Oberfläche und Browser-Dashboard, damit
/// "Entwicklung" überall dieselbe Farbe hat. Werte aus der validierten Dataviz-Referenzpalette
/// (Farbfehlsichtigkeits-Check bestanden, hell und dunkel). Farbe folgt der Kategorie, nie dem Rang:
/// eigene Kategorien bekommen die freien Slots 7/8 in alphabetischer Reihenfolge, alles darüber
/// hinaus und "Sonstiges" neutrales Grau, "Inaktiv" ein helleres Grau.
/// </summary>
public static class CategoryPalette
{
    public readonly record struct Swatch(string Light, string Dark);

    private static readonly Swatch[] Slots =
    [
        new("#2a78d6", "#3987e5"), // 1 blau
        new("#eb6834", "#d95926"), // 2 orange
        new("#1baf7a", "#199e70"), // 3 aqua
        new("#eda100", "#c98500"), // 4 gelb
        new("#e87ba4", "#d55181"), // 5 magenta
        new("#008300", "#008300"), // 6 grün
        new("#4a3aa7", "#9085e9"), // 7 violett
        new("#e34948", "#e66767"), // 8 rot
    ];

    public static readonly Swatch Other = new("#898781", "#8f8d86");
    public static readonly Swatch Idle = new("#c3c2b7", "#4a4945");

    private static readonly Dictionary<string, int> BuiltIn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Entwicklung"] = 0,
        ["Browser"] = 1,
        ["Kommunikation"] = 2,
        ["Büro"] = 3,
        ["Unterhaltung"] = 4,
        ["System"] = 5,
    };

    /// <param name="customCategories">Alle vom Nutzer frei vergebenen Kategorienamen (Reihenfolge egal).</param>
    public static Swatch For(string category, IEnumerable<string>? customCategories = null)
    {
        if (category == CategoryMapper.IdleCategory)
            return Idle;
        if (BuiltIn.TryGetValue(category, out var slot))
            return Slots[slot];

        if (customCategories is not null)
        {
            var custom = customCategories
                .Where(c => !BuiltIn.ContainsKey(c) && c != CategoryMapper.IdleCategory && c != CategoryMapper.OtherCategory)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var index = custom.FindIndex(c => string.Equals(c, category, StringComparison.OrdinalIgnoreCase));
            if (index is 0 or 1)
                return Slots[6 + index];
        }

        return Other;
    }
}
