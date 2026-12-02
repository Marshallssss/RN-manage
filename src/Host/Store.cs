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
        Execute(db, """
            PRAGMA journal_mode=WAL;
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
            """);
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
