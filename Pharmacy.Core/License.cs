using System;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Pharmacy.Core
{
    // ---------- Ed25519 (pure managed, RFC 8032) ----------
    // net48/netstandard2.0 has no Ed25519 in the BCL, so PharmaPro carries its own.
    // BigInteger + extended coordinates; verify runs once at startup, speed is fine.
    public static class Ed25519
    {
        private static readonly BigInteger P = (BigInteger.One << 255) - 19;
        private static readonly BigInteger L = (BigInteger.One << 252) +
            BigInteger.Parse("27742317777372353535851937790883648493");
        private static readonly BigInteger D = Mod(-121665 * ModInv(121666));
        private static readonly BigInteger I = BigInteger.ModPow(2, (P - 1) / 4, P);

        private struct Pt { public BigInteger X, Y, Z, T; }

        private static BigInteger Mod(BigInteger a) { var r = a % P; return r.Sign < 0 ? r + P : r; }
        private static BigInteger ModInv(BigInteger a) { return BigInteger.ModPow(Mod(a), P - 2, P); }

        private static Pt BasePoint()
        {
            var y = Mod(4 * ModInv(5));
            var x = RecoverX(y, 0);
            return new Pt { X = x, Y = y, Z = BigInteger.One, T = Mod(x * y) };
        }

        private static BigInteger RecoverX(BigInteger y, int sign)
        {
            var yy = Mod(y * y);
            var xx = Mod((yy - 1) * ModInv(Mod(D * yy + 1)));
            var x = BigInteger.ModPow(xx, (P + 3) / 8, P);
            if (Mod(x * x - xx) != 0) x = Mod(x * I);
            if ((int)(x & 1) != sign) x = P - x;
            return x;
        }

        private static Pt Add(Pt p, Pt q)
        {
            var a = Mod((p.Y - p.X) * (q.Y - q.X));
            var b = Mod((p.Y + p.X) * (q.Y + q.X));
            var c = Mod(2 * D * p.T * q.T);
            var d = Mod(2 * p.Z * q.Z);
            var e = Mod(b - a); var f = Mod(d - c); var g = Mod(d + c); var h = Mod(b + a);
            return new Pt { X = Mod(e * f), Y = Mod(g * h), T = Mod(e * h), Z = Mod(f * g) };
        }

        private static Pt ScalarMult(Pt p, BigInteger s)
        {
            var r = new Pt { X = 0, Y = 1, Z = 1, T = 0 };
            var addend = p;
            while (s > 0)
            {
                if (!s.IsEven) r = Add(r, addend);
                addend = Add(addend, addend);
                s >>= 1;
            }
            return r;
        }

        private static byte[] EncodePoint(Pt p)
        {
            var zInv = ModInv(p.Z);
            var x = Mod(p.X * zInv); var y = Mod(p.Y * zInv);
            var bytes = ToLittleEndian(y, 32);
            if (!x.IsEven) bytes[31] |= 0x80;
            return bytes;
        }

        private static bool DecodePoint(byte[] bytes, out Pt p)
        {
            p = new Pt();
            if (bytes == null || bytes.Length != 32) return false;
            int sign = (bytes[31] & 0x80) != 0 ? 1 : 0;
            var yBytes = (byte[])bytes.Clone(); yBytes[31] &= 0x7F;
            var y = FromLittleEndian(yBytes);
            if (y >= P) return false;
            try
            {
                var x = RecoverX(y, sign);
                // Reject points not on the curve.
                var yy = Mod(y * y); var xx = Mod(x * x);
                if (Mod(-xx + yy - 1 - D * xx * yy) != 0) return false;
                p = new Pt { X = x, Y = y, Z = BigInteger.One, T = Mod(x * y) };
                return true;
            }
            catch { return false; }
        }

        private static byte[] Sha512(params byte[][] parts)
        {
            using (var sha = SHA512.Create())
            {
                int total = 0; foreach (var p in parts) total += p.Length;
                var buf = new byte[total]; int o = 0;
                foreach (var p in parts) { Buffer.BlockCopy(p, 0, buf, o, p.Length); o += p.Length; }
                return sha.ComputeHash(buf);
            }
        }

        private static BigInteger HashModL(params byte[][] parts)
        {
            return FromLittleEndian(Sha512(parts)) % L;
        }

        private static void ExpandSeed(byte[] seed, out BigInteger a, out byte[] prefix)
        {
            var h = Sha512(seed);
            var aBytes = new byte[32]; Buffer.BlockCopy(h, 0, aBytes, 0, 32);
            aBytes[0] &= 248; aBytes[31] &= 63; aBytes[31] |= 64;
            a = FromLittleEndian(aBytes);
            prefix = new byte[32]; Buffer.BlockCopy(h, 32, prefix, 0, 32);
        }

        public static byte[] PublicKeyFromSeed(byte[] seed)
        {
            BigInteger a; byte[] prefix;
            ExpandSeed(seed, out a, out prefix);
            return EncodePoint(ScalarMult(BasePoint(), a));
        }

        public static byte[] Sign(byte[] seed, byte[] message)
        {
            BigInteger a; byte[] prefix;
            ExpandSeed(seed, out a, out prefix);
            var pub = EncodePoint(ScalarMult(BasePoint(), a));
            var r = HashModL(prefix, message);
            var rEnc = EncodePoint(ScalarMult(BasePoint(), r));
            var k = HashModL(rEnc, pub, message);
            var s = (r + k * a) % L;
            var sig = new byte[64];
            Buffer.BlockCopy(rEnc, 0, sig, 0, 32);
            Buffer.BlockCopy(ToLittleEndian(s, 32), 0, sig, 32, 32);
            return sig;
        }

        public static bool Verify(byte[] publicKey, byte[] message, byte[] signature)
        {
            if (publicKey == null || signature == null || signature.Length != 64) return false;
            Pt aPt, rPt;
            if (!DecodePoint(publicKey, out aPt)) return false;
            var rEnc = new byte[32]; Buffer.BlockCopy(signature, 0, rEnc, 0, 32);
            if (!DecodePoint(rEnc, out rPt)) return false;
            var sBytes = new byte[32]; Buffer.BlockCopy(signature, 32, sBytes, 0, 32);
            var s = FromLittleEndian(sBytes);
            if (s >= L) return false;
            var k = HashModL(rEnc, publicKey, message);
            var left = ScalarMult(BasePoint(), s);
            var right = Add(rPt, ScalarMult(aPt, k));
            return Mod(left.X * right.Z - right.X * left.Z) == 0 &&
                   Mod(left.Y * right.Z - right.Y * left.Z) == 0;
        }

        internal static byte[] ToLittleEndian(BigInteger v, int len)
        {
            var raw = v.ToByteArray(); // little-endian, may have sign byte
            var outp = new byte[len];
            Buffer.BlockCopy(raw, 0, outp, 0, Math.Min(raw.Length, len));
            return outp;
        }

        internal static BigInteger FromLittleEndian(byte[] bytes)
        {
            var tmp = new byte[bytes.Length + 1];
            Buffer.BlockCopy(bytes, 0, tmp, 0, bytes.Length);
            return new BigInteger(tmp);
        }
    }

    // ---------- PharmaPro licensing ----------
    // Code format:  PP1-XXXXX-XXXXX-...  (Crockford base32 of payload+signature)
    // Payload: [version=1][expiry days since 2020-01-01, 3 bytes LE; 0xFFFFFF = lifetime]
    //          [PC binding: 10 bytes = first 10 bytes of the machine fingerprint hash]
    // Signature: Ed25519 over "PharmaPro-License-v1|" + payload, FAISAL's private key.
    // The app only carries the PUBLIC key — codes cannot be forged from the exe.
    public enum LicenseStatus { Trial, Licensed, TrialExpired, LicenseExpired, ClockTampered, InvalidCode }

    public class LicenseInfo
    {
        public LicenseStatus Status;
        public DateTime? Expiry;      // null = lifetime
        public int DaysLeft;          // trial or license days remaining (0 if expired/lifetime)
        public bool IsLifetime;
        // Which stored copy won (file/DB/common mirror) so the app can
        // rewrite every mirror with the valid code after an update.
        public string ActivationCodeUsed;
        public bool Usable { get { return Status == LicenseStatus.Trial || Status == LicenseStatus.Licensed; } }
        public bool WarnExpiring { get { return Usable && !IsLifetime && DaysLeft <= 7; } }
    }

    public static class Licensing
    {
        public const int TrialDays = 14;
        private static readonly DateTime Epoch = new DateTime(2020, 1, 1);

        // PharmaPro production public key (private key stays with FAISAL only).
        public static readonly byte[] PublicKey = FromHex(
            "c386e989f1df21210f82a7878ca5d54792c1ea51e9e9b9987c9e0fd7d5c2cc07");

        public static byte[] FromHex(string hex)
        {
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return b;
        }
        public static string ToHex(byte[] b)
        {
            var sb = new StringBuilder();
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        // ----- PC code (what the customer reads out / WhatsApps to FAISAL) -----
        // fingerprintHash = SHA256 of stable machine ids, computed by the app.
        // PC binding bytes = first 10 bytes of that hash; PC Code shows them base32.
        public static byte[] PcBinding(byte[] fingerprintHash)
        {
            var b = new byte[10]; Buffer.BlockCopy(fingerprintHash, 0, b, 0, 10); return b;
        }
        public static string PcCode(byte[] fingerprintHash)
        {
            return Group(Base32Encode(PcBinding(fingerprintHash)), 4);
        }
        public static bool TryParsePcCode(string text, out byte[] binding)
        {
            binding = null;
            var bytes = Base32Decode(Normalize(text));
            if (bytes == null || bytes.Length != 10) return false;
            binding = bytes; return true;
        }

        // ----- Activation code issue / verify -----
        public static string IssueCode(byte[] privateSeed, byte[] pcBinding, DateTime? expiry)
        {
            var payload = new byte[14];
            payload[0] = 1;
            int days = expiry.HasValue ? (int)(expiry.Value.Date - Epoch).TotalDays : 0xFFFFFF;
            payload[1] = (byte)(days & 0xFF);
            payload[2] = (byte)((days >> 8) & 0xFF);
            payload[3] = (byte)((days >> 16) & 0xFF);
            Buffer.BlockCopy(pcBinding, 0, payload, 4, 10);
            var sig = Ed25519.Sign(privateSeed, SignedBytes(payload));
            var all = new byte[payload.Length + sig.Length];
            Buffer.BlockCopy(payload, 0, all, 0, payload.Length);
            Buffer.BlockCopy(sig, 0, all, payload.Length, sig.Length);
            return "PP1-" + Group(Base32Encode(all), 5);
        }

        private static byte[] SignedBytes(byte[] payload)
        {
            var prefix = Encoding.ASCII.GetBytes("PharmaPro-License-v1|");
            var buf = new byte[prefix.Length + payload.Length];
            Buffer.BlockCopy(prefix, 0, buf, 0, prefix.Length);
            Buffer.BlockCopy(payload, 0, buf, prefix.Length, payload.Length);
            return buf;
        }

        // Returns null when the code is malformed / forged / for another PC.
        public static LicenseInfo VerifyCode(string code, byte[] pcBinding, DateTime today, byte[] publicKey = null)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            var text = Normalize(code);
            if (text.StartsWith("PP1")) text = text.Substring(3);
            var all = Base32Decode(text);
            if (all == null || all.Length != 14 + 64) return null;
            var payload = new byte[14]; Buffer.BlockCopy(all, 0, payload, 0, 14);
            var sig = new byte[64]; Buffer.BlockCopy(all, 14, sig, 0, 64);
            if (payload[0] != 1) return null;
            for (int i = 0; i < 10; i++) if (payload[4 + i] != pcBinding[i]) return null;
            if (!Ed25519.Verify(publicKey ?? PublicKey, SignedBytes(payload), sig)) return null;
            int days = payload[1] | (payload[2] << 8) | (payload[3] << 16);
            if (days == 0xFFFFFF)
                return new LicenseInfo { Status = LicenseStatus.Licensed, IsLifetime = true, Expiry = null };
            var expiry = Epoch.AddDays(days);
            int left = (int)(expiry - today.Date).TotalDays;
            return new LicenseInfo
            {
                Status = left >= 0 ? LicenseStatus.Licensed : LicenseStatus.LicenseExpired,
                Expiry = expiry,
                DaysLeft = Math.Max(0, left)
            };
        }

        // Verify one code against every binding this PC may legitimately
        // have had. Older builds bound the code to the FIRST network
        // adapter's MAC; Windows can enumerate adapters in a different
        // order after a reboot/update/network change, so that binding
        // changed and a valid Forever code suddenly looked like another
        // PC's code. The app now supplies the stable binding plus every
        // legacy adapter variant, and any one match is this PC.
        public static LicenseInfo VerifyCode(string code,
            IEnumerable<byte[]> pcBindings, DateTime today, byte[] publicKey = null)
        {
            LicenseInfo expired = null;
            if (pcBindings != null)
                foreach (var binding in pcBindings)
                {
                    if (binding == null || binding.Length != 10) continue;
                    var info = VerifyCode(code, binding, today, publicKey);
                    if (info == null) continue;
                    info.ActivationCodeUsed = code.Trim();
                    if (info.Status == LicenseStatus.Licensed) return info;
                    if (expired == null) expired = info;
                }
            return expired;
        }

        // ----- Whole-state evaluation (trial + code + clock) -----
        public static LicenseInfo Evaluate(DateTime today, DateTime trialStart, DateTime lastSeen,
            string activationCode, byte[] pcBinding, byte[] publicKey = null)
        {
            return Evaluate(today, trialStart, lastSeen,
                new[] { activationCode }, new[] { pcBinding }, publicKey);
        }

        // Every stored copy of the code (license.dat, DB setting,
        // machine-wide mirror, legacy folders) is tried: one blank or
        // corrupt copy must never hide a valid code in another copy,
        // which is what made updates ask for activation again.
        public static LicenseInfo Evaluate(DateTime today, DateTime trialStart, DateTime lastSeen,
            IEnumerable<string> activationCodes, IEnumerable<byte[]> pcBindings,
            byte[] publicKey = null)
        {
            LicenseInfo expired = null;
            bool sawCode = false;
            if (activationCodes != null)
                foreach (var code in activationCodes)
                {
                    if (string.IsNullOrWhiteSpace(code)) continue;
                    sawCode = true;
                    var info = VerifyCode(code, pcBindings, today, publicKey);
                    if (info == null) continue;
                    // A lifetime code has no date to protect: a wrong PC
                    // clock must never lock a Forever customer out.
                    if (info.IsLifetime) return info;
                    if (info.Status == LicenseStatus.Licensed)
                    {
                        if (today.Date < lastSeen.Date.AddDays(-1))
                            return new LicenseInfo { Status = LicenseStatus.ClockTampered };
                        return info;
                    }
                    if (expired == null) expired = info;
                }
            if (expired != null) return expired; // real code, muddat khatam: no trial fallback

            // Clock rollback: date moved backwards more than a day vs last run.
            if (today.Date < lastSeen.Date.AddDays(-1))
                return new LicenseInfo { Status = LicenseStatus.ClockTampered };

            int used = (int)(today.Date - trialStart.Date).TotalDays;
            int left = TrialDays - used;
            if (left > 0)
                return new LicenseInfo { Status = LicenseStatus.Trial, DaysLeft = left, Expiry = trialStart.Date.AddDays(TrialDays) };
            // Trial bhi khatam aur stored code bhi is PC ka nahi: wajah
            // saaf batao, lekin trial ke dauran corrupt copy lock na kare.
            if (sawCode)
                return new LicenseInfo { Status = LicenseStatus.InvalidCode };
            return new LicenseInfo { Status = LicenseStatus.TrialExpired, DaysLeft = 0, Expiry = trialStart.Date.AddDays(TrialDays) };
        }

        // ----- Crockford base32 -----
        private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        public static string Base32Encode(byte[] data)
        {
            var sb = new StringBuilder();
            int buffer = 0, bits = 0;
            foreach (var b in data)
            {
                buffer = (buffer << 8) | b; bits += 8;
                while (bits >= 5) { bits -= 5; sb.Append(Alphabet[(buffer >> bits) & 31]); }
            }
            if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
            return sb.ToString();
        }
        public static byte[] Base32Decode(string text)
        {
            if (text == null) return null;
            var outp = new System.Collections.Generic.List<byte>();
            int buffer = 0, bits = 0;
            foreach (var ch in text)
            {
                int v = Alphabet.IndexOf(ch);
                if (v < 0) return null;
                buffer = (buffer << 5) | v; bits += 5;
                if (bits >= 8) { bits -= 8; outp.Add((byte)((buffer >> bits) & 0xFF)); }
            }
            return outp.ToArray();
        }
        private static string Normalize(string text)
        {
            if (text == null) return "";
            var sb = new StringBuilder();
            foreach (var ch in text.Trim().ToUpperInvariant())
            {
                if (ch == '-' || ch == ' ' || ch == '\n' || ch == '\r' || ch == '\t') continue;
                if (ch == 'O') sb.Append('0');
                else if (ch == 'I' || ch == 'L') sb.Append('1');
                else sb.Append(ch);
            }
            return sb.ToString();
        }
        private static string Group(string s, int n)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0 && i % n == 0) sb.Append('-');
                sb.Append(s[i]);
            }
            return sb.ToString();
        }
    }
}
