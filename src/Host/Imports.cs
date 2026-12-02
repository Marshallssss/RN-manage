using System.Security.Cryptography;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using S=DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.Data.Sqlite;
using static Store;

static class Imports
{
    record ImportRow(string Source,string Version,string Number,string Title,string Module,string Internal,string Public,string[] Tags,string? Reason);
    public static void Map(RouteGroupBuilder api,Store store)
    {
        using(var db=store.Open())Execute(db,"""
            CREATE TABLE IF NOT EXISTS source_files(hash TEXT PRIMARY KEY,name TEXT NOT NULL,body BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS import_rows(hash TEXT REFERENCES source_files(hash),source TEXT,item INTEGER REFERENCES requirements(id),reason TEXT,raw TEXT NOT NULL,PRIMARY KEY(hash,source));
            """);
        api.MapPost("/import/{kind}/{action}",async(string kind,string action,HttpContext c)=>{
            if(kind=="legacy"&&!c.User.IsInRole("admin"))return Results.StatusCode(403);
            if(kind is not ("legacy" or "xlsx")||action is not ("preview" or "commit"))return Results.NotFound();
            var form=await c.Request.ReadFormAsync();var f=form.Files.GetFile("file");if(f==null||f.Length is 0 or >20971520)return Results.BadRequest(new{error="请选择不超过 20 MB 的文件"});
            using var stream=new MemoryStream();await f.CopyToAsync(stream);byte[] bytes=stream.ToArray();string hash=Convert.ToHexString(SHA256.HashData(bytes));
            var rows=kind=="xlsx"?Excel(bytes):Legacy(bytes);
            using var db=store.Open();var versions=Rows(db,"SELECT id,name FROM versions").ToDictionary(v=>(string)v["name"]!,v=>(long)v["id"]!);
            var existing=Rows(db,"SELECT source FROM import_rows WHERE hash=$p0 AND item IS NOT NULL",hash).Select(r=>(string)r["source"]!).ToHashSet();
            var result=rows.Select(r=>r with{Reason=r.Reason??(existing.Contains(r.Source)?"已导入":!versions.ContainsKey(r.Version)?"请先建立对应版本":string.IsNullOrWhiteSpace(r.Title)?"标题为空":null)}).ToList();
            if(action=="commit"){
                if(form["hash"]!=hash)return Results.Conflict(new{error="原件变化，请重新预览"});
                Write(db,()=>{
                    Execute(db,"INSERT OR IGNORE INTO source_files VALUES($p0,$p1,$p2)",hash,Path.GetFileName(f.FileName),bytes);
                    foreach(var r in result){
                        if(r.Reason=="已导入")continue;
                        long? id=null;
                        if(r.Reason==null){
                            if(Rows(db,"SELECT item FROM import_rows WHERE hash=$p0 AND source=$p1 AND item IS NOT NULL",hash,r.Source).Count>0)continue;
                            Execute(db,"INSERT INTO requirements(version,number,title,module,internal,public) VALUES($p0,$p1,$p2,$p3,$p4,$p5)",versions[r.Version],r.Number,r.Title,r.Module,r.Internal,r.Public);
                            id=(long)Rows(db,"SELECT last_insert_rowid() AS id")[0]["id"]!;
                            foreach(var tag in r.Tags.Distinct()){
                                Execute(db,"INSERT OR IGNORE INTO tags(name,color) VALUES($p0,'#367a70')",tag);
                                Execute(db,"INSERT INTO labels SELECT $p0,id FROM tags WHERE name=$p1",id,tag);}
                            Execute(db,"INSERT INTO revisions VALUES($p0,1,$p1,$p2)",id,JsonSerializer.Serialize(r),c.User.Identity!.Name);
                        }
                        Execute(db,"INSERT OR REPLACE INTO import_rows VALUES($p0,$p1,$p2,$p3,$p4)",hash,r.Source,id,r.Reason,JsonSerializer.Serialize(r));
                    }
                    return true;});
            }
            return Results.Ok(new{hash,total=result.Count,eligible=result.Count(r=>r.Reason==null),rows=result.Take(150)});
        });
    }
    static List<ImportRow> Excel(byte[] bytes)
    {
        using var stream=new MemoryStream(bytes);
        using(var zip=new System.IO.Compression.ZipArchive(stream,System.IO.Compression.ZipArchiveMode.Read,true)){
            if(zip.Entries.Sum(e=>e.Length)>100_000_000)throw new ArgumentException("工作簿解压后过大");}
        stream.Position=0;using var book=SpreadsheetDocument.Open(stream,false);
        var main=book.WorkbookPart!;var sheet=(main.Workbook??throw new ArgumentException("无效工作簿")).Descendants<S.Sheet>().First();var part=(WorksheetPart)main.GetPartById(sheet.Id!);
        var strings=main.SharedStringTablePart?.SharedStringTable?.Elements<S.SharedStringItem>().Select(v=>v.InnerText).ToArray()??[];
        Dictionary<string,string> Cells(S.Row row)=>row.Elements<S.Cell>().ToDictionary(c=>new string((c.CellReference?.Value??"").TakeWhile(char.IsLetter).ToArray()),c=>c.DataType?.Value==S.CellValues.SharedString?strings[int.Parse(c.CellValue!.Text)]:c.InlineString?.InnerText??c.CellValue?.Text??"");
        var rows=(part.Worksheet??throw new ArgumentException("无效工作表")).Descendants<S.Row>().GetEnumerator();if(!rows.MoveNext())throw new ArgumentException("工作表为空");
        var headers=Cells(rows.Current).Where(c=>c.Value.Length>0).ToDictionary(p=>p.Value.Trim(),p=>p.Key);
        if(!headers.ContainsKey("合入版本")||!headers.ContainsKey("标题"))throw new ArgumentException("首行须含“合入版本”和“标题”");
        var result=new List<ImportRow>();while(rows.MoveNext()){var values=Cells(rows.Current);if(values.Values.All(string.IsNullOrWhiteSpace))continue;
            string Value(string key)=>headers.TryGetValue(key,out var col)?values.GetValueOrDefault(col,"").Trim():"";
            result.Add(new($"{sheet.Name}#{rows.Current.RowIndex}",Value("合入版本"),Value("编号"),Value("标题"),Value("模块"),Value("内部描述"),Value("对外发布描述"),Value("标签").Split(['，',','],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries),null));}
        return result;
    }
    static List<ImportRow> Legacy(byte[] bytes)
    {
        string path=Path.GetTempFileName();
        try{
            File.WriteAllBytes(path,bytes);using var old=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());old.Open();
            var rows=Rows(old,"""
                SELECT i.id,i.title,i.description,v.name AS version,
                    (SELECT count(*) FROM version_items x WHERE x.item_id=i.id AND x.inherited_from IS NULL) AS roots
                FROM items i LEFT JOIN version_items vi ON vi.item_id=i.id AND vi.inherited_from IS NULL
                LEFT JOIN versions v ON v.id=vi.version_id ORDER BY i.id
                """);
            var pdfIds=Rows(old,"SELECT name FROM sqlite_master WHERE type='table' AND name='import_sources'").Count>0?
                Rows(old,"SELECT DISTINCT item_id FROM import_sources").Select(x=>(long)x["item_id"]!).ToHashSet():new HashSet<long>();
            var tags=Rows(old,"SELECT it.item_id,t.name FROM item_tags it JOIN tags t ON t.id=it.tag_id").ToLookup(t=>(long)t["item_id"]!,t=>(string)t["name"]!);
            return rows.DistinctBy(r=>r["id"]).Select(r=>new ImportRow("item:"+r["id"],r["version"] as string??"","",r["title"] as string??"","",r["description"] as string??"","",tags[(long)r["id"]!].ToArray(),
                (long)r["roots"]! !=1||pdfIds.Contains((long)r["id"]!)?"旧版归属待核对":null)).ToList();
        }finally{File.Delete(path);}
    }
}
