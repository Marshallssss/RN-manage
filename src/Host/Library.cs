using System.Text.Json;
using Microsoft.Data.Sqlite;
using static Store;

static class Library
{
    public static void Map(RouteGroupBuilder api,Store store)
    {
        using(var db=store.Open())Execute(db,"""
            CREATE TABLE IF NOT EXISTS views(id INTEGER PRIMARY KEY,name TEXT NOT NULL UNIQUE,query TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS drafts(id INTEGER PRIMARY KEY,key TEXT UNIQUE NOT NULL,owner TEXT NOT NULL,body TEXT NOT NULL,rev INTEGER NOT NULL DEFAULT 1);
            """);
        api.MapPost("/query",(Query q)=>{using var db=store.Open();return Search(db,q);});
        api.MapGet("/views",()=>{using var db=store.Open();return Rows(db,"SELECT * FROM views ORDER BY name");});
        api.MapPost("/views",(View v)=>{using var db=store.Open();if(string.IsNullOrWhiteSpace(v.Name))return Results.BadRequest();Execute(db,"INSERT INTO views(name,query) VALUES($p0,$p1)",v.Name,JsonSerializer.Serialize(v.Query,JsonSerializerOptions.Web));return Results.Ok();});
        api.MapPost("/labels",(Bulk b,HttpContext c)=>{using var db=store.Open();return Write(db,()=>{
            if(b.Items.Length==0||Rows(db,"SELECT 1 FROM tags WHERE id=$p0",b.Tag).Count!=1)throw new ArgumentException("请选择条目和标签");
            foreach(var i in b.Items){
                if(Execute(db,"UPDATE requirements SET rev=rev+1 WHERE id=$p0 AND rev=$p1",i.Id,i.Rev)!=1)throw new InvalidOperationException("部分条目已变化，整批未保存");
                Execute(db,b.Remove?"DELETE FROM labels WHERE item=$p0 AND tag=$p1":"INSERT OR IGNORE INTO labels VALUES($p0,$p1)",i.Id,b.Tag);
                Execute(db,"INSERT INTO revisions VALUES($p0,$p1,$p2,$p3)",i.Id,i.Rev+1,JsonSerializer.Serialize(new{tag=b.Tag,remove=b.Remove}),c.User.Identity!.Name);
            }return Results.Ok();});});
        api.MapGet("/drafts",(HttpContext c)=>{using var db=store.Open();return Rows(db,"SELECT key,body,rev FROM drafts WHERE owner=$p0 ORDER BY id DESC",c.User.Identity!.Name);});
        api.MapPost("/drafts",(DraftSave d,HttpContext c)=>{using var db=store.Open();return Write(db,()=>{
            if(d.Rev==0)Execute(db,"INSERT INTO drafts(key,owner,body) VALUES($p0,$p1,$p2)",d.Key.ToString(),c.User.Identity!.Name,d.Body.GetRawText());
            else if(Execute(db,"UPDATE drafts SET body=$p0,rev=rev+1 WHERE key=$p1 AND owner=$p2 AND rev=$p3",d.Body.GetRawText(),d.Key.ToString(),c.User.Identity!.Name,d.Rev)!=1)throw new InvalidOperationException("草稿已变化");
            return new{rev=d.Rev+1};});});
    }
    public static List<Dictionary<string,object?>> Search(SqliteConnection db,Query q)
    {
        var where=new List<string>();var args=new List<object?>();
        string Bind(object? v){string key="$p"+args.Count;args.Add(v);return key;}
        if(!string.IsNullOrWhiteSpace(q.Q)){var p=Bind(q.Q.Trim());where.Add($"(instr(r.title,{p})>0 OR instr(r.number,{p})>0 OR instr(r.internal,{p})>0)");}
        if(q.Version>0)where.Add("r.version="+Bind(q.Version));
        var tags=(q.Include??[]).Concat(q.Exclude??[]).Distinct().ToArray();
        if(tags.Length>300)throw new ArgumentException("标签过多");
        foreach(var id in tags)if(Rows(db,"SELECT id FROM tags WHERE id=$p0",id).Count==0)throw new ArgumentException("引用标签已失效，请修正筛选");
        if(q.Untagged)where.Add("NOT EXISTS(SELECT 1 FROM labels WHERE item=r.id)");
        void Group(long[]? ids,bool exclude){if(ids==null||ids.Length==0)return;
            var list=string.Join(",",ids.Distinct().Select(t=>Bind(t)));string match=$"SELECT COUNT(*) FROM labels WHERE item=r.id AND tag IN ({list})";
            where.Add($"({match})"+(exclude?"=0":q.Any?">0":"="+ids.Distinct().Count()));}
        Group(q.Include,false);Group(q.Exclude,true);
        string clauses=where.Count==0?"1":string.Join(" AND ",where);
        return Rows(db,$"SELECT r.*,v.name AS versionName,(SELECT group_concat(tag) FROM labels WHERE item=r.id) AS tagIds FROM requirements r JOIN versions v ON v.id=r.version WHERE {clauses} ORDER BY r.id DESC LIMIT 50 OFFSET "+Bind(Math.Max(0L,(long)q.Page-1)*50),args.ToArray());
    }
}
record Query(string? Q,long? Version,long[]? Include,long[]? Exclude,bool Any,bool Untagged,int Page=1);
record View(string Name,Query Query);
record Bulk(RevisionRef[] Items,long Tag,bool Remove);
record RevisionRef(long Id,long Rev);
record DraftSave(Guid Key,int Rev,JsonElement Body);
