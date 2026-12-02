using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using static Store;

static class Workspace
{
    public static void Map(RouteGroupBuilder api,Store store)
    {
        api.MapGet("/catalog",()=>{using var db=store.Open();return new{versions=Rows(db,"SELECT * FROM versions ORDER BY id"),tags=Rows(db,"SELECT * FROM tags ORDER BY name")};});
        api.MapPost("/versions",(VersionInput v)=>{using var db=store.Open();Execute(db,"INSERT INTO versions(name,parent) VALUES($p0,$p1)",Required(v.Name),v.Parent);return Results.Ok();});
        api.MapPost("/tags",(TagInput t,HttpContext c)=>{if(t.Blocked&&!c.User.IsInRole("admin"))return Results.StatusCode(403);
            if(!System.Text.RegularExpressions.Regex.IsMatch(t.Color,"^#[0-9a-fA-F]{6}$"))return Results.BadRequest();
            using var db=store.Open();Execute(db,"INSERT INTO tags(name,color,blocked) VALUES($p0,$p1,$p2)",Required(t.Name),t.Color,t.Blocked);return Results.Ok();});
        api.MapGet("/items",(string? q,long? version,long? tag,int? page)=>{
            using var db=store.Open();return Rows(db,"""
                SELECT r.*,v.name AS versionName,(SELECT group_concat(tag) FROM labels WHERE item=r.id) AS tagIds
                FROM requirements r JOIN versions v ON v.id=r.version
                WHERE ($p0='' OR instr(r.title,$p0)>0 OR instr(r.number,$p0)>0 OR instr(r.internal,$p0)>0)
                AND ($p1 IS NULL OR r.version=$p1) AND ($p2 IS NULL OR EXISTS(SELECT 1 FROM labels WHERE item=r.id AND tag=$p2))
                ORDER BY r.id DESC LIMIT 50 OFFSET $p3
                """,q??"",version,tag,50L*Math.Max(0,(page??1)-1));});
        api.MapPost("/items",(ItemInput i,HttpContext c)=>{using var db=store.Open();return Write(db,()=>{
            var title=Required(i.Title);
            long id;
            if(i.Id is {} existing){
                if(Execute(db,"UPDATE requirements SET number=$p0,title=$p1,module=$p2,internal=$p3,public=$p4,rev=rev+1 WHERE id=$p5 AND rev=$p6 AND version=$p7",i.Number,title,i.Module,i.Internal,i.Public,existing,i.Rev,i.Version)!=1)throw new InvalidOperationException("该记录已变化，请重新载入");
                id=existing;
            }else{
                Execute(db,"INSERT INTO requirements(version,number,title,module,internal,public) VALUES($p0,$p1,$p2,$p3,$p4,$p5)",i.Version,i.Number,title,i.Module,i.Internal,i.Public);
                id=(long)Rows(db,"SELECT last_insert_rowid() AS id")[0]["id"]!;
            }
            Execute(db,"DELETE FROM labels WHERE item=$p0",id);
            foreach(var tag in i.Tags.Distinct())Execute(db,"INSERT INTO labels VALUES($p0,$p1)",id,tag);
            Execute(db,"INSERT INTO revisions SELECT id,rev,$p0,$p1 FROM requirements WHERE id=$p2",JsonSerializer.Serialize(i),c.User.Identity!.Name,id);
            return new{id};});});
        api.MapGet("/path",(long start,long end)=>{using var db=store.Open();var path=PathRows(db,start,end);return path.SelectMany(v=>Rows(db,"SELECT id,number,title,public,rev,(SELECT group_concat(tag) FROM labels WHERE item=requirements.id) AS tagIds FROM requirements WHERE version=$p0 ORDER BY id",v["id"])).ToList();});
        api.MapPost("/preview",(DraftInput d,HttpContext c)=>{
            using var db=store.Open();var preview=Write(db,()=>Preview(db,d));var files=Documents.Render(preview.snapshot);
            return Write(db,()=>{var owner=c.User.Identity!.Name;
                Execute(db,"DELETE FROM preview_files WHERE owner=$p0",owner);
                foreach(var f in files)Execute(db,"INSERT INTO preview_files VALUES($p0,$p1,$p2,$p3)",owner,preview.digest,f.Key,f.Value);
                return preview;});});
        api.MapGet("/preview/{digest}/pdf",(string digest,HttpContext c)=>{
            using var db=store.Open();var r=Rows(db,"SELECT body FROM preview_files WHERE owner=$p0 AND digest=$p1 AND format='pdf'",c.User.Identity!.Name,digest).SingleOrDefault();
            return r==null?Results.NotFound():Results.File((byte[])r["body"]!,"application/pdf");});
        api.MapPost("/publish",(DraftInput d,HttpContext c)=>{using var db=store.Open();return Write(db,()=>{
            var author=c.User.Identity!.Name!;
            var key=author+"/"+d.Key.ToString();
            var prior=Rows(db,"SELECT id FROM releases WHERE token=$p0",key);
            if(prior.Count>0)return prior[0];
            var preview=Preview(db,d);
            if(preview.digest!=d.Digest)throw new InvalidOperationException("预览已变化，请重新核对");
            Execute(db,"INSERT INTO releases(token,customer,created,author,snapshot) VALUES($p0,$p1,$p2,$p3,$p4)",key,d.Customer,DateTimeOffset.UtcNow.ToString("O"),author,preview.snapshot);
            var result=Rows(db,"SELECT last_insert_rowid() AS id")[0];
            if(Execute(db,"INSERT INTO release_files SELECT $p0,format,body FROM preview_files WHERE owner=$p1 AND digest=$p2",result["id"],author,preview.digest)!=3)throw new InvalidOperationException("请重新预览本稿后发布");
            foreach(var i in d.Items)Execute(db,"INSERT INTO release_sources VALUES($p0,$p1,$p2)",result["id"],i.Id,i.Text.Trim());
            return result;});});
        api.MapGet("/archive",()=>{using var db=store.Open();return Rows(db,"SELECT id,customer,created,author FROM releases ORDER BY id DESC");});
        api.MapGet("/archive/{id:long}",(long id)=>{using var db=store.Open();var row=Rows(db,"SELECT snapshot FROM releases WHERE id=$p0",id).SingleOrDefault();return row==null?Results.NotFound():Results.Content((string)row["snapshot"]!,"application/json");});
    }
    static string Required(string s)=>string.IsNullOrWhiteSpace(s)?throw new ArgumentException("请填写必填项"):s.Trim();
    static List<Dictionary<string,object?>> PathRows(SqliteConnection db,long start,long end)
    {
        var path=Rows(db,"""
          WITH RECURSIVE chain(id,name,parent,depth) AS (
            SELECT id,name,parent,0 FROM versions WHERE id=$p0
            UNION ALL SELECT v.id,v.name,v.parent,c.depth+1 FROM versions v JOIN chain c ON v.id=c.parent WHERE c.id<>$p1
          ) SELECT id,name FROM chain ORDER BY depth DESC
          """,end,start);
        if(path.Count<2||(long)path[0]["id"]! !=start)throw new ArgumentException("请选择同一路线上先后发布的两个版本");
        return path.Skip(1).ToList();
    }
    static PreviewResult Preview(SqliteConnection db,DraftInput d)
    {
        var path=PathRows(db,d.Start,d.End);var versions=path.Select(v=>(long)v["id"]!).ToHashSet();
        if(d.Items.Length==0||d.Items.Select(i=>i.Id).Distinct().Count()!=d.Items.Length)throw new ArgumentException("请选择有效且不重复的条目");
        var items=new List<object>();
        foreach(var item in d.Items){
            var r=Rows(db,"SELECT id,number,version,rev FROM requirements WHERE id=$p0",item.Id).SingleOrDefault();
            if(r==null||!versions.Contains((long)r["version"]!))throw new ArgumentException("条目不属于本次升级路径");
            var tags=Rows(db,"SELECT t.name,t.color,t.blocked FROM labels l JOIN tags t ON t.id=l.tag WHERE l.item=$p0 ORDER BY t.id",item.Id);
            if(tags.Any(t=>(long)t["blocked"]! ==1))throw new ArgumentException("条目含禁止对外标签");
            items.Add(new{source=r,tags,text=Required(item.Text)});
        }
        var snapshot=JsonSerializer.Serialize(new{customer=Required(d.Customer),start=Rows(db,"SELECT id,name FROM versions WHERE id=$p0",d.Start)[0],path,items});
        return new(snapshot,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot))));
    }
}
record PreviewResult(string snapshot,string digest);
record DraftInput(long Start,long End,string Customer,DraftEntry[] Items,Guid Key,string? Digest);
record DraftEntry(long Id,string Text);
record ItemInput(long? Id,int? Rev,long Version,string Number,string Title,string Module,string Internal,string Public,long[] Tags);
record VersionInput(string Name,long? Parent);
record TagInput(string Name,string Color,bool Blocked);
