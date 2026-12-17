using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Pharmacy.Core
{
    // ============================================================
    // Voice Assistant (FAISAL: Jarvis/Skydive jaisa — bolen,
    // screen par kaam hota dikhe). Ye file awaaz ko nahi, boli
    // hui baat (text) ko samajhti hai: Roman Urdu, Urdu script
    // aur English mix, teeno. Awaaz se text banana App ki
    // zimmedari hai (offline recognizer); yahan se har jumla
    // saaf commands mein badal jata hai jinhen App screen par
    // ek ek karke chalata hai.
    //
    // Usool (FAISAL ke rulings):
    //  - Jis cheez ki baat na ho, wo skip / 0 rahegi — khud se
    //    discount/rate/free/GST kabhi nahi lagega.
    //  - Do discount hain: pehla phir doosra, dono bol sakte
    //    hain ("12 percent aur 2 percent discount").
    //  - Ek jumle mein kai kaam: "wholesale bill banao,
    //    panadol 2 dabba 12 percent discount, print karo".
    //  - Dawai ka naam adhoora/ghalat suna jaye to fuzzy match;
    //    do dawaiyan qareeb hon to App poochega, andaza nahi
    //    lagayega (galat dawai bill par kabhi nahi).
    // ============================================================

    public enum VoiceAction
    {
        Unknown,
        Navigate,        // Text = screen key (Billing/Drafts/...)
        NewBill,         // Mode = Wholesale/Retail ya khaali
        SetMode,         // Mode = Wholesale/Retail
        AddMedicine,     // Text = dawai ka suna hua naam + fields
        SetLineField,    // select/aakhri row ke fields badlen
        DeleteLine,
        Print,
        Save,
        Draft,
        LastBill,
        Undo,
        Redo,
        TodaySale,
        Shortcuts,
        Refresh,
        Help,
        StopVoice,
        SetParty,        // Text = party ka naam
        SetCash,         // Number
        SetPaid,         // Number
        SetBillDiscount, // Number (+ Percent flag)
        SearchMedicine,  // Text = query (Medicines screen)
        MedicineFilter,  // Text = Low/Expiry/Expired/NoStock/Locked/All
        RateHistory,     // F9
        PurchaseHistory, // F8
        EditMedicine,    // F3
        Logout
    }

    public class VoiceCommand
    {
        public VoiceAction Action = VoiceAction.Unknown;
        public string Text = "";       // naam / screen / query
        public string Mode = "";       // Wholesale / Retail
        public string Heard = "";      // asal jumla (screen par dikhane ke liye)
        // Bill row ke fields — null = baat nahi hui, skip/0.
        public int? Dabba;
        public int? Loose;
        public int? FreeDabba;
        public int? FreeLoose;
        public decimal? Rate;
        public decimal? Disc1;
        public decimal? Disc2;
        public decimal? Gst;
        public decimal? Number;        // cash/paid/bill discount
        public bool Percent;           // bill discount % mein hai
        public bool BareQty;           // sirf number bola, dabba/loose nahi kaha
        public bool CreateParty;       // "nayi party banao X" — wazeh hukm

        public bool HasLineFields
        {
            get
            {
                return Dabba.HasValue || Loose.HasValue || FreeDabba.HasValue ||
                       FreeLoose.HasValue || Rate.HasValue || Disc1.HasValue ||
                       Disc2.HasValue || Gst.HasValue;
            }
        }
    }

    public static class VoiceParser
    {
        // ---------- Numbers: Urdu/Roman/English alfaaz ----------
        private static readonly Dictionary<string, decimal> NumberWords =
            new Dictionary<string, decimal>
        {
            { "zero", 0 }, { "sifar", 0 }, { "ek", 1 }, { "aik", 1 }, { "one", 1 },
            { "do", 2 }, { "two", 2 }, { "teen", 3 }, { "three", 3 },
            { "char", 4 }, { "chaar", 4 }, { "four", 4 },
            { "panch", 5 }, { "paanch", 5 }, { "five", 5 },
            { "chhe", 6 }, { "chay", 6 }, { "six", 6 },
            { "saat", 7 }, { "seven", 7 }, { "aath", 8 }, { "eight", 8 },
            { "nau", 9 }, { "nine", 9 }, { "das", 10 }, { "ten", 10 },
            { "gyarah", 11 }, { "eleven", 11 }, { "barah", 12 }, { "twelve", 12 },
            { "terah", 13 }, { "thirteen", 13 }, { "chaudah", 14 }, { "fourteen", 14 },
            { "pandrah", 15 }, { "fifteen", 15 }, { "solah", 16 }, { "sixteen", 16 },
            { "satrah", 17 }, { "seventeen", 17 }, { "atharah", 18 }, { "eighteen", 18 },
            { "unnis", 19 }, { "nineteen", 19 }, { "bees", 20 }, { "twenty", 20 },
            { "ikkees", 21 }, { "baees", 22 }, { "teees", 23 }, { "chaubees", 24 },
            { "pachis", 25 }, { "pachees", 25 }, { "twentyfive", 25 },
            { "chhabis", 26 }, { "sattais", 27 }, { "athais", 28 }, { "untis", 29 },
            { "tees", 30 }, { "thirty", 30 }, { "ikattis", 31 }, { "battis", 32 },
            { "taintis", 33 }, { "chauntis", 34 }, { "paintis", 35 },
            { "chhattis", 36 }, { "saintis", 37 }, { "arttis", 38 }, { "untalis", 39 },
            { "chalis", 40 }, { "forty", 40 }, { "iktalis", 41 }, { "bayalis", 42 },
            { "taintalis", 43 }, { "chavalis", 44 }, { "paintalis", 45 },
            { "chhiyalis", 46 }, { "saintalis", 47 }, { "artalis", 48 }, { "unchas", 49 },
            { "pachas", 50 }, { "fifty", 50 }, { "ikawan", 51 }, { "bawan", 52 },
            { "tirpan", 53 }, { "chauwan", 54 }, { "pachpan", 55 }, { "chhappan", 56 },
            { "satawan", 57 }, { "athawan", 58 }, { "unsath", 59 },
            { "saath", 60 }, { "sixty", 60 }, { "iksath", 61 }, { "basath", 62 },
            { "tirsath", 63 }, { "chausath", 64 }, { "painsath", 65 },
            { "chhiyasath", 66 }, { "sarsath", 67 }, { "arsath", 68 }, { "unhattar", 69 },
            { "sattar", 70 }, { "seventy", 70 }, { "ikhattar", 71 }, { "bahattar", 72 },
            { "tihattar", 73 }, { "chauhattar", 74 }, { "pachhattar", 75 },
            { "chhihattar", 76 }, { "sathattar", 77 }, { "athhattar", 78 }, { "unasi", 79 },
            { "assi", 80 }, { "eighty", 80 }, { "ikkasi", 81 }, { "bayasi", 82 },
            { "tirasi", 83 }, { "chaurasi", 84 }, { "pachasi", 85 }, { "chhiyasi", 86 },
            { "satasi", 87 }, { "athasi", 88 }, { "navasi", 89 },
            { "nawway", 90 }, { "ninety", 90 }, { "ikkanway", 91 }, { "banway", 92 },
            { "tiranway", 93 }, { "chauranway", 94 }, { "pachanway", 95 },
            { "chhiyanway", 96 }, { "satanway", 97 }, { "athanway", 98 }, { "ninanway", 99 },
        };

        // Urdu script ke aam alfaaz -> Roman (recognizer Urdu
        // script de to bhi wohi samajh aye).
        private static readonly Dictionary<string, string> UrduWords =
            new Dictionary<string, string>
        {
            { "بل", "bill" }, { "پرنٹ", "print" }, { "ڈبہ", "dabba" },
            { "ڈبے", "dabba" }, { "دوا", "dawai" }, { "دوائی", "dawai" },
            { "نیا", "naya" }, { "بناؤ", "banao" }, { "بنا", "bana" },
            { "کرو", "karo" }, { "کردو", "kardo" }, { "لگاؤ", "lagao" },
            { "ہٹاؤ", "hatao" }, { "کھولو", "kholo" }, { "دکھاؤ", "dikhao" },
            { "فیصد", "percent" }, { "رعایت", "discount" },
            { "ہول", "wholesale" }, { "ریٹیل", "retail" },
            { "ایک", "ek" }, { "دو", "do" }, { "تین", "teen" },
            { "چار", "char" }, { "پانچ", "paanch" }, { "چھ", "chhe" },
            { "سات", "saat" }, { "آٹھ", "aath" }, { "نو", "nau" },
            { "دس", "das" }, { "بیس", "bees" }, { "تیس", "tees" },
            { "چالیس", "chalis" }, { "پچاس", "pachas" }, { "سو", "sau" },
            { "ہزار", "hazar" }, { "مفت", "free" }, { "آج", "aaj" },
            { "فروخت", "sale" }, { "اسٹاک", "stock" }, { "کھاتہ", "khata" },
            { "بند", "band" }, { "مدد", "madad" }, { "واپس", "wapis" },
            { "سیل", "wholesale" }, { "ہولسیل", "wholesale" },
            { "گولی", "goli" }, { "گولیاں", "goliyan" },
            { "لوز", "loose" }, { "ڈسکاؤنٹ", "discount" },
            { "ریٹ", "rate" }, { "کیش", "cash" },
            { "پارٹی", "party" }, { "کسٹمر", "customer" },
            { "نام", "naam" }, { "لکھ", "likh" }, { "لکھو", "likho" },
            { "لکھدو", "likhdo" }, { "نئی", "nayi" },
            { "گاہک", "gahak" }, { "رہنے", "rehne" }, { "چھوڑ", "chor" },
            { "سیو", "save" }, { "ڈرافٹ", "draft" },
            { "کروں", "karo" }, { "کر", "kar" },
            { "گیارہ", "gyarah" }, { "بارہ", "barah" },
            { "تیرہ", "terah" }, { "چودہ", "chaudah" },
            { "پندرہ", "pandrah" }, { "سولہ", "solah" },
            { "سترہ", "satrah" }, { "اٹھارہ", "atharah" },
            { "انیس", "unnis" }, { "اکیس", "ikkees" },
            { "بائیس", "baees" }, { "پچیس", "pachis" },
            { "ساٹھ", "saath" },
            { "ستر", "sattar" }, { "اسی", "assi" },
            { "نوے", "nawway" }, { "چھبیس", "chhabis" },
            // Whisper ki aam ghaltiyan (FAISAL ki asal awaaz
            // par test karke mili hain, 2026-12-16): syrup ko
            // چیرپ/شیرب, دس ko دارسہ/داشر, بیس ko بیز,
            // تیس ko تیز, بارہ ko بارا, پرسنٹ ko پرسائنٹ
            // sun leta hai. Ye seedha sahi lafz ban jayen to
            // jumla samajh aata hai.
            { "پرسنٹ", "percent" }, { "پرسائنٹ", "percent" },
            { "پرسائن", "percent" }, { "فیصدی", "percent" },
            { "سیرپ", "syrup" }, { "شیرب", "syrup" },
            { "چیرپ", "syrup" }, { "چیرب", "syrup" },
            { "صیرب", "syrup" }, { "شربت", "syrup" },
            { "ٹیبلٹ", "tablet" }, { "کیپسول", "capsule" },
            { "کالپول", "calpol" }, { "گالپول", "calpol" },
            { "کارپول", "calpol" }, { "قلپول", "calpol" },
            { "بروفین", "brufen" }, { "روفین", "brufen" },
            { "پروفین", "brufen" },
            { "آگمنٹن", "augmentin" }, { "اگمینڈن", "augmentin" },
            { "عگمیندن", "augmentin" }, { "آگمینٹن", "augmentin" },
            { "پیناڈول", "panadol" },
            { "داس", "das" }, { "داشر", "das" },
            { "دارسہ", "das" }, { "دارسا", "das" },
            { "داشت", "das" }, { "داؤس", "das" },
            { "بیز", "bees" }, { "تیز", "tees" },
            { "ٹیس", "tees" }, { "بارا", "barah" },
            { "دسکاؤنٹ", "discount" }, { "دیسکاؤنٹ", "discount" },
            { "دسکاون", "discount" }, { "دیسکا", "discount" },
            { "ارڈسکاؤنٹ", "discount" }, { "اردسکاؤنٹ", "discount" },
            { "اورڈسکاؤنٹ", "discount" },
            { "سب", "sab" }, { "اوپر", "opar" },
            { "اور", "aur" }, { "پھر", "phir" },
            { "دیں", "den" }, { "کردیں", "karden" },
            { "فری", "free" }, { "میں", "mein" },
            { "برسنٹ", "percent" }, { "پنچ", "paanch" },
            { "کردے", "kardo" }, { "دارسے", "das" },
            { "دسکاؤن", "discount" }, { "اسکو", "isko" }, { "رپورٹ", "report" },
            { "رپورٹس", "reports" }, { "ہفتہ", "hafta" },
            { "ہفتے", "hafta" }, { "مہینہ", "mahina" },
            { "مہینے", "mahina" }, { "پورے", "poora" },
            { "پوری", "poora" }, { "پورا", "poora" },
            { "اسکل", "isko" }, { "جو", "jo" }, { "پر", "par" },
            // "اس کوجوہ پرنٹ کرتے پر" (upload.mp3 ki asal
            // transcript): matlab "isko print kar do" tha,
            // lekin "kojoh krte" naam ki jhooti dawai ban
            // gayi thi. کوجوہ = isko ki bigri shakal,
            // کرتے = karte (filler, dawai ka naam nahi).
            { "کوجوہ", "isko" }, { "کرتے", "karte" },
            // "بروفین دی رب دس" (upload.ogg): syrup ko
            // "di rb" suna gaya tha. Normalize mein di+rb
            // mil kar syrup banta hai; akelay bigre lafz bhi.
            { "دی", "di" }, { "رب", "rb" },
            { "dirb", "syrup" }, { "sirb", "syrup" },
            { "sirab", "syrup" }, { "serb", "syrup" },
            // Hukm wale alfaaz ki saari aam shaklen (FAISAL
            // 2026-12-17): print kar / karo / kar do / karen /
            // isko print karo — har cheez ke sath har tarah
            // kehne par wohi kaam ho. Whisper Urdu script
            // deta hai, is liye script shaklen yahan aur
            // Roman shaklen RomanWords mein ek hi canonical
            // lafz banti hain.
            { "کریں", "karen" }, { "کیجیے", "kijiye" },
            { "کیجئے", "kijiye" },  { "کرلیں", "karlen" },
            { "کرلو", "karlo" }, { "کرنا", "karna" },
            { "کرنے", "karne" },
            { "دے", "de" },
            { "لیں", "len" }, { "لو", "lo" },
            { "نکالو", "nikalo" }, { "نکال", "nikalo" },
            { "نکالیں", "nikalo" }, { "نکالدو", "nikalo" },
            { "چھاپو", "chhaap" }, { "چھاپ", "chhaap" },
            { "چھاپیں", "chhaap" }, { "پرچی", "parchi" },
            { "رسید", "parchi" }, { "محفوظ", "save" },
            { "مٹاؤ", "mitao" }, { "مٹا", "mitao" },
            { "دکھا", "dikhao" }, { "دکھادو", "dikhao" },
            { "دکھائیں", "dikhao" }, { "کھول", "kholo" },
            { "کھولدو", "kholo" }, { "کھولیں", "kholo" },
            { "تلاش", "talash" }, { "ڈھونڈو", "dhoondo" },
            { "ڈھونڈ", "dhoondo" }, { "ڈھونڈھ", "dhoondo" },
            { "شامل", "shamil" }, { "ڈالو", "daalo" },
            { "ڈال", "daalo" }, { "لگادو", "lagao" },
            { "لگا", "lagao" }, { "ہٹادو", "hatao" },
            { "ہٹا", "hatao" }, { "بدلو", "badlo" },
            { "بدل", "badlo" }, { "تبدیل", "badlo" },
            { "بنادو", "banao" }, { "بنائیں", "banao" },
            { "شروع", "shuru" }, { "آغاز", "shuru" },
            { "نہیں", "nahi" }, { "مت", "mat" }, { "نہ", "na" },
            { "روکو", "roko" }, { "روک", "roko" },
            { "بس", "bas" }, { "ابھی", "abhi" }, { "ذرا", "zara" },
            { "جلدی", "jaldi" }, { "فوراً", "foran" },
            { "فورا", "foran" }, { "دوبارہ", "dobara" },
            { "آگے", "aage" }, { "پیچھے", "peeche" },
            { "نیچے", "neeche" }, { "اس", "is" },
            { "اسے", "isko" },
            { "یہ", "ye" }, { "وہ", "wo" }, { "والا", "wala" },
            { "والی", "wali" }, { "والے", "walay" },
            { "چاہیے", "chahiye" }, { "چاہتا", "chahta" },
            { "مہربانی", "please" }, { "پلیز", "please" },
            { "دوائیاں", "dawaiyan" }, { "دوائیں", "dawaiyan" },
            { "ختم", "khatam" }, { "تازہ", "taaza" }, { "شکریہ", "shukriya" },
            { "دیسکاؤن", "discount" },
            { "کرتا", "karte" }, { "چھرپ", "syrup" },
            { "قالپول", "calpol" }, { "فریمے", "free" },
            { "فریمیں", "free" },
            // Purchase / tabs (FAISAL 2026-12-17 screenshot:
            // "برچیز کنو" dawai ban gaya tha, matlab "purchase
            // karo" tha; log mein wholesale "حول سیل" suna).
            { "پرچیز", "purchase" }, { "برچیز", "purchase" },
            { "پرچس", "purchase" }, { "برچس", "purchase" },
            { "پرجیز", "purchase" }, { "خرید", "purchase" },
            { "خریداری", "purchase" }, { "کنو", "karo" },
            { "حول", "wholesale" }, { "بنای", "banao" },
            { "بنائے", "banao" }, { "بنائی", "banao" },
            { "بلنگ", "billing" }, { "ڈرافٹس", "drafts" },
            { "سپلائر", "supplier" }, { "سپلائرز", "suppliers" },
            { "پارٹیاں", "parties" }, { "سیٹنگ", "settings" },
            { "سیٹنگز", "settings" }, { "ایڈمن", "admin" },
            { "اسکرین", "screen" }, { "ٹیب", "screen" },
            { "کھاتے", "khate" },
            { "دار", "das" }, { "سے", "se" },
            { "دیرپ", "syrup" }, { "دیرب", "syrup" },
            { "نیو", "new" }, { "اوڈ", "wholesale" },
        };

        // Roman Urdu ki wohi shaklen: karein/karain/kren,
        // karlo/karlen, nikaalo, chhaapo, dikhaado waghaira
        // sab ek canonical lafz. Is se har combination
        // ("print kar", "print karo", "print kar do",
        // "print karen", "isko print kar dijiye") ek hi
        // hukm banta hai, har jagah alag list nahi rakhni
        // parti.
        private static readonly Dictionary<string, string> RomanWords =
            new Dictionary<string, string>
        {
            { "karein", "karen" }, { "karain", "karen" },
            { "kren", "karen" }, { "krein", "karen" },
            { "krain", "karen" }, { "krn", "karen" },
            { "kijye", "kijiye" }, { "kijie", "kijiye" },
            { "dijiye", "kijiye" }, { "dijye", "kijiye" },
            { "kardain", "karden" }, { "krdain", "karden" },
            { "karden", "karden" }, { "kardein", "karden" },
            { "kardena", "kardo" }, { "krdena", "kardo" },
            { "karlo", "karlo" }, { "krlo", "karlo" },
            { "karlen", "karlen" }, { "karlein", "karlen" },
            { "karlain", "karlen" }, { "krlen", "karlen" },
            { "kro", "karo" }, { "krdo", "kardo" },
            { "kr", "kar" }, { "karna", "karna" },
            { "karne", "karne" }, { "karte", "karte" },
            { "dedo", "dedo" }, { "dedain", "karden" },
            { "nikaalo", "nikalo" }, { "nikal", "nikalo" },
            { "nikaal", "nikalo" }, { "nikalen", "nikalo" },
            { "nikalein", "nikalo" }, { "nikaldo", "nikalo" },
            { "chhaapo", "chhaap" }, { "chhap", "chhaap" },
            { "chap", "chhaap" }, { "chaap", "chhaap" },
            { "chhapdo", "chhaap" }, { "chhaapdo", "chhaap" },
            { "raseed", "parchi" }, { "rasid", "parchi" },
            { "mehfooz", "save" }, { "mahfooz", "save" },
            { "mitado", "mitao" }, { "mita", "mitao" },
            { "dikhaado", "dikhao" }, { "dikhado", "dikhao" },
            { "dikha", "dikhao" }, { "dikhaen", "dikhao" },
            { "dikhayen", "dikhao" }, { "kholdo", "kholo" },
            { "khol", "kholo" }, { "kholen", "kholo" },
            { "dhundo", "dhoondo" }, { "dhoondho", "dhoondo" },
            { "dhundho", "dhoondo" }, { "talaash", "talash" },
            { "lagado", "lagao" }, { "lagaado", "lagao" },
            { "hatado", "hatao" }, { "hata", "hatao" },
            { "daaldo", "daalo" }, { "daldo", "daalo" },
            { "banado", "banao" }, { "banaado", "banao" },
            { "banayen", "banao" }, { "banaen", "banao" },
            { "nahin", "nahi" }, { "nhn", "nahi" },
            { "nahi", "nahi" }, { "mat", "mat" },
            { "forun", "foran" }, { "fauran", "foran" },
            { "dobarah", "dobara" }, { "shukria", "shukriya" },
            { "brchiz", "purchase" }, { "purchiz", "purchase" },
            { "parchiz", "purchase" }, { "purches", "purchase" },
            { "khareed", "purchase" }, { "kharid", "purchase" },
            { "holsale", "wholesale" }, { "wholesail", "wholesale" },
            { "holesale", "wholesale" },
            // Typed/Whisper "aur" aksar "our"/"or" ban jata hai
            // (FAISAL typed: "discount 12 our 2" par "our"
            // dawai ban gaya tha, 2026-12-17).
            { "our", "aur" }, { "or", "aur" },
        };

        private static readonly HashSet<string> StopWords = new HashSet<string>
        {
            "karo", "kardo", "kar", "karte", "krte", "do", "de", "den", "karden", "please", "zara",
            "kro", "krdo", "kr", "kren", "krain", "karain", "kijiye",
            "mujhe", "mera", "meri", "hai", "hain", "ho", "jayega", "jaye",
            "lagao", "laga", "lagana", "add", "shamil", "daalo", "dalo",
            "banao", "bana", "banana", "chahiye", "chahta", "chahti",
            "wala", "wali", "walay", "ko", "ka", "ki", "ke", "mein", "me",
            "par", "per", "aur", "phir", "bhi", "ab", "ye", "yeh", "wo",
            "is", "us", "as", "isko", "usko", "jo", "ek", "dawai", "medicine", "item", "please",
            "the", "a", "an", "to", "for", "of", "and", "then", "make",
            "karke", "karen", "karna", "hoga", "hogi", "tha", "thi",
            "sirf", "bas", "acha", "theek", "ok", "okay", "han", "haan",
            "qty", "quantity", "tadad", "number", "no", "wala",
            "naam", "name", "likh", "likho", "likhdo", "likhden",
            "likhna", "nayi", "gahak",
            "karen", "kijiye", "karden", "karlo", "karlen",
            "karne", "dedo", "nikalo", "chhaap", "mitao",
            "dikhao", "kholo", "talash", "dhoondo", "shamil",
            "daalo", "badlo", "shuru", "nahi", "mat", "na",
            "roko", "abhi", "jaldi", "foran", "dobara",
            "aage", "peeche", "neeche", "chahiye", "shukriya",
            "dawaiyan", "khatam", "taaza", "madad", "len", "lo", "se",
        };

        public static string Normalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var sb = new StringBuilder();
            foreach (char c in text.Trim().ToLowerInvariant())
            {
                // Urdu/Arabic digits -> English digits
                if (c >= '۰' && c <= '۹') sb.Append((char)('0' + (c - '۰')));
                else if (c >= '٠' && c <= '٩') sb.Append((char)('0' + (c - '٠')));
                else if (c == '%') sb.Append(" percent ");
                else if (c == '+' ) sb.Append(" plus ");
                else if (char.IsLetterOrDigit(c) || c == '.') sb.Append(c);
                else sb.Append(' ');
            }
            var tokens = new List<string>();
            foreach (var raw in sb.ToString().Split(new[] { ' ' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                string t = raw.Trim('.');
                if (t.Length == 0) continue;
                string mapped;
                if (UrduWords.TryGetValue(t, out mapped)) t = mapped;
                else if (RomanWords.TryGetValue(t, out mapped)) t = mapped;
                else t = TransliterateUrdu(t);
                // Jura hua hukm: "printkaro", "printkardo",
                // "billbanao", "parchinikalo" — Whisper/typed
                // dono mein aa sakta hai. Mashhoor hukm lafz
                // ke baad verb suffix ho to alag kar den.
                string joinedPrefix = null, joinedSuffix = null;
                foreach (var pre in new[] { "print", "parchi",
                             "save", "draft", "bill", "reports",
                             "report", "stock", "voice", "undo",
                             "redo", "party", "customer" })
                {
                    if (!t.StartsWith(pre) || t.Length <= pre.Length)
                        continue;
                    string rest = t.Substring(pre.Length);
                    if (rest == "kar" || rest == "karo" ||
                        rest == "kardo" || rest == "karen" ||
                        rest == "karein" || rest == "kijiye" ||
                        rest == "kro" || rest == "krdo" ||
                        rest == "nikalo" || rest == "banao" ||
                        rest == "kholo" || rest == "dikhao")
                    { joinedPrefix = pre; joinedSuffix = rest; break; }
                }
                if (joinedPrefix != null)
                {
                    tokens.Add(joinedPrefix);
                    string sm;
                    tokens.Add(RomanWords.TryGetValue(joinedSuffix,
                        out sm) ? sm : joinedSuffix);
                }
                else tokens.Add(t);
            }
            // Do lafzon wale hukm ek canonical: "kar do",
            // "kar den", "kar lo", "nikal do", "chhaap do",
            // "dikha do", "khol do", "laga do", "hata do",
            // "bana do", "is ko", "us ko". Is se "print kar",
            // "print karo", "print kar do", "print karen",
            // "isko print kar dijiye" sab ek hukm hain.
            for (int i = 0; i + 1 < tokens.Count; i++)
            {
                string a = tokens[i], b = tokens[i + 1], one = null;
                if (a == "kar" && (b == "do" || b == "de")) one = "kardo";
                else if (a == "kar" && b == "den") one = "karden";
                else if (a == "kar" && b == "lo") one = "karlo";
                else if (a == "kar" && b == "len") one = "karlen";
                else if (a == "de" && b == "do") one = "dedo";
                else if (a == "is" && b == "ko") one = "isko";
                else if (a == "us" && b == "ko") one = "usko";
                else if (b == "do" || b == "den" || b == "de")
                {
                    if (a == "nikalo") one = "nikalo";
                    else if (a == "chhaap") one = "chhaap";
                    else if (a == "dikhao") one = "dikhao";
                    else if (a == "kholo") one = "kholo";
                    else if (a == "lagao") one = "lagao";
                    else if (a == "hatao") one = "hatao";
                    else if (a == "banao") one = "banao";
                    else if (a == "daalo") one = "daalo";
                    else if (a == "mitao") one = "mitao";
                    else if (a == "bana") one = "banao";
                    else if (a == "likho" || a == "likh") one = "likhdo";
                }
                if (one != null)
                {
                    tokens[i] = one;
                    tokens.RemoveAt(i + 1);
                    i--;
                }
            }
            // "di rb" = syrup ki bigri shakal (FAISAL ki
            // awaaz upload.ogg) — do tukre mil kar ek lafz.
            for (int i = 0; i + 1 < tokens.Count; i++)
            {
                if (tokens[i] == "di" && tokens[i + 1] == "rb")
                {
                    tokens[i] = "syrup";
                    tokens.RemoveAt(i + 1);
                }
            }
            return string.Join(" ", tokens.ToArray());
        }

        // Urdu script dawai ka naam (Whisper Urdu mein deta
        // hai: پیناڈول) -> Roman (pinadol), taake English
        // dawai list se fuzzy match ho jaye. Bina is ke
        // Urdu script naam kabhi match nahi hota tha.
        private static string TransliterateUrdu(string t)
        {
            bool urdu = false;
            foreach (char c in t)
                if (c >= '\u0600' && c <= '\u06FF') { urdu = true; break; }
            if (!urdu) return t;
            var sb = new StringBuilder();
            foreach (char c in t)
            {
                switch (c)
                {
                    case 'ا': case 'آ': case 'ع': sb.Append('a'); break;
                    case 'ب': sb.Append('b'); break;
                    case 'پ': sb.Append('p'); break;
                    case 'ت': case 'ٹ': case 'ط': sb.Append('t'); break;
                    case 'ث': case 'س': case 'ص': sb.Append('s'); break;
                    case 'ج': sb.Append('j'); break;
                    case 'چ': sb.Append("ch"); break;
                    case 'ح': case 'ہ': case 'ھ': sb.Append('h'); break;
                    case 'خ': sb.Append("kh"); break;
                    case 'د': case 'ڈ': sb.Append('d'); break;
                    case 'ذ': case 'ز': case 'ض': case 'ظ': sb.Append('z'); break;
                    case 'ر': case 'ڑ': sb.Append('r'); break;
                    case 'ژ': sb.Append("zh"); break;
                    case 'ش': sb.Append("sh"); break;
                    case 'غ': sb.Append("gh"); break;
                    case 'ف': sb.Append('f'); break;
                    case 'ق': sb.Append('q'); break;
                    case 'ک': sb.Append('k'); break;
                    case 'گ': sb.Append('g'); break;
                    case 'ل': sb.Append('l'); break;
                    case 'م': sb.Append('m'); break;
                    case 'ن': case 'ں': sb.Append('n'); break;
                    case 'و': case 'ؤ': sb.Append('o'); break;
                    case 'ی': case 'ئ': case 'ى': sb.Append('i'); break;
                    case 'ے': sb.Append('e'); break;
                    case 'ء': break;
                    default:
                        if (c < '\u0600' || c > '\u06FF') sb.Append(c);
                        break;
                }
            }
            return sb.Length > 0 ? sb.ToString() : t;
        }

        // Alfaaz wale numbers ko digits mein: "do sau pachas" ->
        // 250, "ek hazar" -> 1000, "panch sau mg" -> "500 mg".
        // "point" ke baad wala hissa decimal.
        private static List<string> NumbersToDigits(List<string> tokens)
        {
            var outp = new List<string>();
            int i = 0;
            while (i < tokens.Count)
            {
                decimal val;
                // "ek/do" aam alfaaz bhi hain ("bill bana do") —
                // number sirf tab jab sath unit/percent/rate ho.
                bool weak = tokens[i] == "ek" || tokens[i] == "aik" ||
                            tokens[i] == "do";
                string nxt = i + 1 < tokens.Count ? tokens[i + 1] : "";
                string prv = i > 0 ? tokens[i - 1] : "";
                bool weakOk = nxt == "dabba" || nxt == "dabbe" ||
                    nxt == "loose" || nxt == "pack" || nxt == "box" ||
                    nxt == "goli" || nxt == "percent" || nxt == "discount" ||
                    nxt == "free" || nxt == "sau" || nxt == "hazar" ||
                    nxt == "mg" || nxt == "ml" || prv == "discount" ||
                    prv == "rate" || prv == "gst" || prv == "free" ||
                    (prv == "mein" && i >= 2 && tokens[i - 2] == "free");
                if ((!weak || weakOk) &&
                    (NumberWords.TryGetValue(tokens[i], out val) ||
                    tokens[i] == "sau" || tokens[i] == "hazar" ||
                    tokens[i] == "hundred" || tokens[i] == "thousand" ||
                    tokens[i] == "lakh"))
                {
                    decimal total = 0, current = 0;
                    bool any = false;
                    while (i < tokens.Count)
                    {
                        string t = tokens[i];
                        decimal v;
                        if (NumberWords.TryGetValue(t, out v))
                        { current += v; any = true; i++; }
                        else if (t == "sau" || t == "hundred")
                        { current = (current == 0 ? 1 : current) * 100; any = true; i++; }
                        else if (t == "hazar" || t == "thousand")
                        { total += (current == 0 ? 1 : current) * 1000; current = 0; any = true; i++; }
                        else if (t == "lakh")
                        { total += (current == 0 ? 1 : current) * 100000; current = 0; any = true; i++; }
                        else break;
                    }
                    decimal num = total + current;
                    // "point paanch" = .5
                    if (i < tokens.Count && (tokens[i] == "point" || tokens[i] == "dashariya"))
                    {
                        i++;
                        decimal frac = 0, place = 0.1m;
                        while (i < tokens.Count)
                        {
                            decimal d;
                            if (NumberWords.TryGetValue(tokens[i], out d) && d < 10)
                            { frac += d * place; place /= 10m; i++; }
                            else
                            {
                                decimal parsed;
                                if (decimal.TryParse(tokens[i],
                                        NumberStyles.Number,
                                        CultureInfo.InvariantCulture, out parsed) &&
                                    parsed < 10)
                                { frac += parsed * place; place /= 10m; i++; }
                                else break;
                            }
                        }
                        num += frac;
                    }
                    if (any)
                        outp.Add(num.ToString("0.###", CultureInfo.InvariantCulture));
                    continue;
                }
                outp.Add(tokens[i]);
                i++;
            }
            return outp;
        }

        private static bool IsNumber(string t, out decimal v)
        {
            return decimal.TryParse(t, NumberStyles.Number,
                CultureInfo.InvariantCulture, out v);
        }

        private static bool Has(List<string> tokens, params string[] words)
        {
            foreach (var w in words)
                if (tokens.Contains(w)) return true;
            return false;
        }

        private static bool HasPhrase(string joined, params string[] phrases)
        {
            foreach (var p in phrases)
                if (joined.Contains(p)) return true;
            return false;
        }

        // Ek boli hui baat -> commands ki list (tarteeb se).
        public static List<VoiceCommand> Parse(string heard)
        {
            var result = new List<VoiceCommand>();
            if (string.IsNullOrWhiteSpace(heard)) return result;
            string norm = Normalize(heard);
            // Jumla toren: comma pehle hi space ban gaya; "phir"
            // aur "aur" par toren lekin "12 aur 2 percent" wala
            // discount na tore — is liye sirf tab toren jab
            // aas paas number na ho.
            var parts = SplitClauses(norm);
            foreach (var part in parts)
            {
                var cmds = ParseClause(part, heard.Trim());
                if (cmds == null) continue;
                foreach (var c in cmds)
                {
                    // "…aur 5 free mein 10 percent discount"
                    // pichli dawai ka hissa hai, nayi dawai
                    // nahi — fields usi row par lagao.
                    VoiceCommand prevMed = null;
                    for (int k = result.Count - 1; k >= 0; k--)
                        if (result[k].Action == VoiceAction.AddMedicine)
                        { prevMed = result[k]; break; }
                    if (c.Action == VoiceAction.SetLineField &&
                        c.Text != "sab" && prevMed != null)
                    {
                        if (prevMed.Dabba == null) prevMed.Dabba = c.Dabba;
                        if (prevMed.Loose == null) prevMed.Loose = c.Loose;
                        if (prevMed.FreeDabba == null) prevMed.FreeDabba = c.FreeDabba;
                        if (prevMed.FreeLoose == null) prevMed.FreeLoose = c.FreeLoose;
                        if (prevMed.Rate == null) prevMed.Rate = c.Rate;
                        if (prevMed.Disc1 == null) prevMed.Disc1 = c.Disc1;
                        if (prevMed.Disc2 == null) prevMed.Disc2 = c.Disc2;
                        if (prevMed.Gst == null) prevMed.Gst = c.Gst;
                        continue;
                    }
                    result.Add(c);
                }
            }
            if (result.Count == 0)
                result.Add(new VoiceCommand
                {
                    Action = VoiceAction.Unknown,
                    Heard = heard.Trim(),
                    Text = norm
                });
            return result;
        }

        // ---------- Context / pending sawal ka jawab ----------
        // Software ne poocha ho "party ka naam bolen" to agla
        // jumla usi sawal ka jawab hai — sirf naam bhi ho to
        // party hai, dawai nahi (FAISAL 2026-12-17: print ruka,
        // naam kaha to "is naam ki dawai nahi mili" aya tha).
        // Wazeh doosra hukm (print/dawai/undo/screen...) ho to
        // null — woh hukm chalega, context khatam.
        public static bool IsCancel(string heard)
        {
            string joined = " " + Normalize(heard) + " ";
            return HasPhrase(joined, " cancel ", " rehne do ",
                " rehne den ", " chor do ", " chhor do ",
                " mat karo ", " nahi chahiye ", " na karo ",
                " ruk jao ", " bas karo ", " mat karen ",
                " na karen ", " nahi karna ", " roko ",
                " print mat ", " print nahi ");
        }

        // Beech kaam mein sirf dekhne wala hukm (reports,
        // stock, aaj ki sale, search...): bill aur pending
        // sawal (party naam / dawai choice) waisa hi rahega,
        // dekh kar wapis aa kar wohi kaam aage chalega.
        public static bool IsLookAway(List<VoiceCommand> cmds)
        {
            if (cmds == null || cmds.Count == 0) return false;
            foreach (var c in cmds)
            {
                if (c.Action != VoiceAction.Navigate &&
                    c.Action != VoiceAction.TodaySale &&
                    c.Action != VoiceAction.MedicineFilter &&
                    c.Action != VoiceAction.SearchMedicine &&
                    c.Action != VoiceAction.Help &&
                    c.Action != VoiceAction.Shortcuts &&
                    c.Action != VoiceAction.Refresh)
                    return false;
            }
            return true;
        }

        public static VoiceCommand ExtractPartyAnswer(string heard)
        {
            if (string.IsNullOrWhiteSpace(heard)) return null;
            if (IsCancel(heard)) return null;
            var tokens = NumbersToDigits(new List<string>(
                Normalize(heard).Split(new[] { ' ' },
                    StringSplitOptions.RemoveEmptyEntries)));
            if (tokens.Count == 0) return null;
            // Wazeh doosra hukm hai to ye party jawab nahi.
            if (Has(tokens, "print", "parchi", "save", "draft",
                    "discount", "percent", "dabba", "dabbe",
                    "loose", "free", "muft", "rate", "gst",
                    "cash", "paid", "undo", "redo", "hatao",
                    "delete", "kholo", "dikhao", "reports", "report",
                    "hafta", "haftay", "hafte", "mahina", "mahine", "wapis",
                    "billing", "sale", "aaj",
                    "stock", "expiry", "search", "dhoondo",
                    "wholesale", "retail", "bill", "logout",
                    "chhaap", "nikalo", "mitao", "talash",
                    "dhoondo", "kholo", "dikhao", "nahi", "mat",
                    "syrup", "tablet", "capsule", "mg", "ml"))
                return null;
            var cmd = new VoiceCommand
            {
                Action = VoiceAction.SetParty,
                Heard = heard.Trim(),
                CreateParty = Has(tokens, "nayi", "new") &&
                    Has(tokens, "banao", "bana", "banado", "banana"),
                Mode = Has(tokens, "party") ? "Wholesale" : ""
            };
            _consumed = null;
            cmd.Text = ExtractName(tokens, cmd);
            // Sirf number ya khaali naam jawab nahi hai.
            decimal dummy;
            if (cmd.Text.Length == 0 || IsNumber(cmd.Text, out dummy))
                return null;
            return cmd;
        }

        private static List<string> SplitClauses(string norm)
        {
            var tokens = new List<string>(norm.Split(new[] { ' ' },
                StringSplitOptions.RemoveEmptyEntries));
            var parts = new List<string>();
            var cur = new List<string>();
            for (int i = 0; i < tokens.Count; i++)
            {
                string t = tokens[i];
                bool sep = t == "phir" || t == "then";
                if (t == "aur" || t == "and")
                {
                    // "12 aur 2 percent" — number ke beech wala
                    // aur separator nahi hai.
                    decimal dummy;
                    bool prevNum = cur.Count > 0 &&
                        (IsNumber(cur[cur.Count - 1], out dummy) ||
                         cur[cur.Count - 1] == "percent" ||
                         cur[cur.Count - 1] == "discount");
                    bool nextNum = i + 1 < tokens.Count &&
                        (IsNumber(tokens[i + 1], out dummy) ||
                         NumberWords.ContainsKey(tokens[i + 1]));
                    // "…tees aur discount barah percent sab par"
                    // — discount wala hissa usi jumle ka hai,
                    // alag command nahi.
                    bool nextDisc = i + 1 < tokens.Count &&
                        (tokens[i + 1] == "discount" ||
                         tokens[i + 1] == "sab");
                    sep = !(prevNum && nextNum) && !nextDisc;
                }
                if (sep)
                {
                    if (cur.Count > 0) parts.Add(string.Join(" ", cur.ToArray()));
                    cur.Clear();
                }
                else cur.Add(t);
            }
            if (cur.Count > 0) parts.Add(string.Join(" ", cur.ToArray()));
            if (parts.Count == 0 && norm.Length > 0) parts.Add(norm);
            return parts;
        }


        private static List<VoiceCommand> One(VoiceCommand c)
        { return new List<VoiceCommand> { c }; }

        // Ek hi jumle mein dawai + aakhri kaam: "panadol 2 dabba
        // print karo" = pehle dawai, phir print. Dawai na ho to
        // null (sirf print/save wala purana rasta chalega).
        private static List<VoiceCommand> ChainMedicine(
            List<string> tokens, string heard, VoiceCommand tail)
        {
            var probe = new VoiceCommand { Heard = heard };
            _consumed = null;
            ExtractLineFields(tokens, probe);
            string name = ExtractName(tokens, probe);
            if (name.Length == 0) return null;
            probe.Action = VoiceAction.AddMedicine;
            probe.Text = name;
            if (Has(tokens, "wholesale", "thok")) probe.Mode = "Wholesale";
            else if (Has(tokens, "retail", "parchoon")) probe.Mode = "Retail";
            string joined = " " + string.Join(" ", tokens.ToArray()) + " ";
            if (HasPhrase(joined, " naya bill ", " new bill ", " bill banao ",
                    " bill banana ", " bill bana "))
            {
                var nb = new VoiceCommand
                {
                    Action = VoiceAction.NewBill,
                    Mode = probe.Mode,
                    Heard = heard
                };
                return new List<VoiceCommand> { nb, probe, tail };
            }
            return new List<VoiceCommand> { probe, tail };
        }

        // Ek jumle mein kai dawaiyan (FAISAL ki asal awaaz):
        // "Calpol syrup 10, Brufen syrup 20, Augmentin syrup
        // 30, sab par 12 percent discount" — har dawai apni
        // qty ke sath alag command, "sab par" wala discount
        // har dawai par. Aakhir mein print/save bhi chalega.
        // Do se kam dawaiyan hon to null (purana rasta).
        private static List<VoiceCommand> TryMultiMedicine(
            List<string> tokens, string heard)
        {
            if (Has(tokens, "hatao", "delete", "nikalo", "remove",
                    "mitao", "undo", "redo", "party", "customer", "cash",
                    "paid", "search", "dhoondo", "edit", "rate",
                    "gst", "free", "muft"))
                return null;
            bool sabDiscount = Has(tokens, "sab") &&
                               Has(tokens, "discount", "percent");
            var work = new List<string>(tokens);
            var sabDisc = new List<decimal>();
            if (sabDiscount)
            {
                // Discount wale number nikaal kar woh alfaaz
                // hata den, warna woh qty samjhe jayenge.
                for (int i = 0; i < work.Count; i++)
                {
                    decimal v;
                    if (!IsNumber(work[i], out v)) continue;
                    string prev = i > 0 ? work[i - 1] : "";
                    string next = i + 1 < work.Count ? work[i + 1] : "";
                    // Sirf percent ke sath wala ya discount ke
                    // baad wala number discount hai — "tees
                    // discount barah percent" mein tees qty
                    // hai, discount nahi.
                    if (next == "percent" || prev == "discount")
                        sabDisc.Add(v);
                }
                if (sabDisc.Count == 0) sabDiscount = false;
                else
                {
                    var kept = new List<string>();
                    for (int i = 0; i < work.Count; i++)
                    {
                        string t = work[i];
                        if (t == "sab" || t == "opar" ||
                            t == "discount" || t == "percent")
                            continue;
                        decimal v;
                        if (IsNumber(t, out v) && sabDisc.Contains(v) &&
                            ((i + 1 < work.Count &&
                              work[i + 1] == "percent") ||
                             (i > 0 && work[i - 1] == "discount")))
                            continue;
                        kept.Add(t);
                    }
                    work = kept;
                }
            }

            string mode = Has(work, "wholesale", "thok") ? "Wholesale"
                        : Has(work, "retail", "parchoon") ? "Retail" : "";
            bool newBill = HasPhrase(
                " " + string.Join(" ", work.ToArray()) + " ",
                " naya bill ", " new bill ", " bill banao ",
                " bill banana ", " bill bana ");
            VoiceCommand tail = null;
            if (Has(work, "print", "parchi", "chhaap"))
                tail = new VoiceCommand
                    { Action = VoiceAction.Print, Heard = heard };
            else if (Has(work, "save"))
                tail = new VoiceCommand
                    { Action = VoiceAction.Save, Heard = heard };

            var segments = new List<VoiceCommand>();
            var name = new List<string>();
            for (int i = 0; i < work.Count; i++)
            {
                string t = work[i];
                decimal v;
                string next = i + 1 < work.Count ? work[i + 1] : "";
                string prev = i > 0 ? work[i - 1] : "";

                // Segment ke foran baad wala discount usi
                // dawai ka: "panadol 2 dabba 12 percent ..."
                if (IsNumber(t, out v) && next == "percent" &&
                    name.Count == 0 && segments.Count > 0)
                {
                    var last = segments[segments.Count - 1];
                    if (last.Disc1 == null) last.Disc1 = v;
                    else if (last.Disc2 == null) last.Disc2 = v;
                    i++; // percent bhi kha liya
                    continue;
                }
                if (t == "discount" && IsNumber(next, out v) &&
                    name.Count == 0 && segments.Count > 0)
                {
                    var last = segments[segments.Count - 1];
                    if (last.Disc1 == null) last.Disc1 = v;
                    else if (last.Disc2 == null) last.Disc2 = v;
                    i++;
                    continue;
                }

                bool isQty = IsNumber(t, out v) &&
                    v == Math.Floor(v) && v > 0 && v <= 999 &&
                    next != "mg" && next != "ml" && next != "g" &&
                    next != "gm" && next != "mcg" &&
                    next != "percent" && prev != "discount" &&
                    prev != "rate" && prev != "gst" &&
                    prev != "free" && prev != "muft";
                if (isQty && name.Count > 0)
                {
                    var seg = new VoiceCommand
                    {
                        Action = VoiceAction.AddMedicine,
                        Heard = heard,
                        Mode = mode,
                        Text = string.Join(" ", name.ToArray())
                    };
                    if (next == "dabba" || next == "dabbe" ||
                        next == "pack" || next == "box")
                    { seg.Dabba = (int)v; i++; }
                    else if (next == "loose" || next == "goli" ||
                             next == "goliyan" || next == "tablet" ||
                             next == "tablets" || next == "unit")
                    { seg.Loose = (int)v; i++; }
                    else { seg.Dabba = (int)v; seg.BareQty = true; }
                    segments.Add(seg);
                    name.Clear();
                    continue;
                }
                if (StopWords.Contains(t) ||
                    t == "wholesale" || t == "retail" ||
                    t == "bill" || t == "naya" || t == "new" ||
                    t == "print" || t == "parchi" || t == "chhaap" ||
                    t == "nikalo" || t == "save" ||
                    t == "discount" || t == "percent" ||
                    t == "sab" || t == "opar" || t == "mode")
                    continue;
                name.Add(t);
            }
            // Aakhir mein bacha hua naam = adhoora jumla,
            // andaza nahi lagayenge.
            if (segments.Count < 2 || name.Count > 0) return null;

            if (sabDiscount)
                foreach (var seg in segments)
                {
                    if (seg.Disc1 == null) seg.Disc1 = sabDisc[0];
                    if (sabDisc.Count > 1 && seg.Disc2 == null)
                        seg.Disc2 = sabDisc[1];
                }
            var result = new List<VoiceCommand>();
            if (newBill)
                result.Add(new VoiceCommand
                {
                    Action = VoiceAction.NewBill,
                    Mode = mode,
                    Heard = heard
                });
            result.AddRange(segments);
            if (tail != null) result.Add(tail);
            return result;
        }

        private static List<VoiceCommand> ParseClause(string clause, string heard)
        {
            var rawTokens = new List<string>(clause.Split(new[] { ' ' },
                StringSplitOptions.RemoveEmptyEntries));
            if (rawTokens.Count == 0) return null;
            _consumed = null;
            var tokens = NumbersToDigits(rawTokens);
            string joined = " " + string.Join(" ", tokens.ToArray()) + " ";
            var cmd = new VoiceCommand { Heard = heard };

            bool wholesale = Has(tokens, "wholesale", "hole", "thok");
            bool retail = Has(tokens, "retail", "walkin", "walk", "parchoon", "parchun");

            // Mana wala jumla hukm nahi hai: "print mat karo",
            // "print nahi karna", "save na karen", "ye mat
            // hatao" — ghalat suna lafz print/delete/save na
            // ban jaye. "stock nahi hai" is se alag hai (woh
            // filter hai, neeche chalega).
            if (Has(tokens, "nahi", "mat", "na") &&
                Has(tokens, "print", "parchi", "chhaap", "save",
                    "draft", "hatao", "mitao", "delete", "logout",
                    "undo", "redo") &&
                !HasPhrase(joined, " stock nahi "))
            { cmd.Action = VoiceAction.Unknown; cmd.Text = clause; return One(cmd); }

            // --- Voice band / madad ---
            if (HasPhrase(joined, " voice band ", " band karo voice ",
                    " stop listening ", " sunna band ", " chup ",
                    " voice roko ", " sunna roko ") ||
                (Has(tokens, "voice") &&
                 Has(tokens, "band", "roko", "khatam")))
            { cmd.Action = VoiceAction.StopVoice; return One(cmd); }
            if (Has(tokens, "madad", "help") ||
                HasPhrase(joined, " kya kar sakte ", " kia kar sakte "))
            { cmd.Action = VoiceAction.Help; return One(cmd); }
            if (Has(tokens, "shortcuts", "shortcut"))
            { cmd.Action = VoiceAction.Shortcuts; return One(cmd); }
            if (Has(tokens, "logout", "log") && Has(tokens, "out", "logout"))
            { cmd.Action = VoiceAction.Logout; return One(cmd); }

            // --- Undo / Redo ---
            if (Has(tokens, "undo") ||
                HasPhrase(joined, " wapis lao ", " wapis karo ", " peeche karo ",
                    " wapis kardo ", " wapis karen ", " galti wapis "))
            { cmd.Action = VoiceAction.Undo; return One(cmd); }
            if (Has(tokens, "redo") ||
                HasPhrase(joined, " dobara karo ", " aage karo ",
                    " dobara kardo ", " dobara karen ", " aage kardo "))
            { cmd.Action = VoiceAction.Redo; return One(cmd); }

            // --- Today Sale ---
            if (HasPhrase(joined, " today sale ", " aaj ki sale ",
                    " aaj sale ", " aj ki sale "))
            { cmd.Action = VoiceAction.TodaySale; return One(cmd); }

            // --- Ek jumle mein kai dawaiyan ---
            var multi = TryMultiMedicine(tokens, heard);
            if (multi != null) return multi;

            // --- Party / customer ka naam (print se pehle) ---
            // "party ka name dr hashim likhdo" dawai nahi hai.
            // Naam ke sath print/save bhi kaha ho to pehle naam,
            // phir wohi kaam — beech mein rukna nahi parega.
            bool partyWords = Has(tokens, "party", "customer", "gahak");
            bool naamWords = Has(tokens, "naam", "name") &&
                Has(tokens, "likh", "likho", "likhdo", "likhden",
                    "laga", "lagao", "party", "customer", "gahak");
            if ((partyWords || naamWords) &&
                !Has(tokens, "khata", "parties"))
            {
                var pc = new VoiceCommand
                {
                    Action = VoiceAction.SetParty,
                    Heard = heard,
                    CreateParty = Has(tokens, "nayi", "new") &&
                        Has(tokens, "party", "customer", "gahak") &&
                        Has(tokens, "banao", "bana", "banado", "banana"),
                    // "party" wazeh kaha to wholesale party;
                    // sirf customer/naam kaha to App mode dekhega
                    // (retail mein customer naam, wholesale party).
                    Mode = Has(tokens, "party") ? "Wholesale" : ""
                };
                _consumed = null;
                pc.Text = ExtractName(tokens, pc);
                if (pc.Text.Length > 0)
                {
                    if (Has(tokens, "print", "parchi", "chhaap"))
                        return new List<VoiceCommand> { pc,
                            new VoiceCommand { Action = VoiceAction.Print,
                                               Heard = heard } };
                    if (Has(tokens, "save") && !Has(tokens, "draft"))
                        return new List<VoiceCommand> { pc,
                            new VoiceCommand { Action = VoiceAction.Save,
                                               Heard = heard } };
                    return One(pc);
                }
            }

            // --- Print / Save / Draft ---
            if ((Has(tokens, "print", "chhaap", "parchi") ||
                 (Has(tokens, "nikalo") &&
                  Has(tokens, "bill", "parchi", "print"))) &&
                !Has(tokens, "previous", "purana", "purane"))
            {
                cmd.Action = VoiceAction.Print;
                var chain = ChainMedicine(tokens, heard, cmd);
                return chain ?? One(cmd);
            }
            if (Has(tokens, "draft", "drafts") &&
                Has(tokens, "kholo", "dikhao", "screen", "list",
                    "jao", "aao") &&
                !Has(tokens, "save", "banao", "bana"))
            {
                cmd.Action = VoiceAction.Navigate;
                cmd.Text = "Drafts";
                return One(cmd);
            }
            if (Has(tokens, "draft"))
            {
                cmd.Action = VoiceAction.Draft;
                var chain = ChainMedicine(tokens, heard, cmd);
                return chain ?? One(cmd);
            }
            if (HasPhrase(joined, " aakhri bill ", " last bill ",
                    " wohi bill ", " repeat bill "))
            { cmd.Action = VoiceAction.LastBill; return One(cmd); }
            if (Has(tokens, "save") && !Has(tokens, "draft"))
            {
                cmd.Action = VoiceAction.Save;
                var chain = ChainMedicine(tokens, heard, cmd);
                return chain ?? One(cmd);
            }

            // --- Delete row ---
            if (Has(tokens, "hatao", "delete", "nikalo", "remove",
                    "mitao") ||
                (Has(tokens, "khatam") &&
                 Has(tokens, "ye", "isko", "usko", "row", "line")))
            {
                // "panadol hatao" bhi yahin ayega — naam Text mein.
                cmd.Action = VoiceAction.DeleteLine;
                cmd.Text = ExtractName(tokens, cmd);
                return One(cmd);
            }

            // --- Purchase bill/screen (dawai nahi) ---
            // "purchase bill banao / purchase karo" par naya
            // sale bill nahi, Purchases screen khulegi — kisi
            // bhi tab se bolen. "purchase history" F8 hai,
            // woh neeche apni jagah chalega.
            if (Has(tokens, "purchase", "purchases") &&
                !Has(tokens, "history") &&
                (Has(tokens, "bill", "banao", "bana", "karo",
                     "kardo", "karen", "kholo", "dikhao", "screen",
                     "jao", "aao", "nayi", "naya", "shuru") ||
                 tokens.Count <= 2))
            {
                cmd.Action = VoiceAction.Navigate;
                cmd.Text = "Purchases";
                return One(cmd);
            }

            // --- Naya bill / mode ---
            if (HasPhrase(joined, " naya bill ", " new bill ", " bill banao ",
                    " bill banana ", " bill bana ", " bill start ", " bill shuru ",
                    " bill shuru karo ", " bill shuru kardo ",
                    " bill shuru karen ", " naya bill shuru ") ||
                (Has(tokens, "bill") && (wholesale || retail)))
            {
                cmd.Action = VoiceAction.NewBill;
                cmd.Mode = wholesale ? "Wholesale" : retail ? "Retail" : "";
                var probe = new VoiceCommand { Heard = heard };
                _consumed = null;
                ExtractLineFields(tokens, probe);
                string medName = ExtractName(tokens, probe);
                if (medName.Length > 0)
                {
                    probe.Action = VoiceAction.AddMedicine;
                    probe.Text = medName;
                    probe.Mode = cmd.Mode;
                    return new List<VoiceCommand> { cmd, probe };
                }
                return One(cmd);
            }
            if ((wholesale || retail) &&
                Has(tokens, "mode", "karo", "kardo", "karen",
                    "kijiye", "karden", "karlo", "karlen", "lagao",
                    "par", "mein", "shuru"))
            {
                cmd.Action = VoiceAction.SetMode;
                cmd.Mode = wholesale ? "Wholesale" : "Retail";
                return One(cmd);
            }

            // --- Screens ---
            string screen = ScreenOf(tokens, joined);
            if (screen != null &&
                (Has(tokens, "kholo", "dikhao", "jao", "aao", "open", "show",
                     "screen", "par", "mein", "wala", "wali", "wapis",
                     "chalo", "le", "karen", "kardo", "karo") ||
                 tokens.Count <= 3 || screen == "Reports"))
            {
                cmd.Action = VoiceAction.Navigate;
                cmd.Text = screen;
                // "poore hafte ki reports" — period sath rakho,
                // warna reports aaj par khulti thi (FAISAL:
                // bill banate banate hafte ki reports).
                if (screen == "Reports")
                {
                    if (Has(tokens, "hafta", "haftay", "hafte", "week", "weekly"))
                        cmd.Mode = "week";
                    else if (Has(tokens, "mahina", "mahine", "month",
                                 "monthly"))
                        cmd.Mode = "month";
                    else if (Has(tokens, "aaj", "today"))
                        cmd.Mode = "today";
                }
                return One(cmd);
            }

            // --- Medicine filter (stock kam / expiry...) ---
            if (HasPhrase(joined, " stock kam ", " low stock ", " kam stock "))
            { cmd.Action = VoiceAction.MedicineFilter; cmd.Text = "Low"; return One(cmd); }
            if (Has(tokens, "expired"))
            { cmd.Action = VoiceAction.MedicineFilter; cmd.Text = "Expired"; return One(cmd); }
            if (Has(tokens, "expiry") && Has(tokens, "qareeb", "karib", "wali", "walay", "dikhao", "kholo"))
            { cmd.Action = VoiceAction.MedicineFilter; cmd.Text = "Expiry"; return One(cmd); }
            if (HasPhrase(joined, " stock nahi ", " stock khatam ", " no stock "))
            { cmd.Action = VoiceAction.MedicineFilter; cmd.Text = "NoStock"; return One(cmd); }
            if (Has(tokens, "locked", "lock") && Has(tokens, "dikhao", "kholo", "wali", "walay"))
            { cmd.Action = VoiceAction.MedicineFilter; cmd.Text = "Locked"; return One(cmd); }

            // --- History / edit (select dawai par) ---
            if (HasPhrase(joined, " rate history ", " wholesale rate ",
                    " kitne rate par di ", " kis rate par di "))
            { cmd.Action = VoiceAction.RateHistory; return One(cmd); }
            if (HasPhrase(joined, " purchase history ", " kitne ki aayi ",
                    " kitne ki ayi ", " tp history ", " khareed history "))
            { cmd.Action = VoiceAction.PurchaseHistory; return One(cmd); }
            if (Has(tokens, "edit") &&
                Has(tokens, "dawai", "medicine", "rate", "rates"))
            { cmd.Action = VoiceAction.EditMedicine; return One(cmd); }

            if (Has(tokens, "refresh", "taaza", "taza"))
            { cmd.Action = VoiceAction.Refresh; return One(cmd); }

            // --- Party / customer ---
            if (Has(tokens, "party", "customer", "gahak") &&
                !Has(tokens, "khata", "parties"))
            {
                cmd.Action = VoiceAction.SetParty;
                cmd.Text = ExtractName(tokens, cmd);
                if (cmd.Text.Length > 0) return One(cmd);
            }

            // --- Cash / Paid / bill discount ---
            decimal? firstNum = FirstNumber(tokens);
            if (Has(tokens, "cash", "naqad") && firstNum.HasValue)
            { cmd.Action = VoiceAction.SetCash; cmd.Number = firstNum; return One(cmd); }
            if (Has(tokens, "paid", "ada", "jama") && firstNum.HasValue &&
                !Has(tokens, "party"))
            { cmd.Action = VoiceAction.SetPaid; cmd.Number = firstNum; return One(cmd); }
            if (HasPhrase(joined, " bill discount ", " total discount ",
                    " poore bill par discount ", " bill par discount ") &&
                firstNum.HasValue)
            {
                cmd.Action = VoiceAction.SetBillDiscount;
                cmd.Number = firstNum;
                cmd.Percent = Has(tokens, "percent");
                return One(cmd);
            }

            // --- Dawai search (sirf dekhna hai, bill nahi) ---
            if (Has(tokens, "search", "dhoondo", "talash"))
            {
                cmd.Action = VoiceAction.SearchMedicine;
                cmd.Text = ExtractName(tokens, cmd);
                return One(cmd);
            }

            // --- Bill row: dawai + fields, ya sirf fields ---
            ExtractLineFields(tokens, cmd);
            string name = ExtractName(tokens, cmd);
            if (name.Length > 0)
            {
                cmd.Action = VoiceAction.AddMedicine;
                cmd.Text = name;
                if (wholesale) cmd.Mode = "Wholesale";
                else if (retail) cmd.Mode = "Retail";
                return One(cmd);
            }
            if (cmd.HasLineFields)
            {
                // "discount 12 kar do" / "rate 250 kar do" —
                // select ya aakhri row par lagega. "sab par"
                // kaha ho to Text="sab": har row par lagega.
                cmd.Action = VoiceAction.SetLineField;
                if (Has(tokens, "sab")) cmd.Text = "sab";
                return One(cmd);
            }

            cmd.Action = VoiceAction.Unknown;
            cmd.Text = clause;
            return One(cmd);
        }

        private static string ScreenOf(List<string> tokens, string joined)
        {
            // "purane bill dikhao" Billing nahi, Previous hai —
            // ye check pehle, warna bill+dikhao Billing bana
            // deta tha.
            if (HasPhrase(joined, " previous bills ", " purane bill ",
                    " purana bill ", " pehle wale bill ",
                    " previous bill ", " purani bills "))
                return "Previous";
            if (Has(tokens, "billing") || HasPhrase(joined, " bill wali screen ") ||
                (Has(tokens, "bill") &&
                 Has(tokens, "wapis", "jao", "aao", "dikhao", "kholo", "back")))
                return "Billing";
            if (Has(tokens, "drafts", "draft") &&
                Has(tokens, "kholo", "dikhao", "screen", "jao",
                    "aao", "wali", "walay", "list"))
                return "Drafts";
            if (HasPhrase(joined, " previous bills ", " purane bill ",
                    " purana bill ", " pehle wale bill ",
                    " previous bill ", " purani bills "))
                return "Previous";
            if ((Has(tokens, "medicines", "medicine", "dawaiyan") &&
                 Has(tokens, "stock", "screen", "kholo", "dikhao",
                     "jao", "aao", "list")) ||
                HasPhrase(joined, " dawaiyon wali screen ",
                          " medicine wali screen "))
                return "Medicines";
            if (Has(tokens, "stock") && Has(tokens, "kholo", "dikhao", "screen") &&
                !Has(tokens, "kam", "expiry", "expired", "nahi", "khatam", "locked"))
                return "Medicines";
            if (Has(tokens, "purchases", "purchase", "khareed") &&
                !Has(tokens, "history"))
                return "Purchases";
            if (Has(tokens, "suppliers", "supplier"))
                return "Suppliers";
            if (Has(tokens, "parties", "khata", "khate"))
                return "Parties";
            if (Has(tokens, "reports", "report"))
                return "Reports";
            if (Has(tokens, "settings", "setting", "admin"))
                return "Admin";
            return null;
        }

        private static decimal? FirstNumber(List<string> tokens)
        {
            foreach (var t in tokens)
            {
                decimal v;
                if (IsNumber(t, out v)) return v;
            }
            return null;
        }

        // Row ke fields nikalen aur un tokens ko naam se hata
        // den (ExtractName phir baqi lafzon se naam banata hai).
        // consumed[] batata hai konsa token field mein gaya.
        private static bool[] _consumed;

        private static void ExtractLineFields(List<string> tokens, VoiceCommand cmd)
        {
            _consumed = new bool[tokens.Count];
            var discounts = new List<decimal>();

            for (int i = 0; i < tokens.Count; i++)
            {
                string t = tokens[i];
                decimal v;
                bool isNum = IsNumber(t, out v);
                string prev = i > 0 ? tokens[i - 1] : "";
                string next = i + 1 < tokens.Count ? tokens[i + 1] : "";
                string next2 = i + 2 < tokens.Count ? tokens[i + 2] : "";

                if (!isNum) continue;

                // "<n> percent" ya "<n> percent discount" ya
                // "discount <n>" — pehla Disc1, doosra Disc2.
                // "15 plus 2 percent": plus ke dono taraf number.
                // "30 discount 12 percent" mein 30 qty hai —
                // discount ke baad percent wala number ho to
                // pehla number discount nahi mana jayega.
                decimal dummyNum;
                bool qtyBeforeDiscount = next == "discount" &&
                    i + 2 < tokens.Count &&
                    IsNumber(tokens[i + 2], out dummyNum) &&
                    i + 3 < tokens.Count && tokens[i + 3] == "percent";
                if (!qtyBeforeDiscount &&
                    (next == "percent" || prev == "discount" ||
                     prev == "riayat" || next == "discount"))
                {
                    discounts.Add(v);
                    _consumed[i] = true;
                    if (next == "percent") _consumed[i + 1] = true;
                    if (next == "discount") _consumed[i + 1] = true;
                    if (prev == "discount" || prev == "riayat")
                        _consumed[i - 1] = true;
                    if (next2 == "discount") _consumed[i + 2] = true;
                    continue;
                }
                if (next == "plus" && IsNumber(next2, out v))
                {
                    // sirf tab jab aage percent/discount aye
                    string after = i + 3 < tokens.Count ? tokens[i + 3] : "";
                    if (after == "percent" || after == "discount")
                    {
                        decimal first;
                        IsNumber(t, out first);
                        discounts.Add(first);
                        discounts.Add(v);
                        _consumed[i] = _consumed[i + 1] = _consumed[i + 2] = true;
                        if (i + 3 < tokens.Count) _consumed[i + 3] = true;
                        i += 2;
                        continue;
                    }
                }
                // Doosra discount bina percent ke: "discount
                // 12 aur 2" / "12 percent aur 2 kar do" — pehla
                // discount pakra ja chuka ho to "aur" ke baad
                // wala number Disc2 hai, qty/dawai nahi
                // (FAISAL typed "discount 12 our 2", 2026-12-17).
                if (discounts.Count == 1 &&
                    (prev == "aur" || prev == "and" || prev == "plus") &&
                    i >= 2)
                {
                    string beforeAur = tokens[i - 2];
                    decimal prevVal;
                    if (beforeAur == "percent" ||
                        (IsNumber(beforeAur, out prevVal) &&
                         _consumed[i - 2]))
                    {
                        discounts.Add(v);
                        _consumed[i] = true;
                        _consumed[i - 1] = true;
                        if (next == "percent" || next == "discount")
                            _consumed[i + 1] = true;
                        continue;
                    }
                }
                // GST
                if (prev == "gst" || next == "gst")
                {
                    cmd.Gst = v; _consumed[i] = true;
                    if (prev == "gst") _consumed[i - 1] = true;
                    if (next == "gst") _consumed[i + 1] = true;
                    continue;
                }
                // Rate
                if (prev == "rate" || next == "rate" || prev == "qeemat" ||
                    prev == "price")
                {
                    cmd.Rate = v; _consumed[i] = true;
                    if (prev == "rate" || prev == "qeemat" || prev == "price")
                        _consumed[i - 1] = true;
                    if (next == "rate") _consumed[i + 1] = true;
                    continue;
                }
                // Free dabba/loose: "1 free dabba", "free 1 dabba",
                // "2 free", "free loose 5"
                string prev2 = i >= 2 ? tokens[i - 2] : "";
                bool freeNear = prev == "free" || next == "free" ||
                                prev == "muft" || next == "muft" ||
                                // "free mein ek" — number se
                                // pehle "mein", us se pehle free.
                                ((prev == "mein" || prev == "me") &&
                                 (prev2 == "free" || prev2 == "muft"));
                if (freeNear)
                {
                    string unit = next == "free" || next == "muft" ? next2 : next;
                    if (unit == "loose" || unit == "goli" || unit == "tablet" ||
                        unit == "unit" || prev == "loose")
                        cmd.FreeLoose = (int)v;
                    else
                        cmd.FreeDabba = (int)v;
                    _consumed[i] = true;
                    if (prev == "free" || prev == "muft") _consumed[i - 1] = true;
                    if ((prev == "mein" || prev == "me") &&
                        (prev2 == "free" || prev2 == "muft"))
                    { _consumed[i - 1] = true; _consumed[i - 2] = true; }
                    if (next == "free" || next == "muft")
                    {
                        _consumed[i + 1] = true;
                        if (i + 2 < tokens.Count &&
                            (next2 == "dabba" || next2 == "loose" ||
                             next2 == "pack" || next2 == "goli"))
                            _consumed[i + 2] = true;
                    }
                    if (next == "dabba" || next == "loose" || next == "pack" ||
                        next == "goli" || next == "tablet")
                        _consumed[i + 1] = true;
                    continue;
                }
                // Dabba / pack / box
                if (next == "dabba" || next == "dabbe" || next == "pack" ||
                    next == "box" || next == "packet" || prev == "dabba" ||
                    prev == "pack")
                {
                    cmd.Dabba = (int)v; _consumed[i] = true;
                    if (i + 1 < tokens.Count && next != "") _consumed[i + 1] = true;
                    if (prev == "dabba" || prev == "pack") _consumed[i - 1] = true;
                    continue;
                }
                // Loose / goli / tablet / unit
                if (next == "loose" || next == "goli" || next == "goliyan" ||
                    next == "tablet" || next == "tablets" || next == "unit" ||
                    next == "units" || prev == "loose")
                {
                    cmd.Loose = (int)v; _consumed[i] = true;
                    if (i + 1 < tokens.Count && next != "") _consumed[i + 1] = true;
                    if (prev == "loose") _consumed[i - 1] = true;
                    continue;
                }
            }

            if (discounts.Count > 0) cmd.Disc1 = discounts[0];
            if (discounts.Count > 1) cmd.Disc2 = discounts[1];

            // Sirf ek number bacha aur koi field nahi bana to wo
            // qty hai: "panadol 2" = 2 dabba (wholesale) — mode
            // App tay karega; yahan Dabba mein rakhen aur App
            // retail mein loose samjhe agar Dabba hi akela ho?
            // Nahi — andaza ghalat ho sakta hai. Sirf tab qty
            // manen jab naam ke sath akela chhota number ho aur
            // koi aur field na ho; App mode ke hisaab se lagaye
            // ga (VoiceCommand.Dabba = qty, Loose null).
            if (cmd.Dabba == null && cmd.Loose == null)
            {
                int numCount = 0; decimal only = 0; int onlyIdx = -1;
                for (int i = 0; i < tokens.Count; i++)
                {
                    decimal v;
                    if (!_consumed[i] && IsNumber(tokens[i], out v) &&
                        v == Math.Floor(v) && v > 0 && v <= 999)
                    {
                        // strength wala number (500 mg) qty nahi
                        string next = i + 1 < tokens.Count ? tokens[i + 1] : "";
                        if (next == "mg" || next == "ml" || next == "g" ||
                            next == "gm" || next == "mcg") continue;
                        numCount++; only = v; onlyIdx = i;
                    }
                }
                if (numCount == 1)
                {
                    cmd.Dabba = (int)only;
                    cmd.BareQty = true;
                    _consumed[onlyIdx] = true;
                }
            }
        }

        private static string ExtractName(List<string> tokens, VoiceCommand cmd)
        {
            if (_consumed == null || _consumed.Length != tokens.Count)
                ExtractLineFields(tokens, cmd);
            var name = new List<string>();
            for (int i = 0; i < tokens.Count; i++)
            {
                if (_consumed[i]) continue;
                string t = tokens[i];
                if (StopWords.Contains(t)) continue;
                if (t == "wholesale" || t == "retail" || t == "bill" ||
                    t == "party" || t == "customer" || t == "gahak" ||
                    t == "search" || t == "dhoondo" || t == "talash" ||
                    t == "hatao" || t == "delete" || t == "nikalo" ||
                    t == "remove" || t == "mitao" || t == "dikhao" ||
                    t == "kholo" || t == "discount" || t == "percent" ||
                    t == "rate" || t == "free" || t == "muft" ||
                    t == "dabba" || t == "loose" || t == "pack" ||
                    t == "gst" || t == "plus" || t == "naya" ||
                    t == "print" || t == "save" || t == "draft" ||
                    t == "parchi" || t == "chhaap" ||
                    t == "sab" || t == "opar" ||
                    t == "new" || t == "mode" ||
                    t == "naam" || t == "name" || t == "likh" ||
                    t == "likho" || t == "likhdo" || t == "likhden")
                    continue;
                name.Add(t);
            }
            return string.Join(" ", name.ToArray()).Trim();
        }
    }

    // ---------- Dawai ka fuzzy match ----------
    // Boli hui dawai ka naam asal list se milana. Ghalat dawai
    // bill par jana sab se bara nuqsan hai, is liye confidence
    // kam ho ya do naam qareeb hon to App poochega.
    public class VoiceMatch
    {
        public Medicine Medicine;
        public double Score;   // 0..1
    }

    public static class VoiceMatcher
    {
        // Dawai ki shakal (form) ke alfaaz: user poora lafz
        // bolta hai ("Calpol syrup", "Brufen tablet") lekin
        // seed DB ke naamon mein mukhtasir shakal hai — asal
        // DB gin kar (2026-12-17): syp 2306 (syrup sirf 2),
        // tab 7324 (tablet 8), cap 1978 (capsule 4),
        // inj 933 (injection 0), cream 785 (creame 7),
        // drop 631 + drops 31, oint 126 + ointment 35,
        // susp 1, sachete 115 + sachet 78 + sachets 60,
        // shampo 88 + shampoo 101. Bina is naqshay ke
        // "calpol syrup" ka score Calpol Syp par 0.44 tha
        // (0.45 cutoff se neeche) aur choice mein sirf
        // Calpol Tab ati thi — ghalat shakal. Dono taraf
        // (boli hui baat aur DB naam) ek hi canonical
        // shakal banti hai, taake syrup=syp, tablet=tab.
        private static readonly Dictionary<string, string> FormSynonyms =
            new Dictionary<string, string>
        {
            { "syrup", "syp" }, { "syp", "syp" },
            { "tablet", "tab" }, { "tablets", "tab" },
            { "tab", "tab" }, { "tabs", "tab" },
            { "capsule", "cap" }, { "capsules", "cap" },
            { "cap", "cap" }, { "caps", "cap" },
            { "injection", "inj" }, { "inj", "inj" },
            { "drops", "drop" }, { "drop", "drop" },
            { "ointment", "oint" }, { "oint", "oint" },
            { "suspension", "susp" }, { "susp", "susp" },
            { "sachete", "sachet" }, { "sachets", "sachet" },
            { "sachet", "sachet" },
            { "creame", "cream" }, { "cream", "cream" },
            { "shampo", "shampoo" }, { "shampoo", "shampoo" },
            { "goli", "tab" }, { "goliyan", "tab" },
            { "sharab", "syp" },
        };

        // Canonical form alfaaz (DB naamon mein asal mojood
        // shaklen). Query mein form kaha gaya ho aur naam
        // ki form mukhtalif ho to woh dawai choice mein
        // nahi ayegi — "syrup" kehne par Tab dikhana hi
        // woh ghalti thi jis se bill rukta/ghalat hota tha.
        private static readonly HashSet<string> FormTokens =
            new HashSet<string>
        {
            "syp", "tab", "cap", "inj", "drop", "cream", "oint",
            "susp", "sachet", "powder", "spray", "lotion", "gel",
            "oil", "soap", "shampoo", "inhaler", "solution",
            "paste", "wash", "serum", "tonic",
        };

        private static List<string> CanonicalTokens(string s)
        {
            var list = new List<string>();
            foreach (var t in VoiceParser.Normalize(s ?? "").Split(' '))
            {
                if (t.Length == 0) continue;
                string canon;
                list.Add(FormSynonyms.TryGetValue(t, out canon)
                    ? canon : t);
            }
            return list;
        }

        // Query mein form hai, naam mein bhi hai, lekin
        // dono mukhtalif hain (syrup vs tab). Naam mein
        // form hi na ho to sazaa nahi — andaza nahi.
        private static bool FormMismatch(List<string> qTokens,
                                         List<string> nTokens)
        {
            bool qForm = false, nForm = false;
            foreach (var qt in qTokens)
            {
                if (!FormTokens.Contains(qt)) continue;
                qForm = true;
                if (nTokens.Contains(qt)) return false;
            }
            if (!qForm) return false;
            foreach (var nt in nTokens)
                if (FormTokens.Contains(nt)) nForm = true;
            return nForm;
        }

        // Size/pack wale alfaaz jo naam ke aakhir mein hon
        // to dawai wohi rehti hai: 100, ml, 156mg, 90ml,
        // 6s, pack, new, x200 waghaira.
        private static bool IsSizeToken(string t)
        {
            if (t.Length == 0) return true;
            switch (t)
            {
                case "ml": case "mg": case "g": case "gm":
                case "gram": case "iu": case "pack":
                case "pak": case "new": case "x":
                case "pcs": case "pc": case "s":
                    return true;
            }
            bool digit = false;
            foreach (char c in t)
            {
                if (char.IsDigit(c)) digit = true;
                else if (c == '.') continue;
                else if (digit && (c == 'm' || c == 'l' ||
                         c == 'g' || c == 's' || c == 'x'))
                    continue;
                else return false;
            }
            return digit;
        }

        private static bool IsPlainPrefix(List<string> qTokens,
                                          List<string> nTokens)
        {
            if (qTokens.Count == 0 ||
                qTokens.Count >= nTokens.Count) return false;
            for (int i = 0; i < qTokens.Count; i++)
                if (qTokens[i] != nTokens[i]) return false;
            for (int i = qTokens.Count; i < nTokens.Count; i++)
                if (!IsSizeToken(nTokens[i])) return false;
            return true;
        }

        public static string Squash(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }

        private static int Levenshtein(string a, string b)
        {
            if (a.Length == 0) return b.Length;
            if (b.Length == 0) return a.Length;
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1),
                                      prev[j - 1] + cost);
                }
                var tmp = prev; prev = cur; cur = tmp;
            }
            return prev[b.Length];
        }

        public static double Score(string query, string name)
        {
            // Form synonyms dono taraf canonical: "calpol
            // syrup" aur "Calpol Syp 100 ml" ab ek hi
            // "calpolsyp" se shuru hote hain.
            var qTokens = CanonicalTokens(query);
            var nTokens = CanonicalTokens(name);
            string q = string.Join("", qTokens.ToArray()).Replace(".", "");
            string n = string.Join("", nTokens.ToArray()).Replace(".", "");
            if (q.Length == 0 || n.Length == 0) return 0;
            if (q == n) return 1.0;
            double best = 0;
            // Plain variant: boli hui baat naam ke shuru mein
            // lafz-ba-lafz hai aur baqi sirf size/pack hai
            // ("calpol syrup" -> "Calpol Syp 100 ml"). Ye
            // "Calpol 6 + Syp" se wazeh behtar hai jahan
            // beech mein "6 +" hai jo bola hi nahi gaya —
            // pehle dono 0.92/0.88 par choice ruk jati thi
            // aur bill banta hi nahi tha (exact test
            // 2026-12-17). Baqi mein form/differentiator
            // (tab, ds, plus, extra) ho to plain nahi.
            if (IsPlainPrefix(qTokens, nTokens))
                best = Math.Max(best, 0.97);
            // Poora naam ya naam ka shuru
            if (n.StartsWith(q)) best = Math.Max(best, 0.92);
            if (n.Contains(q)) best = Math.Max(best, 0.85);
            // Har lafz alag: "augmentin 625" vs "AUGMENTIN 625 Tab"
            int hit = 0;
            foreach (var qt in qTokens)
            {
                foreach (var nt in nTokens)
                {
                    if (nt == qt || nt.StartsWith(qt) || qt.StartsWith(nt))
                    { hit++; break; }
                    // halki si ghalti (1-2 harf) bhi chalegi
                    if (qt.Length >= 4 && nt.Length >= 4 &&
                        Levenshtein(qt, nt) <= (qt.Length >= 8 ? 2 : 1))
                    { hit++; break; }
                }
            }
            if (qTokens.Count > 0)
                best = Math.Max(best, 0.88 * hit / qTokens.Count);
            // Poori string ki mushabihat
            int dist = Levenshtein(q, n.Length > q.Length + 12
                ? n.Substring(0, q.Length + 12) : n);
            double ratio = 1.0 - (double)dist / Math.Max(q.Length, 1);
            if (ratio > 0) best = Math.Max(best, ratio * 0.9);
            // Form wazeh kahi gayi aur naam ki form mukhtalif
            // hai to Rank ke 0.45 cutoff se neeche rakho:
            // "calpol syrup" par Calpol Tab choice mein
            // kabhi nahi ayegi, sirf Syp wali ayengi.
            if (FormMismatch(qTokens, nTokens))
                best = Math.Min(best, 0.44);
            return best;
        }

        private static int ChoicePriority(string name)
        {
            var toks = CanonicalTokens(name ?? "");
            int form = 5, diff = 0;
            foreach (var t in toks)
            {
                if (t == "syp" || t == "tab") form = Math.Min(form, 0);
                else if (t == "cap" || t == "drop") form = Math.Min(form, 1);
                else if (FormTokens.Contains(t)) form = Math.Min(form, 2);
                if (t == "duo" || t == "plus" || t == "ds" ||
                    t == "bd" || t == "extra" || t == "forte" ||
                    t == "sr" || t == "er")
                    diff += 3;
            }
            return form + diff;
        }

        // Candidates ko score ke hisaab se tartib den.
        public static List<VoiceMatch> Rank(string query,
            IEnumerable<Medicine> candidates, int take)
        {
            var list = new List<VoiceMatch>();
            var qTokens = CanonicalTokens(query);
            foreach (var m in candidates)
            {
                double s = Math.Max(Score(query, m.Name),
                                    Score(query, m.Generic ?? "") * 0.95);
                // Generic naam se match ho jaye tab bhi asal
                // dawai ki form mukhtalif ho to choice se
                // bahar ("paracetamol syrup" par Tab nahi).
                if (FormMismatch(qTokens, CanonicalTokens(m.Name)))
                    s = Math.Min(s, 0.44);
                if (s >= 0.45) list.Add(new VoiceMatch { Medicine = m, Score = s });
            }
            list.Sort(delegate(VoiceMatch a, VoiceMatch b)
            {
                int c = b.Score.CompareTo(a.Score);
                if (c != 0) return c;
                // Barabar score par plain aam form pehle
                // (Syp/Tab), differentiator wale (duo/plus/
                // ds/bd/extra) baad mein — choice ki tartib
                // wohi jo pharmacy mein aam hai.
                int pa = ChoicePriority(a.Medicine.Name);
                int pb = ChoicePriority(b.Medicine.Name);
                if (pa != pb) return pa.CompareTo(pb);
                return (a.Medicine.Name ?? "").Length
                    .CompareTo((b.Medicine.Name ?? "").Length);
            });
            // Plain variant mil gaya ho (0.97) to us se
            // wazeh peeche wale (DS/BD/6+ wale 0.88) choice
            // mein na dikhao — choice sirf asal muqabla
            // (do strengths) reh jaye.
            if (list.Count > 1 && list[0].Score >= 0.97)
                list.RemoveAll(delegate(VoiceMatch m)
                { return m.Score < list[0].Score - 0.08; });
            if (list.Count > take) list.RemoveRange(take, list.Count - take);
            return list;
        }

        // Khud chun sakte hain ya poochhna parega?
        public static bool Confident(List<VoiceMatch> ranked)
        {
            if (ranked.Count == 0) return false;
            if (ranked.Count == 1)
                return ranked[0].Score >= 0.72;
            // Do plain strengths barabar hon ("Augmentin
            // Syp 156mg" vs "312.5mg", dono 0.97) to andaza
            // nahi — choice poochho, ghalat strength bill
            // par na jaye.
            if (ranked[0].Score - ranked[1].Score < 0.03)
                return false;
            if (ranked[0].Score >= 0.97) return true;
            if (ranked[0].Score < 0.72) return false;
            return ranked[0].Score - ranked[1].Score >= 0.10;
        }
    }

    // Whisper (whisper-cli.exe) band honay ka code saada alfaaz
    // mein — panel par user ko wajah samajh aye aur log mein
    // asal code bhi likha jaye. Windows ke mashhoor crash code:
    //  0xC0000135 = koi DLL nahi mili (masalan MSVCP140.dll)
    //  0xC0000142 = DLL shuru nahi ho saki
    //  0xC000001D = CPU ye instruction nahi samajhta (purana PC)
    //  0xC0000005 = Whisper khud crash ho gaya
    public static class WhisperExit
    {
        public static string Describe(int exitCode)
        {
            switch (unchecked((uint)exitCode))
            {
                case 0:
                    return "theek band hua";
                case 0xC0000135:
                    return "ek zaroori file (DLL) nahi mili — " +
                           "software dobara install karen";
                case 0xC0000142:
                    return "ek zaroori file (DLL) shuru nahi ho saki — " +
                           "software dobara install karen";
                case 0xC000001D:
                    return "is PC ka processor Whisper ke liye " +
                           "bohat purana hai";
                case 0xC0000005:
                    return "Whisper khud crash ho gaya";
                default:
                    return "Whisper error code " + exitCode +
                           " (0x" + unchecked((uint)exitCode)
                               .ToString("X8") + ")";
            }
        }
    }
}
