namespace UnityGameTranslator.Manager.Core.Model;

/// <summary>
/// How wide each column of a table is drawn when nobody has set it: a column whose content fits is given exactly its content, and the columns too long for the room share what the others left.
///
/// 🔴 It replaced fixed shares of the window (« 3*,*,*,3* »): a count of three digits took a fifth of a wide window while a path beside it was cut, and both grew together when the window did.
/// A share says how the room is divided; it knows nothing of what a column holds.
///
/// ⚠ Not <c>ListRooms.Share</c> (common), which divides in PROPORTION to the content: right for lists that are all scrolled, wrong here, where a short column squeezed by a tenth is a number
/// cut in half. The short ones are served whole first.
/// </summary>
public static class ColumnWidths
{
    /// <summary>
    /// One width per column: <paramref name="whole"/> when everything fits, otherwise one level every column is cut at, the columns under it staying whole. Never under <paramref name="least"/>
    /// (the column's name), so room under the sum of those overflows and the table scrolls sideways.
    /// </summary>
    /// <param name="whole">What each column needs to show its longest content.</param>
    /// <param name="least">What each column needs to show its name. Not above <paramref name="whole"/>.</param>
    /// <param name="room">The width there is for these columns.</param>
    public static double[] Fit(IReadOnlyList<double> whole, IReadOnlyList<double> least, double room)
    {
        int n = whole.Count;
        var top = new double[n];
        var floor = new double[n];
        for (int i = 0; i < n; i++)
        {
            top[i] = Math.Max(0, whole[i]);
            floor[i] = Math.Min(top[i], Math.Max(0, least[i]));
        }

        if (top.Sum() <= room) return top;
        if (floor.Sum() >= room) return floor;

        // The total is a broken line of the level, rising between two neighbouring floors or ceilings by as many columns as lie open there: the level is on the first segment that reaches the room.
        double At(double level) => Enumerable.Range(0, n).Sum(i => Math.Clamp(level, floor[i], top[i]));
        var marks = floor.Concat(top).Distinct().OrderBy(v => v).ToList();
        double level = marks[^1];
        for (int k = 1; k < marks.Count; k++)
        {
            double reached = At(marks[k]);
            if (reached < room) continue;
            double from = At(marks[k - 1]);
            level = marks[k - 1] + (room - from) * (marks[k] - marks[k - 1]) / (reached - from);
            break;
        }

        var widths = new double[n];
        for (int i = 0; i < n; i++) widths[i] = Math.Clamp(level, floor[i], top[i]);
        return widths;
    }
}
