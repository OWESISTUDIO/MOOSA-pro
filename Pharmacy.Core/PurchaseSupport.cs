using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;

namespace Pharmacy.Core
{
    public sealed class ReturnCandidate
    {
        public string Supplier { get; set; }
        public string Medicine { get; set; }
        public string Batch { get; set; }
        public DateTime Expiry { get; set; }
        public int Units { get; set; }
        public decimal Cost { get; set; }
    }

    public partial class PharmacyDb
    {
        // Positive batches only. Opening stock has no supplier invoice.
        public List<ReturnCandidate> ReturnList(DateTime through)
        {
            var result=new List<ReturnCandidate>();
            foreach (var r in Query(@"SELECT b.batch_no, b.expiry, b.qty_units, b.cost_paisa,
                    s.name AS supplier, m.name AS med
                FROM batches b JOIN medicines m ON m.id=b.medicine_id
                LEFT JOIN purchase_items i ON i.batch_id=b.id
                LEFT JOIN purchases p ON p.id=i.purchase_id
                LEFT JOIN suppliers s ON s.id=p.supplier_id
                WHERE b.qty_units>0 AND b.expiry IS NOT NULL AND b.expiry<=@p0
                ORDER BY s.name COLLATE NOCASE, b.expiry, m.name",IsoD(through)))
            {
                var date=Dt(r,"expiry");
                if (!date.HasValue) continue;
                result.Add(new ReturnCandidate { Supplier=S(r,"supplier")??"Unassigned",
                    Medicine=S(r,"med"), Batch=S(r,"batch_no"), Expiry=date.Value,
                    Units=(int)L(r,"qty_units"), Cost=M(r,"cost_paisa")*L(r,"qty_units") });
            }
            return result;
        }

        public long SimilarPurchase(long supplier, IList<PurchaseLine> lines, DateTime date)
        {
            foreach (var line in lines)
            {
                var id=Scalar(@"SELECT p.id FROM purchases p JOIN purchase_items i ON i.purchase_id=p.id
                    WHERE p.supplier_id=@p0 AND p.date>=@p1 AND p.date<@p2 AND i.medicine_id=@p3
                    AND trim(coalesce(i.batch_no,''))=@p4 COLLATE NOCASE AND i.qty_units=@p5
                    AND coalesce(i.free_loose,0)+coalesce(i.free_qty,0)*
                        (CASE WHEN i.is_box=1 THEN i.units_per_pack ELSE 1 END)=@p6
                    ORDER BY p.id DESC LIMIT 1",supplier,IsoD(date),IsoD(date.AddDays(1)),
                    line.MedicineId,(line.BatchNo??"").Trim(),line.PaidUnits,line.FreeUnits);
                if (id!=null && id!=DBNull.Value) return Convert.ToInt64(id);
            }
            return 0;
        }

        public void FlushBackup()
        {
            if (Convert.ToInt32(Scalar("PRAGMA wal_checkpoint(TRUNCATE)"))!=0)
                throw new IOException("Database busy. Backup baad mein karein.");
        }

        private static void VerifyDatabase(DbConnection c)
        {
            using (var cmd=c.CreateCommand())
            {
                cmd.CommandText="PRAGMA integrity_check";
                if (!string.Equals(Convert.ToString(cmd.ExecuteScalar()),"ok",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Backup integrity check failed.");
                cmd.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('settings','medicines','batches','bills','bill_items','purchases','purchase_items','users')";
                if (Convert.ToInt32(cmd.ExecuteScalar())!=8) throw new InvalidDataException("MOOSApro backup required.");
                // Admin password khatam kiya ho to hash jaan boojh
                // kar nahi hota — aisi backup bhi mukammal hai.
                cmd.CommandText="SELECT value FROM settings WHERE key='admin_pass_hash'";
                string passHash=Convert.ToString(cmd.ExecuteScalar());
                cmd.CommandText="SELECT value FROM settings WHERE key='admin_password_enabled'";
                string passEnabled=Convert.ToString(cmd.ExecuteScalar());
                if (string.IsNullOrEmpty(passHash) && passEnabled!="0")
                    throw new InvalidDataException("Incomplete backup.");
            }
        }

        public string RestoreChecked(string source, Func<string,DbConnection> open)
        {
            if (string.Equals(System.IO.Path.GetFullPath(Path),System.IO.Path.GetFullPath(source),StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a separate backup.");
            if (File.Exists(source+"-wal") && new FileInfo(source+"-wal").Length>0)
                throw new IOException("Open database. Choose an exported backup.");
            string suffix=Guid.NewGuid().ToString("N");
            string staged=Path+".restore-"+suffix, safety=Path+".safety-"+suffix+".db";
            try
            {
                File.Copy(source,staged);
                using (var c=open(staged)) { c.Open(); VerifyDatabase(c); }
                // Prove schema upgrades work on a disposable copy first.
                using (var probe=new PharmacyDb(staged,()=>open(staged))) probe.FlushBackup();
                FlushBackup();
                // CloseForBackup pool bhi saaf karta hai, is liye
                // apni connection ki wal/shm band ho jati hain.
                // Is ke baad bhi wal/shm hon to asal mein doosri
                // session khuli hai — wahan rukna hi safety hai.
                CloseForBackup();
                bool swapped=false;
                try
                {
                    if (File.Exists(Path+"-wal") || File.Exists(Path+"-shm"))
                        throw new IOException("Close other database sessions.");
                    File.Replace(staged,Path,safety);
                    swapped=true;
                    Reopen();
                    VerifyDatabase(_conn);
                    // Restore ke baad purani undo history ka
                    // matlab nahi — data badal chuka hai.
                    ClearUndoHistory();
                    return safety;
                }
                catch
                {
                    CloseAndClearPools();
                    if (swapped)
                    {
                        File.Delete(Path+"-wal");
                        File.Delete(Path+"-shm");
                        File.Replace(safety,Path,staged);
                    }
                    Reopen();
                    throw;
                }
            }
            finally
            {
                foreach (var f in new[]{staged,staged+"-wal",staged+"-shm"})
                    try { File.Delete(f); } catch (IOException) { }
            }
        }
    }
}
