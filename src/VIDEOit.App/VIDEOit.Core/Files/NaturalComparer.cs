namespace VIDEOit.Core.Files;

/// <summary>Sorts like Windows Explorer: "img2" before "img10", case-insensitive.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                var si = i;
                var sj = j;
                while (si < x.Length && x[si] == '0')
                {
                    si++;
                }

                while (sj < y.Length && y[sj] == '0')
                {
                    sj++;
                }

                var ei = si;
                var ej = sj;
                while (ei < x.Length && char.IsDigit(x[ei]))
                {
                    ei++;
                }

                while (ej < y.Length && char.IsDigit(y[ej]))
                {
                    ej++;
                }

                var lengthDiff = (ei - si) - (ej - sj);
                if (lengthDiff != 0)
                {
                    return lengthDiff;
                }

                for (int a = si, b = sj; a < ei; a++, b++)
                {
                    if (x[a] != y[b])
                    {
                        return x[a] - y[b];
                    }
                }

                // Same value: fewer leading zeros first.
                var zeros = (si - i) - (sj - j);
                if (zeros != 0)
                {
                    return zeros;
                }

                i = ei;
                j = ej;
                continue;
            }

            var cx = char.ToUpperInvariant(x[i]);
            var cy = char.ToUpperInvariant(y[j]);
            if (cx != cy)
            {
                return string.Compare(x[i].ToString(), y[j].ToString(), StringComparison.CurrentCultureIgnoreCase);
            }

            i++;
            j++;
        }

        return (x.Length - i) - (y.Length - j);
    }
}
