using Microsoft.Data.Sqlite;

public sealed class Store
{
    public string Root { get; }
    private readonly string connectionString;

    public Store(string root)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(Root,"rn.sqlite"), ForeignKeys=true, DefaultTimeout=5 }.ToString();
        using var db = Open();
        var version = Convert.ToInt32(Rows(db, "PRAGMA user_version")[0]["user_version"]);
        if (version > 2) throw new InvalidDataException("数据库来自更高版本，请使用配套程序");
        if (version == 2) return;
        if (Rows(db, "SELECT 1 FROM sqlite_schema WHERE type='table' LIMIT 1").Count != 0)
        {
            if (Rows(db, "SELECT name FROM sqlite_schema WHERE type='table' AND name IN ('users','versions','requirements')").Count != 3)
                throw new InvalidDataException("当前数据库不是 RN Manager 业务库");
            Backups.Create(this, "before-schema-2");
        }
        Execute(db, "PRAGMA journal_mode=WAL");
        Write(db, () =>
        {
            Execute(db, """
            CREATE TABLE IF NOT EXISTS users(id INTEGER PRIMARY KEY,name TEXT NOT NULL UNIQUE COLLATE NOCASE,password TEXT NOT NULL,admin INTEGER NOT NULL CHECK(admin IN(0,1)));
            CREATE TABLE IF NOT EXISTS versions(id INTEGER PRIMARY KEY,name TEXT NOT NULL UNIQUE,parent INTEGER REFERENCES versions(id));
            CREATE UNIQUE INDEX IF NOT EXISTS one_child ON versions(parent) WHERE parent IS NOT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS one_root ON versions((1)) WHERE parent IS NULL;
            CREATE TABLE IF NOT EXISTS requirements(id INTEGER PRIMARY KEY,version INTEGER NOT NULL REFERENCES versions(id),number TEXT NOT NULL,title TEXT NOT NULL,module TEXT NOT NULL,internal TEXT NOT NULL,public TEXT NOT NULL,rev INTEGER NOT NULL DEFAULT 1);
            CREATE INDEX IF NOT EXISTS by_version ON requirements(version,id);
            CREATE INDEX IF NOT EXISTS by_number ON requirements(number);
            CREATE TABLE IF NOT EXISTS tags(id INTEGER PRIMARY KEY,name TEXT NOT NULL UNIQUE,color TEXT NOT NULL,blocked INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS labels(item INTEGER REFERENCES requirements(id),tag INTEGER REFERENCES tags(id),PRIMARY KEY(item,tag));
            CREATE TABLE IF NOT EXISTS releases(id INTEGER PRIMARY KEY,token TEXT NOT NULL UNIQUE,customer TEXT NOT NULL,created TEXT NOT NULL,author TEXT NOT NULL,snapshot TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS preview_files(owner TEXT,digest TEXT,format TEXT,body BLOB NOT NULL,PRIMARY KEY(owner,digest,format));
            CREATE TABLE IF NOT EXISTS release_files(release INTEGER REFERENCES releases(id),format TEXT NOT NULL,body BLOB NOT NULL,PRIMARY KEY(release,format));
            CREATE TABLE IF NOT EXISTS historical_docs(id INTEGER PRIMARY KEY,name TEXT NOT NULL,hash TEXT NOT NULL UNIQUE,body BLOB NOT NULL,author TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS historical_items(id INTEGER PRIMARY KEY,doc INTEGER REFERENCES historical_docs(id),page INTEGER NOT NULL,text TEXT NOT NULL,matched INTEGER REFERENCES requirements(id));
            CREATE TABLE IF NOT EXISTS revisions(item INTEGER NOT NULL,rev INTEGER NOT NULL,body TEXT NOT NULL,author TEXT NOT NULL,PRIMARY KEY(item,rev));
            CREATE TABLE IF NOT EXISTS source_files(hash TEXT PRIMARY KEY,name TEXT NOT NULL,body BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS import_rows(hash TEXT REFERENCES source_files(hash),source TEXT,item INTEGER REFERENCES requirements(id),reason TEXT,raw TEXT NOT NULL,PRIMARY KEY(hash,source));
            CREATE TABLE IF NOT EXISTS views(id INTEGER PRIMARY KEY,name TEXT NOT NULL UNIQUE,query TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS drafts(id INTEGER PRIMARY KEY,key TEXT UNIQUE NOT NULL,owner TEXT NOT NULL,body TEXT NOT NULL,rev INTEGER NOT NULL DEFAULT 1);
            CREATE TABLE IF NOT EXISTS relations(item INTEGER REFERENCES requirements(id),other INTEGER REFERENCES requirements(id),kind TEXT NOT NULL,author TEXT NOT NULL,CHECK(item<>other),PRIMARY KEY(item,other,kind));
            CREATE TABLE IF NOT EXISTS release_sources(release INTEGER REFERENCES releases(id),item INTEGER REFERENCES requirements(id),description TEXT NOT NULL,PRIMARY KEY(release,item));
            CREATE TABLE IF NOT EXISTS historical_corrections(item INTEGER NOT NULL REFERENCES historical_items(id),revision INTEGER NOT NULL,description TEXT NOT NULL,author TEXT NOT NULL,created TEXT NOT NULL,PRIMARY KEY(item,revision));
            PRAGMA user_version=2;
            """);
            return true;
        });
    }

    public SqliteConnection Open() { var db=new SqliteConnection(connectionString); db.Open(); return db; }
    private static SqliteCommand Command(SqliteConnection db,string sql,params object?[] args)
    {
        var cmd=db.CreateCommand(); cmd.CommandText=sql;
        // Commands participate in the active connection transaction.
        for(int i=0;i<args.Length;i++) cmd.Parameters.AddWithValue("$p"+i,args[i]??DBNull.Value);
        return cmd;
    }
    public static int Execute(SqliteConnection db,string sql,params object?[] args)
    { using var cmd=Command(db,sql,args); return cmd.ExecuteNonQuery(); }
    public static List<Dictionary<string,object?>> Rows(SqliteConnection db,string sql,params object?[] args)
    {
        using var cmd=Command(db,sql,args); using var r=cmd.ExecuteReader();
        var rows=new List<Dictionary<string,object?>>();
        while(r.Read()){var row=new Dictionary<string,object?>();for(int i=0;i<r.FieldCount;i++)row[r.GetName(i)]=r.IsDBNull(i)?null:r.GetValue(i);rows.Add(row);}
        return rows;
    }
    public static T Write<T>(SqliteConnection db, Func<T> action)
    {
        Execute(db,"BEGIN IMMEDIATE");
        try { var result=action(); Execute(db,"COMMIT");return result; }
        catch { Execute(db,"ROLLBACK"); throw; }
    }
}
