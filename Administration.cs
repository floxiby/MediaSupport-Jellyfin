using Jellyfin.Data;
using System.Text.Json;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ContentRequests;

// Serialize writes to both stores during backup/restore. Their individual files remain atomic.
internal static class StorageCoordinator { internal static readonly object Gate=new(); }
public sealed class SupportBackup
{
    public string Format {get;set;}="";
    public int Version {get;set;}
    public Data? Requests {get;set;}
    public IssueData? Reports {get;set;}
}
public sealed record IntegrityResult(bool Ok,DateTimeOffset CheckedAt,string Message);
public sealed class BackupService(RequestStore requests,IssueStore reports)
{
    public SupportBackup Export()
    {
        lock(StorageCoordinator.Gate){
            var d=requests.Snapshot();d.TmdbToken="";d.OmdbKey="";
            return new(){Format="MediaSupport",Version=1,Requests=d,Reports=reports.Snapshot()};
        }
    }
    public static void Validate(SupportBackup backup)
    {
        if(backup.Format!="MediaSupport"||backup.Version!=1||backup.Requests is not {Schema:1} d||backup.Reports is not {Schema:1} issues)
            throw new RequestException("Format de sauvegarde Media Support invalide.");
        ValidateRequests(d);
        ValidateIssues(issues);
    }
    internal static void ValidateIssues(IssueData issues)
    {
        if(issues.Schema!=1||issues.Issues==null||issues.ResolvedDays is <0 or >365||
           issues.Issues.Any(r=>r==null||r.Id==Guid.Empty||r.OwnerId==Guid.Empty||r.Context==null||!IssueService.Statuses.Contains(r.Status)||string.IsNullOrWhiteSpace(r.Title)||r.Title.Length>150||string.IsNullOrWhiteSpace(r.Explanation)||r.Explanation.Length>4000||
             (r.Original==null)!=(r.Linked==null)||new[]{r.Original,r.Linked}.Any(s=>s!=null&&(s.Id==Guid.Empty||s.Providers==null||s.SeriesProviders==null||string.IsNullOrWhiteSpace(s.Kind))))||
           issues.Issues.Select(r=>r.Id).Distinct().Count()!=issues.Issues.Count)
            throw new RequestException("Données de signalements invalides.");
    }
    internal static void ValidateRequests(Data d)
    {
        if(d.Schema!=1||d.Requests==null||d.Categories==null||
           d.Requests.Any(r=>r==null||r.Content==null||r.Votes==null||r.Id==Guid.Empty||r.OwnerId==Guid.Empty||!Rules.Statuses.Contains(r.Status))||
           d.Requests.Select(r=>r.Id).Distinct().Count()!=d.Requests.Count)
            throw new RequestException("Données de demandes invalides.");
        Rules.ValidateSettings(d,new(){Categories=d.Categories,Language=d.Language,ScanMinutes=d.ScanMinutes,AutoDetect=d.AutoDetect});
        foreach(var r in d.Requests){
            var c=r.Content;Rules.GetCategory(d,c.CategoryId,false);
            if(string.IsNullOrWhiteSpace(c.Title)||c.Title.Length>250||!LanguageRequests.ValidShape(c)||c.Year<(LanguageRequests.IsLanguage(c)?0:1)||c.Year>DateTime.UtcNow.Year+10||
               c.ImdbId!=null&&!Rules.IsImdb(c.ImdbId)||c.TmdbId!=null&&(!Rules.IsTmdb(c.TmdbId)||c.TmdbKind is not ("movie" or "tv"))||
               c.PosterPath!=null&&!Rules.IsPoster(c.PosterPath)||c.ImdbPosterUrl!=null&&!Rules.IsImdbPoster(c.ImdbPosterUrl))
                throw new RequestException("Demande invalide dans la sauvegarde.");
        }
    }
    public IntegrityResult CheckIntegrity()
    {
        try
        {
            lock(StorageCoordinator.Gate)
            {
                Validate(new(){Format="MediaSupport",Version=1,Requests=requests.VerifyPersisted(),Reports=reports.VerifyPersisted()});
                return new(true,DateTimeOffset.UtcNow,"Données cohérentes.");
            }
        }
        catch(Exception ex) when(ex is RequestException or IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
        {return new(false,DateTimeOffset.UtcNow,"Vérification en échec. Contrôlez les fichiers et les sauvegardes avant toute restauration.");}
    }
    public void Restore(SupportBackup backup)
    {
        Validate(backup);
        var d=backup.Requests!;var issues=backup.Reports!;
        lock(StorageCoordinator.Gate){
            var old=requests.Snapshot();
            void Apply(Data source)=>requests.Recover(t=>{t.Categories=source.Categories;t.Requests=source.Requests;t.Language=source.Language;t.ScanMinutes=source.ScanMinutes;t.AutoDetect=source.AutoDetect;return 0;});
            Apply(d);
            try{reports.Recover(t=>{t.Issues=issues.Issues;t.ResolvedDays=issues.ResolvedDays;return 0;});}
            catch{Apply(old);throw;}
        }
    }
}

[ApiController]
[Authorize]
[Route("MediaSupport/admin")]
public sealed class AdministrationController(BackupService backups,RequestStore requests,IssueStore reports,MaintenanceService maintenance,IUserManager users,TmdbClient tmdb,OmdbClient omdb):ControllerBase
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){WriteIndented=true};
    private void Admin()=>SessionAuthorization.Require(User,users,true);
    private IActionResult Safe(Func<IActionResult> action){Response.Headers.CacheControl="no-store";try{Admin();return action();}catch(RequestException e){return StatusCode(e.Status,new{error=e.Message});}}
    [HttpGet("diagnostic")]
    public IActionResult Diagnostic()=>Safe(()=>{
        var d=requests.Snapshot();var i=reports.Snapshot();
        return new JsonResult(new{version=typeof(Plugin).Assembly.GetName().Version!.ToString(3),pluginPages=maintenance.PagesRegistered,injector=maintenance.InjectorRegistered,tmdbConfigured=!string.IsNullOrEmpty(d.TmdbToken),imdbConfigured=!string.IsNullOrEmpty(d.OmdbKey),lastScan=maintenance.LastSuccessfulScan,requests=d.Requests?.Count??0,reports=i.Issues?.Count??0,integrity=backups.CheckIntegrity(),cache=new{imdb=omdb.CacheStatistics(),tmdb=tmdb.CacheStatistics()}},Json);
    });
    [HttpGet("integrity")]
    public IActionResult Integrity()=>Safe(()=>new JsonResult(backups.CheckIntegrity(),Json));
    [HttpPost("test-sources")]
    public async Task<IActionResult> TestSources(CancellationToken ct){
        Response.Headers.CacheControl="no-store";try{Admin();}catch(RequestException e){return StatusCode(e.Status,new{error=e.Message});}
        var d=requests.Snapshot();var cat=new Category{TmdbMode="movie"};
        async Task<string> Test(bool configured,Func<Task<List<SearchHit>>> search){
            if(!configured)return "Non configuré";
            try{var hits=await search();return hits.Count>0?"Connexion réussie":"Réponse reçue sans résultat";}
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch{return "Échec de connexion ou clé invalide";}
        }
        var a=Test(d.OmdbKey.Length>0,()=>omdb.Search(d,cat,"The Matrix","movie",ct,true));
        var b=Test(d.TmdbToken.Length>0,()=>tmdb.Search(d,cat,"The Matrix","movie",ct,true));
        await Task.WhenAll(a,b);return new JsonResult(new{imdb=await a,tmdb=await b},Json);
    }
    [HttpGet("backup")]
    public IActionResult Backup()=>Safe(()=>File(JsonSerializer.SerializeToUtf8Bytes(backups.Export(),Json),"application/json","media-support-backup.json"));
    [HttpPost("restore")]
    [RequestSizeLimit(20_000_000)]
    public IActionResult Restore([FromBody]JsonElement input)=>Safe(()=>{
        // Require explicit fields; missing collections must not turn into empty default lists.
        if(input.ValueKind!=JsonValueKind.Object||!input.TryGetProperty("requests",out var r)||r.ValueKind!=JsonValueKind.Object||!input.TryGetProperty("reports",out var i)||i.ValueKind!=JsonValueKind.Object||
            !r.TryGetProperty("schema",out _)||!r.TryGetProperty("requests",out _)||!r.TryGetProperty("categories",out _)||!r.TryGetProperty("language",out _)||!r.TryGetProperty("scanMinutes",out _)||!r.TryGetProperty("autoDetect",out _)||
            !i.TryGetProperty("schema",out _)||!i.TryGetProperty("issues",out _)||!i.TryGetProperty("resolvedDays",out _))throw new RequestException("Sauvegarde incomplète.");
        SupportBackup backup;try{backup=input.Deserialize<SupportBackup>(Json)??throw new JsonException();}catch(JsonException){throw new RequestException("Sauvegarde JSON invalide.");}
        backups.Restore(backup);return new JsonResult(new{ok=true});
    });
}
