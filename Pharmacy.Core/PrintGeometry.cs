using System;

namespace Pharmacy.Core
{
    // Parchi ki chaudai ka hisaab (DIP, 96 per inch).
    //
    // Asal masla (FAISAL ki parchi, bar bar): bill ka daayan kinara
    // kat jata tha aur baayen zyada khaali jagah hoti thi. Wajah:
    // thermal printer poora paper print nahi karta — 80mm paper par
    // print head sirf darmiyan ke ~72mm par chalta hai, 58mm par
    // ~48mm. Bill paper ke hisaab se center karne se content
    // printable hisse se bahar chala jata tha.
    //
    // Theek tareeqa: content printable hisse ke ANDAR rakho, us ke
    // bilkul center mein, aur donon taraf mehfooz margin chhoro.
    // Printer se asal printable area (origin + width) mil jaye to
    // wahi istemal hota hai; na mile to aam POS printer ke hisaab
    // se andaza lagta hai. Content pehle se tang bhi hai (252 ki
    // jagah 240) taake driver ki chhoti moti shift/scale par bhi
    // kinara na kate — sirf center karna kaafi nahi tha.
    public class ThermalGeometry
    {
        public double PageWidth;    // poora paper
        public double ContentWidth; // bill ka asal content
        public double LeftPad;      // paper ke baayen kinare se
        public double RightPad;     // paper ke daayen kinare tak
        public double PrintableLeft;
        public double PrintableWidth;
        public double LeftMarginInPrintable
        { get { return LeftPad - PrintableLeft; } }
        public double RightMarginInPrintable
        { get { return PrintableLeft + PrintableWidth - (LeftPad + ContentWidth); } }
    }

    public static class PrintGeometry
    {
        // Har taraf printable hisse ke andar kam az kam itna margin
        // (12 DIP = 3.2mm) — driver shift ho bhi jaye to kinara
        // mehfooz rahe.
        public const double SafeMargin = 12.0;

        // Parchi ke oopar/neeche ki jagah (DIP). Oopar pehle
        // 20/24 DIP tha aur printer ka apna top margin us par
        // aur jud jata tha — bill se pehle lambi khaali jagah
        // ati thi (FAISAL). Ab oopar sirf itna ke naam kinare
        // se na kate. Neeche notes ke baad cutter ki mehfooz
        // jagah hai, lekin lambi khaali dum nahi — teesra note
        // parchi ke aakhir mein mukammal khatam hota hai.
        public static double ThermalTopPad(bool small)
        {
            // Zero (FAISAL ki asal parchi: oopar ~55mm khaali).
            // Printer ka apna top margin/feed hi kaafi hai;
            // software ki taraf se oopar kuch nahi jodte.
            return 0.0;
        }

        // Driver ke supported paper sizes mein se content ke
        // liye sab se chhoti height jo content se bari ho —
        // chahe kitni hi bari ho. Wajah (FAISAL ki asal parchi
        // 2026-12-16, bina naam/phone/address ke bhi oopar
        // lambi khaali jagah): custom height driver ignore kar
        // deta hai aur apne default lambay paper (masalan
        // 80x210 ya 80x297) par page ko center karke print
        // karta hai — bill se pehle khaali jagah aa jati hai.
        // Pehle height content se 40mm se zyada bari ho to
        // custom size par gir jate thay, aur wohi centering
        // oopar khaali jagah banati thi. Ab hamesha supported
        // size chunte hain aur document ki height bhi wahi
        // rakhte hain, taake content hamesha oopar se shuru
        // ho; jo khaali jagah bache woh notes ke neeche jati
        // hai, bill se pehle kabhi nahi. Supported size hi na
        // mile to 0 — tab custom size aakhri raasta hai.
        public static double ChooseMediaHeight(double contentH,
            System.Collections.Generic.IEnumerable<double> heights)
        {
            double best = 0;
            if (heights != null)
                foreach (double h in heights)
                    if (h >= contentH && (best == 0 || h < best))
                        best = h;
            return best;
        }
        public const double ThermalBottomPad = 18.0;
        // Notes ke baad khaali feed paragraph ki height:
        // 10pt line (x1.25) + 6 margin.
        public const double ThermalNoteFeed = 18.5;

        public static ThermalGeometry Thermal(int sizeMm,
            double? imageableOrigin, double? imageableWidth)
        {
            bool small = sizeMm == 58;
            double pageW = small ? 219 : 302;            // 58/80mm
            // Aam POS printer ka printable hissa: 80mm par ~72mm
            // (272 DIP), 58mm par ~48mm (181 DIP), paper ke center
            // mein.
            double printW = small ? 181 : 272;
            double origin = (pageW - printW) / 2.0;
            if (imageableWidth.HasValue && imageableWidth.Value > 80 &&
                imageableWidth.Value <= pageW + 40)
            {
                printW = imageableWidth.Value;
                origin = imageableOrigin.HasValue
                    ? Math.Max(0, Math.Min(imageableOrigin.Value, pageW - 40))
                    : Math.Max(0, (pageW - printW) / 2.0);
            }
            // Content ki zyada se zyada chaudai: printable se
            // mehfooz margin nikaal kar, aur had se zyada chaura
            // kabhi nahi (80mm: 240 DIP = 63.5mm, 58mm: 156 DIP =
            // 41.3mm) taake har driver par kinara mehfooz rahe.
            double maxContent = small ? 156 : 240;
            double contentW = Math.Min(maxContent, printW - 2 * SafeMargin);
            contentW = Math.Max(100, contentW);
            // Printable hisse ke bilkul center mein.
            double left = origin + (printW - contentW) / 2.0;
            return new ThermalGeometry
            {
                PageWidth = pageW,
                ContentWidth = contentW,
                LeftPad = left,
                RightPad = pageW - left - contentW,
                PrintableLeft = origin,
                PrintableWidth = printW
            };
        }

