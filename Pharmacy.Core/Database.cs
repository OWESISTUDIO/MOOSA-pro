using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Pharmacy.Core
{
    // Provider-agnostic SQLite layer. App passes System.Data.SQLite factory (net48/Win7+),
    // tests pass Microsoft.Data.Sqlite. Money stored as integer paisa; dates ISO text.
    public partial class PharmacyDb : IDisposable
    {
        private readonly Func<DbConnection> _factory;
        private DbConnection _conn;
        public string Path { get; private set; }

        public PharmacyDb(string path, Func<DbConnection> factory)
        {
            Path = path; _factory = factory;
            _conn = factory(); _conn.Open();
            Exec("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA synchronous=NORMAL;" +
                 " PRAGMA cache_size=-8000; PRAGMA temp_store=MEMORY;");
            CreateSchema();
        }
        public void Checkpoint() { if (_conn != null) { try { Exec("PRAGMA wal_checkpoint(TRUNCATE);"); } catch { } } }
        public void Dispose() { if (_conn != null) { Checkpoint(); _conn.Dispose(); _conn = null; } }
        public void CloseForBackup() { if (_conn != null) { Checkpoint(); _conn.Close(); _conn.Dispose(); _conn = null; } }
        public void Reopen() { if (_conn == null) { _conn = _factory(); _conn.Open(); Exec("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;"); CreateSchema(); } }

        private DbCommand Cmd(string sql, params object[] args)
        {
            var c = _conn.CreateCommand(); c.CommandText = sql;
            for (int i = 0; i < args.Length; i++)
            {
                var p = c.CreateParameter(); p.ParameterName = "@p" + i;
                p.Value = args[i] ?? DBNull.Value; c.Parameters.Add(p);
            }
            return c;
        }
        private int Exec(string sql, params object[] args) { using (var c = Cmd(sql, args)) return c.ExecuteNonQuery(); }
        private object Scalar(string sql, params object[] args) { using (var c = Cmd(sql, args)) return c.ExecuteScalar(); }
        private long LastId() { return Convert.ToInt64(Scalar("SELECT last_insert_rowid()")); }
        private List<Dictionary<string, object>> Query(string sql, params object[] args)
        {
            var rows = new List<Dictionary<string, object>>();
            using (var c = Cmd(sql, args))
            using (var r = c.ExecuteReader())
                while (r.Read())
                {
                    var d = new Dictionary<string, object>();
                    for (int i = 0; i < r.FieldCount; i++) d[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
                    rows.Add(d);
                }
            return rows;
        }
        private static long L(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToInt64(v) : 0; }
        private static string S(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : null; }
        private static decimal M(Dictionary<string, object> d, string k) { return Money.FromPaisa(L(d, k)); }
        private static DateTime? Dt(Dictionary<string, object> d, string k)
        {
            var s = S(d, k); DateTime v;
            return s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out v) ? (DateTime?)v : null;
        }
        private static string Iso(DateTime d) { return d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        private static string IsoD(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        private void CreateSchema()
        {
            string[] ddl = {
            "CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT)",
            "CREATE TABLE IF NOT EXISTS users(id INTEGER PRIMARY KEY, name TEXT UNIQUE NOT NULL, role INTEGER NOT NULL, pass_hash TEXT, pass_salt TEXT)",
            "CREATE TABLE IF NOT EXISTS medicines(id INTEGER PRIMARY KEY, code TEXT UNIQUE, name TEXT NOT NULL, name_lower TEXT NOT NULL, generic TEXT, generic_lower TEXT, generic_code TEXT, company TEXT, company_code TEXT, pack TEXT, units_per_pack INTEGER NOT NULL DEFAULT 1, retail_paisa INTEGER NOT NULL DEFAULT 0, wholesale_paisa INTEGER NOT NULL DEFAULT 0, cost_paisa INTEGER NOT NULL DEFAULT 0, barcode TEXT, low_stock INTEGER NOT NULL DEFAULT 10, sales_tax_paisa INTEGER NOT NULL DEFAULT 0, item_group TEXT, discount_bp INTEGER NOT NULL DEFAULT 0, discount_bp2 INTEGER NOT NULL DEFAULT 0, gst_bp INTEGER NOT NULL DEFAULT 0)",
            "CREATE INDEX IF NOT EXISTS ix_med_name ON medicines(name_lower)",
            "CREATE INDEX IF NOT EXISTS ix_med_generic ON medicines(generic_lower)",
            "CREATE INDEX IF NOT EXISTS ix_med_barcode ON medicines(barcode)",
            "CREATE TABLE IF NOT EXISTS batches(id INTEGER PRIMARY KEY, medicine_id INTEGER NOT NULL REFERENCES medicines(id), batch_no TEXT, expiry TEXT, qty_units INTEGER NOT NULL DEFAULT 0, cost_paisa INTEGER NOT NULL DEFAULT 0, created TEXT)",
            "CREATE INDEX IF NOT EXISTS ix_batch_med ON batches(medicine_id, expiry)",
            "CREATE TABLE IF NOT EXISTS suppliers(id INTEGER PRIMARY KEY, name TEXT NOT NULL, phone TEXT)",
            "CREATE TABLE IF NOT EXISTS purchases(id INTEGER PRIMARY KEY, supplier_id INTEGER, date TEXT, total_paisa INTEGER, paid_paisa INTEGER)",
            "CREATE TABLE IF NOT EXISTS purchase_items(id INTEGER PRIMARY KEY, purchase_id INTEGER, medicine_id INTEGER, qty_units INTEGER, cost_paisa INTEGER, batch_no TEXT, expiry TEXT)",
            "CREATE TABLE IF NOT EXISTS supplier_payments(id INTEGER PRIMARY KEY, supplier_id INTEGER, date TEXT, amount_paisa INTEGER, note TEXT)",
            "CREATE TABLE IF NOT EXISTS parties(id INTEGER PRIMARY KEY, name TEXT NOT NULL, phone TEXT, opening_paisa INTEGER NOT NULL DEFAULT 0)",
            "CREATE TABLE IF NOT EXISTS party_ledger(id INTEGER PRIMARY KEY, party_id INTEGER NOT NULL, date TEXT, kind TEXT, ref TEXT, amount_paisa INTEGER NOT NULL, note TEXT)",
            "CREATE TABLE IF NOT EXISTS bills(id INTEGER PRIMARY KEY, bill_no INTEGER UNIQUE NOT NULL, date TEXT, type INTEGER, customer_name TEXT, party_id INTEGER, user_name TEXT, gross_paisa INTEGER, discount_paisa INTEGER, sales_tax_paisa INTEGER, total_paisa INTEGER, cash_paisa INTEGER, paid_paisa INTEGER, profit_paisa INTEGER, status TEXT DEFAULT 'Completed')",
            "CREATE INDEX IF NOT EXISTS ix_bills_date ON bills(date)",
            "CREATE TABLE IF NOT EXISTS bill_items(id INTEGER PRIMARY KEY, bill_id INTEGER NOT NULL, medicine_id INTEGER, name TEXT, pack TEXT, qty INTEGER, is_box INTEGER, pack_qty INTEGER, loose_qty INTEGER, free_qty INTEGER, units_per_pack INTEGER, units_sold INTEGER, rate_paisa INTEGER, discount_bp INTEGER, sales_tax_paisa INTEGER, amount_paisa INTEGER, cost_paisa INTEGER)",
            "CREATE TABLE IF NOT EXISTS bill_item_batches(id INTEGER PRIMARY KEY, bill_item_id INTEGER, batch_id INTEGER, qty_units INTEGER)",
            "CREATE TABLE IF NOT EXISTS drafts(id INTEGER PRIMARY KEY, updated TEXT, type INTEGER, customer_name TEXT, party_id INTEGER, discount_bp INTEGER)",
            "CREATE TABLE IF NOT EXISTS draft_items(id INTEGER PRIMARY KEY, draft_id INTEGER, medicine_id INTEGER, name TEXT, pack TEXT, qty INTEGER, is_box INTEGER, pack_qty INTEGER, loose_qty INTEGER, free_qty INTEGER, units_per_pack INTEGER, rate_paisa INTEGER, discount_bp INTEGER, sales_tax_paisa INTEGER, cost_paisa INTEGER)",
            "CREATE TABLE IF NOT EXISTS sales_returns(id INTEGER PRIMARY KEY, bill_id INTEGER, date TEXT, total_paisa INTEGER, reason TEXT)",
            "CREATE INDEX IF NOT EXISTS ix_bills_party ON bills(party_id, date)",
            "CREATE INDEX IF NOT EXISTS ix_bill_items_med ON bill_items(medicine_id, bill_id)",
            "CREATE TABLE IF NOT EXISTS credit_notes(id INTEGER PRIMARY KEY, party_id INTEGER, date TEXT, amount_paisa INTEGER, note TEXT, applied INTEGER DEFAULT 1)",
            // Stock movement history: kitna maal aya, kahan gaya —
            // har purchase/sale/return/opening/modify yahan likha
            // jata hai (FAISAL: sab detail chahiye).
            "CREATE TABLE IF NOT EXISTS stock_movements(id INTEGER PRIMARY KEY, medicine_id INTEGER NOT NULL, date TEXT, kind TEXT, ref TEXT, qty_in INTEGER NOT NULL DEFAULT 0, qty_out INTEGER NOT NULL DEFAULT 0, note TEXT)",
            "CREATE INDEX IF NOT EXISTS ix_mov_med ON stock_movements(medicine_id, date, id)"
            };
            foreach (var s in ddl) Exec(s);
            BackupBeforeMigration();
            MigratePackLoose("bill_items");
            // Bill-level discount % parchi ke liye save hota hai —
            // pehle sirf amount save hota tha, % ghayab ho jata tha
            // aur parchi par discount percentage nahi dikhta tha.
            {
                var bcols = new HashSet<string>();
                foreach (var r in Query("PRAGMA table_info(bills)")) bcols.Add(S(r, "name"));
                if (!bcols.Contains("bill_discount_bp"))
                    Exec("ALTER TABLE bills ADD COLUMN bill_discount_bp INTEGER DEFAULT 0");
                // Discount Rs mein tha ya % mein — modify par waisa
                // hi khule (warna total paisay bhar badal jata tha).
                if (!bcols.Contains("bill_discount_use_amount"))
                    Exec("ALTER TABLE bills ADD COLUMN bill_discount_use_amount INTEGER DEFAULT 0");
                if (!bcols.Contains("bill_discount_amount_paisa"))
                    Exec("ALTER TABLE bills ADD COLUMN bill_discount_amount_paisa INTEGER DEFAULT 0");
                // GST (FAISAL): bill par GST % + rakam alag save ho,
                // modify/reprint/report mein waisa hi aye.
                if (!bcols.Contains("gst_bp"))
                    Exec("ALTER TABLE bills ADD COLUMN gst_bp INTEGER DEFAULT 0");
                if (!bcols.Contains("gst_paisa"))
                    Exec("ALTER TABLE bills ADD COLUMN gst_paisa INTEGER DEFAULT 0");
                var dcols = new HashSet<string>();
                foreach (var r in Query("PRAGMA table_info(drafts)")) dcols.Add(S(r, "name"));
                if (dcols.Count > 0 && !dcols.Contains("discount_use_amount"))
                    Exec("ALTER TABLE drafts ADD COLUMN discount_use_amount INTEGER DEFAULT 0");
                if (dcols.Count > 0 && !dcols.Contains("discount_amount_paisa"))
                    Exec("ALTER TABLE drafts ADD COLUMN discount_amount_paisa INTEGER DEFAULT 0");
                if (dcols.Count > 0 && !dcols.Contains("gst_bp"))
                    Exec("ALTER TABLE drafts ADD COLUMN gst_bp INTEGER DEFAULT 0");
            }
            MigratePackLoose("draft_items");
            // Doosra discount % (FAISAL: 15% + 2% sath) har line par,
            // aur GST % per item (FAISAL: FREE ki tarah har row mein
            // apna GST khaana, jiska likhna hai likho).
            foreach (var tbl in new[] { "bill_items", "draft_items", "purchase_items" })
            {
                var cc = new HashSet<string>();
                foreach (var r in Query("PRAGMA table_info(" + tbl + ")")) cc.Add(S(r, "name"));
                if (cc.Count > 0 && !cc.Contains("discount_bp2"))
                    Exec("ALTER TABLE " + tbl + " ADD COLUMN discount_bp2 INTEGER DEFAULT 0");
                if (cc.Count > 0 && !cc.Contains("gst_bp"))
                    Exec("ALTER TABLE " + tbl + " ADD COLUMN gst_bp INTEGER DEFAULT 0");
            }
            // Medicine par default Discount % + GST % (FAISAL
            // 23:19) — purani DB mein khaane khud jud jayen,
            // purani dawaiyon par 0 (koi default nahi).
            {
                var mcols = new HashSet<string>();
                foreach (var r in Query("PRAGMA table_info(medicines)")) mcols.Add(S(r, "name"));
                if (mcols.Count > 0 && !mcols.Contains("discount_bp"))
                    Exec("ALTER TABLE medicines ADD COLUMN discount_bp INTEGER DEFAULT 0");
                if (mcols.Count > 0 && !mcols.Contains("discount_bp2"))
                    Exec("ALTER TABLE medicines ADD COLUMN discount_bp2 INTEGER DEFAULT 0");
                if (mcols.Count > 0 && !mcols.Contains("gst_bp"))
                    Exec("ALTER TABLE medicines ADD COLUMN gst_bp INTEGER DEFAULT 0");
            }
            MigratePurchases();
            Exec("CREATE INDEX IF NOT EXISTS ix_purchase_batch ON purchase_items(batch_id)");
            Exec("CREATE INDEX IF NOT EXISTS ix_purchase_med ON purchase_items(medicine_id, purchase_id)");
            Exec("CREATE INDEX IF NOT EXISTS ix_purchase_supplier_day ON purchases(supplier_id,date)");
            BackfillStockMovements();
            if (Scalar("SELECT value FROM settings WHERE key='admin_pass_hash'") == null)
            {
                SetAdminPassword("admin123");
                // Pharmacy name optional hai (FAISAL): fresh install par khaali,
                // setup_done flag batata hai ke pehli setup ho chuki hai ya nahi.
                Exec("INSERT OR IGNORE INTO settings(key,value) VALUES('pharmacy_name',''),('pharmacy_setup_done','0'),('next_bill_no','1'),('seeded','0')");
            }
        }

        // QTY-P/QTY-L migration: purani rows mein sirf qty/is_box tha aur
        // rate DONO modes mein pack rate tha (walk-in retail pack rate,
        // wholesale trade pack rate) — qty asal mein pack count tha.
        // Is liye purani qty ko pack_qty mein rakha jata hai taake purane
        // bills ki reprint amount bilkul waisi hi rahe (loose man-ne se
        // amount units-per-pack guna kam ho jati). Nayi rows dono
        // columns bharti hain.
        // Migration se pehle data file ki safety copy — agar beech mein
        // kuch ghalat ho jaye to purana data wapis mil sakta hai. Sirf
        // tab banti hai jab asal mein column judna ho (roz nahi).
        private void BackupBeforeMigration()
        {
            try
            {
                bool needed = false;
                foreach (var table in new[] { "bill_items", "draft_items" })
                {
                    var cols = new HashSet<string>();
                    foreach (var r in Query("PRAGMA table_info(" + table + ")")) cols.Add(S(r, "name"));
                    if (cols.Count > 0 && (!cols.Contains("pack_qty") ||
                        !cols.Contains("free_loose") || !cols.Contains("loose_qty") || !cols.Contains("free_qty")))
                        needed = true;
                }
                if (!needed || string.IsNullOrEmpty(Path) || !File.Exists(Path)) return;
                FlushBackup();
                string bak = Path + ".pre-migration-" +
                    DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".bak";
                File.Copy(Path, bak, false);
            }
            catch (Exception ex) { throw new IOException("Pre-migration backup failed.", ex); }
        }

        private void MigratePackLoose(string table)
        {
            var cols = new HashSet<string>();
            foreach (var r in Query("PRAGMA table_info(" + table + ")")) cols.Add(S(r, "name"));
            if (!cols.Contains("pack_qty")) Exec("ALTER TABLE " + table + " ADD COLUMN pack_qty INTEGER");
            if (!cols.Contains("loose_qty")) Exec("ALTER TABLE " + table + " ADD COLUMN loose_qty INTEGER");
            // Free (bonus pack) column — purani rows mein free nahi tha, 0.
            if (!cols.Contains("free_loose")) Exec("ALTER TABLE " + table + " ADD COLUMN free_loose INTEGER NOT NULL DEFAULT 0");
            if (!cols.Contains("free_qty")) Exec("ALTER TABLE " + table + " ADD COLUMN free_qty INTEGER");
            Exec("UPDATE " + table + " SET pack_qty=qty, loose_qty=0 WHERE pack_qty IS NULL");
            Exec("UPDATE " + table + " SET free_qty=0 WHERE free_qty IS NULL");
        }
        private static void ReadPackLoose(Dictionary<string, object> i, BillLine line)
        {
            if (i.ContainsKey("pack_qty") && i["pack_qty"] != null)
            {
                line.PackQty = (int)L(i, "pack_qty");
                line.LooseQty = (int)L(i, "loose_qty");
                line.FreeLooseQty = (int)L(i, "free_loose");
                line.FreeQty = i.ContainsKey("free_qty") && i["free_qty"] != null
                    ? (int)L(i, "free_qty") : 0;
            }
            else line.PackQty = (int)L(i, "qty"); // migration se pehle ki row
        }

        // Purchase free/discount migration (FAISAL): har item par
        // FREE (bonus) + discount %, poori purchase par discount %.
        // Purani rows: qty_units/cost_paisa hi tha — wo loose qty aur
        // per-unit cost ban jata hai, free/discount 0.
        private void MigratePurchases()
        {
            var pcols = new HashSet<string>();
            foreach (var r in Query("PRAGMA table_info(purchases)")) pcols.Add(S(r, "name"));
            if (!pcols.Contains("gross_paisa")) Exec("ALTER TABLE purchases ADD COLUMN gross_paisa INTEGER");
            if (!pcols.Contains("discount_paisa")) Exec("ALTER TABLE purchases ADD COLUMN discount_paisa INTEGER DEFAULT 0");
            if (!pcols.Contains("discount_bp")) Exec("ALTER TABLE purchases ADD COLUMN discount_bp INTEGER DEFAULT 0");
            // GST (FAISAL): purchase par GST % + rakam.
            if (!pcols.Contains("gst_bp")) Exec("ALTER TABLE purchases ADD COLUMN gst_bp INTEGER DEFAULT 0");
            if (!pcols.Contains("gst_paisa")) Exec("ALTER TABLE purchases ADD COLUMN gst_paisa INTEGER DEFAULT 0");
            Exec("UPDATE purchases SET gross_paisa=total_paisa WHERE gross_paisa IS NULL");

            var icols = new HashSet<string>();
            foreach (var r in Query("PRAGMA table_info(purchase_items)")) icols.Add(S(r, "name"));
            string[] add = { "name TEXT", "pack TEXT", "qty INTEGER", "is_box INTEGER",
                "free_qty INTEGER", "free_loose INTEGER NOT NULL DEFAULT 0", "extra_loose INTEGER NOT NULL DEFAULT 0", "units_per_pack INTEGER", "discount_bp INTEGER", "product_code TEXT",
                "rate_paisa INTEGER", "amount_paisa INTEGER", "batch_id INTEGER" };
            foreach (var a in add)
            {
                string col = a.Split(' ')[0];
                if (!icols.Contains(col))
                    Exec("ALTER TABLE purchase_items ADD COLUMN " + a);
            }
            Exec("UPDATE purchase_items SET qty=qty_units, is_box=0, free_qty=0, " +
                 "units_per_pack=1, discount_bp=0, rate_paisa=cost_paisa, " +
                 "amount_paisa=qty_units*cost_paisa WHERE qty IS NULL");
        }

        // ---------- Stock movements ----------
        private void LogMovement(long medicineId, string kind, string refText,
            int qtyIn, int qtyOut, string note)
        {
            if (medicineId == 0 || (qtyIn == 0 && qtyOut == 0)) return;
            Exec("INSERT INTO stock_movements(medicine_id,date,kind,ref,qty_in,qty_out,note) " +
                 "VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                medicineId, Iso(DateTime.Now), kind, refText, qtyIn, qtyOut, note);
        }

        // Purana data (movement table se pehle ka): purchases, bills
        // aur returns se history bana lo, aur jo stock phir bhi
        // samajh na aye (opening stock) wo pehli entry ban jaye —
        // taake har dawai ka balance aaj ke asal stock par khatam ho.
        private void BackfillStockMovements()
        {
            try
            {
                if (Convert.ToInt64(Scalar("SELECT COUNT(*) FROM stock_movements")) > 0) return;
                bool anyHistory = Convert.ToInt64(Scalar(
                    "SELECT (SELECT COUNT(*) FROM purchases)+(SELECT COUNT(*) FROM bills)")) > 0;
                if (!anyHistory) return;
                using (var tx = _conn.BeginTransaction())
                {
                    Exec("INSERT INTO stock_movements(medicine_id,date,kind,ref,qty_in,qty_out,note) " +
                         "SELECT i.medicine_id, p.date, 'Purchase', 'Purchase #'||p.id, " +
                         "i.qty_units + i.free_loose + COALESCE(i.free_qty,0) * (CASE WHEN COALESCE(i.is_box,0)=1 " +
                         "THEN COALESCE(i.units_per_pack,1) ELSE 1 END), 0, '' " +
                         "FROM purchase_items i JOIN purchases p ON p.id=i.purchase_id " +
                         "WHERE i.medicine_id IS NOT NULL");
                    Exec("INSERT INTO stock_movements(medicine_id,date,kind,ref,qty_in,qty_out,note) " +
                         "SELECT i.medicine_id, b.date, 'Sale', 'Bill #'||b.bill_no, 0, " +
                         "COALESCE(i.pack_qty,0)*COALESCE(i.units_per_pack,1)+COALESCE(i.loose_qty,0)" +
                         "+i.free_loose+COALESCE(i.free_qty,0)*COALESCE(i.units_per_pack,1), " +
                         "COALESCE(b.customer_name,'') " +
                         "FROM bill_items i JOIN bills b ON b.id=i.bill_id " +
                         "WHERE i.medicine_id IS NOT NULL");
                    Exec("INSERT INTO stock_movements(medicine_id,date,kind,ref,qty_in,qty_out,note) " +
                         "SELECT i.medicine_id, r.date, 'Return', 'Bill #'||b.bill_no, " +
                         "COALESCE(i.pack_qty,0)*COALESCE(i.units_per_pack,1)+COALESCE(i.loose_qty,0)" +
                         "+i.free_loose+COALESCE(i.free_qty,0)*COALESCE(i.units_per_pack,1), 0, " +
                         "COALESCE(r.reason,'') " +
                         "FROM sales_returns r JOIN bills b ON b.id=r.bill_id " +
                         "JOIN bill_items i ON i.bill_id=b.id WHERE i.medicine_id IS NOT NULL");
                    // Opening residual: aaj ka stock - history ka net.
                    foreach (var r in Query(
                        "SELECT m.id AS med_id, " +
                        "COALESCE((SELECT SUM(qty_units) FROM batches b WHERE b.medicine_id=m.id),0) AS stock, " +
                        "COALESCE((SELECT SUM(qty_in-qty_out) FROM stock_movements mv WHERE mv.medicine_id=m.id),0) AS net, " +
                        "(SELECT MIN(created) FROM batches b WHERE b.medicine_id=m.id) AS first_batch, " +
                        "(SELECT MIN(date) FROM stock_movements mv WHERE mv.medicine_id=m.id) AS first_mov " +
                        "FROM medicines m WHERE EXISTS (SELECT 1 FROM batches b WHERE b.medicine_id=m.id) " +
                        "OR EXISTS (SELECT 1 FROM stock_movements mv WHERE mv.medicine_id=m.id)"))
                    {
                        long residual = L(r, "stock") - L(r, "net");
                        if (residual == 0) continue;
                        string when = S(r, "first_batch") ?? S(r, "first_mov") ?? Iso(DateTime.Now);
                        // Opening hamesha pehli movement se pehle dikhe.
                        DateTime d;
                        if (DateTime.TryParse(when, CultureInfo.InvariantCulture,
                                DateTimeStyles.None, out d))
                            when = Iso(d.AddMinutes(-1));
                        Exec("INSERT INTO stock_movements(medicine_id,date,kind,ref,qty_in,qty_out,note) " +
                             "VALUES(@p0,@p1,'Opening','',@p2,@p3,'Purana / opening stock')",
                            L(r, "med_id"), when,
                            residual > 0 ? residual : 0,
                            residual < 0 ? -residual : 0);
                    }
                    tx.Commit();
                }
            }
            catch { /* history na bane to software na ruke */ }
        }

        // Ek dawai ki poori stock history, running balance ke sath.
        public List<StockMovement> StockHistory(long medicineId, int limit)
        {
            var list = new List<StockMovement>();
            int balance = 0;
            foreach (var r in Query(
                "SELECT * FROM stock_movements WHERE medicine_id=@p0 ORDER BY date, id",
                medicineId))
            {
                int qin = (int)L(r, "qty_in"), qout = (int)L(r, "qty_out");
                balance += qin - qout;
                list.Add(new StockMovement
                {
                    Id = L(r, "id"), MedicineId = medicineId,
                    Date = Dt(r, "date") ?? DateTime.Now,
                    Kind = S(r, "kind"), Ref = S(r, "ref"),
                    QtyIn = qin, QtyOut = qout, Balance = balance,
                    Note = S(r, "note")
                });
            }
            if (limit > 0 && list.Count > limit)
                list.RemoveRange(0, list.Count - limit);
            return list;
        }

        // ---------- Settings / auth ----------
        public string GetSetting(string k, string def)
        { var v = Scalar("SELECT value FROM settings WHERE key=@p0", k); return v == null ? def : Convert.ToString(v); }
        public void SetSetting(string k, string v)
        { Exec("INSERT INTO settings(key,value) VALUES(@p0,@p1) ON CONFLICT(key) DO UPDATE SET value=@p1", k, v); }

        private static string Hash(string password, string salt)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(salt + "|" + password));
                var sb = new StringBuilder(); foreach (var b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
        private static string NewSalt()
        {
            var buf = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(buf);
            return Convert.ToBase64String(buf);
        }
        public void SetAdminPassword(string password)
        {
            var salt = NewSalt();
            SetSetting("admin_pass_salt", salt); SetSetting("admin_pass_hash", Hash(password, salt));
        }
        public bool CheckAdminPassword(string password)
        {
            if (string.IsNullOrEmpty(password)) return false;
            return Hash(password, GetSetting("admin_pass_salt", "")) == GetSetting("admin_pass_hash", "");
        }
        public List<UserAccount> ListUsers()
        {
            var list = new List<UserAccount>();
            foreach (var r in Query("SELECT id,name,role,pass_hash FROM users ORDER BY name"))
                list.Add(new UserAccount { Id = L(r, "id"), Name = S(r, "name"), Role = (Role)L(r, "role"), HasPassword = S(r, "pass_hash") != null });
            return list;
        }
        public long SaveUser(long id, string name, string passwordOrNull)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("User ka naam likhen.");
            if (id == 0)
            {
                string salt = passwordOrNull == null ? null : NewSalt();
                Exec("INSERT INTO users(name,role,pass_hash,pass_salt) VALUES(@p0,0,@p1,@p2)",
                    name.Trim(), passwordOrNull == null ? null : Hash(passwordOrNull, salt), salt);
                return LastId();
            }
            Exec("UPDATE users SET name=@p0 WHERE id=@p1", name.Trim(), id);
            if (passwordOrNull != null)
            {
                var salt = NewSalt();
                Exec("UPDATE users SET pass_hash=@p0, pass_salt=@p1 WHERE id=@p2",
                    passwordOrNull.Length == 0 ? null : Hash(passwordOrNull, salt), passwordOrNull.Length == 0 ? null : salt, id);
            }
            return id;
        }
        public void DeleteUser(long id) { Exec("DELETE FROM users WHERE id=@p0", id); }
        public bool CheckUserPassword(long id, string password)
        {
            var rows = Query("SELECT pass_hash,pass_salt FROM users WHERE id=@p0", id);
            if (rows.Count == 0) return false;
            var h = S(rows[0], "pass_hash"); if (h == null) return true;
            return Hash(password ?? "", S(rows[0], "pass_salt") ?? "") == h;
        }

        // ---------- Medicines ----------
        private Medicine MapMedicine(Dictionary<string, object> r)
        {
            return new Medicine
            {
                Id = L(r, "id"), Code = S(r, "code"), Name = S(r, "name"), Generic = S(r, "generic"),
                GenericCode = S(r, "generic_code"), Company = S(r, "company"), CompanyCode = S(r, "company_code"),
                Pack = S(r, "pack"), UnitsPerPack = Math.Max(1, (int)L(r, "units_per_pack")),
                RetailRate = M(r, "retail_paisa"), WholesaleRate = M(r, "wholesale_paisa"), CostRate = M(r, "cost_paisa"),
                Barcode = S(r, "barcode"), LowStockThreshold = (int)L(r, "low_stock"),
                SalesTaxPerUnit = M(r, "sales_tax_paisa"), ItemGroup = S(r, "item_group"),
                DiscountPct = r.ContainsKey("discount_bp") && r["discount_bp"] != null ? L(r, "discount_bp") / 100m : 0m,
                DiscountPct2 = r.ContainsKey("discount_bp2") && r["discount_bp2"] != null ? L(r, "discount_bp2") / 100m : 0m,
                GstPct = r.ContainsKey("gst_bp") && r["gst_bp"] != null ? L(r, "gst_bp") / 100m : 0m,
                StockUnits = (int)L(r, "stock"), HasBatch = L(r, "has_batch") != 0,
                NearestExpiry = Dt(r, "nearest_expiry")
            };
        }
        private const string MedSelect =
            "SELECT m.*, COALESCE((SELECT SUM(qty_units) FROM batches b WHERE b.medicine_id=m.id),0) AS stock," +
            " (SELECT MIN(expiry) FROM batches b WHERE b.medicine_id=m.id AND b.qty_units>0 AND b.expiry IS NOT NULL) AS nearest_expiry," +
            " EXISTS (SELECT 1 FROM batches b WHERE b.medicine_id=m.id) AS has_batch FROM medicines m ";

        // 23k medicines par har keystroke par LIKE '%q%' poori table scan
        // karta tha (~8-13ms seed par, purane PC par is se zyada). Ab
        // naam/generic/barcode/code ka halka sa index memory mein rehta
        // hai (pehli search par banta hai), search wahin hoti hai aur
        // sirf chuni hui rows DB se stock samet ati hain. Medicine
        // save/delete/import par index khud refresh ho jata hai.
        private class SearchEntry
        {
            public long Id; public string NameLower; public string GenericLower;
            public string Barcode; public string Code;
        }
        private List<SearchEntry> _searchIndex;
        private readonly object _searchLock = new object();

        private List<SearchEntry> SearchIndex()
        {
            lock (_searchLock)
            {
                if (_searchIndex != null) return _searchIndex;
                var list = new List<SearchEntry>();
                // Raw reader: 23k rows dictionary bana kar load karna sust tha.
                using (var c = Cmd(
                    "SELECT id,name_lower,generic_lower,barcode,code FROM medicines " +
                    "ORDER BY name_lower"))
                using (var r = c.ExecuteReader())
                    while (r.Read())
                        list.Add(new SearchEntry
                        {
                            Id = r.GetInt64(0),
                            NameLower = r.IsDBNull(1) ? "" : r.GetString(1),
                            GenericLower = r.IsDBNull(2) ? "" : r.GetString(2),
                            Barcode = r.IsDBNull(3) ? null : r.GetString(3),
                            Code = r.IsDBNull(4) ? null : r.GetString(4)
                        });
                _searchIndex = list;
                return list;
            }
        }
        private void InvalidateSearchIndex()
        {
            lock (_searchLock) { _searchIndex = null; }
        }

        // Startup par index pehle se bana len taake pehli search bhi foran ho.
        public void WarmSearchIndex() { SearchIndex(); }

        public List<Medicine> SearchMedicines(string query, int limit)
        {
            query = (query ?? "").Trim().ToLowerInvariant();
            // Index naam ki tartib mein hai; har rank ki bucket usi
            // tartib mein bharti hai — bara sort kabhi nahi hota, aur
            // naam-prefix wale limit bhar jayen to scan wahin ruk jata hai.
            var buckets = new[] { new List<long>(), new List<long>(), new List<long>() };
            foreach (var e in SearchIndex())
            {
                int rank;
                if (query.Length == 0 || e.NameLower.StartsWith(query, StringComparison.Ordinal))
                    rank = 0;
                else if (e.GenericLower.StartsWith(query, StringComparison.Ordinal)) rank = 1;
                else if (e.NameLower.Contains(query) || e.GenericLower.Contains(query) ||
                         e.Barcode == query || e.Code == query) rank = 2;
                else continue;
                if (buckets[rank].Count < limit) buckets[rank].Add(e.Id);
                if (buckets[0].Count >= limit) break;
            }
            var ids = new List<long>();
            foreach (var bucket in buckets)
                foreach (var id in bucket)
                {
                    if (ids.Count >= limit) break;
                    ids.Add(id);
                }
            return MedicinesByIds(ids);
        }

        // Chuni hui ids ki poori rows (stock/expiry samet), usi tartib mein.
        private List<Medicine> MedicinesByIds(List<long> ids)
        {
            var list = new List<Medicine>();
            if (ids.Count == 0) return list;
            var marks = new List<string>();
            var args = new List<object>();
            for (int i = 0; i < ids.Count; i++) { marks.Add("@p" + i); args.Add(ids[i]); }
            var byId = new Dictionary<long, Medicine>();
            foreach (var r in Query(MedSelect + "WHERE m.id IN (" +
                     string.Join(",", marks.ToArray()) + ")", args.ToArray()))
            {
                var m = MapMedicine(r);
                byId[m.Id] = m;
            }
            foreach (var id in ids)
            {
                Medicine m;
                if (byId.TryGetValue(id, out m)) list.Add(m);
            }
            return list;
        }
        public Medicine GetByBarcode(string barcode)
        {
            var rows = Query(MedSelect + "WHERE m.barcode=@p0 OR m.code=@p0 LIMIT 1", (barcode ?? "").Trim());
            return rows.Count == 0 ? null : MapMedicine(rows[0]);
        }
        public Medicine GetMedicine(long id)
        {
            var rows = Query(MedSelect + "WHERE m.id=@p0", id);
            return rows.Count == 0 ? null : MapMedicine(rows[0]);
        }
        public long CountMedicines() { return Convert.ToInt64(Scalar("SELECT COUNT(*) FROM medicines")); }

        public long SaveMedicine(Medicine m)
        {
            if (string.IsNullOrWhiteSpace(m.Name)) throw new ArgumentException("Medicine ka naam likhen.");
            if (m.DiscountPct < 0m || m.DiscountPct > 100m || m.DiscountPct2 < 0m || m.DiscountPct2 > 100m)
                throw new ArgumentException("Discount % 0 se 100% ke andar likhen.");
            if (m.GstPct < 0m || m.GstPct > 100m)
                throw new ArgumentException("GST % 0 se 100% ke andar likhen.");
            object[] a = {
                string.IsNullOrWhiteSpace(m.Code) ? null : m.Code.Trim(), m.Name.Trim(), m.Name.Trim().ToLowerInvariant(),
                m.Generic, (m.Generic ?? "").ToLowerInvariant(), m.GenericCode, m.Company, m.CompanyCode, m.Pack,
                Math.Max(1, m.UnitsPerPack), Money.ToPaisa(m.RetailRate), Money.ToPaisa(m.WholesaleRate),
                Money.ToPaisa(m.CostRate), string.IsNullOrWhiteSpace(m.Barcode) ? null : m.Barcode.Trim(),
                m.LowStockThreshold, Money.ToPaisa(m.SalesTaxPerUnit), m.ItemGroup,
                (long)Math.Round(m.DiscountPct * 100m, 0, MidpointRounding.AwayFromZero),
                (long)Math.Round(m.DiscountPct2 * 100m, 0, MidpointRounding.AwayFromZero),
                (long)Math.Round(m.GstPct * 100m, 0, MidpointRounding.AwayFromZero) };
            InvalidateSearchIndex();
            if (m.Id == 0)
            {
                Exec("INSERT INTO medicines(code,name,name_lower,generic,generic_lower,generic_code,company,company_code,pack,units_per_pack,retail_paisa,wholesale_paisa,cost_paisa,barcode,low_stock,sales_tax_paisa,item_group,discount_bp,discount_bp2,gst_bp) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16,@p17,@p18,@p19)", a);
                return LastId();
            }
            var args = new List<object>(a); args.Add(m.Id);
            InvalidateSearchIndex();
            Exec("UPDATE medicines SET code=@p0,name=@p1,name_lower=@p2,generic=@p3,generic_lower=@p4,generic_code=@p5,company=@p6,company_code=@p7,pack=@p8,units_per_pack=@p9,retail_paisa=@p10,wholesale_paisa=@p11,cost_paisa=@p12,barcode=@p13,low_stock=@p14,sales_tax_paisa=@p15,item_group=@p16,discount_bp=@p17,discount_bp2=@p18,gst_bp=@p19 WHERE id=@p20", args.ToArray());
            return m.Id;
        }
        public void DeleteMedicine(long id)
        {
            // Bill/purchase history wali dawai delete ho to purane
            // bill modify/return par stock wapis nahi ata aur khata
            // history toot jati hai — supplier/party ki tarah roko.
            long history = Convert.ToInt64(Scalar(
                "SELECT (SELECT COUNT(*) FROM bill_items WHERE medicine_id=@p0)+" +
                "(SELECT COUNT(*) FROM purchase_items WHERE medicine_id=@p0)+" +
                "(SELECT COUNT(*) FROM draft_items WHERE medicine_id=@p0)", id));
            if (history > 0)
                throw new InvalidOperationException(
                    "Is dawai ki bill/purchase history hai, delete nahi ho sakti. Purane bill aur khata mehfooz rahega.");
            InvalidateSearchIndex();
            Exec("DELETE FROM batches WHERE medicine_id=@p0", id);
            Exec("DELETE FROM stock_movements WHERE medicine_id=@p0", id);
            Exec("DELETE FROM medicines WHERE id=@p0", id);
        }

        // Bulk import (Excel/CSV rows already mapped to Medicine). Identity: code, else barcode, else name.
        public ImportResult ImportMedicines(IList<Medicine> meds, Action<int, int> progress)
        {
            var res = new ImportResult();
            using (var tx = _conn.BeginTransaction())
            {
                var existing = new Dictionary<string, long>();
                var existingDefaults = new Dictionary<long, decimal[]>();
                foreach (var r in Query("SELECT id,code,barcode,name_lower,discount_bp,discount_bp2,gst_bp FROM medicines"))
                {
                    existingDefaults[L(r, "id")] = new[]
                    {
                        (r["discount_bp"] != null ? L(r, "discount_bp") : 0) / 100m,
                        (r["discount_bp2"] != null ? L(r, "discount_bp2") : 0) / 100m,
                        (r["gst_bp"] != null ? L(r, "gst_bp") : 0) / 100m
                    };
                    if (S(r, "code") != null) existing["c:" + S(r, "code")] = L(r, "id");
                    if (S(r, "barcode") != null && !existing.ContainsKey("b:" + S(r, "barcode"))) existing["b:" + S(r, "barcode")] = L(r, "id");
                    if (!existing.ContainsKey("n:" + S(r, "name_lower"))) existing["n:" + S(r, "name_lower")] = L(r, "id");
                }
                int i = 0;
                foreach (var m in meds)
                {
                    i++;
                    if (progress != null && (i % 500 == 0 || i == meds.Count)) progress(i, meds.Count);
                    if (string.IsNullOrWhiteSpace(m.Name)) { res.SkippedCount++; continue; }
                    long id = 0;
                    if (!string.IsNullOrWhiteSpace(m.Code)) existing.TryGetValue("c:" + m.Code.Trim(), out id);
                    if (id == 0 && !string.IsNullOrWhiteSpace(m.Barcode)) existing.TryGetValue("b:" + m.Barcode.Trim(), out id);
                    if (id == 0) existing.TryGetValue("n:" + m.Name.Trim().ToLowerInvariant(), out id);
                    m.Id = id;
                    // File mein discount/GST na ho (0) to dawai par
                    // pehle se set default na ude (rates wali
                    // import se set kiye hue default mehfooz rahen).
                    decimal[] defs;
                    if (id > 0 && existingDefaults.TryGetValue(id, out defs))
                    {
                        if (m.DiscountPct == 0m) m.DiscountPct = defs[0];
                        if (m.DiscountPct2 == 0m) m.DiscountPct2 = defs[1];
                        if (m.GstPct == 0m) m.GstPct = defs[2];
                    }
                    long saved = SaveMedicine(m);
                    if (id == 0)
                    {
                        res.NewCount++;
                        if (!string.IsNullOrWhiteSpace(m.Code)) existing["c:" + m.Code.Trim()] = saved;
                        existing["n:" + m.Name.Trim().ToLowerInvariant()] = saved;
                    }
                    else res.UpdatedCount++;
                }
                tx.Commit();
            }
            return res;
        }
        public ImportResult PreviewImport(IList<Medicine> meds)
        {
            var res = new ImportResult();
            var codes = new HashSet<string>(); var names = new HashSet<string>();
            foreach (var r in Query("SELECT code,name_lower FROM medicines"))
            { if (S(r, "code") != null) codes.Add(S(r, "code")); names.Add(S(r, "name_lower")); }
            // File ke andar hi duplicate rows: aakhri row jeet-ti hai,
            // pehle wali gin-ti mein na ayen warna preview jhoota lagega.
            var seenInFile = new HashSet<string>();
            foreach (var m in meds)
            {
                if (string.IsNullOrWhiteSpace(m.Name)) { res.SkippedCount++; continue; }
                string key = !string.IsNullOrWhiteSpace(m.Code)
                    ? "c:" + m.Code.Trim()
                    : "n:" + m.Name.Trim().ToLowerInvariant();
                if (!seenInFile.Add(key))
                {
                    res.DuplicateCount++;
                    if (res.Problems.Count < 20)
                        res.Problems.Add("Duplicate row (file mein do dafa): " + m.Name.Trim());
                    continue;
                }
                bool exists = (!string.IsNullOrWhiteSpace(m.Code) && codes.Contains(m.Code.Trim()))
                              || names.Contains(m.Name.Trim().ToLowerInvariant());
                if (exists) res.UpdatedCount++; else res.NewCount++;
            }
            return res;
        }

        // ---------- Stock / batches ----------
        // Stock chadhana + movement history. Batch id wapis milta
        // hai taake purchase modify par wahi batch adjust ho sake.
        public long AddStock(long medicineId, int qtyUnits, string batchNo, DateTime? expiry,
            decimal costPerUnit, string kind = "Stock Add", string refText = "", string note = "")
        {
            if (qtyUnits == 0) return 0;
            Exec("INSERT INTO batches(medicine_id,batch_no,expiry,qty_units,cost_paisa,created) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",
                medicineId, batchNo, expiry.HasValue ? IsoD(expiry.Value) : null, qtyUnits, Money.ToPaisa(costPerUnit), Iso(DateTime.Now));
            long batchId = LastId();
            LogMovement(medicineId, kind, refText, qtyUnits > 0 ? qtyUnits : 0,
                qtyUnits < 0 ? -qtyUnits : 0, note);
            return batchId;
        }
        public int StockOf(long medicineId)
        { return (int)Convert.ToInt64(Scalar("SELECT COALESCE(SUM(qty_units),0) FROM batches WHERE medicine_id=@p0", medicineId)); }
        // FEFO: earliest expiry first, no-expiry last. Returns allocations (batchId, qty).
        public List<KeyValuePair<long, int>> DeductFefo(long medicineId, int qtyUnits, DbTransaction tx)
        {
            var alloc = new List<KeyValuePair<long, int>>();
            int remaining = qtyUnits;
            foreach (var r in Query("SELECT id,qty_units FROM batches WHERE medicine_id=@p0 AND qty_units>0 ORDER BY (expiry IS NULL), expiry, id", medicineId))
            {
                if (remaining <= 0) break;
                int take = Math.Min(remaining, (int)L(r, "qty_units"));
                Exec("UPDATE batches SET qty_units=qty_units-@p0 WHERE id=@p1", take, L(r, "id"));
                alloc.Add(new KeyValuePair<long, int>(L(r, "id"), take));
                remaining -= take;
            }
            if (remaining > 0)
            {
                // Allow negative via adjustment batch so billing never hard-blocks; stock shows negative = data to fix.
                Exec("INSERT INTO batches(medicine_id,batch_no,expiry,qty_units,cost_paisa,created) VALUES(@p0,'SHORT',NULL,@p1,0,@p2)",
                    medicineId, -remaining, Iso(DateTime.Now));
                alloc.Add(new KeyValuePair<long, int>(LastId(), remaining));
            }
            return alloc;
        }
        public List<Medicine> LowStock()
        {
            var list = new List<Medicine>();
            // Only medicines that have actually been stocked (a batch exists) can be
            // "low" — the 23k seed medicines with no stock yet must not flood this.
            foreach (var r in Query(MedSelect + "WHERE m.low_stock > 0 AND EXISTS (SELECT 1 FROM batches b WHERE b.medicine_id=m.id) AND (SELECT COALESCE(SUM(qty_units),0) FROM batches b WHERE b.medicine_id=m.id) <= m.low_stock ORDER BY stock, m.name_lower LIMIT 500"))
                list.Add(MapMedicine(r));
            return list;
        }
        // Billing chips ke liye sirf gin-ti — poori list load nahi hoti.
        public int ExpirySoonCount(int withinDays)
        {
            return (int)Convert.ToInt64(Scalar(
                "SELECT COUNT(*) FROM batches WHERE qty_units>0 AND expiry IS NOT NULL " +
                "AND expiry>=@p0 AND expiry<=@p1",
                IsoD(DateTime.Today), IsoD(DateTime.Today.AddDays(withinDays))));
        }
        public int LowStockCount()
        {
            return (int)Convert.ToInt64(Scalar(
                "SELECT COUNT(*) FROM medicines m WHERE m.low_stock>0 " +
                "AND EXISTS (SELECT 1 FROM batches b WHERE b.medicine_id=m.id) " +
                "AND (SELECT COALESCE(SUM(qty_units),0) FROM batches b WHERE b.medicine_id=m.id) <= m.low_stock"));
        }
        public List<BatchInfo> ExpiryList(int withinDays, bool expiredOnly)
        {
            var list = new List<BatchInfo>();
            string limit = IsoD(DateTime.Today.AddDays(withinDays));
            string today = IsoD(DateTime.Today);
            var rows = expiredOnly
                ? Query("SELECT b.*, m.name AS med_name FROM batches b JOIN medicines m ON m.id=b.medicine_id WHERE b.qty_units>0 AND b.expiry IS NOT NULL AND b.expiry<@p0 ORDER BY b.expiry LIMIT 1000", today)
                : Query("SELECT b.*, m.name AS med_name FROM batches b JOIN medicines m ON m.id=b.medicine_id WHERE b.qty_units>0 AND b.expiry IS NOT NULL AND b.expiry>=@p0 AND b.expiry<=@p1 ORDER BY b.expiry LIMIT 1000", today, limit);
            foreach (var r in rows)
                list.Add(new BatchInfo { Id = L(r, "id"), MedicineId = L(r, "medicine_id"), MedicineName = S(r, "med_name"), BatchNo = S(r, "batch_no"), Expiry = Dt(r, "expiry"), QtyUnits = (int)L(r, "qty_units"), CostRate = M(r, "cost_paisa") });
            return list;
        }
        public List<BatchInfo> BatchesOf(long medicineId)
        {
            var list = new List<BatchInfo>();
            foreach (var r in Query("SELECT b.*, m.name AS med_name FROM batches b JOIN medicines m ON m.id=b.medicine_id WHERE b.medicine_id=@p0 ORDER BY (b.expiry IS NULL), b.expiry", medicineId))
                list.Add(new BatchInfo { Id = L(r, "id"), MedicineId = medicineId, MedicineName = S(r, "med_name"), BatchNo = S(r, "batch_no"), Expiry = Dt(r, "expiry"), QtyUnits = (int)L(r, "qty_units"), CostRate = M(r, "cost_paisa") });
            return list;
        }

        // Merged "Medicines & Stock" screen ke filter chips ke liye
        // medicine-level lists (batch-level ExpiryList billing/reports
        // ke liye waisa hi rehta hai).
        public List<Medicine> ExpirySoonMedicines(int withinDays)
        {
            var list = new List<Medicine>();
            foreach (var r in Query(MedSelect +
                "WHERE EXISTS (SELECT 1 FROM batches b WHERE b.medicine_id=m.id AND b.qty_units>0 " +
                "AND b.expiry IS NOT NULL AND b.expiry>=@p0 AND b.expiry<=@p1) " +
                "ORDER BY nearest_expiry, m.name_lower LIMIT 500",
                IsoD(DateTime.Today), IsoD(DateTime.Today.AddDays(withinDays))))
                list.Add(MapMedicine(r));
            return list;
        }
        public List<Medicine> ExpiredMedicines()
        {
            var list = new List<Medicine>();
            foreach (var r in Query(MedSelect +
                "WHERE EXISTS (SELECT 1 FROM batches b WHERE b.medicine_id=m.id AND b.qty_units>0 " +
                "AND b.expiry IS NOT NULL AND b.expiry<@p0) " +
                "ORDER BY nearest_expiry, m.name_lower LIMIT 500",
                IsoD(DateTime.Today)))
                list.Add(MapMedicine(r));
            return list;
        }
        // Stock record hi nahi (seed ki 23k dawaiyan) ya stock khatam.
        // Search text ho to naam/formula se chhant kar — poori list
        // kabhi nahi ati, limit lagti hai.
        public List<Medicine> NoStockMedicines(string query, int limit)
        {
            query = (query ?? "").Trim().ToLowerInvariant()
                .Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            string like = "%" + query + "%";
            var list = new List<Medicine>();
            foreach (var r in Query(MedSelect +
                "WHERE (NOT EXISTS (SELECT 1 FROM batches b WHERE b.medicine_id=m.id) " +
                "OR (SELECT COALESCE(SUM(qty_units),0) FROM batches b WHERE b.medicine_id=m.id) <= 0) " +
                "AND (@p0='' OR m.name_lower LIKE @p1 ESCAPE '\\' OR m.generic_lower LIKE @p1 ESCAPE '\\') " +
                "ORDER BY m.name_lower LIMIT @p2", query, like, limit))
                list.Add(MapMedicine(r));
            return list;
        }

        // Opening stock (pehle din ka stock chadhana): pack + loose
        // dono, ek batch banta hai, FEFO/expiry waisa hi chalta hai.
        // Cost pack rate mein optional hai; na dein to dawai ka cost
        // rate lag jata hai. Returns kul units jo add hue.
        public int AddOpeningStock(long medicineId, int packQty, int looseQty,
            DateTime? expiry, decimal? costPerPack)
        {
            var med = GetMedicine(medicineId);
            if (med == null) throw new ArgumentException("Dawai nahi mili.");
            if (packQty < 0 || looseQty < 0)
                throw new ArgumentException("Quantity negative nahi ho sakti.");
            int units = packQty * Math.Max(1, med.UnitsPerPack) + looseQty;
            if (units <= 0)
                throw new ArgumentException("Pack ya loose quantity likhen.");
            decimal costPerUnit = costPerPack.HasValue && costPerPack.Value > 0
                ? Calculator.PerUnitRate(costPerPack.Value, Math.Max(1, med.UnitsPerPack))
                : Calculator.PerUnitRate(med.CostRate, Math.Max(1, med.UnitsPerPack));
            AddStock(medicineId, units, "OPENING", expiry, costPerUnit,
                "Opening", "", packQty + " pack + " + looseQty + " loose");
            return units;
        }

        // ---------- Validation (billing + purchase) ----------
        // Ghalat values (negative qty/paid, discount >100, sirf FREE
        // wala bill, ghayab dawai) kabhi save na hon — UI ke ilawa
        // core par bhi pakki checking, taake koi bhi rasta khata ya
        // stock kharab na kare.
        private void EnsureMedicinesExist(IList<long> ids)
        {
            var seen = new HashSet<long>();
            foreach (var id in ids)
            {
                if (!seen.Add(id)) continue;
                if (Convert.ToInt64(Scalar(
                        "SELECT COUNT(*) FROM medicines WHERE id=@p0", id)) == 0)
                    throw new ArgumentException(
                        "Ek dawai ab mojood nahi hai (delete ho chuki hai). Wo line hata kar dobara koshish karen.");
            }
        }

        private void ValidateBillLines(IList<BillLine> lines)
        {
            if (lines == null || lines.Count == 0)
                throw new ArgumentException("Bill khaali hai.");
            int paidQty = 0;
            var ids = new List<long>();
            foreach (var l in lines)
            {
                if (l.MedicineId <= 0)
                    throw new ArgumentException("Bill ki ek line mein dawai nahi chuni gayi.");
                if (l.PackQty < 0 || l.LooseQty < 0 || l.FreeLooseQty < 0 || l.FreeQty < 0)
                    throw new ArgumentException(l.Name + ": quantity negative nahi ho sakti.");
                if (l.UnitsOut <= 0)
                    throw new ArgumentException(l.Name + ": quantity 0 hai — qty likhen ya line hatayen.");
                if (l.Rate < 0m)
                    throw new ArgumentException(l.Name + ": rate negative nahi ho sakta.");
                if (l.DiscountPct < 0m || l.DiscountPct > 100m || l.DiscountPct2 < 0m || l.DiscountPct2 > 100m)
                    throw new ArgumentException(l.Name + ": discount 0 se 100% ke andar rakhen.");
                if (l.GstPct < 0m || l.GstPct > 100m)
                    throw new ArgumentException(l.Name + ": GST 0 se 100% ke andar rakhen.");
                if (l.SalesTaxPerUnit < 0m)
                    throw new ArgumentException(l.Name + ": sales tax negative nahi ho sakta.");
                paidQty += l.PackQty + l.LooseQty;
                ids.Add(l.MedicineId);
            }
            if (paidQty <= 0)
                throw new ArgumentException(
                    "Bill mein sirf FREE hai — paid quantity bhi likhen, warna stock muft mein kat jayega.");
            EnsureMedicinesExist(ids);
        }

        private void ValidatePurchaseLines(long supplierId, IList<PurchaseLine> lines)
        {
            if (supplierId <= 0)
                throw new ArgumentException("Pehle supplier chunen.");
            if (lines == null || lines.Count == 0)
                throw new ArgumentException("Purchase khaali hai.");
            int paidQty = 0;
            var ids = new List<long>();
            foreach (var l in lines)
            {
                if (l.MedicineId <= 0)
                    throw new ArgumentException("Purchase ki ek line mein dawai nahi chuni gayi.");
                if (l.Qty < 0 || l.FreeQty < 0 || l.ExtraLoose < 0 || l.FreeLooseQty < 0)
                    throw new ArgumentException(l.Name + ": quantity negative nahi ho sakti.");
                if (l.TotalUnits <= 0)
                    throw new ArgumentException(l.Name + ": quantity 0 hai — qty likhen ya line hatayen.");
                if (l.CostRate < 0m)
                    throw new ArgumentException(l.Name + ": cost negative nahi ho sakti.");
                if (l.DiscountPct < 0m || l.DiscountPct > 100m || l.DiscountPct2 < 0m || l.DiscountPct2 > 100m)
                    throw new ArgumentException(l.Name + ": discount 0 se 100% ke andar rakhen.");
                if (l.GstPct < 0m || l.GstPct > 100m)
                    throw new ArgumentException(l.Name + ": GST 0 se 100% ke andar rakhen.");
                paidQty = checked(paidQty + l.PaidUnits);
                ids.Add(l.MedicineId);
            }
            if (paidQty <= 0)
                throw new ArgumentException(
                    "Purchase mein sirf FREE hai — paid quantity bhi likhen.");
            EnsureMedicinesExist(ids);
        }

        private static void ValidatePaid(decimal paid, string who)
        {
            if (paid < 0m)
                throw new ArgumentException(who + " paid amount negative nahi ho sakta.");
        }
        private static void ValidateGst(decimal gstPct)
        {
            if (gstPct < 0m || gstPct > 100m)
                throw new ArgumentException("GST 0 se 100% ke andar likhen.");
        }

        // ---------- Suppliers / purchases ----------
        public List<Supplier> ListSuppliers()
        {
            var list = new List<Supplier>();
            foreach (var r in Query("SELECT s.*, COALESCE((SELECT SUM(total_paisa) FROM purchases p WHERE p.supplier_id=s.id),0) AS bought," +
                " COALESCE((SELECT SUM(paid_paisa) FROM purchases p WHERE p.supplier_id=s.id),0)+COALESCE((SELECT SUM(amount_paisa) FROM supplier_payments sp WHERE sp.supplier_id=s.id),0) AS paid FROM suppliers s ORDER BY s.name"))
                list.Add(new Supplier { Id = L(r, "id"), Name = S(r, "name"), Phone = S(r, "phone"), TotalPurchased = M(r, "bought"), TotalPaid = M(r, "paid") });
            return list;
        }
        public long SaveSupplier(long id, string name, string phone)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Supplier ka naam likhen.");
            if (id == 0) { Exec("INSERT INTO suppliers(name,phone) VALUES(@p0,@p1)", name.Trim(), phone); return LastId(); }
            Exec("UPDATE suppliers SET name=@p0, phone=@p1 WHERE id=@p2", name.Trim(), phone, id); return id;
        }
        // Purchase totals Models.PurchaseCalculator mein hain —
        // UI preview aur save ka hisaab ek hi ho (GST samait).

        public long RecordPurchase(long supplierId, IList<PurchaseLine> lines,
            decimal paid, decimal discountPct)
        {
            return RecordPurchase(supplierId, lines, paid, discountPct, 0m);
        }
        public long RecordPurchase(long supplierId, IList<PurchaseLine> lines,
            decimal paid, decimal discountPct, decimal gstPct, string recoveryKey = null)
        {
            ValidatePurchaseLines(supplierId, lines);
            ValidatePaid(paid, "Supplier ko");
            ValidateGst(gstPct);
            var pt = PurchaseCalculator.Compute(lines, discountPct, gstPct);
            using (var tx = _conn.BeginTransaction())
            {
                Exec("INSERT INTO purchases(supplier_id,date,total_paisa,paid_paisa,gross_paisa,discount_paisa,discount_bp,gst_bp,gst_paisa) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",
                    supplierId, Iso(DateTime.Now), Money.ToPaisa(pt.Total), Money.ToPaisa(paid),
                    Money.ToPaisa(pt.Gross), Money.ToPaisa(pt.Discount),
                    (long)Math.Round(Math.Max(0m, Math.Min(100m, discountPct)) * 100m),
                    (long)Math.Round(pt.GstPct * 100m), Money.ToPaisa(pt.Gst));
                long pid = LastId();
                InsertPurchaseLines(pid, lines, discountPct);
                if (recoveryKey != null) SetSetting(recoveryKey, "");
                tx.Commit(); return pid;
            }
        }

        // Purana signature (tests/compatibility): BillLine ko
        // PurchaseLine bana kar wahi kaam.
        public long RecordPurchase(long supplierId, IList<BillLine> lines, decimal paid, string batchNo, DateTime? expiry)
        {
            var plines = new List<PurchaseLine>();
            foreach (var l in lines)
                plines.Add(new PurchaseLine
                {
                    MedicineId = l.MedicineId, Name = l.Name, Pack = l.Pack,
                    Qty = l.PackQty > 0 ? l.PackQty : l.LooseQty,
                    IsBox = l.PackQty > 0, FreeQty = l.PackQty > 0 ? l.FreeQty : 0,
                    ExtraLoose = l.PackQty > 0 ? l.LooseQty : 0, FreeLooseQty = l.FreeLooseQty + (l.PackQty == 0 ? l.FreeQty * l.UnitsPerPack : 0),
                    UnitsPerPack = Math.Max(1, l.UnitsPerPack),
                    CostRate = l.PackQty > 0
                        ? l.CostPerUnit * Math.Max(1, l.UnitsPerPack) : l.CostPerUnit,
                    BatchNo = batchNo, Expiry = expiry
                });
            return RecordPurchase(supplierId, plines, paid, 0m);
        }

        private void InsertPurchaseLines(long purchaseId, IList<PurchaseLine> lines,
            decimal wholeDiscountPct)
        {
            // Poori purchase ka discount bhi asal cost halki karta
            // hai — batch/medicine cost mein shamil ho, warna profit
            // kam dikhta tha.
            decimal wholeFactor = 1m - Math.Max(0m, Math.Min(100m, wholeDiscountPct)) / 100m;
            foreach (var l in lines)
            {
                if (l.TotalUnits <= 0) continue;
                decimal effCost = l.EffectiveCostPerUnit * wholeFactor;
                // Stock paid + free dono ka chadhta hai; batch cost
                // effective (item + whole discount + free ke baad wali).
                long batchId = AddStock(l.MedicineId, l.TotalUnits, l.BatchNo, l.Expiry,
                    effCost, "Purchase", "Purchase #" + purchaseId,
                    l.QtyText + (l.DiscountText.Length > 0 ? " disc " + l.DiscountText : ""));
                decimal costPerPaidUnit = l.PaidUnits > 0 ? l.Gross / l.PaidUnits : 0m;
                Exec("INSERT INTO purchase_items(purchase_id,medicine_id,qty_units,cost_paisa,batch_no,expiry,name,pack,qty,is_box,free_qty,units_per_pack,discount_bp,rate_paisa,amount_paisa,batch_id,discount_bp2,gst_bp,product_code,free_loose,extra_loose) " +
                     "VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16,@p17,@p18,@p19,@p20)",
                    purchaseId, l.MedicineId, l.PaidUnits, Money.ToPaisa(costPerPaidUnit),
                    l.BatchNo, l.Expiry.HasValue ? IsoD(l.Expiry.Value) : null,
                    l.Name, l.Pack, l.Qty, l.IsBox ? 1 : 0, l.FreeQty,
                    Math.Max(1, l.UnitsPerPack),
                    (long)Math.Round(l.DiscountPct * 100m), Money.ToPaisa(l.CostRate),
                    Money.ToPaisa(l.Amount), batchId == 0 ? (object)null : batchId,
                    (long)Math.Round(l.DiscountPct2 * 100m),
                    (long)Math.Round(Gst.Clamp(l.GstPct) * 100m),
                    string.IsNullOrWhiteSpace(l.ProductCode) ? null : l.ProductCode.Trim(), l.FreeLooseQty, l.ExtraLoose);
                if (effCost > 0)
                    Exec("UPDATE medicines SET cost_paisa=@p0 WHERE id=@p1",
                        Money.ToPaisa(effCost * Math.Max(1, l.UnitsPerPack)),
                        l.MedicineId);
            }
        }

        public List<PurchaseRecord> PreviousPurchases(string search, int limit)
        {
            var list = new List<PurchaseRecord>();
            var rows = string.IsNullOrWhiteSpace(search)
                ? Query("SELECT p.*, s.name AS supplier_name FROM purchases p " +
                        "LEFT JOIN suppliers s ON s.id=p.supplier_id ORDER BY p.id DESC LIMIT @p0", limit)
                : Query("SELECT p.*, s.name AS supplier_name FROM purchases p " +
                        "LEFT JOIN suppliers s ON s.id=p.supplier_id " +
                        "WHERE CAST(p.id AS TEXT) LIKE @p0 OR s.name LIKE @p0 " +
                        "ORDER BY p.id DESC LIMIT @p1", "%" + search.Trim() + "%", limit);
            foreach (var r in rows) list.Add(MapPurchase(r, false));
            return list;
        }

        public PurchaseRecord GetPurchase(long id)
        {
            var rows = Query("SELECT p.*, s.name AS supplier_name FROM purchases p " +
                             "LEFT JOIN suppliers s ON s.id=p.supplier_id WHERE p.id=@p0", id);
            return rows.Count == 0 ? null : MapPurchase(rows[0], true);
        }

        private PurchaseRecord MapPurchase(Dictionary<string, object> r, bool withLines)
        {
            var p = new PurchaseRecord
            {
                Id = L(r, "id"),
                SupplierId = r["supplier_id"] == null ? 0 : L(r, "supplier_id"),
                SupplierName = S(r, "supplier_name"),
                Date = Dt(r, "date") ?? DateTime.Now,
                Gross = r.ContainsKey("gross_paisa") && r["gross_paisa"] != null
                    ? M(r, "gross_paisa") : M(r, "total_paisa"),
                Discount = r.ContainsKey("discount_paisa") && r["discount_paisa"] != null
                    ? M(r, "discount_paisa") : 0m,
                DiscountPct = r.ContainsKey("discount_bp") && r["discount_bp"] != null
                    ? L(r, "discount_bp") / 100m : 0m,
                GstPct = r.ContainsKey("gst_bp") && r["gst_bp"] != null
                    ? L(r, "gst_bp") / 100m : 0m,
                GstAmount = r.ContainsKey("gst_paisa") && r["gst_paisa"] != null
                    ? M(r, "gst_paisa") : 0m,
                Total = M(r, "total_paisa"), Paid = M(r, "paid_paisa")
            };
            if (withLines)
                foreach (var i in Query(
                    "SELECT i.*, m.name AS med_name, m.pack AS med_pack, m.code AS med_code, " +
                    "m.units_per_pack AS med_units FROM purchase_items i " +
                    "LEFT JOIN medicines m ON m.id=i.medicine_id " +
                    "WHERE i.purchase_id=@p0 ORDER BY i.id", p.Id))
                {
                    bool migrated = i.ContainsKey("qty") && i["qty"] != null;
                    p.Lines.Add(new PurchaseLine
                    {
                        MedicineId = L(i, "medicine_id"),
                        Name = S(i, "name") ?? S(i, "med_name"),
                        ProductCode = (i.ContainsKey("product_code") ? S(i, "product_code") : null) ?? S(i, "med_code"),
                        Pack = S(i, "pack") ?? S(i, "med_pack"),
                        Qty = migrated ? (int)L(i, "qty") : (int)L(i, "qty_units"),
                        IsBox = migrated && L(i, "is_box") != 0,
                        ExtraLoose = (int)L(i, "extra_loose"), FreeLooseQty = (int)L(i, "free_loose"),
                    FreeQty = migrated ? (int)L(i, "free_qty") : 0,
                        UnitsPerPack = migrated
                            ? Math.Max(1, (int)L(i, "units_per_pack"))
                            : Math.Max(1, (int)L(i, "med_units")),
                        CostRate = migrated ? M(i, "rate_paisa") : M(i, "cost_paisa"),
                        DiscountPct = migrated ? L(i, "discount_bp") / 100m : 0m,
                        DiscountPct2 = i.ContainsKey("discount_bp2") && i["discount_bp2"] != null ? L(i, "discount_bp2") / 100m : 0m,
                        GstPct = i.ContainsKey("gst_bp") && i["gst_bp"] != null ? L(i, "gst_bp") / 100m : 0m,
                        BatchNo = S(i, "batch_no"), Expiry = Dt(i, "expiry"),
                        BatchId = i.ContainsKey("batch_id") && i["batch_id"] != null
                            ? L(i, "batch_id") : 0
                    });
                }
            return p;
        }

        // Purchase modify (FAISAL): purani lines ka stock wapis
        // (wahi batch jo purchase se bana tha), nayi lines ka stock
        // chadhta hai, supplier khata total/paid se khud theek ho
        // jata hai. Maal bik chuka ho to batch negative ja sakta
        // hai — stock sahi dikhega, chhupa nahi rahega.
        public PurchaseRecord UpdatePurchase(long purchaseId, long supplierId,
            IList<PurchaseLine> lines, decimal paid, decimal discountPct)
        {
            return UpdatePurchase(purchaseId, supplierId, lines, paid, discountPct, 0m);
        }
        public PurchaseRecord UpdatePurchase(long purchaseId, long supplierId,
            IList<PurchaseLine> lines, decimal paid, decimal discountPct, decimal gstPct)
        {
            var old = GetPurchase(purchaseId);
            if (old == null) throw new ArgumentException("Purchase nahi mili.");
            ValidatePurchaseLines(supplierId, lines);
            ValidatePaid(paid, "Supplier ko");
            ValidateGst(gstPct);
            var pt = PurchaseCalculator.Compute(lines, discountPct, gstPct);
            using (var tx = _conn.BeginTransaction())
            {
                foreach (var l in old.Lines)
                {
                    if (l.BatchId > 0)
                    {
                        if (Exec("UPDATE batches SET qty_units=qty_units-@p0 WHERE id=@p1 AND medicine_id=@p2 AND qty_units>=@p0",
                            l.TotalUnits, l.BatchId, l.MedicineId) != 1)
                            throw new InvalidOperationException(l.Name + ": is batch ka stock istemal ho chuka hai. Purchase badli ya delete nahi hui.");
                    }
                    else
                        RemoveStockFefo(l.MedicineId, l.TotalUnits);
                    LogMovement(l.MedicineId, "Purchase Modify",
                        "Purchase #" + purchaseId, 0, l.TotalUnits,
                        "Purani purchase modify — stock wapis");
                }
                Exec("DELETE FROM purchase_items WHERE purchase_id=@p0", purchaseId);
                Exec("UPDATE purchases SET supplier_id=@p0,total_paisa=@p1,paid_paisa=@p2," +
                     "gross_paisa=@p3,discount_paisa=@p4,discount_bp=@p5," +
                     "gst_bp=@p6,gst_paisa=@p7 WHERE id=@p8",
                    supplierId, Money.ToPaisa(pt.Total), Money.ToPaisa(paid),
                    Money.ToPaisa(pt.Gross), Money.ToPaisa(pt.Discount),
                    (long)Math.Round(Math.Max(0m, Math.Min(100m, discountPct)) * 100m),
                    (long)Math.Round(pt.GstPct * 100m), Money.ToPaisa(pt.Gst),
                    purchaseId);
                InsertPurchaseLines(purchaseId, lines, discountPct);
                tx.Commit();
                return GetPurchase(purchaseId);
            }
        }

        // Ghalat purchase delete (FAISAL: edit/view/delete sab ho):
        // stock wahi batches se wapis, supplier khata total/paid
        // hatne se khud theek. Consumed batches must not become negative.
        public void DeletePurchase(long purchaseId)
        {
            var old = GetPurchase(purchaseId);
            if (old == null) throw new ArgumentException("Purchase nahi mili.");
            using (var tx = _conn.BeginTransaction())
            {
                foreach (var l in old.Lines)
                {
                    if (l.BatchId > 0)
                    {
                        if (Exec("UPDATE batches SET qty_units=qty_units-@p0 WHERE id=@p1 AND medicine_id=@p2 AND qty_units>=@p0",
                            l.TotalUnits, l.BatchId, l.MedicineId) != 1)
                            throw new InvalidOperationException(l.Name + ": is batch ka stock istemal ho chuka hai. Purchase badli ya delete nahi hui.");
                    }
                    else
                        RemoveStockFefo(l.MedicineId, l.TotalUnits);
                    LogMovement(l.MedicineId, "Purchase Delete",
                        "Purchase #" + purchaseId, 0, l.TotalUnits,
                        "Purchase delete — stock wapis");
                }
                Exec("DELETE FROM purchase_items WHERE purchase_id=@p0", purchaseId);
                Exec("DELETE FROM purchases WHERE id=@p0", purchaseId);
                tx.Commit();
            }
        }

        // Stock ghatao baghair bill ke (purani purchase modify jahan
        // batch link nahi hai): FEFO, kami ho to negative adjustment.
        private void RemoveStockFefo(long medicineId, int qtyUnits)
        {
            int remaining = qtyUnits;
            foreach (var r in Query("SELECT id,qty_units FROM batches WHERE medicine_id=@p0 AND qty_units>0 ORDER BY (expiry IS NULL), expiry, id", medicineId))
            {
                if (remaining <= 0) break;
                int take = Math.Min(remaining, (int)L(r, "qty_units"));
                Exec("UPDATE batches SET qty_units=qty_units-@p0 WHERE id=@p1", take, L(r, "id"));
                remaining -= take;
            }
            if (remaining > 0) throw new InvalidOperationException("Stock kam hai. Purchase badli ya delete nahi hui.");
        }
        public void PaySupplier(long supplierId, decimal amount, string note)
        {
            if (amount <= 0m) throw new ArgumentException("Payment amount likhen (0 se zyada).");
            Exec("INSERT INTO supplier_payments(supplier_id,date,amount_paisa,note) VALUES(@p0,@p1,@p2,@p3)", supplierId, Iso(DateTime.Now), Money.ToPaisa(amount), note);
        }
        public void DeleteSupplier(long id)
        {
            long history = Convert.ToInt64(Scalar(
                "SELECT (SELECT COUNT(*) FROM purchases WHERE supplier_id=@p0)+" +
                "(SELECT COUNT(*) FROM supplier_payments WHERE supplier_id=@p0)", id));
            if (history > 0)
                throw new InvalidOperationException(
                    "Is supplier ki purchase/payment history hai, delete nahi ho sakta. Khata mehfooz rahega.");
            Exec("DELETE FROM suppliers WHERE id=@p0", id);
        }

        // ---------- Parties (wholesale khata) ----------
        public List<Party> ListParties()
        {
            var list = new List<Party>();
            foreach (var r in Query("SELECT p.*, p.opening_paisa+COALESCE((SELECT SUM(amount_paisa) FROM party_ledger l WHERE l.party_id=p.id),0) AS bal FROM parties p ORDER BY p.name"))
                list.Add(new Party { Id = L(r, "id"), Name = S(r, "name"), Phone = S(r, "phone"), Balance = M(r, "bal") });
            return list;
        }
        public long SaveParty(long id, string name, string phone, decimal opening)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Party ka naam likhen.");
            if (id == 0) { Exec("INSERT INTO parties(name,phone,opening_paisa) VALUES(@p0,@p1,@p2)", name.Trim(), phone, Money.ToPaisa(opening)); return LastId(); }
            Exec("UPDATE parties SET name=@p0,phone=@p1 WHERE id=@p2", name.Trim(), phone, id); return id;
        }
        public void DeleteParty(long id)
        {
            long history = Convert.ToInt64(Scalar(
                "SELECT (SELECT COUNT(*) FROM party_ledger WHERE party_id=@p0)+" +
                "(SELECT COUNT(*) FROM bills WHERE party_id=@p0)+" +
                "(SELECT COUNT(*) FROM credit_notes WHERE party_id=@p0)+" +
                "(SELECT COUNT(*) FROM drafts WHERE party_id=@p0)", id));
            var rows = Query("SELECT opening_paisa FROM parties WHERE id=@p0", id);
            long opening = rows.Count == 0 ? 0 : L(rows[0], "opening_paisa");
            if (history > 0 || opening != 0)
                throw new InvalidOperationException(
                    "Is party ka khata/balance hai, delete nahi ho sakti. Khata mehfooz rahega.");
            Exec("DELETE FROM parties WHERE id=@p0", id);
        }
        public decimal PartyBalance(long partyId)
        {
            var rows = Query("SELECT opening_paisa+COALESCE((SELECT SUM(amount_paisa) FROM party_ledger WHERE party_id=@p0),0) AS bal FROM parties WHERE id=@p0", partyId);
            return rows.Count == 0 ? 0m : M(rows[0], "bal");
        }
        // Khata view: opening balance pehli line, phir har entry tartib se,
        // har line ke sath us waqt ka running balance.
        public List<PartyLedgerEntry> PartyLedger(long partyId)
        {
            var list = new List<PartyLedgerEntry>();
            var prows = Query("SELECT opening_paisa FROM parties WHERE id=@p0", partyId);
            decimal running = prows.Count == 0 ? 0m : M(prows[0], "opening_paisa");
            if (running != 0m)
                list.Add(new PartyLedgerEntry
                {
                    Kind = "Opening", Ref = "", Amount = running,
                    Note = "Purana udhaar", RunningBalance = running
                });
            foreach (var r in Query(
                "SELECT * FROM party_ledger WHERE party_id=@p0 ORDER BY date, id", partyId))
            {
                decimal amount = M(r, "amount_paisa");
                running += amount;
                list.Add(new PartyLedgerEntry
                {
                    Id = L(r, "id"), Date = Dt(r, "date"), Kind = S(r, "kind"),
                    Ref = S(r, "ref"), Amount = amount, Note = S(r, "note"),
                    RunningBalance = running
                });
            }
            return list;
        }
        public void PartyLedgerAdd(long partyId, string kind, string refText, decimal amount, string note)
        { Exec("INSERT INTO party_ledger(party_id,date,kind,ref,amount_paisa,note) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)", partyId, Iso(DateTime.Now), kind, refText, Money.ToPaisa(amount), note); }
        public void PartyPayment(long partyId, decimal amount, string note)
        {
            if (amount <= 0m) throw new ArgumentException("Payment amount likhen (0 se zyada).");
            PartyLedgerAdd(partyId, "Payment", "", -amount, note);
        }
        public long CreditNote(long partyId, decimal amount, string note)
        {
            if (amount <= 0m) throw new ArgumentException("Credit note amount likhen (0 se zyada).");
            Exec("INSERT INTO credit_notes(party_id,date,amount_paisa,note) VALUES(@p0,@p1,@p2,@p3)", partyId, Iso(DateTime.Now), Money.ToPaisa(amount), note);
            long id = LastId();
            PartyLedgerAdd(partyId, "CreditNote", "CN-" + id, -amount, note);
            return id;
        }

        // Bill save se pehle stock ki kami: sirf un dawaiyon par jinka
        // stock record asal mein hai (seed ki 23k dawaiyan baghair stock
        // record ke hain — un par har bill par warning bekaar alarm hai).
        public List<StockShortage> CheckStockShortages(IList<BillLine> lines)
        {
            var result = new List<StockShortage>();
            var wanted = new Dictionary<long, int>();
            var names = new Dictionary<long, string>();
            foreach (var l in lines)
            {
                if (l.MedicineId == 0 || l.UnitsOut <= 0) continue;
                int cur;
                wanted.TryGetValue(l.MedicineId, out cur);
                wanted[l.MedicineId] = cur + l.UnitsOut;
                names[l.MedicineId] = l.Name;
            }
            if (wanted.Count == 0) return result;
            var marks = new List<string>();
            var args = new List<object>();
            int i = 0;
            foreach (var id in wanted.Keys) { marks.Add("@p" + i++); args.Add(id); }
            foreach (var r in Query(
                "SELECT m.id, COALESCE((SELECT SUM(qty_units) FROM batches b WHERE b.medicine_id=m.id),0) AS stock, " +
                "(SELECT MIN(expiry) FROM batches b WHERE b.medicine_id=m.id AND b.qty_units>0 AND b.expiry IS NOT NULL) AS nearest_expiry, " +
                "EXISTS (SELECT 1 FROM batches b WHERE b.medicine_id=m.id) AS has_batch " +
                "FROM medicines m WHERE m.id IN (" + string.Join(",", marks.ToArray()) + ")",
                args.ToArray()))
            {
                long id = L(r, "id");
                int stock = (int)L(r, "stock");
                // Batch record hai = dawai kabhi stock hui thi; stock 0
                // (bik kar khatam) par bhi warning lazmi hai.
                bool hasRecord = L(r, "has_batch") != 0;
                if (hasRecord && wanted[id] > stock)
                    result.Add(new StockShortage
                    {
                        MedicineId = id, Name = names[id],
                        StockUnits = stock, WantedUnits = wanted[id]
                    });
            }
            return result;
        }

        // Bill mein expired batch wali dawai hai? FEFO expired ko
        // pehle nikaalta hai, is liye save se pehle saaf warning.
        public List<string> CheckExpiredStock(IList<BillLine> lines)
        {
            var result = new List<string>();
            var seen = new HashSet<long>();
            foreach (var l in lines)
            {
                if (l.MedicineId == 0 || l.UnitsOut <= 0 || !seen.Add(l.MedicineId)) continue;
                long expired = Convert.ToInt64(Scalar(
                    "SELECT COALESCE(SUM(qty_units),0) FROM batches " +
                    "WHERE medicine_id=@p0 AND qty_units>0 AND expiry IS NOT NULL AND expiry<@p1",
                    l.MedicineId, IsoD(DateTime.Today)));
                if (expired > 0) result.Add(l.Name + " (expired stock " + expired + " units)");
            }
            return result;
        }

        // ---------- Bills ----------
        public long NextBillNo() { long n; return long.TryParse(GetSetting("next_bill_no", "1"), out n) ? n : 1; }
        public BillRecord SaveBill(BillType type, string customer, long? partyId, string userName,
            IList<BillLine> lines, decimal discountPct, decimal discountAmount, bool useAmount, decimal cash, decimal paid)
        {
            return SaveBill(type, customer, partyId, userName, lines,
                discountPct, discountAmount, useAmount, cash, paid, 0m);
        }
        public BillRecord SaveBill(BillType type, string customer, long? partyId, string userName,
            IList<BillLine> lines, decimal discountPct, decimal discountAmount, bool useAmount, decimal cash, decimal paid, decimal gstPct)
        {
            ValidateBillLines(lines);
            ValidatePaid(paid, "Party ne");
            ValidateGst(gstPct);
            if (cash < 0m) throw new ArgumentException("Cash amount negative nahi ho sakta.");
            // Walk-in bill kabhi party khate mein na jaye — party
            // sirf wholesale ki hai (purani selection chipki reh
            // jaye to bhi khata kharab na ho).
            if (type == BillType.WalkIn) partyId = null;
            var t = Calculator.Compute(lines, discountPct, discountAmount, useAmount, cash, gstPct);
            using (var tx = _conn.BeginTransaction())
            {
                long billNo = NextBillNo();
                SetSetting("next_bill_no", (billNo + 1).ToString());
                decimal effPct = useAmount
                    ? (t.Subtotal > 0 ? Math.Round(t.BillDiscount / t.Subtotal * 100m, 2) : 0m)
                    : Math.Max(0m, Math.Min(100m, discountPct));
                Exec("INSERT INTO bills(bill_no,date,type,customer_name,party_id,user_name,gross_paisa,discount_paisa,sales_tax_paisa,total_paisa,cash_paisa,paid_paisa,profit_paisa,bill_discount_bp,bill_discount_use_amount,bill_discount_amount_paisa,gst_bp,gst_paisa) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16,@p17)",
                    billNo, Iso(DateTime.Now), (int)type, customer, partyId, userName,
                    Money.ToPaisa(t.Gross), Money.ToPaisa(t.ItemDiscount + t.BillDiscount), Money.ToPaisa(t.SalesTax),
                    Money.ToPaisa(t.Total), Money.ToPaisa(cash), Money.ToPaisa(paid), Money.ToPaisa(t.Profit), (long)Math.Round(effPct * 100m),
                    useAmount ? 1 : 0, Money.ToPaisa(t.BillDiscount),
                    (long)Math.Round(t.GstPct * 100m), Money.ToPaisa(t.Gst));
                long billId = LastId();
                InsertBillLines(billId, billNo, lines, tx, "Sale");
                if (partyId.HasValue)
                {
                    decimal due = t.Total - paid;
                    if (due != 0m) PartyLedgerAdd(partyId.Value, "Bill", "Bill #" + billNo, due, customer);
                }
                tx.Commit();
                return GetBill(billId);
            }
        }
        private void InsertBillLines(long billId, long billNo, IList<BillLine> lines,
            DbTransaction tx, string movementKind)
        {
            foreach (var l in lines)
            {
                Exec("INSERT INTO bill_items(bill_id,medicine_id,name,pack,qty,is_box,pack_qty,loose_qty,free_qty,units_per_pack,units_sold,rate_paisa,discount_bp,sales_tax_paisa,amount_paisa,cost_paisa,discount_bp2,gst_bp,free_loose) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16,@p17,@p18)",
                    billId, l.MedicineId, l.Name, l.Pack, l.Qty, l.IsBox ? 1 : 0, l.PackQty, l.LooseQty, l.FreeQty, l.UnitsPerPack, l.UnitsSold,
                    Money.ToPaisa(l.Rate), (long)Math.Round(l.DiscountPct * 100m), Money.ToPaisa(l.SalesTaxPerUnit),
                    Money.ToPaisa(l.Amount), Money.ToPaisa(l.CostPerUnit), (long)Math.Round(l.DiscountPct2 * 100m),
                    (long)Math.Round(Gst.Clamp(l.GstPct) * 100m), l.FreeLooseQty);
                long itemId = LastId();
                // Stock paid + free dono ka kat-ta hai; return/modify
                // par allocations se poora wapis.
                foreach (var alloc in DeductFefo(l.MedicineId, l.UnitsOut, tx))
                    Exec("INSERT INTO bill_item_batches(bill_item_id,batch_id,qty_units) VALUES(@p0,@p1,@p2)", itemId, alloc.Key, alloc.Value);
                LogMovement(l.MedicineId, movementKind, "Bill #" + billNo,
                    0, l.UnitsOut, l.QtyText);
            }
        }

        // Bill modify (FAISAL: har bill modify ho sake): wahi bill
        // number aur date rehti hai, purana stock asal batches mein
        // wapis, naya stock kat-ta hai, party khata naye total ke
        // hisaab se adjust ho jata hai. Return shuda bill modify
        // nahi hota.
        public BillRecord UpdateBill(long billId, BillType type, string customer,
            long? partyId, string userName, IList<BillLine> lines,
            decimal discountPct, decimal discountAmount, bool useAmount,
            decimal cash, decimal paid)
        {
            return UpdateBill(billId, type, customer, partyId, userName, lines,
                discountPct, discountAmount, useAmount, cash, paid, 0m);
        }
        public BillRecord UpdateBill(long billId, BillType type, string customer,
            long? partyId, string userName, IList<BillLine> lines,
            decimal discountPct, decimal discountAmount, bool useAmount,
            decimal cash, decimal paid, decimal gstPct)
        {
            ValidateGst(gstPct);
            var old = GetBill(billId);
            if (old == null) throw new ArgumentException("Bill nahi mila.");
            if (old.Status == "Returned")
                throw new InvalidOperationException("Return shuda bill modify nahi ho sakta.");
            ValidateBillLines(lines);
            ValidatePaid(paid, "Party ne");
            if (cash < 0m) throw new ArgumentException("Cash amount negative nahi ho sakta.");
            if (type == BillType.WalkIn) partyId = null;
            var t = Calculator.Compute(lines, discountPct, discountAmount, useAmount, cash, gstPct);
            using (var tx = _conn.BeginTransaction())
            {
                // Purana stock asal batches mein wapis.
                Exec("UPDATE batches SET qty_units=qty_units+COALESCE(" +
                     "(SELECT SUM(a.qty_units) FROM bill_item_batches a " +
                     " JOIN bill_items i ON i.id=a.bill_item_id " +
                     " WHERE i.bill_id=@p0 AND a.batch_id=batches.id),0) " +
                     "WHERE id IN (SELECT a.batch_id FROM bill_item_batches a " +
                     " JOIN bill_items i ON i.id=a.bill_item_id WHERE i.bill_id=@p0)",
                     billId);
                foreach (var l in old.Lines)
                    LogMovement(l.MedicineId, "Bill Modify", "Bill #" + old.BillNo,
                        l.UnitsOut, 0, "Purana bill modify — stock wapis");
                Exec("DELETE FROM bill_item_batches WHERE bill_item_id IN " +
                     "(SELECT id FROM bill_items WHERE bill_id=@p0)", billId);
                Exec("DELETE FROM bill_items WHERE bill_id=@p0", billId);

                decimal effPct = useAmount
                    ? (t.Subtotal > 0 ? Math.Round(t.BillDiscount / t.Subtotal * 100m, 2) : 0m)
                    : Math.Max(0m, Math.Min(100m, discountPct));
                Exec("UPDATE bills SET type=@p0,customer_name=@p1,party_id=@p2,user_name=@p3," +
                     "gross_paisa=@p4,discount_paisa=@p5,sales_tax_paisa=@p6,total_paisa=@p7," +
                     "cash_paisa=@p8,paid_paisa=@p9,profit_paisa=@p10,bill_discount_bp=@p11," +
                     "bill_discount_use_amount=@p12,bill_discount_amount_paisa=@p13," +
                     "gst_bp=@p14,gst_paisa=@p15 " +
                     "WHERE id=@p16",
                    (int)type, customer, partyId, userName,
                    Money.ToPaisa(t.Gross), Money.ToPaisa(t.ItemDiscount + t.BillDiscount),
                    Money.ToPaisa(t.SalesTax), Money.ToPaisa(t.Total),
                    Money.ToPaisa(cash), Money.ToPaisa(paid), Money.ToPaisa(t.Profit),
                    (long)Math.Round(effPct * 100m), useAmount ? 1 : 0,
                    Money.ToPaisa(t.BillDiscount),
                    (long)Math.Round(t.GstPct * 100m), Money.ToPaisa(t.Gst), billId);
                InsertBillLines(billId, old.BillNo, lines, tx, "Bill Modify");

                // Party khata: purani Bill entry hata kar nayi due
                // lagao — party badli ho to purani party ka khata bhi
                // saaf, nayi party par naya udhaar.
                if (old.PartyId.HasValue)
                    Exec("DELETE FROM party_ledger WHERE party_id=@p0 AND kind='Bill' AND ref=@p1",
                        old.PartyId.Value, "Bill #" + old.BillNo);
                if (partyId.HasValue)
                {
                    decimal due = t.Total - paid;
                    if (due != 0m)
                        PartyLedgerAdd(partyId.Value, "Bill", "Bill #" + old.BillNo, due, customer);
                }
                tx.Commit();
                return GetBill(billId);
            }
        }

        public BillRecord GetBill(long id)
        {
            var rows = Query("SELECT b.*, p.name AS party_name FROM bills b LEFT JOIN parties p ON p.id=b.party_id WHERE b.id=@p0", id);
            return rows.Count == 0 ? null : MapBill(rows[0], true);
        }
        public List<BillRecord> PreviousBills(string search, int limit)
        {
            var list = new List<BillRecord>();
            var rows = string.IsNullOrWhiteSpace(search)
                ? Query("SELECT b.*, p.name AS party_name FROM bills b LEFT JOIN parties p ON p.id=b.party_id ORDER BY b.id DESC LIMIT @p0", limit)
                : Query("SELECT b.*, p.name AS party_name FROM bills b LEFT JOIN parties p ON p.id=b.party_id WHERE CAST(b.bill_no AS TEXT) LIKE @p0 OR b.customer_name LIKE @p1 OR p.name LIKE @p1 ORDER BY b.id DESC LIMIT @p2",
                    "%" + search.Trim() + "%", "%" + search.Trim() + "%", limit);
            foreach (var r in rows) list.Add(MapBill(r, false));
            return list;
        }
        public BillRecord LastBill()
        {
            var rows = Query("SELECT b.*, p.name AS party_name FROM bills b LEFT JOIN parties p ON p.id=b.party_id ORDER BY b.id DESC LIMIT 1");
            return rows.Count == 0 ? null : MapBill(rows[0], true);
        }
        private BillRecord MapBill(Dictionary<string, object> r, bool withLines)
        {
            var b = new BillRecord
            {
                Id = L(r, "id"), BillNo = L(r, "bill_no"), Date = Dt(r, "date") ?? DateTime.Now,
                Type = (BillType)L(r, "type"), CustomerName = S(r, "customer_name"),
                PartyId = r["party_id"] == null ? (long?)null : L(r, "party_id"), PartyName = S(r, "party_name"),
                UserName = S(r, "user_name"), Gross = M(r, "gross_paisa"), Discount = M(r, "discount_paisa"),
                SalesTax = M(r, "sales_tax_paisa"), Total = M(r, "total_paisa"), Cash = M(r, "cash_paisa"),
                Paid = M(r, "paid_paisa"), Status = S(r, "status"),
                DiscountPct = r.ContainsKey("bill_discount_bp") && r["bill_discount_bp"] != null
                    ? L(r, "bill_discount_bp") / 100m : 0m,
                DiscountUseAmount = r.ContainsKey("bill_discount_use_amount") &&
                    r["bill_discount_use_amount"] != null && L(r, "bill_discount_use_amount") != 0,
                BillDiscountAmount = r.ContainsKey("bill_discount_amount_paisa") &&
                    r["bill_discount_amount_paisa"] != null
                    ? M(r, "bill_discount_amount_paisa") : 0m,
                GstPct = r.ContainsKey("gst_bp") && r["gst_bp"] != null
                    ? L(r, "gst_bp") / 100m : 0m,
                GstAmount = r.ContainsKey("gst_paisa") && r["gst_paisa"] != null
                    ? M(r, "gst_paisa") : 0m
            };
            if (withLines)
                foreach (var i in Query("SELECT * FROM bill_items WHERE bill_id=@p0 ORDER BY id", b.Id))
                {
                    var line = new BillLine
                    {
                        MedicineId = L(i, "medicine_id"), Name = S(i, "name"), Pack = S(i, "pack"),
                        UnitsPerPack = Math.Max(1, (int)L(i, "units_per_pack")),
                        Rate = M(i, "rate_paisa"), DiscountPct = L(i, "discount_bp") / 100m,
                        DiscountPct2 = i.ContainsKey("discount_bp2") && i["discount_bp2"] != null ? L(i, "discount_bp2") / 100m : 0m,
                        GstPct = i.ContainsKey("gst_bp") && i["gst_bp"] != null ? L(i, "gst_bp") / 100m : 0m,
                        SalesTaxPerUnit = M(i, "sales_tax_paisa"), CostPerUnit = M(i, "cost_paisa")
                    };
                    ReadPackLoose(i, line);
                    b.Lines.Add(line);
                }
            return b;
        }
        // Full-bill sales return: stock back to original batches, party credited.
        public long SalesReturn(long billId, string reason)
        {
            var bill = GetBill(billId);
            if (bill == null) throw new ArgumentException("Bill nahi mila.");
            if (bill.Status == "Returned") throw new InvalidOperationException("Ye bill pehle hi return ho chuka hai.");
            using (var tx = _conn.BeginTransaction())
            {
                // Ek hi UPDATE mein saara stock asal batches mein wapis
                // (pehle har allocation par alag query chalti thi).
                Exec("UPDATE batches SET qty_units=qty_units+COALESCE(" +
                     "(SELECT SUM(a.qty_units) FROM bill_item_batches a " +
                     " JOIN bill_items i ON i.id=a.bill_item_id " +
                     " WHERE i.bill_id=@p0 AND a.batch_id=batches.id),0) " +
                     "WHERE id IN (SELECT a.batch_id FROM bill_item_batches a " +
                     " JOIN bill_items i ON i.id=a.bill_item_id WHERE i.bill_id=@p0)",
                     billId);
                foreach (var l in bill.Lines)
                    LogMovement(l.MedicineId, "Return", "Bill #" + bill.BillNo,
                        l.UnitsOut, 0, reason);
                Exec("UPDATE bills SET status='Returned' WHERE id=@p0", billId);
                Exec("INSERT INTO sales_returns(bill_id,date,total_paisa,reason) VALUES(@p0,@p1,@p2,@p3)",
                    billId, Iso(DateTime.Now), Money.ToPaisa(bill.Total), reason);
                long id = LastId();
                if (bill.PartyId.HasValue)
                {
                    decimal due = bill.Total - bill.Paid;
                    if (due != 0m) PartyLedgerAdd(bill.PartyId.Value, "SalesReturn", "Bill #" + bill.BillNo, -due, reason);
                }
                tx.Commit(); return id;
            }
        }

        // Per-party, per-item rate history (SeaSoft parity): every rate charged to this party for this medicine.
        public List<RateHistoryRow> RateHistory(long partyId, long medicineId, int limit)
        {
            var list = new List<RateHistoryRow>();
            foreach (var r in Query(
                "SELECT b.date, b.bill_no, i.qty, i.is_box, i.pack_qty, i.loose_qty, i.free_qty, i.free_loose, i.rate_paisa, i.discount_bp, i.discount_bp2 FROM bill_items i " +
                "JOIN bills b ON b.id=i.bill_id WHERE b.party_id=@p0 AND i.medicine_id=@p1 AND b.status<>'Returned' " +
                "ORDER BY b.date DESC, b.id DESC LIMIT @p2", partyId, medicineId, limit))
                list.Add(new RateHistoryRow { Date = Dt(r, "date") ?? DateTime.Now, BillNo = L(r, "bill_no"),
                    PackQty = r["pack_qty"] != null ? (int)L(r, "pack_qty") : (int)L(r, "qty"),
                    LooseQty = (int)L(r, "loose_qty"),
                    FreeLooseQty = (int)L(r, "free_loose"), FreeQty = r["free_qty"] != null ? (int)L(r, "free_qty") : 0,
                    Rate = M(r, "rate_paisa"), DiscountPct = L(r, "discount_bp") / 100m,
                    DiscountPct2 = r["discount_bp2"] != null ? L(r, "discount_bp2") / 100m : 0m });
            return list;
        }

        // F8: is dawai ki har purchase ka rate — latest sab se
        // oopar (FAISAL: har bar jab purchase kya, latest ooper).
        public List<PurchaseRateHistoryRow> PurchaseRateHistory(long medicineId, int limit)
        {
            var list = new List<PurchaseRateHistoryRow>();
            foreach (var r in Query(
                "SELECT p.id AS purchase_id, p.date, p.discount_bp AS whole_bp, " +
                "s.name AS supplier_name, i.qty, i.is_box, i.free_qty, i.free_loose, i.extra_loose, i.qty_units, " +
                "i.units_per_pack, i.discount_bp, i.discount_bp2, i.gst_bp, i.rate_paisa, i.cost_paisa, i.amount_paisa, " +
                "m.retail_paisa AS med_retail, m.wholesale_paisa AS med_wholesale, m.cost_paisa AS med_cost " +
                "FROM purchase_items i JOIN purchases p ON p.id=i.purchase_id " +
                "LEFT JOIN suppliers s ON s.id=p.supplier_id " +
                "LEFT JOIN medicines m ON m.id=i.medicine_id " +
                "WHERE i.medicine_id=@p0 " +
                "ORDER BY p.date DESC, p.id DESC, i.id DESC LIMIT @p1", medicineId, limit))
            {
                bool migrated = r["qty"] != null;
                list.Add(new PurchaseRateHistoryRow
                {
                    Date = Dt(r, "date") ?? DateTime.Now,
                    PurchaseId = L(r, "purchase_id"),
                    SupplierName = S(r, "supplier_name"),
                    Qty = migrated ? (int)L(r, "qty") : (int)L(r, "qty_units"),
                    IsBox = migrated && L(r, "is_box") != 0,
                    ExtraLoose = (int)L(r, "extra_loose"), FreeLooseQty = (int)L(r, "free_loose"),
                    FreeQty = migrated ? (int)L(r, "free_qty") : 0,
                    UnitsPerPack = migrated
                        ? Math.Max(1, (int)L(r, "units_per_pack")) : 1,
                    CostRate = migrated ? M(r, "rate_paisa") : M(r, "cost_paisa"),
                    DiscountPct = migrated ? L(r, "discount_bp") / 100m : 0m,
                    DiscountPct2 = r["discount_bp2"] != null ? L(r, "discount_bp2") / 100m : 0m,
                    WholeDiscountPct = r["whole_bp"] != null ? L(r, "whole_bp") / 100m : 0m,
                    GstPct = r["gst_bp"] != null ? L(r, "gst_bp") / 100m : 0m,
                    Amount = r["amount_paisa"] != null ? M(r, "amount_paisa") : 0m,
                    // F8 TP display: mojooda Retail/TP rates.
                    RetailRate = r["med_retail"] != null ? M(r, "med_retail") : 0m,
                    TpRate = r["med_wholesale"] != null && M(r, "med_wholesale") > 0
                        ? M(r, "med_wholesale")
                        : (r["med_cost"] != null ? M(r, "med_cost") : 0m)
                });
            }
            return list;
        }

        // ---------- Drafts ----------
        public long SaveDraft(long draftId, BillType type, string customer, long? partyId, decimal discountPct, IList<BillLine> lines)
        {
            return SaveDraft(draftId, type, customer, partyId, discountPct, 0m, false, lines);
        }

        // Discount Rs mein ho to waisa hi save ho — % mein badalne
        // se draft ka total badal jata tha.
        public long SaveDraft(long draftId, BillType type, string customer, long? partyId,
            decimal discountPct, decimal discountAmount, bool useAmount, IList<BillLine> lines)
        {
            return SaveDraft(draftId, type, customer, partyId,
                discountPct, discountAmount, useAmount, lines, 0m);
        }
        public long SaveDraft(long draftId, BillType type, string customer, long? partyId,
            decimal discountPct, decimal discountAmount, bool useAmount, IList<BillLine> lines,
            decimal gstPct)
        {
            ValidateGst(gstPct);
            if (type == BillType.WalkIn) partyId = null;
            using (var tx = _conn.BeginTransaction())
            {
                if (draftId == 0)
                {
                    Exec("INSERT INTO drafts(updated,type,customer_name,party_id,discount_bp,discount_use_amount,discount_amount_paisa,gst_bp) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",
                        Iso(DateTime.Now), (int)type, customer, partyId, (long)Math.Round(discountPct * 100m),
                        useAmount ? 1 : 0, Money.ToPaisa(Math.Max(0m, discountAmount)),
                        (long)Math.Round(Gst.Clamp(gstPct) * 100m));
                    draftId = LastId();
                }
                else
                {
                    Exec("UPDATE drafts SET updated=@p0,type=@p1,customer_name=@p2,party_id=@p3,discount_bp=@p4,discount_use_amount=@p5,discount_amount_paisa=@p6,gst_bp=@p7 WHERE id=@p8",
                        Iso(DateTime.Now), (int)type, customer, partyId, (long)Math.Round(discountPct * 100m),
                        useAmount ? 1 : 0, Money.ToPaisa(Math.Max(0m, discountAmount)),
                        (long)Math.Round(Gst.Clamp(gstPct) * 100m), draftId);
                    Exec("DELETE FROM draft_items WHERE draft_id=@p0", draftId);
                }
                foreach (var l in lines)
                    Exec("INSERT INTO draft_items(draft_id,medicine_id,name,pack,qty,is_box,pack_qty,loose_qty,free_qty,units_per_pack,rate_paisa,discount_bp,sales_tax_paisa,cost_paisa,discount_bp2,gst_bp,free_loose) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16)",
                        draftId, l.MedicineId, l.Name, l.Pack, l.Qty, l.IsBox ? 1 : 0, l.PackQty, l.LooseQty, l.FreeQty, l.UnitsPerPack,
                        Money.ToPaisa(l.Rate), (long)Math.Round(l.DiscountPct * 100m), Money.ToPaisa(l.SalesTaxPerUnit), Money.ToPaisa(l.CostPerUnit), (long)Math.Round(l.DiscountPct2 * 100m),
                        (long)Math.Round(Gst.Clamp(l.GstPct) * 100m), l.FreeLooseQty);
                tx.Commit(); return draftId;
            }
        }
        public List<DraftRecord> ListDrafts()
        {
            // Ek query mein drafts + un ki lines (pehle har draft par
            // alag query — drafts zyada hon to screen sust parti thi).
            var list = new List<DraftRecord>();
            var byId = new Dictionary<long, DraftRecord>();
            foreach (var r in Query(
                "SELECT d.id AS draft_id, d.updated, d.type, d.customer_name, d.party_id, " +
                "d.discount_bp AS draft_discount_bp, d.discount_use_amount AS draft_use_amount, " +
                "d.discount_amount_paisa AS draft_discount_amount, " +
                "d.gst_bp AS draft_gst_bp, i.* FROM drafts d " +
                "LEFT JOIN draft_items i ON i.draft_id=d.id " +
                "ORDER BY d.updated DESC, d.id DESC, i.id"))
            {
                long draftId = L(r, "draft_id");
                DraftRecord d;
                if (!byId.TryGetValue(draftId, out d))
                {
                    d = new DraftRecord
                    {
                        Id = draftId, Updated = Dt(r, "updated") ?? DateTime.Now,
                        Type = (BillType)L(r, "type"),
                        CustomerName = S(r, "customer_name"),
                        PartyId = r["party_id"] == null ? (long?)null : L(r, "party_id"),
                        DiscountPct = L(r, "draft_discount_bp") / 100m,
                        DiscountUseAmount = r.ContainsKey("draft_use_amount") &&
                            r["draft_use_amount"] != null && L(r, "draft_use_amount") != 0,
                        DiscountAmount = r.ContainsKey("draft_discount_amount") &&
                            r["draft_discount_amount"] != null
                            ? M(r, "draft_discount_amount") : 0m,
                        GstPct = r.ContainsKey("draft_gst_bp") &&
                            r["draft_gst_bp"] != null
                            ? L(r, "draft_gst_bp") / 100m : 0m
                    };
                    byId[draftId] = d;
                    list.Add(d);
                }
                if (r["id"] == null) continue; // khaali draft, koi line nahi
                var line = new BillLine
                {
                    MedicineId = L(r, "medicine_id"), Name = S(r, "name"), Pack = S(r, "pack"),
                    UnitsPerPack = Math.Max(1, (int)L(r, "units_per_pack")),
                    Rate = M(r, "rate_paisa"), DiscountPct = L(r, "discount_bp") / 100m,
                    DiscountPct2 = r.ContainsKey("discount_bp2") && r["discount_bp2"] != null ? L(r, "discount_bp2") / 100m : 0m,
                    GstPct = r.ContainsKey("gst_bp") && r["gst_bp"] != null ? L(r, "gst_bp") / 100m : 0m,
                    SalesTaxPerUnit = M(r, "sales_tax_paisa"), CostPerUnit = M(r, "cost_paisa")
                };
                ReadPackLoose(r, line);
                d.Lines.Add(line);
            }
            foreach (var d in list)
                d.Total = Calculator.Compute(d.Lines, d.DiscountPct,
                    d.DiscountAmount, d.DiscountUseAmount, 0m, d.GstPct).Total;
            return list;
        }
        public void DeleteDraft(long id)
        { Exec("DELETE FROM draft_items WHERE draft_id=@p0", id); Exec("DELETE FROM drafts WHERE id=@p0", id); }

        // ---------- Reports ----------
        public List<ReportRow> SalesReport(DateTime from, DateTime to, string groupBy)
        {
            string fmt = groupBy == "month" ? "%Y-%m" : "%Y-%m-%d";
            var list = new List<ReportRow>();
            foreach (var r in Query(
                "SELECT strftime('" + fmt + "',date) AS label, COUNT(*) AS bills, SUM(total_paisa) AS sales, SUM(profit_paisa) AS profit " +
                "FROM bills WHERE date>=@p0 AND date<@p1 AND status<>'Returned' GROUP BY label ORDER BY label",
                Iso(from.Date), Iso(to.Date.AddDays(1))))
                list.Add(new ReportRow { Label = S(r, "label"), Bills = (int)L(r, "bills"), Sales = M(r, "sales"), Profit = M(r, "profit") });
            return list;
        }
        public decimal TodaySales()
        {
            var v = Scalar("SELECT COALESCE(SUM(total_paisa),0) FROM bills WHERE date>=@p0 AND status<>'Returned'", Iso(DateTime.Today));
            return Money.FromPaisa(Convert.ToInt64(v));
        }

        // Full downloadable report for a period (daily / weekly / monthly / custom).
        // Sales figures exclude returned bills; returns are counted on the return date.
        public ReportData BuildReport(DateTime from, DateTime to)
        {
            from = from.Date; to = to.Date;
            if (to < from) { var tmp = from; from = to; to = tmp; }
            var r = new ReportData
            {
                From = from, To = to, Generated = DateTime.Now,
                PharmacyName = GetSetting("pharmacy_name", ""),
                PharmacyAddress = GetSetting("pharmacy_address", ""),
                PharmacyPhone = GetSetting("pharmacy_phone", ""),
                PeriodLabel = from == to
                    ? from.ToString("dd MMM yyyy (dddd)", CultureInfo.InvariantCulture)
                    : from.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) + " - " +
                      to.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
            };
            string lo = Iso(from), hi = Iso(to.AddDays(1));

            var byDay = new Dictionary<string, ReportDayRow>();
            foreach (var row in Query(
                "SELECT substr(date,1,10) AS d, COUNT(*) AS bills, SUM(total_paisa) AS sales, " +
                "SUM(gross_paisa) AS gross, SUM(discount_paisa) AS discount, SUM(sales_tax_paisa) AS tax, " +
                "SUM(COALESCE(gst_paisa,0)) AS gst, " +
                "SUM(profit_paisa) AS profit, " +
                "SUM(CASE WHEN type=1 THEN 1 ELSE 0 END) AS ws_bills, " +
                "SUM(CASE WHEN type=1 THEN total_paisa ELSE 0 END) AS ws_sales " +
                "FROM bills WHERE date>=@p0 AND date<@p1 AND status<>'Returned' GROUP BY d ORDER BY d", lo, hi))
            {
                var day = new ReportDayRow
                {
                    Date = DateTime.ParseExact(S(row, "d"), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Bills = (int)L(row, "bills"), Sales = M(row, "sales"), Profit = M(row, "profit"),
                    Discount = M(row, "discount"), SalesTax = M(row, "tax"),
                    Gst = M(row, "gst")
                };
                byDay[S(row, "d")] = day;
                r.Bills += day.Bills; r.Sales += day.Sales; r.Profit += day.Profit;
                r.Discount += day.Discount; r.SalesTax += day.SalesTax;
                r.Gst += day.Gst; r.Gross += M(row, "gross");
                r.WholesaleBills += (int)L(row, "ws_bills"); r.WholesaleSales += M(row, "ws_sales");
            }
            // Purchase GST (input) usi period ka — report summary mein.
            r.PurchaseGst = Money.FromPaisa(Convert.ToInt64(Scalar(
                "SELECT COALESCE(SUM(COALESCE(gst_paisa,0)),0) FROM purchases " +
                "WHERE date>=@p0 AND date<@p1", lo, hi)));
            r.WalkInBills = r.Bills - r.WholesaleBills;
            r.WalkInSales = r.Sales - r.WholesaleSales;

            foreach (var row in Query(
                "SELECT substr(date,1,10) AS d, COUNT(*) AS n, SUM(total_paisa) AS amt " +
                "FROM sales_returns WHERE date>=@p0 AND date<@p1 GROUP BY d ORDER BY d", lo, hi))
            {
                r.ReturnsCount += (int)L(row, "n"); r.ReturnsAmount += M(row, "amt");
                ReportDayRow day;
                if (!byDay.TryGetValue(S(row, "d"), out day))
                {
                    day = new ReportDayRow { Date = DateTime.ParseExact(S(row, "d"), "yyyy-MM-dd", CultureInfo.InvariantCulture) };
                    byDay[S(row, "d")] = day;
                }
                day.Returns = (int)L(row, "n"); day.ReturnsAmount = M(row, "amt");
            }

            // Day-by-day rows for every date in range (zero-sale days included),
            // capped so a very long custom range stays readable.
            if ((to - from).TotalDays <= 366)
                for (var d = from; d <= to; d = d.AddDays(1))
                {
                    ReportDayRow day;
                    r.Days.Add(byDay.TryGetValue(IsoD(d), out day) ? day : new ReportDayRow { Date = d });
                }
            else
            {
                var keys = new List<string>(byDay.Keys); keys.Sort();
                foreach (var k in keys) r.Days.Add(byDay[k]);
            }

            if (r.IsDaily)
                foreach (var row in Query(
                    "SELECT b.*, p.name AS party_name FROM bills b LEFT JOIN parties p ON p.id=b.party_id " +
                    "WHERE b.date>=@p0 AND b.date<@p1 ORDER BY b.bill_no", lo, hi))
                    r.BillList.Add(new ReportBillRow
                    {
                        BillNo = L(row, "bill_no"), Date = Dt(row, "date") ?? from,
                        Type = (BillType)L(row, "type"),
                        Customer = !string.IsNullOrEmpty(S(row, "party_name")) ? S(row, "party_name")
                            : (!string.IsNullOrEmpty(S(row, "customer_name")) ? S(row, "customer_name") : "Walk-in"),
                        Total = M(row, "total_paisa"), Discount = M(row, "discount_paisa"),
                        SalesTax = M(row, "sales_tax_paisa"),
                        Gst = row.ContainsKey("gst_paisa") && row["gst_paisa"] != null
                            ? M(row, "gst_paisa") : 0m,
                        Status = S(row, "status")
                    });

            foreach (var row in Query(
                "SELECT i.name AS name, SUM(i.units_sold) AS units, SUM(i.amount_paisa) AS amt " +
                "FROM bill_items i JOIN bills b ON b.id=i.bill_id " +
                "WHERE b.date>=@p0 AND b.date<@p1 AND b.status<>'Returned' " +
                "GROUP BY i.name ORDER BY amt DESC LIMIT 10", lo, hi))
                r.TopMedicines.Add(new ReportTopMedicine
                { Name = S(row, "name"), Units = (int)L(row, "units"), Amount = M(row, "amt") });

            foreach (var p in ListParties())
            {
                if (p.Balance == 0m) continue;
                r.PartyBalances.Add(new ReportPartyBalance { Name = p.Name, Phone = p.Phone, Balance = p.Balance });
                if (p.Balance > 0m) r.TotalUdhaar += p.Balance;
            }
            r.PartyBalances.Sort(delegate(ReportPartyBalance a, ReportPartyBalance b)
            { return b.Balance.CompareTo(a.Balance); });
            return r;
        }

        // ---------- Seed ----------
        public void SeedIfEmpty()
        {
            if (CountMedicines() > 0) return;
            var seed = SeedData.Medicines();
            ImportMedicines(seed, null);
            foreach (var m in SearchMedicines("", 100)) AddStock(m.Id, 200, "OPENING", DateTime.Today.AddMonths(18), Calculator.PerUnitRate(m.CostRate, m.UnitsPerPack), "Opening");
            SetSetting("seeded", "1");
        }
    }
}
