using System;
using System.Collections.Generic;
using System.Text;

namespace Pharmacy.Core
{
    // Undo / Redo (FAISAL: poore software mein, har action par,
    // complete aur perfect). Tareeqa: har data table par SQLite
    // trigger laga hai — jo bhi tabdeeli ho (bill save/modify/
    // delete, purchase, dawai edit/delete, party khata, payment,
    // draft, hold, cash, import, user...), trigger us ki ulti
    // (undo) aur seedhi (redo) SQL _undo_log mein likh deta hai.
    // Koi action miss nahi hota, chahe wo aaj ka ho ya kal koi
    // naya feature jud jaye — table badlegi to trigger khud
    // pakar lega.
    //
    // Grouping: ek user action = ek undo step. App har action
    // ke baad CloseUndoGroup() bulata hai (idle par); chaaho to
    // UndoScope("Bill save") se label ke sath bhi band sakte
    // hain. Bina scope ke pehli tabdeeli khud group bana leti
    // hai, is liye koi raasta chhootta nahi.
    //
    // settings table jaan boojh kar bahir hai: license, trial,
    // admin password, printer aur next_bill_no undo se kabhi
    // nahi badlenge (activation/password mehfooz).
    public partial class PharmacyDb
    {
        private int _undoScopeDepth;

        private static readonly HashSet<string> UndoExcludedTables =
            new HashSet<string> { "settings", "_undo_log", "_undo_groups", "_undo_state" };

        // CreateSchema ke shuru mein: purane triggers hata do
        // taake migration/backfill ki tabdeeliyan undo history
        // mein na jayen. Aakhir mein InstallUndo dobara lagata hai.
        private void DropUndoTriggers()
        {
            try
            {
                foreach (var r in Query(
                    "SELECT name FROM sqlite_master WHERE type='trigger' AND name LIKE '_undo\\_%' ESCAPE '\\'"))
                    Exec("DROP TRIGGER IF EXISTS \"" + S(r, "name") + "\"");
                if (Scalar("SELECT name FROM sqlite_master WHERE type='table' AND name='_undo_state'") != null)
                    Exec("UPDATE _undo_state SET recording=0, grp=0");
            }
            catch { /* undo na lage to software na ruke */ }
        }

        private void InstallUndo()
        {
            try
            {
                Exec("CREATE TABLE IF NOT EXISTS _undo_groups(" +
                     "grp INTEGER PRIMARY KEY AUTOINCREMENT, label TEXT, created TEXT, undone INTEGER NOT NULL DEFAULT 0)");
                Exec("CREATE TABLE IF NOT EXISTS _undo_log(" +
                     "id INTEGER PRIMARY KEY AUTOINCREMENT, grp INTEGER NOT NULL, tbl TEXT, undo_sql TEXT, redo_sql TEXT)");
                Exec("CREATE INDEX IF NOT EXISTS ix_undo_log_grp ON _undo_log(grp, id)");
                Exec("CREATE TABLE IF NOT EXISTS _undo_state(" +
                     "id INTEGER PRIMARY KEY CHECK(id=1), grp INTEGER NOT NULL DEFAULT 0, recording INTEGER NOT NULL DEFAULT 1)");
                Exec("INSERT OR IGNORE INTO _undo_state(id, grp, recording) VALUES(1, 0, 1)");
                Exec("UPDATE _undo_state SET grp=0, recording=1 WHERE id=1");

                var tables = new List<string>();
                foreach (var r in Query(
                    "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\'"))
                {
                    string t = S(r, "name");
                    if (!UndoExcludedTables.Contains(t)) tables.Add(t);
                }
                foreach (var tbl in tables)
                {
                    var cols = new List<string>();
                    foreach (var r in Query("PRAGMA table_info(\"" + tbl + "\")"))
                        cols.Add(S(r, "name"));
                    if (cols.Count == 0) continue;
                    CreateUndoTriggers(tbl, cols);
                }
                PruneUndoHistory();
            }
            catch { /* undo na lage to software na ruke */ }
        }