        // A4: 794 DIP chaura, content 706, donon taraf 44 DIP
        // (11.6mm) — aam A4 printer ke ~5mm margin se kahin andar.
        public static ThermalGeometry A4()
        {
            return new ThermalGeometry
            {
                PageWidth = 794,
                ContentWidth = 706,
                LeftPad = 44,
                RightPad = 44,
                PrintableLeft = 19,
                PrintableWidth = 756
            };
        }
    }

    // Parchi ke text ka hisaab: koi value kate nahi, ghayab na ho.
    // Ye hisaab yahan (Core) hai taake tests se verify ho; WPF
    // wali asal naap (FormattedText) PrintService mein hai, ye
    // us ka mehfooz andaza/fallback hai.
    public static class PrintLayout
    {
        // Bina space wala lamba lafz khaane se bahar na nikle:
        // beech mein zero-width break daal dete hain taake doosri
        // line mein wrap ho jaye, dikhne mein lafz waisa hi rahe.
        public static string BreakLongWords(string text, int maxRun)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            if (maxRun < 2) maxRun = 2;
            var words = text.Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                if (words[i].Length <= maxRun) continue;
                var sb = new System.Text.StringBuilder();
                for (int j = 0; j < words[i].Length; j++)
                {
                    if (j > 0 && j % maxRun == 0) sb.Append('\u200B');
                    sb.Append(words[i][j]);
                }
                words[i] = sb.ToString();
            }
            return string.Join(" ", words);
        }

        // Ek line mein takreeban kitne harf ayenge. Hisaab Segoe
        // UI ke asal ausat se halka sa chaura hai (bold ausat
        // ~0.53em, ank tabular ~0.55em) — lines ka andaza zyada
        // banta hai, kam nahi, lekin itna zyada bhi nahi ke
        // parchi ke neeche lambi khaali dum aa jaye. Height kam
        // parne se neeche wale notes kat jate thay.
        public static double CharsPerLine(double innerWidth, double fontSize,
            bool bold, bool upperCase = false)
        {
            if (innerWidth <= 0 || fontSize <= 0) return 1;
            double perChar = upperCase ? 0.68 : (bold ? 0.56 : 0.52);
            return Math.Max(1.0, innerWidth / (fontSize * perChar));
        }

        // Text kitni lines mein wrap hoga — lafz-ba-lafz greedy
        // wrap, bina space wala lamba lafz tukron mein. Sirf
        // kul harf ginne se andaza kam par jata tha (lafz agli
        // line par chala jata hai, jagah khaali reh jati hai).
        public static int EstimateLines(string text, double charsPerLine)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            if (charsPerLine < 1) charsPerLine = 1;
            int lines = 1;
            double used = 0;
            foreach (string word in text.Split(' '))
            {
                if (word.Length == 0) continue;
                double w = word.Length;
                if (used > 0)
                {
                    if (used + 1 + w <= charsPerLine) { used += 1 + w; continue; }
                    lines++; used = 0;
                }
                // Line ki shuruaat: lamba lafz tukron mein wrap hoga.
                while (w > charsPerLine) { lines++; w -= charsPerLine; }
                used = w;
            }
            return lines;
        }

        // Bara number khaane se bahar na jaye: font itna chhota
        // ke poora number ek line mein khaane ke andar aye.
        // Floor 5 DIP hai — sirf had se bare number par; pehle
        // floor 7 tha, us par bhi number do lines mein toot
        // jata tha (value kat-ti nahi thi, lekin parhna mushkil).
        public static double FitFontSize(int textLength, double baseSize,
            double innerWidth, bool bold)
        {
            if (textLength <= 0 || innerWidth <= 0) return baseSize;
            // Segoe UI bold asal mein chaura hai: 0.60 hisaab se
            // "Qty"/"136.00" khaane mein fit samjha gaya lekin asal
            // parchi par do lines mein toot gaya. 0.70 mehfooz hai.
            double perChar = bold ? 0.70 : 0.62;
            double fit = innerWidth / (textLength * perChar);
            return Math.Max(5.0, Math.Min(baseSize, fit));
        }

        // FREE bonus parchi par saaf dikhe (FAISAL: bill par
        // "+1 free" likha aye). Thermal par Qty sirf plain paid
        // units hai, is liye free ka nishan Description ke sath
        // jata hai — free-only line par Qty 0 ke sath ye na ho
        // to customer ko pata hi nahi chalta maal mila hai.
        public static string FreeSuffix(int freeQty)
        {
            return freeQty > 0 ? " (+" + freeQty + " free)" : "";
        }

        // Discount ke do hisse: item-wise aur bill-level. Dono
        // hon to parchi par alag alag rows — ek hi row par
        // "Discount 5%:" likh kar item+bill ki kul rakam dikhana
        // gumrah-kun tha (5% Gross par nahi banta tha).
        public static bool DiscountSplit(decimal totalDiscount,
            decimal itemDiscount, out decimal billPart)
        {
            billPart = Math.Max(0m, totalDiscount - itemDiscount);
            return itemDiscount > 0m && billPart > 0m;
        }

        // Walk-in cash: total se kam cash diya ho to Wapsi 0 ki
        // jagah Baqi (Due) dikhe — pehle kam cash par bhi
        // "Wapsi 0" ata tha, baqi rakam kahin nahi dikhti thi.
        public static bool CashIsDue(decimal cash, decimal total, out decimal amount)
        {
            if (cash < total) { amount = total - cash; return true; }
            amount = cash - total;
            return false;
        }
    }
}
