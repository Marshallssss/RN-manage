using static Store;
static class Trace
{
    public static void Map(RouteGroupBuilder api,Store store)
    {
        using(var conn=store.Open())Execute(conn,"""
            CREATE TABLE IF NOT EXISTS relations(item INTEGER REFERENCES requirements(id),other INTEGER REFERENCES requirements(id),kind TEXT NOT NULL,author TEXT NOT NULL,CHECK(item<>other),PRIMARY KEY(item,other,kind));
            CREATE TABLE IF NOT EXISTS release_sources(release INTEGER REFERENCES releases(id),item INTEGER REFERENCES requirements(id),description TEXT NOT NULL,PRIMARY KEY(release,item));
            """);
        api.MapGet("/trace/{id:long}",(long id)=>{using var db=store.Open();return new{
            revisions=Rows(db,"SELECT rev,author,body FROM revisions WHERE item=$p0 ORDER BY rev DESC",id),
            releases=Rows(db,"SELECT r.id,r.customer,s.description FROM release_sources s JOIN releases r ON r.id=s.release WHERE s.item=$p0 ORDER BY r.id DESC",id),
            historical=Rows(db,"SELECT d.id,d.name,h.page,h.text FROM historical_items h JOIN historical_docs d ON d.id=h.doc WHERE h.matched=$p0",id),
            sources=Rows(db,"SELECT f.name,r.source FROM import_rows r JOIN source_files f ON f.hash=r.hash WHERE item=$p0",id),
            relations=Rows(db,"SELECT * FROM relations WHERE item=$p0 OR other=$p0",id)};});
        api.MapPost("/relations",(Relation r,HttpContext c)=>{if(!new[]{"续改","重复","再次修复","回退","替代"}.Contains(r.Kind))return Results.BadRequest();
            using var db=store.Open();Execute(db,"INSERT INTO relations VALUES($p0,$p1,$p2,$p3)",r.Item,r.Other,r.Kind,c.User.Identity!.Name);return Results.Ok();});
        api.MapGet("/history/items/{id:long}/candidates",(long id)=>{using var db=store.Open();
            return Rows(db,"""
                SELECT r.id,r.number,r.title,v.name versionName FROM historical_items h JOIN requirements r ON
                (length(r.number)>0 AND instr(h.text,r.number)>0) OR (length(r.title)>=2 AND instr(h.text,r.title)>0)
                JOIN versions v ON v.id=r.version WHERE h.id=$p0 ORDER BY r.id LIMIT 50
                """,id);});
        api.MapGet("/stats",()=>{using var db=store.Open();return new{versions=Rows(db,"SELECT v.name,count(r.id) total FROM versions v LEFT JOIN requirements r ON r.version=v.id GROUP BY v.id ORDER BY v.id"),
            tags=Rows(db,"SELECT t.name,t.color,v.name versionName,count(l.item) total FROM tags t LEFT JOIN labels l ON l.tag=t.id LEFT JOIN requirements r ON r.id=l.item LEFT JOIN versions v ON v.id=r.version GROUP BY t.id,v.id ORDER BY t.id,v.id"),
            modules=Rows(db,"SELECT module,count(*) total FROM requirements GROUP BY module ORDER BY total DESC")};});
    }
}
record Relation(long Item,long Other,string Kind);
