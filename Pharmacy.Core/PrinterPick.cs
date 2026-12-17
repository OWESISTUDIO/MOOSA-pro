using System;
using System.Collections.Generic;

namespace Pharmacy.Core
{
    // Bill print ke liye asal printer khud chunna.
    // Masla (FAISAL 2026-12-11): Windows ka default printer aksar
    // "Microsoft Print to PDF" hota hai, to F12 par parchi ki jagah
    // PDF save ka option aa jata tha. Ab virtual printers (PDF/XPS/
    // Fax/OneNote) kabhi nahi chune jate — asal printer khud mil
    // jata hai, thermal parchi ke liye thermal/POS printer pehle.
    public static class PrinterPick
    {
        private static readonly string[] VirtualMarkers =
        {
            "print to pdf", "microsoft print", "xps", "fax", "onenote",
            "document writer", "send to", "pdfcreator", "pdf creator",
            "bullzip", "cutepdf", "cute pdf", "dopdf", "foxit pdf",
            "adobe pdf", "virtual", " pdf", "pdf "
        };

        // Naam se thermal/POS parchi wala printer pehchanna.
        // Sirf "58"/"80" substring NAHI: A4 models (Brother
        // HL-L2380DW, Epson L805) mein bhi ye ajata tha aur
        // parchi A4 printer par chali jati thi. 58/80 sirf alag
        // lafz ke tor par (POS-80, "80mm", "Printer 58") gina
        // jata hai — ThermalScore mein check hai.
        private static readonly string[] ThermalMarkers =
        {
            "thermal", "receipt", "58mm", "80mm", "posprinter",
            "xp-", "xp ", "rp-", "rp ", "tm-", "tsp", "bixolon",
            "zj-", "star ", "epson tm", "printer-58", "printer-80",
            "xp80", "xp58", "rp80", "rp58", "pos80", "pos58"
        };

        public static bool IsVirtual(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string n = " " + name.Trim().ToLowerInvariant() + " ";
            if (n.Trim() == "pdf") return true;
            foreach (var m in VirtualMarkers)
                if (n.Contains(m)) return true;
            return false;
        }

        public static bool LooksThermal(string name)
        {
            return ThermalScore(name) > 0;
        }

        private static int ThermalScore(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || IsVirtual(name)) return 0;
            string n = name.Trim().ToLowerInvariant();
            int score = 0;
            foreach (var m in ThermalMarkers)
                if (n.Contains(m)) score++;
            // 58/80 alag token ho (shuru/akhir/space/dash ke sath)
            // to thermal width hai; model number ke beech mein
            // (L2380, L805) nahi.
            if (System.Text.RegularExpressions.Regex.IsMatch(n,
                    @"(^|[\s\-_])(58|80)(mm)?([\s\-_]|$)"))
                score++;
            // "pos" bhi alag lafz ho — "PostScript" driver thermal
            // nahi hai, "POS-80" / "POS Printer" hai.
            if (System.Text.RegularExpressions.Regex.IsMatch(n,
                    @"(^|[\s\-_])pos([\s\-_\d]|$)"))
                score++;
            return score;
        }

        private static string Find(IList<string> names, string wanted)
        {
            if (string.IsNullOrWhiteSpace(wanted)) return null;
            foreach (var n in names)
                if (string.Equals(n, wanted.Trim(), StringComparison.OrdinalIgnoreCase))
                    return n;
            return null;
        }

        // installed: PC par lage saare printers ke naam.
        // savedName: Settings mein chuna hua printer ("" / null = Auto).
        // defaultName: Windows ka default printer.
        // preferThermal: thermal parchi hai (A4 par false).
        // Wapsi: chunna gaya asal printer, ya null agar koi asal
        // printer hai hi nahi (sirf PDF/virtual hain).
        public static string Pick(IList<string> installed, string savedName,
            string defaultName, bool preferThermal)
        {
            var real = new List<string>();
            if (installed != null)
                foreach (var n in installed)
                    if (!string.IsNullOrWhiteSpace(n) && !IsVirtual(n))
                        real.Add(n.Trim());
            if (real.Count == 0) return null;

            // Settings mein khud chuna hua asal printer sab se pehle.
            // (Virtual chuna ho to wo nahi chalega — parchi nahi niklegi.)
            string saved = Find(real, savedName);
            if (saved != null) return saved;

            string def = Find(real, defaultName);

            if (preferThermal)
            {
                // Thermal/POS naam wala pehle, phir Windows default,
                // phir pehla asal printer.
                string best = null;
                int bestScore = 0;
                foreach (var n in real)
                {
                    int s = ThermalScore(n);
                    if (s > bestScore) { bestScore = s; best = n; }
                }
                if (best != null) return best;
                if (def != null) return def;
                return real[0];
            }

            // A4: bara page thermal par na jaye — ghair-thermal pehle.
            if (def != null && !LooksThermal(def)) return def;
            foreach (var n in real)
                if (!LooksThermal(n)) return n;
            if (def != null) return def;
            return real[0];
        }
    }
}
