using System;
using System.IO;
using System.Security.Cryptography;
using Pharmacy.Core;

// ============================================================
//  PharmaPro.KeyGen — FAISAL ONLY. DO NOT SHARE. DO NOT SHIP.
//  Ye tool activation codes banata hai. Private key file jis ke
//  paas hogi, wo muft codes bana sakega — key ko mehfooz rakhen,
//  backup lazmi banayen (Drive/email). Key gum = nayi keypair,
//  purane codes bekaar (Cricket wala waqia yaad rakhen!).
// ============================================================
class Program
{
    static int Main(string[] args)
    {
        Console.WriteLine("PharmaPro KeyGen — FAISAL ONLY, kisi ko na den!");
        Console.WriteLine();
        if (args.Length >= 1 && args[0] == "genkey") return GenKey(args);
        if (args.Length >= 1 && args[0] == "issue") return Issue(args);
        return Interactive();
    }

    static int GenKey(string[] args)
    {
        string path = args.Length >= 2 ? args[1] : "pharmapro-private-key.txt";
        if (File.Exists(path))
        {
            Console.WriteLine("File pehle se hai: " + path);
            Console.WriteLine("Nayi key banane se purane saare codes bekaar ho jayenge. Band kar raha hoon.");
            return 1;
        }
        var seed = new byte[32];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(seed);
        File.WriteAllText(path,
            "PharmaPro PRIVATE KEY — FAISAL ONLY — DO NOT SHARE\n" +
            "Is file ka backup Drive/email par lazmi rakhen. Gum ho gayi to nayi keypair\n" +
            "banani paregi aur purane activation codes kaam nahi karenge.\n\n" +
            Licensing.ToHex(seed) + "\n");
        Console.WriteLine("Private key file ban gayi: " + Path.GetFullPath(path));
        Console.WriteLine("Public key (app mein embed hoti hai):");
        Console.WriteLine(Licensing.ToHex(Ed25519.PublicKeyFromSeed(seed)));
        return 0;
    }

    static byte[] LoadSeed(string path)
    {
        foreach (var line in File.ReadAllLines(path))
        {
            var t = line.Trim();
            if (t.Length == 64)
            {
                try { return Licensing.FromHex(t); } catch { }
            }
        }
        throw new Exception("Key file mein 64-harf wali private key nahi mili: " + path);
    }

    static DateTime? ParseDuration(string s)
    {
        s = (s ?? "").Trim().ToLowerInvariant();
        if (s == "lifetime" || s == "life" || s == "hamesha" || s == "forever" || s == "always") return null;
        if (s.EndsWith("m")) return DateTime.Today.AddMonths(int.Parse(s.TrimEnd('m')));
        if (s.EndsWith("y")) return DateTime.Today.AddYears(int.Parse(s.TrimEnd('y')));
        if (s.EndsWith("d")) return DateTime.Today.AddDays(int.Parse(s.TrimEnd('d')));
        DateTime d;
        if (DateTime.TryParse(s, out d)) return d.Date;
        throw new Exception("Duration samajh nahi aya. Misal: 1m, 12m, 1y, lifetime, 2027-12-31");
    }

    static int Issue(string[] args)
    {
        // issue <keyfile> <PC-Code> <1m|12m|1y|lifetime|yyyy-MM-dd>
        if (args.Length < 4)
        {
            Console.WriteLine("Istemaal: PharmaPro.KeyGen issue <keyfile> <PC-Code> <1m|12m|1y|forever|90d>");
            return 1;
        }
        return IssueCore(args[1], args[2], args[3]);
    }

    static int IssueCore(string keyPath, string pcCode, string duration)
    {
        byte[] binding;
        if (!Licensing.TryParsePcCode(pcCode, out binding))
        {
            Console.WriteLine("PC Code ghalat hai (XXXX-XXXX-XXXX-XXXX jaisa hona chahiye): " + pcCode);
            return 1;
        }
        var seed = LoadSeed(keyPath);
        var expiry = ParseDuration(duration);
        var code = Licensing.IssueCode(seed, binding, expiry);
        Console.WriteLine();
        Console.WriteLine("PC Code : " + pcCode.ToUpperInvariant());
        Console.WriteLine("Expiry  : " + (expiry.HasValue ? expiry.Value.ToString("dd MMM yyyy") : "Forever (Always)"));
        Console.WriteLine("Activation Code (customer ko WhatsApp kar den):");
        Console.WriteLine(code);
        return 0;
    }

    static int Interactive()
    {
        Console.Write("Private key file ka path [pharmapro-private-key.txt]: ");
        var keyPath = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(keyPath)) keyPath = "pharmapro-private-key.txt";
        if (!File.Exists(keyPath))
        {
            Console.WriteLine("Key file nahi mili: " + keyPath);
            Console.WriteLine("Pehli dafa hai to: PharmaPro.KeyGen genkey");
            return 1;
        }
        while (true)
        {
            Console.WriteLine();
            Console.Write("Customer ka PC Code (khaali = band): ");
            var pc = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(pc)) return 0;
            Console.Write("Duration (forever = hamesha, 1m = 1 mahina, 12m, 1y, 90d = custom din): ");
            var dur = Console.ReadLine();
            try { IssueCore(keyPath.Trim(), pc.Trim(), (dur ?? "12m").Trim()); }
            catch (Exception ex) { Console.WriteLine("Ghalti: " + ex.Message); }
        }
    }
}