        private void CreateUndoTriggers(string tbl, List<string> cols)
        {
            string colList = string.Join(",", cols.ConvertAll(c => "\"" + c + "\"").ToArray());
            string newVals = string.Join("||','||", cols.ConvertAll(c => "quote(NEW.\"" + c + "\")").ToArray());
            string oldVals = string.Join("||','||", cols.ConvertAll(c => "quote(OLD.\"" + c + "\")").ToArray());
            string changed = string.Join(" OR ",
                cols.ConvertAll(c => "OLD.\"" + c + "\" IS NOT NEW.\"" + c + "\"").ToArray());

            // Har tabdeeli se pehle: (1) nayi tabdeeli redo ko
            // khatam karti hai, (2) group na ho to khud ban jaye.
            string prelude =
                "DELETE FROM _undo_log WHERE grp IN (SELECT grp FROM _undo_groups WHERE undone=1) " +
                "AND EXISTS(SELECT 1 FROM _undo_state WHERE recording=1); " +
                "DELETE FROM _undo_groups WHERE undone=1 " +
                "AND EXISTS(SELECT 1 FROM _undo_state WHERE recording=1); " +
                "INSERT INTO _undo_groups(label,created,undone) " +
                "SELECT 'Tabdeeli', datetime('now','localtime'), 0 FROM _undo_state WHERE recording=1 AND grp=0; " +
                "UPDATE _undo_state SET grp=(SELECT MAX(grp) FROM _undo_groups) WHERE recording=1 AND grp=0; ";

            string insertRowNew =
                "'INSERT OR REPLACE INTO \"" + tbl + "\"(rowid," + colList + ") VALUES('||NEW.rowid||','||" + newVals + "||')'";
            string insertRowOld =
                "'INSERT OR REPLACE INTO \"" + tbl + "\"(rowid," + colList + ") VALUES('||OLD.rowid||','||" + oldVals + "||')'";
            string deleteNew = "'DELETE FROM \"" + tbl + "\" WHERE rowid='||NEW.rowid";
            string deleteOld = "'DELETE FROM \"" + tbl + "\" WHERE rowid='||OLD.rowid";

            Exec("CREATE TRIGGER \"_undo_i_" + tbl + "\" AFTER INSERT ON \"" + tbl + "\" BEGIN " +
                 prelude +
                 "INSERT INTO _undo_log(grp,tbl,undo_sql,redo_sql) SELECT grp,'" + tbl + "'," +
                 deleteNew + "," + insertRowNew +
                 " FROM _undo_state WHERE recording=1; END");
            Exec("CREATE TRIGGER \"_undo_u_" + tbl + "\" AFTER UPDATE ON \"" + tbl + "\" WHEN " + changed + " BEGIN " +
                 prelude +
                 "INSERT INTO _undo_log(grp,tbl,undo_sql,redo_sql) SELECT grp,'" + tbl + "'," +
                 insertRowOld + "," + insertRowNew +
                 " FROM _undo_state WHERE recording=1; END");
            Exec("CREATE TRIGGER \"_undo_d_" + tbl + "\" AFTER DELETE ON \"" + tbl + "\" BEGIN " +
                 prelude +
                 "INSERT INTO _undo_log(grp,tbl,undo_sql,redo_sql) SELECT grp,'" + tbl + "'," +
                 insertRowOld + "," + deleteOld +
                 " FROM _undo_state WHERE recording=1; END");
        }

        private void PruneUndoHistory()
        {
            try
            {
                // Aakhri 200 action yaad rakhen — is se purane
                // khud saaf, database phoolta nahi.
                Exec("DELETE FROM _undo_log WHERE grp IN (" +
                     "SELECT grp FROM _undo_groups WHERE undone=0 ORDER BY grp DESC LIMIT -1 OFFSET 200)");
                Exec("DELETE FROM _undo_groups WHERE undone=0 AND grp NOT IN (SELECT DISTINCT grp FROM _undo_log)");
                Exec("DELETE FROM _undo_groups WHERE grp NOT IN (SELECT DISTINCT grp FROM _undo_log)");
            }
            catch { }
        }

