using System;
using System.Collections.Generic;
using System.Globalization;

namespace Bitwave.Audio
{
    /// <summary>
    /// Everything that a song follows from, as a line of text that can be copied and read back. It looks like
    /// "29 Dec 2026, 23:58:26". Formulas other than z^2 + c come behind that, with a semicolon before each. They are null
    /// when the text does not have them.
    /// </summary>
    public sealed record SongName(Int64 Series, Int64 Index, String? Formula, String? Inner)
    {
        private const Int64 Largest = 99991231235959;
        private const String AsNumber = "yyyyMMddHHmmss";

        private static readonly String[] Months = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

        /// <summary>The date and time that the number stands for, or the number itself when it is not one.</summary>
        public static String Show(Int64 series, Int64 index)
        {
            String text = series.ToString(CultureInfo.InvariantCulture);
            if (DateTime.TryParseExact(text, AsNumber, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date))
            {
                text = date.ToString("d MMM yyyy, HH:mm:ss", CultureInfo.InvariantCulture);
            }

            return index == 0 ? text : String.Create(CultureInfo.InvariantCulture, $"{text}, song {index + 1}");
        }

        public static String Show(Int64 series, Int64 index, SongRules rules)
        {
            String text = Show(series, index);
            return rules.Set.IsPlain && rules.Inner.Set.IsPlain ? text : $"{text}; {SongRules.Show(rules.Set)}; {SongRules.Show(rules.Inner.Set)}";
        }

        /// <summary>Reads what Show writes, and 2026-12-29 23:58:26 as well. Gives null when it is something else.</summary>
        public static SongName? Read(String text)
        {
            String[] pieces = text.Split(';', 3);
            List<Int64> numbers = new List<Int64>();
            Int64 month = 0;
            Int64 index = 0;
            Boolean song = false;
            foreach (String word in Words(pieces[0]))
            {
                if (Char.IsAsciiDigit(word[0]))
                {
                    if (!Int64.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out Int64 number))
                    {
                        return null;
                    }

                    if (song)
                    {
                        index = number - 1;
                        song = false;
                    }
                    else
                    {
                        numbers.Add(number);
                    }

                    continue;
                }

                String lower = word.ToLowerInvariant();
                Int32 found = lower.Length < 3 ? -1 : Array.IndexOf(Months, lower.Substring(0, 3));
                if (lower == "song")
                {
                    song = true;
                }
                else if (found >= 0 && month == 0)
                {
                    // The day comes first here, and the year first in the number.
                    month = found + 1;
                }
                else if (lower is not ("t" or "endless" or "dyadic" or "visualizer"))
                {
                    return null;
                }
            }

            Int64? series = month > 0 && numbers.Count == 5
                ? Number(numbers[1], month, numbers[0], numbers[2], numbers[3], numbers[4])
                : month == 0 && numbers.Count == 6
                ? Number(numbers[0], numbers[1], numbers[2], numbers[3], numbers[4], numbers[5])
                : month == 0 && numbers.Count == 1 && numbers[0] is >= 1 and <= Largest ? numbers[0] : null;
            if (series == null || song || index is < 0 or > Int32.MaxValue)
            {
                return null;
            }

            return new SongName(series.Value, index, pieces.Length > 1 ? pieces[1].Trim() : null, pieces.Length > 2 ? pieces[2].Trim() : null);
        }

        private static Int64? Number(Int64 year, Int64 month, Int64 day, Int64 hour, Int64 minute, Int64 second)
        {
            String text = String.Create(CultureInfo.InvariantCulture, $"{year:0000}{month:00}{day:00}{hour:00}{minute:00}{second:00}");
            Boolean right = DateTime.TryParseExact(text, AsNumber, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
            return right ? Int64.Parse(text, CultureInfo.InvariantCulture) : null;
        }

        /// <summary>The pieces of the text that are all letters or all digits.</summary>
        private static IEnumerable<String> Words(String text)
        {
            Int32 at = 0;
            while (at < text.Length)
            {
                Int32 from = at;
                if (Char.IsAsciiDigit(text[at]))
                {
                    while (at < text.Length && Char.IsAsciiDigit(text[at]))
                    {
                        at++;
                    }
                }
                else if (Char.IsLetter(text[at]))
                {
                    while (at < text.Length && Char.IsLetter(text[at]))
                    {
                        at++;
                    }
                }
                else
                {
                    at++;
                    continue;
                }

                yield return text.Substring(from, at - from);
            }
        }
    }
}
