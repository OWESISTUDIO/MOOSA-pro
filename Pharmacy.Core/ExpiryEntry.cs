using System;
using System.Globalization;

namespace Pharmacy.Core
{
    public static class ExpiryEntry
    {
        // Month-only input is valid through the end of the printed month.
        // Explicit dates from legacy purchases keep their original day.
        public static bool TryRead(string input, out DateTime? value)
        {
            value = null;
            string s = (input ?? "").Trim();
            if (s.Length == 0) return true;
            DateTime day;
            if (DateTime.TryParseExact(s, "dd/MM/yyyy", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out day)) { value = day; return true; }
            if ((s.Length == 5 || s.Length == 7) && s[2] == '/') s = s.Remove(2, 1);
            if (s.Length != 4 && s.Length != 6) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            int m = int.Parse(s.Substring(0,2), CultureInfo.InvariantCulture);
            int y = int.Parse(s.Substring(2), CultureInfo.InvariantCulture);
            if (s.Length == 4) y += 2000;
            if (m < 1 || m > 12 || y < 1) return false;
            value = new DateTime(y, m, DateTime.DaysInMonth(y,m));
            return true;
        }
        public static string Display(DateTime? date)
        {
            if (!date.HasValue) return "";
            DateTime d = date.Value;
            return d.ToString(d.Day == DateTime.DaysInMonth(d.Year,d.Month)
                ? "MM'/'yyyy" : "dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
        }
    }
}