        // Ek action ko label ke sath ek undo step bandna ho to.
        public IDisposable UndoScope(string label)
        {
            if (_undoScopeDepth == 0)
            {
                CloseUndoGroup();
                Exec("INSERT INTO _undo_groups(label,created,undone) VALUES(@p0, datetime('now','localtime'), 0)",
                    string.IsNullOrEmpty(label) ? "Tabdeeli" : label);
                Exec("UPDATE _undo_state SET grp=(SELECT MAX(grp) FROM _undo_groups) WHERE id=1");
            }
            _undoScopeDepth++;
            return new UndoScopeHandle(this);
        }

        private sealed class UndoScopeHandle : IDisposable
        {
            private PharmacyDb _db;
            public UndoScopeHandle(PharmacyDb db) { _db = db; }
            public void Dispose()
            {
                if (_db == null) return;
                var db = _db; _db = null;
                if (--db._undoScopeDepth <= 0)
                {
                    db._undoScopeDepth = 0;
                    db.CloseUndoGroup();
                }
            }
        }

        // Mojooda group band karen (App har action ke baad
        // bulata hai). Khaali group (koi tabdeeli nahi hui)
        // khud ghayab ho jata hai.
        public void CloseUndoGroup()
        {
            if (_undoScopeDepth > 0) return;
            try
            {
                // Group khula hi nahi to kuch na karo — App har
                // key/click par bulata hai, khaali SQL na chale.
                object open = Scalar("SELECT grp FROM _undo_state WHERE id=1");
                if (open == null || Convert.ToInt64(open) == 0) return;
                Exec("UPDATE _undo_state SET grp=0 WHERE id=1");
                Exec("DELETE FROM _undo_groups WHERE grp NOT IN (SELECT DISTINCT grp FROM _undo_log)");
                PruneUndoHistory();
            }
            catch { }
        }

        // Seed/restore jaisi jagah jahan tabdeeli undo mein
        // nahi jani chahiye.
        public IDisposable SuspendUndo()
        {
            try { Exec("UPDATE _undo_state SET recording=0 WHERE id=1"); } catch { }
            return new SuspendUndoHandle(this);
        }

        private sealed class SuspendUndoHandle : IDisposable
        {
            private PharmacyDb _db;
            public SuspendUndoHandle(PharmacyDb db) { _db = db; }
            public void Dispose()
            {
                if (_db == null) return;
                var db = _db; _db = null;
                try { db.Exec("UPDATE _undo_state SET recording=1 WHERE id=1"); } catch { }
            }
        }

        public void ClearUndoHistory()
        {
            try
            {
                Exec("DELETE FROM _undo_log");
                Exec("DELETE FROM _undo_groups");
                Exec("UPDATE _undo_state SET grp=0, recording=1 WHERE id=1");
            }
            catch { }
        }

        private string UndoGroupLabel(long grp, string stored)
        {
            if (!string.IsNullOrEmpty(stored) && stored != "Tabdeeli") return stored;
            // Label na diya gaya ho to table se pehchan len —
            // message saaf aye ke kya undo hua.
            var tables = new HashSet<string>();
            foreach (var r in Query("SELECT DISTINCT tbl FROM _undo_log WHERE grp=@p0", grp))
                tables.Add(S(r, "tbl"));
            if (tables.Contains("bills") || tables.Contains("bill_items")) return "Bill";
            if (tables.Contains("sales_returns")) return "Sale Return";
            if (tables.Contains("purchases") || tables.Contains("purchase_items")) return "Purchase";
            if (tables.Contains("purchase_holds") || tables.Contains("purchase_hold_items")) return "Hold Invoice";
            if (tables.Contains("drafts") || tables.Contains("draft_items")) return "Draft";
            if (tables.Contains("cash_entries")) return "Cash Entry";
            if (tables.Contains("party_ledger") || tables.Contains("credit_notes")) return "Party Khata";
            if (tables.Contains("parties")) return "Party";
            if (tables.Contains("supplier_payments")) return "Supplier Payment";
            if (tables.Contains("suppliers")) return "Supplier";
            if (tables.Contains("medicines")) return "Dawai";
            if (tables.Contains("users")) return "User";
            if (tables.Contains("batches") || tables.Contains("stock_movements")) return "Stock";
            return "Tabdeeli";
        }

