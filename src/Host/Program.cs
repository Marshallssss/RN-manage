using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using static Store;

if(args.Length==3 && args[0]=="--extract-pdf"){Documents.Extract(args[1],args[2]);return;}
var root=Environment.GetEnvironmentVariable("RN_DATA")??Path.Combine(AppContext.BaseDirectory,"data");
Directory.CreateDirectory(root);
using var instanceLock=new FileStream(Path.Combine(root,"host.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
if(args.Length==3 && args[0]=="--restore" && args[2]=="--confirm"){Recovery.Restore(root,args[1]);return;}
var store=new Store(root);
if(args.SequenceEqual(new[] { "--check-schema" }))return;
var builder=WebApplication.CreateBuilder(new WebApplicationOptions{Args=args,ContentRootPath=AppContext.BaseDirectory});
var address=Environment.GetEnvironmentVariable("RN_URL")??"http://127.0.0.1:3211";
var uri=new Uri(address);
if(!uri.IsLoopback && uri.Scheme!="https") throw new InvalidOperationException("局域网访问需要内网 HTTPS 证书");
var networks=NetworkAccess.AllowedNetworks(uri.IsLoopback);
builder.WebHost.UseUrls(address);
builder.Services.AddAuthentication("rn").AddCookie("rn",o=>{o.Cookie.Name="rn.session";o.Cookie.SameSite=SameSiteMode.Strict;o.ExpireTimeSpan=TimeSpan.FromHours(8);o.Events.OnRedirectToLogin=c=>{c.Response.StatusCode=401;return Task.CompletedTask;};});
builder.Services.AddSingleton(store);
builder.Services.AddHostedService<Backups>();
builder.Services.AddRateLimiter(o=>{
    o.RejectionStatusCode=429;
    o.AddPolicy("login",c=>System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString()??"local",_=>new(){PermitLimit=20,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
});
builder.Services.AddAuthorization();
var app=builder.Build();
app.Use(async(ctx,next)=>{
    try{
        if(!NetworkAccess.Allowed(ctx.Connection.RemoteIpAddress,networks)){ctx.Response.StatusCode=403;return;}
        if(ctx.Request.Method!="GET" && ctx.Request.Path.StartsWithSegments("/api") && ctx.Request.Headers["X-RN-Request"]!="1"){ctx.Response.StatusCode=403;return;}
        ctx.Response.Headers.XContentTypeOptions="nosniff";
        await next();
    }catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or SqliteException or JsonException){
        if(ctx.Response.HasStarted)throw;
        ctx.Response.StatusCode=ex is InvalidOperationException?409:400;
        await ctx.Response.WriteAsJsonAsync(new{error=ex is SqliteException?"数据约束冲突，请核对后重试":ex.Message});
    }
});
app.UseRateLimiter();app.UseDefaultFiles();app.UseStaticFiles();app.UseAuthentication();app.UseAuthorization();
var hash=new PasswordHasher<string>();
app.MapGet("/api/session",(HttpContext c)=>{using var db=store.Open();return new{user=c.User.Identity?.Name,admin=c.User.IsInRole("admin"),setup=Rows(db,"SELECT id FROM users LIMIT 1").Count==0};});
app.MapPost("/api/login",async(Login u,HttpContext c)=>{
    using var db=store.Open();
    if(u.Password.Length>256 || u.Name.Length>80)return Results.BadRequest();
    var user=Rows(db,"SELECT * FROM users WHERE name=$p0",u.Name).SingleOrDefault();
    if(user==null||hash.VerifyHashedPassword(u.Name,(string)user["password"]!,u.Password)==PasswordVerificationResult.Failed)return Results.Unauthorized();
    var claims=new[]{new Claim(ClaimTypes.Name,(string)user["name"]!),new Claim(ClaimTypes.Role,(long)user["admin"]! ==1?"admin":"user")};
    await c.SignInAsync("rn",new ClaimsPrincipal(new ClaimsIdentity(claims,"rn")));return Results.Ok();
}).RequireRateLimiting("login");
app.MapPost("/api/users",(Login u,HttpContext c)=>{
    using var db=store.Open();return Write(db,()=>{
        bool first=Rows(db,"SELECT id FROM users LIMIT 1").Count==0;
        if(first? !(c.Connection.RemoteIpAddress is {} ip && IPAddress.IsLoopback(ip)):!c.User.IsInRole("admin"))return Results.StatusCode(403);
        if(string.IsNullOrWhiteSpace(u.Name)||u.Name.Length>80||u.Password.Length is <10 or >256)return Results.BadRequest(new{error="请输入账号及 10 至 256 位密码"});
        Execute(db,"INSERT INTO users(name,password,admin) VALUES($p0,$p1,$p2)",u.Name.Trim(),hash.HashPassword(u.Name,u.Password),first||u.Admin);return Results.Ok();
    });
});
var api=app.MapGroup("/api").RequireAuthorization();
api.MapPost("/logout",async(HttpContext c)=>{await c.SignOutAsync("rn");return Results.Ok();});
Workspace.Map(api,store);
Documents.Map(api,store);
Imports.Map(api,store);
Library.Map(api,store);
Trace.Map(api,store);
if(args.Contains("--headless"))await app.RunAsync();
else {
    await app.StartAsync();
    var tray=new Thread(()=>{
        ApplicationConfiguration.Initialize();
        using var menu=new ContextMenuStrip();
        void Browse()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address){UseShellExecute=true});
        menu.Items.Add("打开 RN Manager",null,(_,_)=>Browse());
        menu.Items.Add("停止并退出",null,(_,_)=>Application.ExitThread());
        using var icon=new NotifyIcon{Text="Release Note Manager",Icon=System.Drawing.SystemIcons.Application,ContextMenuStrip=menu,Visible=true};
        icon.DoubleClick+=(_,_)=>Browse(); Browse(); Application.Run();icon.Visible=false;
        app.Lifetime.StopApplication();
    });tray.SetApartmentState(ApartmentState.STA);tray.Start();await app.WaitForShutdownAsync();
}
record Login(string Name,string Password,bool Admin=false);
