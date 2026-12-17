using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Reflection;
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
        // Provider pooling (System.Data.SQLite / Microsoft.Data.Sqlite
        // dono default ON) band connection ko pool mein zinda rakhta
        // hai — file handle aur -wal/-shm band nahi hote, to restore
        // apni hi wal/shm dekh kar hamesha "Close other sessions"
        // par ruk jata tha. Pool saaf karne se asal close hota hai;
        // doosri asal session ho to us ki wal/shm phir bhi rahegi
        // aur restore wahan rukega (safety waisi hi).
        private static void ClearConnectionPools(Type connType)
        {
            if (connType == null) return;
            try
            {
                var m = connType.GetMethod("ClearAllPools",
                    BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (m != null) m.Invoke(null, null);
            }
            catch { }
        }
        private void CloseAndClearPools()
        {
            if (_conn == null) return;
            var connType = _conn.GetType();
            try { _conn.Close(); } catch { }
            _conn.Dispose(); _conn = null;
            ClearConnectionPools(connType);
        }
        public void Dispose() { if (_conn != null) { Checkpoint(); CloseAndClearPools(); } }
        public void CloseForBackup() { if (_conn != null) { Checkpoint(); CloseAndClearPools(); } }
        public void Reopen()
        {
            if (_conn == null)
            {
                _conn = _factory(); _conn.Open();
                Exec("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;");
                CreateSchema();
                // Restore ke baad file badal chuki hoti hai — purana
                // search index nayi dawaiyon ko chhupa / ghayab
                // dawaiyan dikha sakta tha.
                InvalidateSearchIndex();
            }
        }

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
            // Migration/backfill ki tabdeeliyan undo history
            // mein na jayen — triggers pehle hatao, aakhir mein
            // InstallUndo naye columns ke hisaab se dobara lagayega.
            DropUndoTriggers();
            string[] ddl = {
            "CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT)",
            "CREATE TABLE IF NOT EXISTS users(id INTEGER PRIMARY KEY, name TEXT UNIQUE NOT NULL, role INTEGER NOT NULL, pass_hash TEXT, pass_salt TEXT)",
            "CREATE TABLE IF NOT EXISTS medicines(id INTEGER PRIMARY KEY, code TEXT UNIQUE, name TEXT NOT NULL, name_lower TEXT NOT NULL, generic TEXT, generic_lower TEXT, generic_code TEXT, company TEXT, company_code TEXT, pack TEXT, units_per_pack INTEGER NOT NULL DEFAULT 1, retail_paisa INTEGER NOT NULL DEFAULT 0, wholesale_paisa INTEGER NOT NULL DEFAULT 0, cost_paisa INTEGER NOT NULL DEFAULT 0, barcode TEXT, low_stock INTEGER NOT NULL DEFAULT 10, sales_tax_paisa INTEGER NOT NULL DEFAULT 0, item_group TEXT, discount_bp INTEGER NOT NULL DEFAULT 0, discount_bp2 INTEGER NOT NULL DEFAULT 0, gst_bp INTEGER NOT NULL DEFAULT 0, lock_for_sale INTEGER NOT NULL DEFAULT 0)",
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
            "CREATE INDEX IF NOT EXISTS ix_mov_med ON stock_movements(medicine_id, date, id)",
            // Hold Invoice (purchase) + Cash book (Cash In/Out/Expense)
            "CREATE TABLE IF NOT EXISTS purchase_holds(id INTEGER PRIMARY KEY, updated TEXT, supplier_id INTEGER, doc_no TEXT, doc_date TEXT, discount_bp INTEGER DEFAULT 0, paid_paisa INTEGER DEFAULT 0, total_paisa INTEGER DEFAULT 0)",
            "CREATE TABLE IF NOT EXISTS purchase_hold_items(id INTEGER PRIMARY KEY, hold_id INTEGER NOT NULL, medicine_id INTEGER, name TEXT, pack TEXT, product_code TEXT, qty INTEGER, is_box INTEGER, extra_loose INTEGER DEFAULT 0, free_qty INTEGER, free_loose INTEGER DEFAULT 0, units_per_pack INTEGER, rate_paisa INTEGER, discount_bp INTEGER DEFAULT 0, discount_bp2 INTEGER DEFAULT 0, gst_bp INTEGER DEFAULT 0, batch_no TEXT, expiry TEXT)",
            "CREATE TABLE IF NOT EXISTS cash_entries(id INTEGER PRIMARY KEY, date TEXT, kind TEXT, amount_paisa INTEGER NOT NULL, note TEXT, user_name TEXT)",
            "CREATE INDEX IF NOT EXISTS ix_cash_date ON cash_entries(date)"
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
                // FAISAL: invoice number/date haath se badal sakte
                // hain — draft mein bhi wahi save rahe.
                if (dcols.Count > 0 && !dcols.Contains("invoice_no"))
                    Exec("ALTER TABLE drafts ADD COLUMN invoice_no INTEGER");
                if (dcols.Count > 0 && !dcols.Contains("bill_date"))
                    Exec("ALTER TABLE drafts ADD COLUMN bill_date TEXT");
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
                if (mcols.Count > 0 && !mcols.Contains("lock_for_sale"))
                    Exec("ALTER TABLE medicines ADD COLUMN lock_for_sale INTEGER DEFAULT 0");
            }
            MigratePurchases();
            Exec("CREATE INDEX IF NOT EXISTS ix_purchase_batch ON purchase_items(batch_id)");
            Exec("CREATE INDEX IF NOT EXISTS ix_purchase_med ON purchase_items(medicine_id, purchase_id)");
            Exec("CREATE INDEX IF NOT EXISTS ix_purchase_supplier_day ON purchases(supplier_id,date)");
            BackfillStockMovements();
            // Admin password Settings se khatam kiya ja sakta hai.
            // Khatam ho to restart/restore par admin123 khud wapis
            // na lag jaye; sirf nayi DB (ya password on magar hash
            // ghayab) par default password banta hai.
            if (GetSetting("admin_password_enabled", "1") != "0" &&
                Scalar("SELECT value FROM settings WHERE key='admin_pass_hash'") == null)
                SetAdminPassword("admin123");
            // Pharmacy name optional hai (FAISAL): fresh install par khaali,
            // setup_done flag batata hai ke pehli setup ho chuki hai ya nahi.
            Exec("INSERT OR IGNORE INTO settings(key,value) VALUES('pharmacy_name',''),('pharmacy_setup_done','0'),('next_bill_no','1'),('seeded','0')");
            InstallUndo();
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
            // Doc No / Doc Date (SeaSoft supplier invoice)
            if (!pcols.Contains("doc_no")) Exec("ALTER TABLE purchases ADD COLUMN doc_no TEXT");
            if (!pcols.Contains("doc_date")) Exec("ALTER TABLE purchases ADD COLUMN doc_date TEXT");
            Exec("UPDATE purchases SET gross_paisa=total_paisa WHERE gross_paisa IS NULL");

            var icols = new HashSet<string>();
            foreach (var r in Query("PRAGMA table_info(purchase_items)")) icols.Add(S(r, "name"));
            string[] add = { "name TEXT", "pack TEXT", "qty INTEGER", "is_box INTEGER",
                "free_qty INTEGER", "free_loose INTEGER NOT NULL DEFAULT 0", "extra_loose INTEGER NOT NULL DEFAULT 0", "units_per_pack INTEGER", "discount_bp INTEGER", "product_code TEXT",
                "rate_paisa INTEGER", "amount_paisa INTEGER", "batch_id INTEGER",
                // Purchase ka kitna stock SHORT offset mein gaya —
                // delete/modify par wahi hisaab wapis ho.
                "short_offset INTEGER NOT NULL DEFAULT 0" };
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
        // Admin password on/off (FAISAL): Settings se khatam karen
        // to login par password nahi manga jata. Khatam karne par
        // purana hash bhi mita diya jata hai; dobara lagana ho to
        // naya password set karna hoga.
        public bool AdminPasswordEnabled
        {
            get { return GetSetting("admin_password_enabled", "1") != "0"; }
        }
        public void SetAdminPassword(string password)
        {
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("Admin password khaali nahi ho sakta.");
            var salt = NewSalt();
            SetSetting("admin_pass_salt", salt);
            SetSetting("admin_pass_hash", Hash(password, salt));
            SetSetting("admin_password_enabled", "1");
        }
        public void DisableAdminPassword(string currentPassword)
        {
            if (!AdminPasswordEnabled) return;
            if (!CheckAdminPassword(currentPassword))
                throw new ArgumentException("Mojooda password ghalat hai.");
            using (var tx = _conn.BeginTransaction())
            {
                SetSetting("admin_password_enabled", "0");
                Exec("DELETE FROM settings WHERE key IN ('admin_pass_hash','admin_pass_salt')");
                tx.Commit();
            }
        }
        public bool CheckAdminPassword(string password)
        {
            if (!AdminPasswordEnabled || string.IsNullOrEmpty(password)) return false;
            string hash = GetSetting("admin_pass_hash", "");
            return hash.Length > 0 &&
                Hash(password, GetSetting("admin_pass_salt", "")) == hash;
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
                LockForSale = r.ContainsKey("lock_for_sale") && r["lock_for_sale"] != null && L(r, "lock_for_sale") != 0,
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
            if (m.RetailRate < 0m || m.WholesaleRate < 0m || m.CostRate < 0m)
                throw new ArgumentException("Rate negative nahi ho sakta — retail/TP/cost rate sahi likhen.");
            if (m.SalesTaxPerUnit < 0m)
                throw new ArgumentException("Sales tax negative nahi ho sakta.");
            if (m.LowStockThreshold < 0)
                throw new ArgumentException("Low stock limit negative nahi ho sakti.");
            object[] a = {
                string.IsNullOrWhiteSpace(m.Code) ? null : m.Code.Trim(), m.Name.Trim(), m.Name.Trim().ToLowerInvariant(),
                m.Generic, (m.Generic ?? "").ToLowerInvariant(), m.GenericCode, m.Company, m.CompanyCode, m.Pack,
                Math.Max(1, m.UnitsPerPack), Money.ToPaisa(m.RetailRate), Money.ToPaisa(m.WholesaleRate),
                Money.ToPaisa(m.CostRate), string.IsNullOrWhiteSpace(m.Barcode) ? null : m.Barcode.Trim(),
                m.LowStockThreshold, Money.ToPaisa(m.SalesTaxPerUnit), m.ItemGroup,
                (long)Math.Round(m.DiscountPct * 100m, 0, MidpointRounding.AwayFromZero),
                (long)Math.Round(m.DiscountPct2 * 100m, 0, MidpointRounding.AwayFromZero),
                (long)Math.Round(m.GstPct * 100m, 0, MidpointRounding.AwayFromZero),
                m.LockForSale ? 1 : 0 };
            InvalidateSearchIndex();
            if (m.Id == 0)
            {
                Exec("INSERT INTO medicines(code,name,name_lower,generic,generic_lower,generic_code,company,company_code,pack,units_per_pack,retail_paisa,wholesale_paisa,cost_paisa,barcode,low_stock,sales_tax_paisa,item_group,discount_bp,discount_bp2,gst_bp,lock_for_sale) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16,@p17,@p18,@p19,@p20)", a);
                return LastId();
            }
            var args = new List<object>(a); args.Add(m.Id);
            InvalidateSearchIndex();
            Exec("UPDATE medicines SET code=@p0,name=@p1,name_lower=@p2,generic=@p3,generic_lower=@p4,generic_code=@p5,company=@p6,company_code=@p7,pack=@p8,units_per_pack=@p9,retail_paisa=@p10,wholesale_paisa=@p11,cost_paisa=@p12,barcode=@p13,low_stock=@p14,sales_tax_paisa=@p15,item_group=@p16,discount_bp=@p17,discount_bp2=@p18,gst_bp=@p19,lock_for_sale=@p20 WHERE id=@p21", args.ToArray());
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

        // Bulk import (Excel/CSV rows already mapped to Medicine).
        // Identity: code, else barcode, else name. Preview aur asal
        // import ek hi engine chalate hain (simulate flag), is liye
        // preview ki gin-ti (nayi/update/skip/duplicate) asal import
        // se hamesha milti hai — file ke andar duplicate, barcode
        // match, aur ek naam do code wale case samait.
        public ImportResult ImportMedicines(IList<Medicine> meds, Action<int, int> progress)
        {
            using (var tx = _conn.BeginTransaction())
            {
                var res = ImportCore(meds, progress, false);
                tx.Commit();
                return res;
            }
        }
        public ImportResult PreviewImport(IList<Medicine> meds)
        {
            return ImportCore(meds, null, true);
        }

        private static Medicine CloneMedicine(Medicine m)
        {
            return new Medicine
            {
                Id = m.Id, Code = m.Code, Name = m.Name, Generic = m.Generic,
                GenericCode = m.GenericCode, Company = m.Company,
                CompanyCode = m.CompanyCode, Pack = m.Pack,
                UnitsPerPack = m.UnitsPerPack, RetailRate = m.RetailRate,
                WholesaleRate = m.WholesaleRate, CostRate = m.CostRate,
                Barcode = m.Barcode, LowStockThreshold = m.LowStockThreshold,
                SalesTaxPerUnit = m.SalesTaxPerUnit, ItemGroup = m.ItemGroup,
                DiscountPct = m.DiscountPct, DiscountPct2 = m.DiscountPct2,
                GstPct = m.GstPct, LockForSale = m.LockForSale
            };
        }

        // Rates-only import mojooda dawai ki baqi maloomat na udaye:
        // file mein column na ho / khaali / 0 / default ho to purani
        // value mehfooz, asal nayi value ho to wahi lagegi. (Isi
        // liye wholesale ka 85% andaza RowsToMedicines mein nahi,
        // sirf nayi dawai par yahan lagta hai — warna file mein TP
        // na hone par asal TP 85% se badal jata tha.)
        private static Medicine MergeImported(Medicine existing, Medicine incoming)
        {
            var m = CloneMedicine(incoming);
            m.Id = existing.Id;
            m.Name = incoming.Name.Trim();
            if (string.IsNullOrWhiteSpace(m.Code)) m.Code = existing.Code;
            if (string.IsNullOrWhiteSpace(m.Generic)) m.Generic = existing.Generic;
            if (string.IsNullOrWhiteSpace(m.GenericCode)) m.GenericCode = existing.GenericCode;
            if (string.IsNullOrWhiteSpace(m.Company)) m.Company = existing.Company;
            if (string.IsNullOrWhiteSpace(m.CompanyCode)) m.CompanyCode = existing.CompanyCode;
            if (string.IsNullOrWhiteSpace(m.Pack)) m.Pack = existing.Pack;
            if (string.IsNullOrWhiteSpace(m.Barcode)) m.Barcode = existing.Barcode;
            if (string.IsNullOrWhiteSpace(m.ItemGroup)) m.ItemGroup = existing.ItemGroup;
            if (m.UnitsPerPack <= 1 && existing.UnitsPerPack > 1)
                m.UnitsPerPack = existing.UnitsPerPack;
            if (m.RetailRate == 0m) m.RetailRate = existing.RetailRate;
            if (m.WholesaleRate == 0m) m.WholesaleRate = existing.WholesaleRate;
            if (m.CostRate == 0m) m.CostRate = existing.CostRate;
            if (m.SalesTaxPerUnit == 0m) m.SalesTaxPerUnit = existing.SalesTaxPerUnit;
            // Low stock ka default 10 hai; file mein ye column hota
            // hi nahi, to 10 ka matlab "nahi diya" — set ki hui
            // limit mehfooz rahe.
            if (m.LowStockThreshold == 10 && existing.LowStockThreshold != 10)
                m.LowStockThreshold = existing.LowStockThreshold;
            if (m.DiscountPct == 0m) m.DiscountPct = existing.DiscountPct;
            if (m.DiscountPct2 == 0m) m.DiscountPct2 = existing.DiscountPct2;
            if (m.GstPct == 0m) m.GstPct = existing.GstPct;
            if (existing.LockForSale) m.LockForSale = true;
            // Purani DB mein kabhi negative rate save ho gaya ho to
            // import us par atke nahi — 0 kar ke aage barhe.
            if (m.RetailRate < 0m) m.RetailRate = 0m;
            if (m.WholesaleRate < 0m) m.WholesaleRate = 0m;
            if (m.CostRate < 0m) m.CostRate = 0m;
            if (m.SalesTaxPerUnit < 0m) m.SalesTaxPerUnit = 0m;
            if (m.LowStockThreshold < 0) m.LowStockThreshold = 0;
            return m;
        }

        private ImportResult ImportCore(IList<Medicine> meds,
            Action<int, int> progress, bool simulate)
        {
            var res = new ImportResult();
            if (meds == null) return res;
            var byId = new Dictionary<long, Medicine>();
            var identity = new Dictionary<string, long>();
            var keysById = new Dictionary<long, List<string>>();
            foreach (var r in Query(
                "SELECT m.*, 0 AS stock, 0 AS has_batch, NULL AS nearest_expiry FROM medicines m"))
            {
                var med = MapMedicine(r);
                byId[med.Id] = med;
                RegisterIdentity(identity, keysById, med);
            }
            var targeted = new HashSet<long>();
            long nextSyntheticId = -1;
            int i = 0;
            foreach (var incoming in meds)
            {
                i++;
                if (progress != null && (i % 500 == 0 || i == meds.Count))
                    progress(i, meds.Count);
                if (incoming == null || string.IsNullOrWhiteSpace(incoming.Name))
                { res.SkippedCount++; continue; }
                long id = 0;
                if (!string.IsNullOrWhiteSpace(incoming.Code))
                    identity.TryGetValue("c:" + incoming.Code.Trim(), out id);
                if (id == 0 && !string.IsNullOrWhiteSpace(incoming.Barcode))
                    identity.TryGetValue("b:" + incoming.Barcode.Trim(), out id);
                if (id == 0)
                    identity.TryGetValue("n:" + incoming.Name.Trim().ToLowerInvariant(), out id);

                Medicine merged;
                if (id == 0)
                {
                    merged = CloneMedicine(incoming);
                    merged.Id = 0;
                    merged.Name = incoming.Name.Trim();
                    // Nayi dawai: TP na ho to retail ka 85% andaza,
                    // cost na ho to TP — pehle jaisa hi.
                    if (merged.WholesaleRate == 0m && merged.RetailRate > 0m)
                        merged.WholesaleRate = Money.Round(merged.RetailRate * 0.85m);
                    if (merged.CostRate == 0m && merged.WholesaleRate > 0m)
                        merged.CostRate = merged.WholesaleRate;
                    if (string.IsNullOrWhiteSpace(merged.Pack) && merged.UnitsPerPack > 1)
                        merged.Pack = "Pack x" + merged.UnitsPerPack;
                    id = simulate ? nextSyntheticId-- : SaveMedicine(merged);
                    merged.Id = id;
                    res.NewCount++;
                }
                else
                {
                    if (targeted.Contains(id))
                    {
                        res.DuplicateCount++;
                        if (res.Problems.Count < 20)
                            res.Problems.Add("Duplicate row (file mein do dafa): " +
                                incoming.Name.Trim());
                    }
                    merged = MergeImported(byId[id], incoming);
                    if (!simulate) SaveMedicine(merged);
                    res.UpdatedCount++;
                }
                targeted.Add(id);
                byId[id] = merged;
                RegisterIdentity(identity, keysById, merged);
            }
            return res;
        }

        // Identity keys (code/barcode/naam) dawai ki mojooda halat
        // ke mutabiq rakhen: update par code/naam badle to purani
        // key hate, nayi lage — warna file ki agli row ghalat
        // dawai se milti ya code unique par import ruk jata.
        // Barcode/naam do dawaiyon ka ek ho to pehli wali jeetti
        // hai (code DB mein unique hai, wo hamesha asal malik ki).
        private static void RegisterIdentity(Dictionary<string, long> identity,
            Dictionary<long, List<string>> keysById, Medicine med)
        {
            var keys = new List<string>();
            if (!string.IsNullOrWhiteSpace(med.Code)) keys.Add("c:" + med.Code.Trim());
            if (!string.IsNullOrWhiteSpace(med.Barcode)) keys.Add("b:" + med.Barcode.Trim());
            if (!string.IsNullOrWhiteSpace(med.Name))
                keys.Add("n:" + med.Name.Trim().ToLowerInvariant());
            List<string> oldKeys;
            if (keysById.TryGetValue(med.Id, out oldKeys))
                foreach (var k in oldKeys)
                {
                    long owner;
                    if (!keys.Contains(k) && identity.TryGetValue(k, out owner) &&
                        owner == med.Id)
                        identity.Remove(k);
                }
            var owned = new List<string>();
            foreach (var k in keys)
            {
                long owner;
                bool taken = identity.TryGetValue(k, out owner) && owner != med.Id;
                if (taken && !k.StartsWith("c:", StringComparison.Ordinal))
                    continue; // barcode/naam pehli dawai ka
                identity[k] = med.Id;
                owned.Add(k);
            }
            keysById[med.Id] = owned;
        }

        // ---------- Stock / batches ----------
        // Stock chadhana + movement history. Batch id wapis milta
        // hai taake purchase modify par wahi batch adjust ho sake.
        public long AddStock(long medicineId, int qtyUnits, string batchNo, DateTime? expiry,
            decimal costPerUnit, string kind = "Stock Add", string refText = "", string note = "")
        {
            int ignored;
            return AddStockWithOffset(medicineId, qtyUnits, batchNo, expiry,
                costPerUnit, kind, refText, note, out ignored);
        }
        private long AddStockWithOffset(long medicineId, int qtyUnits, string batchNo,
            DateTime? expiry, decimal costPerUnit, string kind, string refText,
            string note, out int shortOffset)
        {
            shortOffset = 0;
            if (qtyUnits == 0) return 0;
            int remaining = qtyUnits;
            long batchId = 0;
            if (remaining > 0)
            {
                // Pehle SHORT (negative) batch ka hisaab barabar
                // karen: naya stock purani kami ko offset kare,
                // warna negative batch hamesha latka rehta tha aur
                // har sale par naya SHORT banta tha. Offset shuda
                // units bik chuke hain, un ki expiry/batch ki
                // zaroorat nahi; baqi units ka asal batch banta hai.
                foreach (var r in Query(
                    "SELECT id,qty_units FROM batches WHERE medicine_id=@p0 " +
                    "AND batch_no='SHORT' AND expiry IS NULL AND qty_units<0 ORDER BY id",
                    medicineId))
                {
                    if (remaining <= 0) break;
                    int take = Math.Min(remaining, -(int)L(r, "qty_units"));
                    Exec("UPDATE batches SET qty_units=qty_units+@p0 WHERE id=@p1",
                        take, L(r, "id"));
                    batchId = L(r, "id");
                    remaining -= take;
                    shortOffset += take;
                }
            }
            if (remaining != 0)
            {
                Exec("INSERT INTO batches(medicine_id,batch_no,expiry,qty_units,cost_paisa,created) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",
                    medicineId, batchNo, expiry.HasValue ? IsoD(expiry.Value) : null, remaining, Money.ToPaisa(costPerUnit), Iso(DateTime.Now));
                batchId = LastId();
            }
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
                // Mojooda SHORT batch hi barhe — har sale par naya
                // negative batch na bane (purane latke rehte thay).
                var shortRows = Query(
                    "SELECT id FROM batches WHERE medicine_id=@p0 " +
                    "AND batch_no='SHORT' AND expiry IS NULL AND qty_units<=0 ORDER BY id LIMIT 1",
                    medicineId);
                if (shortRows.Count > 0)
                {
                    long shortId = L(shortRows[0], "id");
                    Exec("UPDATE batches SET qty_units=qty_units-@p0 WHERE id=@p1",
                        remaining, shortId);
                    alloc.Add(new KeyValuePair<long, int>(shortId, remaining));
                }
                else
                {
                    Exec("INSERT INTO batches(medicine_id,batch_no,expiry,qty_units,cost_paisa,created) VALUES(@p0,'SHORT',NULL,@p1,0,@p2)",
                        medicineId, -remaining, Iso(DateTime.Now));
                    alloc.Add(new KeyValuePair<long, int>(LastId(), remaining));
                }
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
        // Lock for Sale wali dawaiyan (Medicines filter chip).
        public List<Medicine> LockedMedicines(string query, int limit)
        {
            query = (query ?? "").Trim().ToLowerInvariant()
                .Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            string like = "%" + query + "%";
            var list = new List<Medicine>();
            foreach (var r in Query(MedSelect +
                "WHERE COALESCE(m.lock_for_sale,0)<>0 " +
                "AND (@p0='' OR m.name_lower LIKE @p1 ESCAPE '\\' OR m.generic_lower LIKE @p1 ESCAPE '\\') " +
                "ORDER BY m.name_lower LIMIT @p2", query, like, limit))
                list.Add(MapMedicine(r));
            return list;
        }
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
        // Ghayab party/supplier id par khata na bane (delete ho
        // chuki party ka purana id chipka reh jaye to bill/payment
        // hawa mein chala jata tha, balance kahin nazar nahi ata).
        private void EnsurePartyExists(long? partyId)
        {
            if (partyId.HasValue && Convert.ToInt64(Scalar(
                    "SELECT COUNT(*) FROM parties WHERE id=@p0", partyId.Value)) == 0)
                throw new ArgumentException(
                    "Party nahi mili — party list se dobara chunen.");
        }
        private void EnsureSupplierExists(long supplierId)
        {
            if (Convert.ToInt64(Scalar(
                    "SELECT COUNT(*) FROM suppliers WHERE id=@p0", supplierId)) == 0)
                throw new ArgumentException(
                    "Supplier nahi mila — supplier list se dobara chunen.");
        }
        // Amount 0 se zyada ho lekin 1 paisay se kam (0.001) to
        // paisa 0 save hota tha — khaali entry ban jati thi.
        private static void ValidatePaymentAmount(decimal amount, string label)
        {
            if (amount <= 0m || Money.ToPaisa(amount) == 0)
                throw new ArgumentException(label + " amount likhen (kam se kam 1 paisa).");
        }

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
            // Lock for Sale: locked dawai kisi bhi raste se
            // (search/barcode/draft/F7/modify) bill par nahi bikegi.
            foreach (var l in lines)
            {
                var med = GetMedicine(l.MedicineId);
                if (med != null && med.LockForSale)
                    throw new InvalidOperationException(
                        med.Name + " Lock for Sale hai — ye dawai nahi bik sakti. Admin Medicine Edit se unlock kare to bikegi.");
            }
        }

        private void ValidatePurchaseLines(long supplierId, IList<PurchaseLine> lines)
        {
            if (supplierId <= 0)
                throw new ArgumentException("Pehle supplier chunen.");
            EnsureSupplierExists(supplierId);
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
            decimal paid, decimal discountPct, decimal gstPct, string recoveryKey = null,
            string docNo = null, DateTime? docDate = null)
        {
            return RecordPurchaseCore(0, supplierId, lines, paid,
                discountPct, gstPct, recoveryKey, docNo, docDate);
        }

        // Hold invoice se purchase: hold delete bhi usi
        // transaction mein — purchase save ho jaye aur hold reh
        // jaye (dobara convert = duplicate purchase/stock) ya
        // hold ude aur purchase na bane, dono na hon. Hold pehle
        // hi ghayab ho to purchase bhi nahi banti.
        public long RecordPurchaseFromHold(long holdId, long supplierId,
            IList<PurchaseLine> lines, decimal paid, decimal discountPct,
            decimal gstPct, string recoveryKey = null,
            string docNo = null, DateTime? docDate = null)
        {
            if (holdId <= 0)
                throw new ArgumentException("Hold invoice nahi mili.");
            return RecordPurchaseCore(holdId, supplierId, lines, paid,
                discountPct, gstPct, recoveryKey, docNo, docDate);
        }

        private long RecordPurchaseCore(long holdIdToDelete, long supplierId,
            IList<PurchaseLine> lines, decimal paid, decimal discountPct,
            decimal gstPct, string recoveryKey, string docNo, DateTime? docDate)
        {
            ValidatePurchaseLines(supplierId, lines);
            ValidatePaid(paid, "Supplier ko");
            ValidateGst(gstPct);
            var pt = PurchaseCalculator.Compute(lines, discountPct, gstPct);
            using (var tx = _conn.BeginTransaction())
            {
                if (holdIdToDelete > 0)
                {
                    Exec("DELETE FROM purchase_hold_items WHERE hold_id=@p0", holdIdToDelete);
                    if (Exec("DELETE FROM purchase_holds WHERE id=@p0", holdIdToDelete) != 1)
                        throw new ArgumentException(
                            "Hold invoice nahi mili — purchase save nahi hui.");
                }
                Exec("INSERT INTO purchases(supplier_id,date,total_paisa,paid_paisa,gross_paisa,discount_paisa,discount_bp,gst_bp,gst_paisa,doc_no,doc_date) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10)",
                    supplierId, Iso(DateTime.Now), Money.ToPaisa(pt.Total), Money.ToPaisa(paid),
                    Money.ToPaisa(pt.Gross), Money.ToPaisa(pt.Discount),
                    (long)Math.Round(Math.Max(0m, Math.Min(100m, discountPct)) * 100m),
                    (long)Math.Round(pt.GstPct * 100m), Money.ToPaisa(pt.Gst),
                    string.IsNullOrWhiteSpace(docNo) ? null : docNo.Trim(),
                    docDate.HasValue ? IsoD(docDate.Value) : null);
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
                int shortOffset;
                long batchId = AddStockWithOffset(l.MedicineId, l.TotalUnits, l.BatchNo, l.Expiry,
                    effCost, "Purchase", "Purchase #" + purchaseId,
                    l.QtyText + (l.DiscountText.Length > 0 ? " disc " + l.DiscountText : ""),
                    out shortOffset);
                decimal costPerPaidUnit = l.PaidUnits > 0 ? l.Gross / l.PaidUnits : 0m;
                Exec("INSERT INTO purchase_items(purchase_id,medicine_id,qty_units,cost_paisa,batch_no,expiry,name,pack,qty,is_box,free_qty,units_per_pack,discount_bp,rate_paisa,amount_paisa,batch_id,discount_bp2,gst_bp,product_code,free_loose,extra_loose,short_offset) " +
                     "VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16,@p17,@p18,@p19,@p20,@p21)",
                    purchaseId, l.MedicineId, l.PaidUnits, Money.ToPaisa(costPerPaidUnit),
                    l.BatchNo, l.Expiry.HasValue ? IsoD(l.Expiry.Value) : null,
                    l.Name, l.Pack, l.Qty, l.IsBox ? 1 : 0, l.FreeQty,
                    Math.Max(1, l.UnitsPerPack),
                    (long)Math.Round(l.DiscountPct * 100m), Money.ToPaisa(l.CostRate),
                    Money.ToPaisa(l.Amount), batchId == 0 ? (object)null : batchId,
                    (long)Math.Round(l.DiscountPct2 * 100m),
                    (long)Math.Round(Gst.Clamp(l.GstPct) * 100m),
                    string.IsNullOrWhiteSpace(l.ProductCode) ? null : l.ProductCode.Trim(), l.FreeLooseQty, l.ExtraLoose, shortOffset);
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
                        "WHERE CAST(p.id AS TEXT) LIKE @p0 OR s.name LIKE @p0 OR p.doc_no LIKE @p0 " +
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
                Total = M(r, "total_paisa"), Paid = M(r, "paid_paisa"),
                DocNo = r.ContainsKey("doc_no") ? S(r, "doc_no") : null,
                DocDate = r.ContainsKey("doc_date") ? Dt(r, "doc_date") : null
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
                            ? L(i, "batch_id") : 0,
                        ShortOffset = i.ContainsKey("short_offset") && i["short_offset"] != null
                            ? (int)L(i, "short_offset") : 0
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
            IList<PurchaseLine> lines, decimal paid, decimal discountPct, decimal gstPct,
            string docNo = null, DateTime? docDate = null)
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
                    ReversePurchaseLineStock(l);
                    LogMovement(l.MedicineId, "Purchase Modify",
                        "Purchase #" + purchaseId, 0, l.TotalUnits,
                        "Purani purchase modify — stock wapis");
                }
                Exec("DELETE FROM purchase_items WHERE purchase_id=@p0", purchaseId);
                Exec("UPDATE purchases SET supplier_id=@p0,total_paisa=@p1,paid_paisa=@p2," +
                     "gross_paisa=@p3,discount_paisa=@p4,discount_bp=@p5," +
                     "gst_bp=@p6,gst_paisa=@p7,doc_no=@p9,doc_date=@p10 WHERE id=@p8",
                    supplierId, Money.ToPaisa(pt.Total), Money.ToPaisa(paid),
                    Money.ToPaisa(pt.Gross), Money.ToPaisa(pt.Discount),
                    (long)Math.Round(Math.Max(0m, Math.Min(100m, discountPct)) * 100m),
                    (long)Math.Round(pt.GstPct * 100m), Money.ToPaisa(pt.Gst),
                    purchaseId,
                    string.IsNullOrWhiteSpace(docNo) ? null : docNo.Trim(),
                    docDate.HasValue ? IsoD(docDate.Value) : null);
                InsertPurchaseLines(purchaseId, lines, discountPct);
                var newMedIds = new HashSet<long>();
                foreach (var l in lines) newMedIds.Add(l.MedicineId);
                foreach (var l in old.Lines)
                    if (!newMedIds.Contains(l.MedicineId))
                        RecomputeMedicineCost(l.MedicineId);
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
                    ReversePurchaseLineStock(l);
                    LogMovement(l.MedicineId, "Purchase Delete",
                        "Purchase #" + purchaseId, 0, l.TotalUnits,
                        "Purchase delete — stock wapis");
                }
                Exec("DELETE FROM purchase_items WHERE purchase_id=@p0", purchaseId);
                Exec("DELETE FROM purchases WHERE id=@p0", purchaseId);
                // Delete shuda purchase ki cost dawai par latki na
                // rahe — bachi hui aakhri purchase se dobara hisaab.
                var seenMeds = new HashSet<long>();
                foreach (var l in old.Lines)
                    if (seenMeds.Add(l.MedicineId))
                        RecomputeMedicineCost(l.MedicineId);
                tx.Commit();
            }
        }

        // Dawai ki cost (pack rate) bachi hui sab se nayi purchase
        // se: batch cost asal effective cost hai (discount/free
        // samait), wahi InsertPurchaseLines ne lagayi thi. Koi
        // purchase na bache to TP rate, wo bhi na ho to retail
        // ka 85% — delete shuda purchase ki purani cost nahi.
        private void RecomputeMedicineCost(long medicineId)
        {
            var rows = Query(
                "SELECT i.units_per_pack, i.cost_paisa AS item_cost, " +
                "b.cost_paisa AS batch_cost FROM purchase_items i " +
                "LEFT JOIN batches b ON b.id=i.batch_id " +
                "WHERE i.medicine_id=@p0 ORDER BY i.purchase_id DESC, i.id DESC LIMIT 1",
                medicineId);
            long costPaisa;
            if (rows.Count > 0)
            {
                long units = Math.Max(1, L(rows[0], "units_per_pack"));
                long perUnit = rows[0]["batch_cost"] != null
                    ? L(rows[0], "batch_cost") : 0;
                if (perUnit <= 0) perUnit = L(rows[0], "item_cost");
                costPaisa = perUnit * units;
            }
            else
            {
                var med = Query(
                    "SELECT retail_paisa, wholesale_paisa FROM medicines WHERE id=@p0",
                    medicineId);
                if (med.Count == 0) return;
                long wholesale = L(med[0], "wholesale_paisa");
                costPaisa = wholesale > 0 ? wholesale
                    : (long)Math.Round(L(med[0], "retail_paisa") * 0.85m);
            }
            Exec("UPDATE medicines SET cost_paisa=@p0 WHERE id=@p1",
                Math.Max(0, costPaisa), medicineId);
        }

        // Purchase line ka stock wapis (modify/delete): batch mein
        // asal gaya hissa batch se, SHORT offset wala hissa SHORT
        // mein wapis negative. Batch ka hissa bik chuka ho to
        // pehle ki tarah ruk jaye — offset wala hissa bikna nahi,
        // wo purani kami thi, is liye us par rukawat nahi.
        private void ReversePurchaseLineStock(PurchaseLine l)
        {
            if (l.BatchId <= 0)
            {
                RemoveStockFefo(l.MedicineId, l.TotalUnits);
                return;
            }
            int batchUnits = l.TotalUnits - Math.Max(0, l.ShortOffset);
            if (batchUnits > 0 &&
                Exec("UPDATE batches SET qty_units=qty_units-@p0 WHERE id=@p1 AND medicine_id=@p2 AND qty_units>=@p0",
                    batchUnits, l.BatchId, l.MedicineId) != 1)
                throw new InvalidOperationException(l.Name + ": is batch ka stock istemal ho chuka hai. Purchase badli ya delete nahi hui.");
            if (l.ShortOffset > 0)
            {
                var rows = Query(
                    "SELECT id FROM batches WHERE medicine_id=@p0 " +
                    "AND batch_no='SHORT' AND expiry IS NULL ORDER BY id LIMIT 1",
                    l.MedicineId);
                if (rows.Count > 0)
                    Exec("UPDATE batches SET qty_units=qty_units-@p0 WHERE id=@p1",
                        l.ShortOffset, L(rows[0], "id"));
                else
                    Exec("INSERT INTO batches(medicine_id,batch_no,expiry,qty_units,cost_paisa,created) VALUES(@p0,'SHORT',NULL,@p1,0,@p2)",
                        l.MedicineId, -l.ShortOffset, Iso(DateTime.Now));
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

        // ---------- Hold Invoice (purchase) ----------
        // Adhoori purchase hold: stock/khata bilkul nahi
        // badalta. Supplier khaali bhi chalega, qty 0 wali
        // line bhi — mukammal Save par asal validation hogi.
        public long SavePurchaseHold(long holdId, long supplierId,
            IList<PurchaseLine> lines, decimal paid, decimal discountPct,
            string docNo = null, DateTime? docDate = null)
        {
            if (lines == null || lines.Count == 0)
                throw new ArgumentException("Hold ke liye pehle dawai shamil karen.");
            ValidatePaid(paid, "Supplier ko");
            if (discountPct < 0m || discountPct > 100m)
                throw new ArgumentException("Discount % 0 se 100% ke andar likhen.");
            if (supplierId > 0) EnsureSupplierExists(supplierId);
            var ids = new List<long>();
            foreach (var l in lines)
            {
                if (l.MedicineId <= 0)
                    throw new ArgumentException("Hold ki ek line mein dawai nahi chuni gayi.");
                if (l.Qty < 0 || l.FreeQty < 0 || l.ExtraLoose < 0 || l.FreeLooseQty < 0)
                    throw new ArgumentException(l.Name + ": quantity negative nahi ho sakti.");
                if (l.CostRate < 0m || l.DiscountPct < 0m || l.DiscountPct > 100m ||
                    l.DiscountPct2 < 0m || l.DiscountPct2 > 100m ||
                    l.GstPct < 0m || l.GstPct > 100m)
                    throw new ArgumentException(l.Name + ": rate/discount/GST sahi likhen.");
                ids.Add(l.MedicineId);
            }
            EnsureMedicinesExist(ids);
            var pt = PurchaseCalculator.Compute(lines, discountPct, 0m);
            using (var tx = _conn.BeginTransaction())
            {
                long id = holdId;
                if (id == 0)
                {
                    Exec("INSERT INTO purchase_holds(updated,supplier_id,doc_no,doc_date,discount_bp,paid_paisa,total_paisa) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                        Iso(DateTime.Now), supplierId > 0 ? (object)supplierId : null,
                        string.IsNullOrWhiteSpace(docNo) ? null : docNo.Trim(),
                        docDate.HasValue ? IsoD(docDate.Value) : null,
                        (long)Math.Round(discountPct * 100m),
                        Money.ToPaisa(paid), Money.ToPaisa(pt.Total));
                    id = LastId();
                }
                else
                {
                    if (Exec("UPDATE purchase_holds SET updated=@p0,supplier_id=@p1,doc_no=@p2,doc_date=@p3,discount_bp=@p4,paid_paisa=@p5,total_paisa=@p6 WHERE id=@p7",
                        Iso(DateTime.Now), supplierId > 0 ? (object)supplierId : null,
                        string.IsNullOrWhiteSpace(docNo) ? null : docNo.Trim(),
                        docDate.HasValue ? IsoD(docDate.Value) : null,
                        (long)Math.Round(discountPct * 100m),
                        Money.ToPaisa(paid), Money.ToPaisa(pt.Total), id) != 1)
                        throw new ArgumentException("Hold invoice nahi mili.");
                    Exec("DELETE FROM purchase_hold_items WHERE hold_id=@p0", id);
                }
                foreach (var l in lines)
                    Exec("INSERT INTO purchase_hold_items(hold_id,medicine_id,name,pack,product_code,qty,is_box,extra_loose,free_qty,free_loose,units_per_pack,rate_paisa,discount_bp,discount_bp2,gst_bp,batch_no,expiry) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16)",
                        id, l.MedicineId, l.Name, l.Pack,
                        string.IsNullOrWhiteSpace(l.ProductCode) ? null : l.ProductCode.Trim(),
                        l.Qty, l.IsBox ? 1 : 0, l.ExtraLoose, l.FreeQty, l.FreeLooseQty,
                        Math.Max(1, l.UnitsPerPack), Money.ToPaisa(l.CostRate),
                        (long)Math.Round(l.DiscountPct * 100m),
                        (long)Math.Round(l.DiscountPct2 * 100m),
                        (long)Math.Round(Gst.Clamp(l.GstPct) * 100m),
                        string.IsNullOrWhiteSpace(l.BatchNo) ? null : l.BatchNo.Trim(),
                        l.Expiry.HasValue ? IsoD(l.Expiry.Value) : null);
                tx.Commit(); return id;
            }
        }
        public List<PurchaseHoldRecord> ListPurchaseHolds()
        {
            var list = new List<PurchaseHoldRecord>();
            foreach (var r in Query(
                "SELECT h.*, s.name AS supplier_name FROM purchase_holds h " +
                "LEFT JOIN suppliers s ON s.id=h.supplier_id ORDER BY h.id DESC"))
                list.Add(MapPurchaseHold(r, false));
            return list;
        }
        public PurchaseHoldRecord GetPurchaseHold(long id)
        {
            var rows = Query(
                "SELECT h.*, s.name AS supplier_name FROM purchase_holds h " +
                "LEFT JOIN suppliers s ON s.id=h.supplier_id WHERE h.id=@p0", id);
            return rows.Count == 0 ? null : MapPurchaseHold(rows[0], true);
        }
        private PurchaseHoldRecord MapPurchaseHold(Dictionary<string, object> r, bool withLines)
        {
            var h = new PurchaseHoldRecord
            {
                Id = L(r, "id"), Updated = Dt(r, "updated") ?? DateTime.Now,
                SupplierId = r["supplier_id"] == null ? 0 : L(r, "supplier_id"),
                SupplierName = S(r, "supplier_name"),
                DocNo = S(r, "doc_no"), DocDate = Dt(r, "doc_date"),
                DiscountPct = r["discount_bp"] != null ? L(r, "discount_bp") / 100m : 0m,
                Paid = M(r, "paid_paisa"), Total = M(r, "total_paisa")
            };
            if (withLines)
                foreach (var i in Query(
                    "SELECT i.*, m.name AS med_name, m.pack AS med_pack, m.code AS med_code " +
                    "FROM purchase_hold_items i LEFT JOIN medicines m ON m.id=i.medicine_id " +
                    "WHERE i.hold_id=@p0 ORDER BY i.id", h.Id))
                    h.Lines.Add(new PurchaseLine
                    {
                        MedicineId = L(i, "medicine_id"),
                        Name = S(i, "name") ?? S(i, "med_name"),
                        Pack = S(i, "pack") ?? S(i, "med_pack"),
                        ProductCode = S(i, "product_code") ?? S(i, "med_code"),
                        Qty = (int)L(i, "qty"), IsBox = L(i, "is_box") != 0,
                        ExtraLoose = (int)L(i, "extra_loose"),
                        FreeQty = (int)L(i, "free_qty"), FreeLooseQty = (int)L(i, "free_loose"),
                        UnitsPerPack = Math.Max(1, (int)L(i, "units_per_pack")),
                        CostRate = M(i, "rate_paisa"),
                        DiscountPct = L(i, "discount_bp") / 100m,
                        DiscountPct2 = L(i, "discount_bp2") / 100m,
                        GstPct = L(i, "gst_bp") / 100m,
                        BatchNo = S(i, "batch_no"), Expiry = Dt(i, "expiry")
                    });
            return h;
        }
        public void DeletePurchaseHold(long id)
        {
            Exec("DELETE FROM purchase_hold_items WHERE hold_id=@p0", id);
            Exec("DELETE FROM purchase_holds WHERE id=@p0", id);
        }

        // ---------- Cash book (Cash In / Cash Out / Expense) ----------
        public long AddCashEntry(string kind, decimal amount, string note,
            string userName, DateTime? date = null)
        {
            if (kind != "CashIn" && kind != "CashOut" && kind != "Expense")
                throw new ArgumentException("Cash entry ki qisam sahi chunen.");
            ValidatePaymentAmount(amount, "Cash");
            Exec("INSERT INTO cash_entries(date,kind,amount_paisa,note,user_name) VALUES(@p0,@p1,@p2,@p3,@p4)",
                Iso(date ?? DateTime.Now), kind, Money.ToPaisa(amount),
                string.IsNullOrWhiteSpace(note) ? null : note.Trim(), userName);
            return LastId();
        }
        public List<CashEntry> ListCashEntries(int limit)
        {
            var list = new List<CashEntry>();
            foreach (var r in Query(
                "SELECT * FROM cash_entries ORDER BY date DESC, id DESC LIMIT @p0",
                Math.Max(1, limit)))
                list.Add(new CashEntry
                {
                    Id = L(r, "id"), Date = Dt(r, "date") ?? DateTime.Now,
                    Kind = S(r, "kind"), Amount = M(r, "amount_paisa"),
                    Note = S(r, "note"), UserName = S(r, "user_name")
                });
            return list;
        }
        public void DeleteCashEntry(long id)
        { Exec("DELETE FROM cash_entries WHERE id=@p0", id); }

        public void PaySupplier(long supplierId, decimal amount, string note)
        {
            ValidatePaymentAmount(amount, "Payment");
            EnsureSupplierExists(supplierId);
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
        {
            EnsurePartyExists(partyId);
            Exec("INSERT INTO party_ledger(party_id,date,kind,ref,amount_paisa,note) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)", partyId, Iso(DateTime.Now), kind, refText, Money.ToPaisa(amount), note);
        }
        public void PartyPayment(long partyId, decimal amount, string note)
        {
            ValidatePaymentAmount(amount, "Payment");
            EnsurePartyExists(partyId);
            PartyLedgerAdd(partyId, "Payment", "", -amount, note);
        }
        public long CreditNote(long partyId, decimal amount, string note)
        {
            ValidatePaymentAmount(amount, "Credit note");
            EnsurePartyExists(partyId);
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
        // Default sequence waisi hi chalti hai. Haath se likha
        // number (FAISAL: maslan #100 ki jagah #10005) sequence
        // ko nahi badalta — agla bill phir #100 hi hoga. Agar
        // sequence wala number pehle hi kisi custom bill par lag
        // chuka ho to woh number chhor kar agla khaali number.
        public long NextBillNo()
        {
            long n;
            if (!long.TryParse(GetSetting("next_bill_no", "1"), out n) || n < 1) n = 1;
            while (BillNoExists(n, 0)) n++;
            return n;
        }
        public bool BillNoExists(long billNo, long excludeBillId)
        {
            return Convert.ToInt64(Scalar(
                "SELECT COUNT(*) FROM bills WHERE bill_no=@p0 AND id<>@p1",
                billNo, excludeBillId)) > 0;
        }
        public BillRecord SaveBill(BillType type, string customer, long? partyId, string userName,
            IList<BillLine> lines, decimal discountPct, decimal discountAmount, bool useAmount, decimal cash, decimal paid)
        {
            return SaveBill(type, customer, partyId, userName, lines,
                discountPct, discountAmount, useAmount, cash, paid, 0m);
        }
        public BillRecord SaveBill(BillType type, string customer, long? partyId, string userName,
            IList<BillLine> lines, decimal discountPct, decimal discountAmount, bool useAmount, decimal cash, decimal paid, decimal gstPct)
        {
            return SaveBill(type, customer, partyId, userName, lines,
                discountPct, discountAmount, useAmount, cash, paid, gstPct, null, null);
        }
        // invoiceNo/billDate null = default (sequence wala number,
        // aaj ki date). Custom number sequence nahi badalta.
        public BillRecord SaveBill(BillType type, string customer, long? partyId, string userName,
            IList<BillLine> lines, decimal discountPct, decimal discountAmount, bool useAmount, decimal cash, decimal paid, decimal gstPct,
            long? invoiceNo, DateTime? billDate)
        {
            return SaveBillCore(0, type, customer, partyId, userName, lines,
                discountPct, discountAmount, useAmount, cash, paid, gstPct,
                invoiceNo, billDate);
        }
        // Draft se bill: draft delete bhi bill wali transaction
        // mein — bill ban jaye aur draft reh jaye (dobara bill)
        // wala masla na ho. Draft pehle hi ghayab ho to bill phir
        // bhi save hota hai (asal maqsad pura hai).
        public BillRecord SaveBillFromDraft(long draftId, BillType type, string customer,
            long? partyId, string userName, IList<BillLine> lines,
            decimal discountPct, decimal discountAmount, bool useAmount,
            decimal cash, decimal paid, decimal gstPct,
            long? invoiceNo, DateTime? billDate)
        {
            return SaveBillCore(draftId, type, customer, partyId, userName, lines,
                discountPct, discountAmount, useAmount, cash, paid, gstPct,
                invoiceNo, billDate);
        }
        private BillRecord SaveBillCore(long draftIdToDelete, BillType type, string customer,
            long? partyId, string userName, IList<BillLine> lines,
            decimal discountPct, decimal discountAmount, bool useAmount,
            decimal cash, decimal paid, decimal gstPct,
            long? invoiceNo, DateTime? billDate)
        {
            ValidateBillLines(lines);
            ValidatePaid(paid, "Party ne");
            ValidateGst(gstPct);
            if (cash < 0m) throw new ArgumentException("Cash amount negative nahi ho sakta.");
            if (invoiceNo.HasValue && invoiceNo.Value <= 0)
                throw new ArgumentException("Invoice number sahi likhen (1 ya us se bara).");
            // Walk-in bill kabhi party khate mein na jaye — party
            // sirf wholesale ki hai (purani selection chipki reh
            // jaye to bhi khata kharab na ho).
            if (type == BillType.WalkIn) partyId = null;
            EnsurePartyExists(partyId);
            var t = Calculator.Compute(lines, discountPct, discountAmount, useAmount, cash, gstPct);
            using (var tx = _conn.BeginTransaction())
            {
                long defaultNo = NextBillNo();
                long billNo = invoiceNo ?? defaultNo;
                if (billNo == defaultNo)
                    SetSetting("next_bill_no", (billNo + 1).ToString());
                else if (BillNoExists(billNo, 0))
                    throw new ArgumentException(
                        "Invoice #" + billNo + " pehle se mojood hai — doosra number likhen.");
                decimal effPct = useAmount
                    ? (t.Subtotal > 0 ? Math.Round(t.BillDiscount / t.Subtotal * 100m, 2) : 0m)
                    : Math.Max(0m, Math.Min(100m, discountPct));
                Exec("INSERT INTO bills(bill_no,date,type,customer_name,party_id,user_name,gross_paisa,discount_paisa,sales_tax_paisa,total_paisa,cash_paisa,paid_paisa,profit_paisa,bill_discount_bp,bill_discount_use_amount,bill_discount_amount_paisa,gst_bp,gst_paisa) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16,@p17)",
                    billNo, Iso(billDate ?? DateTime.Now), (int)type, customer, partyId, userName,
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
                if (draftIdToDelete > 0)
                {
                    Exec("DELETE FROM draft_items WHERE draft_id=@p0", draftIdToDelete);
                    Exec("DELETE FROM drafts WHERE id=@p0", draftIdToDelete);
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
            return UpdateBill(billId, type, customer, partyId, userName, lines,
                discountPct, discountAmount, useAmount, cash, paid, gstPct, null, null);
        }
        // Modify mein invoice number/date bhi badal sakte hain
        // (FAISAL); sequence (next_bill_no) is se nahi badalti.
        public BillRecord UpdateBill(long billId, BillType type, string customer,
            long? partyId, string userName, IList<BillLine> lines,
            decimal discountPct, decimal discountAmount, bool useAmount,
            decimal cash, decimal paid, decimal gstPct,
            long? invoiceNo, DateTime? billDate)
        {
            return UpdateBillCore(0, billId, type, customer, partyId, userName,
                lines, discountPct, discountAmount, useAmount, cash, paid,
                gstPct, invoiceNo, billDate);
        }
        public BillRecord UpdateBillFromDraft(long draftId, long billId, BillType type,
            string customer, long? partyId, string userName, IList<BillLine> lines,
            decimal discountPct, decimal discountAmount, bool useAmount,
            decimal cash, decimal paid, decimal gstPct,
            long? invoiceNo, DateTime? billDate)
        {
            return UpdateBillCore(draftId, billId, type, customer, partyId, userName,
                lines, discountPct, discountAmount, useAmount, cash, paid,
                gstPct, invoiceNo, billDate);
        }
        private BillRecord UpdateBillCore(long draftIdToDelete, long billId, BillType type,
            string customer, long? partyId, string userName, IList<BillLine> lines,
            decimal discountPct, decimal discountAmount, bool useAmount,
            decimal cash, decimal paid, decimal gstPct,
            long? invoiceNo, DateTime? billDate)
        {
            ValidateGst(gstPct);
            var old = GetBill(billId);
            if (old == null) throw new ArgumentException("Bill nahi mila.");
            if (old.Status == "Returned")
                throw new InvalidOperationException("Return shuda bill modify nahi ho sakta.");
            ValidateBillLines(lines);
            ValidatePaid(paid, "Party ne");
            if (cash < 0m) throw new ArgumentException("Cash amount negative nahi ho sakta.");
            if (invoiceNo.HasValue && invoiceNo.Value <= 0)
                throw new ArgumentException("Invoice number sahi likhen (1 ya us se bara).");
            long newBillNo = invoiceNo ?? old.BillNo;
            if (newBillNo != old.BillNo && BillNoExists(newBillNo, billId))
                throw new ArgumentException(
                    "Invoice #" + newBillNo + " pehle se mojood hai — doosra number likhen.");
            DateTime newDate = billDate ?? old.Date;
            if (type == BillType.WalkIn) partyId = null;
            EnsurePartyExists(partyId);
            var t = Calculator.Compute(lines, discountPct, discountAmount, useAmount, cash, gstPct);
            using (var tx = _conn.BeginTransaction())
            {
                // Number badla ho to purani stock history bhi naye
                // number par aa jaye (khata neeche delete+add se).
                if (newBillNo != old.BillNo)
                    Exec("UPDATE stock_movements SET ref=@p0 WHERE ref=@p1",
                        "Bill #" + newBillNo, "Bill #" + old.BillNo);
                // Purana stock asal batches mein wapis.
                Exec("UPDATE batches SET qty_units=qty_units+COALESCE(" +
                     "(SELECT SUM(a.qty_units) FROM bill_item_batches a " +
                     " JOIN bill_items i ON i.id=a.bill_item_id " +
                     " WHERE i.bill_id=@p0 AND a.batch_id=batches.id),0) " +
                     "WHERE id IN (SELECT a.batch_id FROM bill_item_batches a " +
                     " JOIN bill_items i ON i.id=a.bill_item_id WHERE i.bill_id=@p0)",
                     billId);
                foreach (var l in old.Lines)
                    LogMovement(l.MedicineId, "Bill Modify", "Bill #" + newBillNo,
                        l.UnitsOut, 0, "Purana bill modify — stock wapis");
                Exec("DELETE FROM bill_item_batches WHERE bill_item_id IN " +
                     "(SELECT id FROM bill_items WHERE bill_id=@p0)", billId);
                Exec("DELETE FROM bill_items WHERE bill_id=@p0", billId);

                decimal effPct = useAmount
                    ? (t.Subtotal > 0 ? Math.Round(t.BillDiscount / t.Subtotal * 100m, 2) : 0m)
                    : Math.Max(0m, Math.Min(100m, discountPct));
                Exec("UPDATE bills SET bill_no=@p17,date=@p18,type=@p0,customer_name=@p1,party_id=@p2,user_name=@p3," +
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
                    (long)Math.Round(t.GstPct * 100m), Money.ToPaisa(t.Gst), billId,
                    newBillNo, Iso(newDate));
                InsertBillLines(billId, newBillNo, lines, tx, "Bill Modify");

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
                        PartyLedgerAdd(partyId.Value, "Bill", "Bill #" + newBillNo, due, customer);
                }
                if (draftIdToDelete > 0)
                {
                    Exec("DELETE FROM draft_items WHERE draft_id=@p0", draftIdToDelete);
                    Exec("DELETE FROM drafts WHERE id=@p0", draftIdToDelete);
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
        // F10 Today Sale: ek din ke tamam bill, latest oopar.
        public List<BillRecord> BillsOnDate(DateTime day, int limit)
        {
            var list = new List<BillRecord>();
            foreach (var r in Query(
                "SELECT b.*, p.name AS party_name FROM bills b " +
                "LEFT JOIN parties p ON p.id=b.party_id " +
                "WHERE b.date>=@p0 AND b.date<@p1 ORDER BY b.id DESC LIMIT @p2",
                Iso(day.Date), Iso(day.Date.AddDays(1)), Math.Max(1, limit)))
                list.Add(MapBill(r, false));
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

        // F9 (FAISAL 2026-12-15): is dawai WHOLESALERS ko kis
        // ko kitne rate par lagayi — sab wholesalers, sirf
        // selected party nahi; walk-in sale shamil NAHI
        // (type=1 sirf wholesale). Returned wholesale bill
        // status ke sath dikhta hai taake detail adhoori na
        // rahe. Ek row = ek bill record, latest sab se oopar.
        public List<RateHistoryRow> WholesaleRateHistory(long medicineId, int limit)
        {
            var list = new List<RateHistoryRow>();
            foreach (var r in Query(
                "SELECT b.date, b.bill_no, b.type, b.customer_name, b.user_name, b.status, " +
                "b.bill_discount_bp, p.name AS party_name, " +
                "i.qty, i.pack_qty, i.loose_qty, i.free_qty, i.free_loose, i.units_per_pack, " +
                "i.rate_paisa, i.discount_bp, i.discount_bp2, i.gst_bp, i.amount_paisa " +
                "FROM bill_items i JOIN bills b ON b.id=i.bill_id " +
                "LEFT JOIN parties p ON p.id=b.party_id " +
                "WHERE i.medicine_id=@p0 AND b.type=1 " +
                "ORDER BY b.date DESC, b.id DESC, i.id DESC LIMIT @p1", medicineId, limit))
                list.Add(new RateHistoryRow
                {
                    Date = Dt(r, "date") ?? DateTime.Now, BillNo = L(r, "bill_no"),
                    Type = (BillType)(int)L(r, "type"),
                    PartyName = S(r, "party_name"), CustomerName = S(r, "customer_name"),
                    UserName = S(r, "user_name"), Status = S(r, "status"),
                    BillDiscountPct = r["bill_discount_bp"] != null ? L(r, "bill_discount_bp") / 100m : 0m,
                    PackQty = r["pack_qty"] != null ? (int)L(r, "pack_qty") : (int)L(r, "qty"),
                    LooseQty = (int)L(r, "loose_qty"),
                    FreeLooseQty = (int)L(r, "free_loose"),
                    FreeQty = r["free_qty"] != null ? (int)L(r, "free_qty") : 0,
                    UnitsPerPack = Math.Max(1, (int)L(r, "units_per_pack")),
                    Rate = M(r, "rate_paisa"), DiscountPct = L(r, "discount_bp") / 100m,
                    DiscountPct2 = r["discount_bp2"] != null ? L(r, "discount_bp2") / 100m : 0m,
                    GstPct = r["gst_bp"] != null ? L(r, "gst_bp") / 100m : 0m,
                    Amount = r["amount_paisa"] != null ? M(r, "amount_paisa") : 0m
                });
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
            return SaveDraft(draftId, type, customer, partyId,
                discountPct, discountAmount, useAmount, lines, gstPct, null, null);
        }
        public long SaveDraft(long draftId, BillType type, string customer, long? partyId,
            decimal discountPct, decimal discountAmount, bool useAmount, IList<BillLine> lines,
            decimal gstPct, long? invoiceNo, DateTime? billDate)
        {
            ValidateGst(gstPct);
            if (type == BillType.WalkIn) partyId = null;
            EnsurePartyExists(partyId);
            if (invoiceNo.HasValue && invoiceNo.Value <= 0)
                throw new ArgumentException("Invoice number sahi likhen (1 ya us se bara).");
            // Draft adhoora bill hai — qty 0 wali line chalegi,
            // lekin negative qty/rate, 100% se zyada discount ya
            // ghayab dawai draft mein save na ho (bill ban-te waqt
            // phansegi). Lock wali dawai draft mein reh sakti hai.
            if (lines == null) lines = new List<BillLine>();
            var draftMedIds = new List<long>();
            foreach (var l in lines)
            {
                if (l.MedicineId <= 0)
                    throw new ArgumentException("Draft ki ek line mein dawai nahi chuni gayi.");
                if (l.PackQty < 0 || l.LooseQty < 0 || l.FreeQty < 0 || l.FreeLooseQty < 0)
                    throw new ArgumentException(l.Name + ": quantity negative nahi ho sakti.");
                if (l.Rate < 0m || l.SalesTaxPerUnit < 0m)
                    throw new ArgumentException(l.Name + ": rate/sales tax negative nahi ho sakta.");
                if (l.DiscountPct < 0m || l.DiscountPct > 100m ||
                    l.DiscountPct2 < 0m || l.DiscountPct2 > 100m)
                    throw new ArgumentException(l.Name + ": discount 0 se 100% ke andar rakhen.");
                if (l.GstPct < 0m || l.GstPct > 100m)
                    throw new ArgumentException(l.Name + ": GST 0 se 100% ke andar rakhen.");
                draftMedIds.Add(l.MedicineId);
            }
            EnsureMedicinesExist(draftMedIds);
            discountPct = Math.Max(0m, Math.Min(100m, discountPct));
            using (var tx = _conn.BeginTransaction())
            {
                if (draftId == 0)
                {
                    Exec("INSERT INTO drafts(updated,type,customer_name,party_id,discount_bp,discount_use_amount,discount_amount_paisa,gst_bp,invoice_no,bill_date) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)",
                        Iso(DateTime.Now), (int)type, customer, partyId, (long)Math.Round(discountPct * 100m),
                        useAmount ? 1 : 0, Money.ToPaisa(Math.Max(0m, discountAmount)),
                        (long)Math.Round(Gst.Clamp(gstPct) * 100m),
                        invoiceNo, billDate.HasValue ? Iso(billDate.Value) : null);
                    draftId = LastId();
                }
                else
                {
                    // Ghayab draft id par orphan draft_items na
                    // banein — update na lage to saaf error.
                    if (Exec("UPDATE drafts SET updated=@p0,type=@p1,customer_name=@p2,party_id=@p3,discount_bp=@p4,discount_use_amount=@p5,discount_amount_paisa=@p6,gst_bp=@p7,invoice_no=@p9,bill_date=@p10 WHERE id=@p8",
                        Iso(DateTime.Now), (int)type, customer, partyId, (long)Math.Round(discountPct * 100m),
                        useAmount ? 1 : 0, Money.ToPaisa(Math.Max(0m, discountAmount)),
                        (long)Math.Round(Gst.Clamp(gstPct) * 100m), draftId,
                        invoiceNo, billDate.HasValue ? Iso(billDate.Value) : null) != 1)
                        throw new ArgumentException("Draft nahi mila — naya draft save karen.");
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
                "d.gst_bp AS draft_gst_bp, d.invoice_no AS draft_invoice_no, " +
                "d.bill_date AS draft_bill_date, i.* FROM drafts d " +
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
                            ? L(r, "draft_gst_bp") / 100m : 0m,
                        InvoiceNo = r.ContainsKey("draft_invoice_no") &&
                            r["draft_invoice_no"] != null
                            ? (long?)L(r, "draft_invoice_no") : null,
                        BillDate = r.ContainsKey("draft_bill_date")
                            ? Dt(r, "draft_bill_date") : null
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
            // Sirf aaj: aane wali date ka bill (custom date) aaj
            // ki sale mein na gine.
            var v = Scalar("SELECT COALESCE(SUM(total_paisa),0) FROM bills WHERE date>=@p0 AND date<@p1 AND status<>'Returned'",
                Iso(DateTime.Today), Iso(DateTime.Today.AddDays(1)));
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
            foreach (var row in Query(
                "SELECT kind, COALESCE(SUM(amount_paisa),0) AS amt FROM cash_entries " +
                "WHERE date>=@p0 AND date<@p1 GROUP BY kind", lo, hi))
            {
                if (S(row, "kind") == "CashIn") r.CashIn = M(row, "amt");
                else if (S(row, "kind") == "CashOut") r.CashOut = M(row, "amt");
                else if (S(row, "kind") == "Expense") r.Expense = M(row, "amt");
            }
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
                            : (!string.IsNullOrEmpty(S(row, "customer_name")) &&
                               !string.Equals(S(row, "customer_name").Trim(), "Walk-in",
                                   StringComparison.OrdinalIgnoreCase)
                                ? S(row, "customer_name") : "Retail"),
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
            // Seed undo mein nahi jayega — 23 hazar dawaiyan
            // ek undo se ghayab na ho jayen.
            using (SuspendUndo())
            {
                var seed = SeedData.Medicines();
                ImportMedicines(seed, null);
                foreach (var m in SearchMedicines("", 100)) AddStock(m.Id, 200, "OPENING", DateTime.Today.AddMonths(18), Calculator.PerUnitRate(m.CostRate, m.UnitsPerPack), "Opening");
                SetSetting("seeded", "1");
            }
            ClearUndoHistory();
        }
    }
}