        public string NextUndoLabel
        {
            get
            {
                try
                {
                    var rows = Query("SELECT grp,label FROM _undo_groups WHERE undone=0 ORDER BY grp DESC LIMIT 1");
                    return rows.Count == 0 ? null : UndoGroupLabel(L(rows[0], "grp"), S(rows[0], "label"));
                }
                catch { return null; }
            }
        }

        public string NextRedoLabel
        {
            get
            {
                try
                {
                    var rows = Query("SELECT grp,label FROM _undo_groups WHERE undone=1 ORDER BY grp ASC LIMIT 1");
                    return rows.Count == 0 ? null : UndoGroupLabel(L(rows[0], "grp"), S(rows[0], "label"));
                }
                catch { return null; }
            }
        }

        public bool CanUndo { get { return NextUndoLabel != null; } }
        public bool CanRedo { get { return NextRedoLabel != null; } }

        // Saved bill undo se kabhi nahi hatega (FAISAL): parchi
        // nikal chuki hoti hai, bill record permanent hai. Galti
        // ho to Modify ya Sale Return hai. Aisa group undo ki
        // deewar hai — us se peeche ki history bhi band, warna
        // stock/khata ka hisaab bigar jayega. Bill Modify ka
        // undo (purani halat wapis) aur Return ka undo chalta
        // rahega, kyunke un mein bill khatam nahi hota.
        public bool NextUndoIsSavedBill
        {
            get
            {
                try
                {
                    var rows = Query("SELECT grp FROM _undo_groups WHERE undone=0 ORDER BY grp DESC LIMIT 1");
                    if (rows.Count == 0) return false;
                    return Convert.ToInt64(Scalar(
                        "SELECT COUNT(*) FROM _undo_log WHERE grp=@p0 AND tbl='bills' " +
                        "AND undo_sql LIKE 'DELETE FROM \"bills\"%'", L(rows[0], "grp"))) > 0;
                }
                catch { return false; }
            }
        }

        // Aakhri action wapis. Label wapis milta hai, kuch na
        // ho to null. Poora group ek transaction mein ulta
        // chalta hai — aadha undo kabhi nahi hoga.
        public string PerformUndo()
        {
            CloseUndoGroup();
            if (NextUndoIsSavedBill) return null; // saved bill mehfooz
            var rows = Query("SELECT grp,label FROM _undo_groups WHERE undone=0 ORDER BY grp DESC LIMIT 1");
            if (rows.Count == 0) return null;
            long grp = L(rows[0], "grp");
            string label = UndoGroupLabel(grp, S(rows[0], "label"));
            ApplyUndoGroup(grp, true);
            InvalidateSearchIndex();
            return label;
        }

        public string PerformRedo()
        {
            CloseUndoGroup();
            var rows = Query("SELECT grp,label FROM _undo_groups WHERE undone=1 ORDER BY grp ASC LIMIT 1");
            if (rows.Count == 0) return null;
            long grp = L(rows[0], "grp");
            string label = UndoGroupLabel(grp, S(rows[0], "label"));
            ApplyUndoGroup(grp, false);
            InvalidateSearchIndex();
            return label;
        }

        private void ApplyUndoGroup(long grp, bool undo)
        {
            var sqls = new List<string>();
            foreach (var r in Query(
                "SELECT " + (undo ? "undo_sql" : "redo_sql") + " AS s FROM _undo_log WHERE grp=@p0 ORDER BY id " +
                (undo ? "DESC" : "ASC"), grp))
                sqls.Add(S(r, "s"));
            using (var tx = _conn.BeginTransaction())
            {
                Exec("UPDATE _undo_state SET recording=0, grp=0 WHERE id=1");
                // Ulti tartib mein FK beech mein na roke — check
                // transaction ke aakhir par ho, jab sab wapis
                // apni jagah par hoga.
                Exec("PRAGMA defer_foreign_keys=ON");
                foreach (var sql in sqls) Exec(sql);
                Exec("UPDATE _undo_groups SET undone=@p0 WHERE grp=@p1", undo ? 1 : 0, grp);
                Exec("UPDATE _undo_state SET recording=1 WHERE id=1");
                tx.Commit();
            }
        }
    }
}
