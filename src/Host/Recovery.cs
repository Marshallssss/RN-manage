using Microsoft.Data.Sqlite;
using static Store;

static class Recovery
{
    public static void Restore(string root,string backup)
    {
        if(!File.Exists(backup))throw new FileNotFoundException("指定备份不存在",backup);
        var stage=Path.Combine(root,"restore-"+Guid.NewGuid().ToString("N")+".sqlite");
        var active=Path.Combine(root,"rn.sqlite");
        if(Path.GetFullPath(active).Equals(Path.GetFullPath(backup),StringComparison.OrdinalIgnoreCase))throw new ArgumentException("请选择备份副本");
        try{
            using(var source=OpenFile(backup,SqliteOpenMode.ReadOnly))
            using(var copy=OpenFile(stage,SqliteOpenMode.ReadWriteCreate)){source.BackupDatabase(copy);Validate(copy);Execute(copy,"PRAGMA journal_mode=DELETE");}
            if(File.Exists(active)){
                using(var previous=OpenFile(active,SqliteOpenMode.ReadWrite)){Execute(previous,"PRAGMA wal_checkpoint(TRUNCATE)");Execute(previous,"PRAGMA journal_mode=DELETE");}
                string previousPath=Path.Combine(root,"before-restore-"+Guid.NewGuid().ToString("N")+".sqlite");
                File.Replace(stage,active,previousPath);
            }else File.Move(stage,active);
        }finally{if(File.Exists(stage))File.Delete(stage);}
    }
    static SqliteConnection OpenFile(string file,SqliteOpenMode mode){
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Mode=mode,Pooling=false}.ToString());db.Open();return db;
    }
    static void Validate(SqliteConnection db){
        if(!Equals(Rows(db,"PRAGMA integrity_check")[0]["integrity_check"],"ok")||Rows(db,"PRAGMA foreign_key_check").Count>0)throw new InvalidDataException("备份完整性校验失败");
        foreach(var table in new[]{"users","versions","requirements","releases","release_files","historical_docs","labels","revisions"}){
            if(Rows(db,"SELECT 1 FROM sqlite_master WHERE type='table' AND name=$p0",table).Count!=1)throw new InvalidDataException("不是可恢复的 RN Manager 数据库");}
    }
}
