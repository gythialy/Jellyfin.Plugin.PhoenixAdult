using System;
using System.Globalization;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// Date parsing for scraped text. Always InvariantCulture: the server's culture must not
    /// change how "03/04/2024" or "Mar 4, 2024" is read.
    /// </summary>
    internal static class DateParser
    {
        /// <summary>Formats seen across sites, tried in order by <see cref="TryParseAny"/>.</summary>
        public static readonly string[] CommonFormats =
        {
            "yyyy-MM-dd", "yyyy/MM/dd", "yyyy-M-d", "yyyyMMdd",
            "MM/dd/yyyy", "MM-dd-yyyy", "dd.MM.yyyy", "dd/MM/yyyy",
            "MMM d, yyyy", "MMM dd, yyyy", "MMMM d, yyyy", "MMM d yyyy", "MMM dd yyyy",
            "yyyy MMMM d", "d MMM yyyy", "d MMMM yyyy",
        };

        /// <summary>Exact parse with an explicit format.</summary>
        /// <param name="value">Text to parse.</param>
        /// <param name="format">Single .NET format string.</param>
        /// <returns>The date, or null.</returns>
        public static DateTime? TryParse(string value, string format)
            => !string.IsNullOrWhiteSpace(value)
                && DateTime.TryParseExact(value.Trim(), format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;

        /// <summary>Exact parse against several formats.</summary>
        /// <param name="value">Text to parse.</param>
        /// <param name="formats">Formats to try in order.</param>
        /// <returns>The date, or null.</returns>
        public static DateTime? TryParseExact(string value, params string[] formats)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            return DateTime.TryParseExact(
                value.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;
        }

        /// <summary>Culture-invariant general parse, for free-form text.</summary>
        /// <param name="value">Text to parse.</param>
        /// <returns>The date, or null.</returns>
        public static DateTime? TryParseInvariant(string value)
            => !string.IsNullOrWhiteSpace(value)
                && DateTime.TryParse(value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;

        /// <summary>
        /// Same shape as <see cref="DateTime.TryParse(string, out DateTime)"/> so a site call can be
        /// swapped in place, but always culture-invariant.
        /// </summary>
        /// <param name="value">Text to parse.</param>
        /// <param name="date">Parsed date.</param>
        /// <returns>Whether parsing succeeded.</returns>
        public static bool TryParseInvariant(string value, out DateTime date)
        {
            date = default;
            var parsed = TryParseInvariant(value);
            if (!parsed.HasValue)
            {
                return false;
            }

            date = parsed.Value;
            return true;
        }

        /// <summary>Common formats first, then the invariant general parse.</summary>
        /// <param name="value">Text to parse.</param>
        /// <returns>The date, or null.</returns>
        public static DateTime? TryParseAny(string value)
            => TryParseExact(value, CommonFormats) ?? TryParseInvariant(value);
    }
}
