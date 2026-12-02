using Microsoft.Data.Sqlite;
using static Store;

sealed class Backups(Store store,ILogger<Backups> log):BackgroundService
{
    static readonly object Gate=new();
    public static string Create(Store store,string reason)
    {
        lock(Gate){
            var folder=Environment.GetEnvironmentVariable("RN_BACKUPS")??Path.Combine(store.Root,"backups");
            Directory.CreateDirectory(folder);
            var path=Path.Combine(folder,$"RN-{reason}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.sqlite");
            using(var src=store.Open())
            using(var dest=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path+".partial",Pooling=false}.ToString())){
                dest.Open();src.BackupDatabase(dest);
                if(!Equals(Rows(dest,"PRAGMA integrity_check")[0]["integrity_check"],"ok")||Rows(dest,"PRAGMA foreign_key_check").Count>0)throw new InvalidDataException("备份完整性检查失败");
            }
            File.Move(path+".partial",path);return path;
        }
    }
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while(!token.IsCancellationRequested){
            try{
                var folder=Environment.GetEnvironmentVariable("RN_BACKUPS")??Path.Combine(store.Root,"backups");
                var backups=Directory.Exists(folder)?new DirectoryInfo(folder).GetFiles("RN-auto-*.sqlite").OrderByDescending(f=>f.LastWriteTimeUtc).ToArray():[];
                using var db=store.Open();
                if(Rows(db,"SELECT 1 FROM users LIMIT 1").Count>0 && (backups.Length==0||backups[0].LastWriteTimeUtc<DateTime.UtcNow.AddDays(-1))){
                    Create(store,"auto");
                    var keep=int.TryParse(Environment.GetEnvironmentVariable("RN_KEEP_BACKUPS"),out var n)?Math.Clamp(n,1,365):7;
                    foreach(var expired in backups.Skip(keep-1))expired.Delete();
                }
            }catch(Exception ex){log.LogError(ex,"自动备份失败");}
            await Task.Delay(TimeSpan.FromMinutes(10),token);
        }
    }
}
