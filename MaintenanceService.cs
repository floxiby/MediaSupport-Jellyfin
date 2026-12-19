using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ContentRequests;
public sealed class MaintenanceService(RequestStore store,LibraryMatcher matcher,ILogger<MaintenanceService> logger,IssueService? issues=null,LanguageRequests? languages=null,BackupService? backups=null):BackgroundService
{
    private DateTimeOffset lastScan=DateTimeOffset.MinValue;
    public volatile bool PagesRegistered;
    public volatile bool InjectorRegistered;
    private long successfulScanTicks;
    public DateTimeOffset? LastSuccessfulScan=>Interlocked.Read(ref successfulScanTicks) is var ticks && ticks>0?new DateTimeOffset(ticks,TimeSpan.Zero):null;
    public int Scan()
    {
        var before=store.Snapshot();
        var found=new HashSet<(Guid Id,DateTimeOffset Updated)>();
        var batch=new LanguageRequests.AnalysisBatch();
        var contentBatch=new LibraryMatcher.ScanBatch();
        foreach(var r in before.Requests.Where(r=>!Rules.Archived(r.Status)))
        {
            var category=Rules.GetCategory(before,r.Content.CategoryId,false);
            if(LanguageRequests.IsLanguage(r.Content)?languages?.Available(r,batch)==true:matcher.Exists(r.Content,category,contentBatch)) found.Add((r.Id,r.Updated));
        }
        if(found.Count==0){Interlocked.Exchange(ref successfulScanTicks,DateTime.UtcNow.Ticks);return 0;}
        var updated=store.Change(d=>{
            var count=0;
            foreach(var r in d.Requests.Where(r=>!Rules.Archived(r.Status) && found.Contains((r.Id,r.Updated))))
            {
                var oldCategory=Rules.GetCategory(before,r.Content.CategoryId,false);
                var newCategory=Rules.GetCategory(d,r.Content.CategoryId,false);
                if(!oldCategory.ItemKinds.SequenceEqual(newCategory.ItemKinds)) continue;
                r.Status="available"; r.Updated=DateTimeOffset.UtcNow; count++;
            }
            return count;
        });
        Interlocked.Exchange(ref successfulScanTicks,DateTime.UtcNow.Ticks);return updated;
    }
    private bool RegisterPage()
    {
        var type=AssemblyLoadContext.All.SelectMany(c=>c.Assemblies).Select(a=>a.GetType("Jellyfin.Plugin.PluginPages.PluginInterface")).FirstOrDefault(t=>t!=null);
        var method=type?.GetMethods(BindingFlags.Static|BindingFlags.Public).FirstOrDefault(m=>m.Name=="RegisterPage" && m.GetParameters().Length==1 && m.GetParameters()[0].ParameterType.FullName=="Newtonsoft.Json.Linq.JObject");
        if(method==null) return false;
        var payload=JsonSerializer.Serialize(new {Id="content-requests",Url="/ContentRequests/page",DisplayText="Demande de contenu",Icon="playlist_add",Version=11});
        var parse=method.GetParameters()[0].ParameterType.GetMethod("Parse",[typeof(string)])!;
        method.Invoke(null,[parse.Invoke(null,[payload])]);
        var issuePage=JsonSerializer.Serialize(new {Id="media-support-issues",Url="/MediaSupport/issues/page",DisplayText="Signalements",Icon="report_problem",Version=7});
        method.Invoke(null,[parse.Invoke(null,[issuePage])]);
        return true;
    }
    private bool RegisterInjector()
    {
        var type=AssemblyLoadContext.All.SelectMany(c=>c.Assemblies).Select(a=>a.GetType("Jellyfin.Plugin.JavaScriptInjector.PluginInterface")).FirstOrDefault(t=>t!=null);
        var method=type?.GetMethods(BindingFlags.Static|BindingFlags.Public).FirstOrDefault(m=>m.Name=="RegisterScript"&&m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType.FullName=="Newtonsoft.Json.Linq.JObject");
        if(method==null)return false;
        using var stream=typeof(Plugin).Assembly.GetManifestResourceStream("ContentRequests.media-support.js")!;
        using var reader=new StreamReader(stream);
        var payload=JsonSerializer.Serialize(new {id="media-support-issues",name="Media Support : signalements",script=reader.ReadToEnd(),enabled=true,requiresAuthentication=true,pluginId=Plugin.PluginGuid,pluginName="Media Support",pluginVersion=typeof(Plugin).Assembly.GetName().Version!.ToString()});
        var parse=method.GetParameters()[0].ParameterType.GetMethod("Parse",[typeof(string)])!;
        return method.Invoke(null,[parse.Invoke(null,[payload])]) is true;
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Wait for other plugins and the library to initialise.
        bool registered=false,injector=false;
        for(var i=0;i<30 && !stoppingToken.IsCancellationRequested;i++)
        {
            try { if(!registered)registered=RegisterPage(); }
            catch(Exception ex) { logger.LogDebug(ex,"Media Support: Plugin Pages not ready"); }
            try{if(!injector)injector=RegisterInjector();}catch(Exception ex){logger.LogDebug(ex,"Media Support: JavaScript Injector not ready");}
            PagesRegistered=registered;InjectorRegistered=injector;
            if(registered&&injector)break;
            await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken);
        }
        if(!registered) logger.LogWarning("Content Requests: Plugin Pages v3 required for menu entry.");
        else logger.LogInformation("Content Requests: menu page registered.");
        if(!injector)logger.LogWarning("Media Support: JavaScript Injector registration failed; install the companion script manually if needed.");
        var lastIssueScan=DateTimeOffset.MinValue;
        var lastIntegrity=DateTimeOffset.MinValue;
        bool integrityHealthy=true;
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if(backups!=null&&DateTimeOffset.UtcNow-lastIntegrity>=TimeSpan.FromHours(1)){lastIntegrity=DateTimeOffset.UtcNow;var check=backups.CheckIntegrity();integrityHealthy=check.Ok;if(!check.Ok)logger.LogWarning("Media Support : contrôle d’intégrité en échec : {Message}",check.Message);}
                var d=store.Snapshot();
                if(integrityHealthy&&DateTimeOffset.UtcNow-lastIssueScan>=TimeSpan.FromMinutes(5)){lastIssueScan=DateTimeOffset.UtcNow;issues?.Reconcile();}
                if(integrityHealthy&&d.AutoDetect && DateTimeOffset.UtcNow-lastScan>=TimeSpan.FromMinutes(d.ScanMinutes))
                {
                    lastScan=DateTimeOffset.UtcNow;
                    var count=Scan();
                    if(count>0) logger.LogInformation("Content Requests: {Count} requests marked available.",count);
                }
            }
            catch(Exception ex) { logger.LogWarning(ex,"Content Requests: automatic library scan failed."); }
            await Task.Delay(TimeSpan.FromMinutes(1),stoppingToken);
        }
    }
}
