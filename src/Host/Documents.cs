using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W=DocumentFormat.OpenXml.Wordprocessing;
using S=DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.Data.Sqlite;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Core;
using static Store;

static class Documents
{
    public static void Map(RouteGroupBuilder api,Store store)
    {
        api.MapGet("/archive/{id:long}/file/{format}",(long id,string format)=>{
            using var db=store.Open();var row=Rows(db,"SELECT body FROM release_files WHERE release=$p0 AND format=$p1",id,format).SingleOrDefault();
            return row==null?Results.NotFound():Results.File((byte[])row["body"]!,format=="pdf"?"application/pdf":"application/octet-stream",$"RN-{id}.{format}");
        });
        api.MapGet("/history",()=>{using var db=store.Open();return Rows(db,"SELECT id,name,author FROM historical_docs ORDER BY id DESC");});
        api.MapGet("/history/{id:long}",(long id)=>{using var db=store.Open();return Rows(db,"SELECT h.id,h.page,h.text,h.matched,c.description AS corrected,coalesce(c.revision,0) AS revision FROM historical_items h LEFT JOIN historical_corrections c ON c.item=h.id AND c.revision=(SELECT max(revision) FROM historical_corrections WHERE item=h.id) WHERE h.doc=$p0 ORDER BY h.id",id);});
        api.MapGet("/history/{id:long}/file",(long id)=>{using var db=store.Open();var r=Rows(db,"SELECT body FROM historical_docs WHERE id=$p0",id).SingleOrDefault();return r==null?Results.NotFound():Results.File((byte[])r["body"]!,"application/pdf");});
        api.MapPost("/history/{id:long}/correct",(long id,CorrectionInput input,HttpContext context)=>{
            if(string.IsNullOrWhiteSpace(input.Description))return Results.BadRequest(new{error="校订文字不能为空"});
            using var db=store.Open();
            return Write(db,()=>{
                if(Rows(db,"SELECT id FROM historical_items WHERE id=$p0",id).Count==0)return Results.NotFound();
                var current=(long)Rows(db,"SELECT coalesce(max(revision),0) AS rev FROM historical_corrections WHERE item=$p0",id)[0]["rev"]!;
                if(current!=input.Revision)return Results.Conflict(new{error="此条目已由其他用户校订，请重新打开"});
                Execute(db,"INSERT INTO historical_corrections VALUES($p0,$p1,$p2,$p3,$p4)",id,current+1,input.Description.Trim(),context.User.Identity!.Name,DateTimeOffset.UtcNow.ToString("O"));
                return Results.Ok();
            });
        });
        api.MapPost("/history/{id:long}/match",(long id,MatchInput m)=>{using var db=store.Open();return Execute(db,"UPDATE historical_items SET matched=$p0 WHERE id=$p1",m.Requirement,id)==1?Results.Ok():Results.NotFound();});
        api.MapPost("/history",async(HttpContext c)=>{
            var form=await c.Request.ReadFormAsync();var file=form.Files.GetFile("file");
            if(file==null||file.Length is 0 or >20971520)return Results.BadRequest(new{error="请选择不超过 20 MB 的 PDF"});
            using var buffer=new MemoryStream();await file.CopyToAsync(buffer,c.RequestAborted);var bytes=buffer.ToArray();
            if(!bytes.AsSpan().StartsWith("%PDF-"u8))return Results.BadRequest(new{error="无效 PDF"});
            var hash=Convert.ToHexString(SHA256.HashData(bytes));using var db=store.Open();
            if(Rows(db,"SELECT id FROM historical_docs WHERE hash=$p0",hash).Count>0)return Results.Conflict(new{error="原件已存在"});
            var dir=Directory.CreateTempSubdirectory("rn-pdf-");
            try{
                string input=Path.Combine(dir.FullName,"input.pdf"),output=Path.Combine(dir.FullName,"text.json");
                await File.WriteAllBytesAsync(input,bytes);
                var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};
                start.ArgumentList.Add("--extract-pdf");start.ArgumentList.Add(input);start.ArgumentList.Add(output);
                using var worker=Process.Start(start)!;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted);timeout.CancelAfter(TimeSpan.FromSeconds(45));
                try{await worker.WaitForExitAsync(timeout.Token);}finally{if(!worker.HasExited){worker.Kill(true);await worker.WaitForExitAsync();}}
                if(worker.ExitCode!=0||!File.Exists(output))return Results.BadRequest(new{error="PDF 解析失败，请检查文件或页数"});
                var pages=JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(output))!;
                return Write(db,()=>{
                    Execute(db,"INSERT INTO historical_docs(name,hash,body,author) VALUES($p0,$p1,$p2,$p3)",Path.GetFileName(file.FileName),hash,bytes,c.User.Identity!.Name);
                    long id=(long)Rows(db,"SELECT last_insert_rowid() AS id")[0]["id"]!;
                    for(int i=0;i<pages.Length;i++){
                        foreach(var entry in SplitEntries(pages[i]))
                            Execute(db,"INSERT INTO historical_items(doc,page,text) VALUES($p0,$p1,$p2)",id,i+1,entry);
                    }
                    return Results.Ok(new{id});});
            }finally{dir.Delete(true);}
        });
        api.MapPost("/backup",(HttpContext c)=>{
            if(!c.User.IsInRole("admin"))return Results.StatusCode(403);
            return Results.Ok(new{file=Path.GetFileName(Backups.Create(store,"manual"))});});
    }
    private static IEnumerable<string> SplitEntries(string page)
    {
        // Split at explicit list markers or ticket IDs. Preserve the introductory text
        // and every continuation line; unfamiliar layouts remain reviewable as a page.
        const string boundary=@"(?m)^(?=[ \t]*(?:[-•●][ \t]+|[0-9]{1,3}[.、)][ \t]+|[A-Za-z]{2,12}[-_]\d+\b))";
        var parts=System.Text.RegularExpressions.Regex.Split(page,boundary).Where(part=>!string.IsNullOrWhiteSpace(part)).ToArray();
        return parts.Length==0 ? [page] : parts;
    }

    public static void Extract(string input,string output)
    {
        using var pdf=UglyToad.PdfPig.PdfDocument.Open(input);
        if(pdf.NumberOfPages>400)throw new ArgumentException("PDF 页数超过限制");
        var pages=new List<string>();
        foreach(var page in pdf.GetPages())pages.Add(UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(page));
        File.WriteAllText(output,JsonSerializer.Serialize(pages));
    }

    public static Dictionary<string,byte[]> Render(string snapshot)
    {
        using var json=JsonDocument.Parse(snapshot);var root=json.RootElement;
        var lines=new List<string>{"Release Note",root.GetProperty("customer").GetString()!,root.GetProperty("start").GetProperty("name").GetString()+" → "+root.GetProperty("path").EnumerateArray().Last().GetProperty("name").GetString()};
        var entries=root.GetProperty("items").EnumerateArray().Select(i=>new[]{i.GetProperty("source").GetProperty("number").GetString()!,i.GetProperty("text").GetString()!}).ToList();
        lines.AddRange(entries.Select(e=>string.Join("  ",e)));
        var files=new Dictionary<string,byte[]>();
        void Save(string format,byte[] bytes)=>files.Add(format,bytes);
        using var doc=new MemoryStream();
        using(var word=WordprocessingDocument.Create(doc,WordprocessingDocumentType.Document)){
            var part=word.AddMainDocumentPart();part.Document=new W.Document(new W.Body(lines.Select(s=>new W.Paragraph(new W.Run(new W.Text(s))))));}
        Save("docx",doc.ToArray());
        using var sheet=new MemoryStream();
        using(var book=SpreadsheetDocument.Create(sheet,SpreadsheetDocumentType.Workbook)){
            var main=book.AddWorkbookPart();var part=main.AddNewPart<WorksheetPart>();var data=new S.SheetData();
            foreach(var row in lines.Take(3).Select(l=>new[]{l}).Concat(new[]{new[]{"编号","发布描述"}}).Concat(entries))
                data.Append(new S.Row(row.Select(s=>new S.Cell{DataType=S.CellValues.InlineString,InlineString=new S.InlineString(new S.Text(s))})));
            part.Worksheet=new S.Worksheet(data);main.Workbook=new S.Workbook(new S.Sheets(new S.Sheet{Name="Release Note",SheetId=1,Id=main.GetIdOfPart(part)}));}
        Save("xlsx",sheet.ToArray());
        var pdf=new PdfDocumentBuilder();
        var fontPath=Path.Combine(AppContext.BaseDirectory,"fonts","NotoSansSC-Regular.ttf");
        var font=pdf.AddTrueTypeFont(File.ReadAllBytes(fontPath));
        var page=pdf.AddPage(595,842);double y=785;
        foreach(var paragraph in lines){
            foreach(var segment in paragraph.Replace("\r","").Split('\n')){
                var glyphs=System.Globalization.StringInfo.GetTextElementEnumerator(segment);
                int count=0;var line=new System.Text.StringBuilder();
                void Flush(){
                    if(y<55){page=pdf.AddPage(595,842);y=785;}
                    if(line.Length>0)page.AddText(line.ToString(),11,new PdfPoint(48,y),font);
                    y-=18;line.Clear();count=0;
                }
                while(glyphs.MoveNext()){if(count==40)Flush();line.Append(glyphs.GetTextElement());count++;}
                Flush();
            }
            y-=5;
        }
        Save("pdf",pdf.Build());
        return files;
    }
}
record MatchInput(long? Requirement);
record CorrectionInput(long Revision,string Description);
