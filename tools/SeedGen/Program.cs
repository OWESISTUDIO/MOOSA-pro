using System; using System.IO; using Microsoft.Data.Sqlite; using Pharmacy.Core;
class P { static int Main(string[] a) {
  string csv=a[0], outDb=a[1];
  if (File.Exists(outDb)) File.Delete(outDb);
  using (var db=new PharmacyDb(outDb,()=>new SqliteConnection("Data Source="+outDb))) {
    System.Collections.Generic.List<string[]> rows;
    using(var sr=new StreamReader(csv)) rows=CsvImport.ReadCsv(sr);
    var map=CsvImport.AutoMap(rows[0]); var problems=new ImportResult();
    var meds=CsvImport.RowsToMedicines(rows,map,true,problems);
    var imp=db.ImportMedicines(meds,null);
    db.SetSetting("seeded","seasoft-20261209");
    Console.WriteLine("seed: new="+imp.NewCount+" updated="+imp.UpdatedCount+" skipped="+problems.SkippedCount+" total="+db.CountMedicines());
    db.Checkpoint();
  }
  SqliteConnection.ClearAllPools();
  foreach(var suf in new[]{"-wal","-shm"}) if(File.Exists(outDb+suf)) File.Delete(outDb+suf);
  Console.WriteLine("size="+new FileInfo(outDb).Length);
  return 0;
} }
