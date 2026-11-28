namespace Screenshots.App.ViewModels;

/// <summary>
/// Chooses the form of a counted noun ("1 рядок", "2 рядки", "5 рядків"; "1 line", "5 lines"). Resources have no plural forms
/// (one neutral wording with the number is the rule); this is the one exception, asked for by the user for the number of lines
/// in the info panel. The rule is named by a resource (<c>PluralRule</c>) so it always follows the language the strings came
/// from, whatever the culture of the process is.
/// </summary>
public static class PluralForm
{
    /// <summary>
    /// <paramref name="rule"/> "uk": one for 1, 21, 31 … (not 11), few for 2 to 4, 22 to 24 … (not 12 to 14), many otherwise.
    /// Any other rule (English): one for 1, many otherwise.
    /// </summary>
    public static string Choose(int count, string rule, string one, string few, string many)
    {
        if (rule != "uk")
        {
            return count == 1 ? one : many;
        }

        var lastTwo = Math.Abs(count) % 100;
        var last = lastTwo % 10;
        if (last == 1 && lastTwo != 11)
        {
            return one;
        }

        return last is >= 2 and <= 4 && lastTwo is < 12 or > 14 ? few : many;
    }
}
