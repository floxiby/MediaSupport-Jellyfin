using Jellyfin.Data;
using System.Text.Json;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ContentRequests;
[ApiController]
[Authorize]
[Route("ContentRequests")]
public sealed class RequestsController(RequestStore store,LibraryMatcher matcher,TmdbClient tmdb,MediaSearch search,IUserManager users,MaintenanceService maintenance,LanguageRequests? languages=null):ControllerBase
{
    private User Current()=>SessionAuthorization.Require(User,users);
    private static bool IsAdmin(User u)=>u.HasPermission(PermissionKind.IsAdministrator);
    private User Admin()=>SessionAuthorization.Require(User,users,true);
    private static JsonResult JsonOk(object value)=>new(value,SessionAuthorization.Json);
    private IActionResult Safe(Func<IActionResult> action)
    {
        Response.Headers.CacheControl="no-store";
        try { return action(); }
        catch(RequestException ex) { return StatusCode(ex.Status,new {error=ex.Message,existingId=ex.ExistingId,code=ex.Code??(ex.ExistingId!=null?"duplicate":null)}); }
    }
    private async Task<IActionResult> SafeAsync(Func<Task<IActionResult>> action)
    {
        Response.Headers.CacheControl="no-store";
        try { return await action(); }
        catch(RequestException ex) { return StatusCode(ex.Status,new {error=ex.Message,existingId=ex.ExistingId,code=ex.Code??(ex.ExistingId!=null?"duplicate":null)}); }
    }
    private object Public(MediaRequest r,Data data,User user)=>new
    {
        id=r.Id, title=r.Content.Title,year=r.Content.Year,categoryId=r.Content.CategoryId,category=Rules.GetCategory(data,r.Content.CategoryId,false).Name,
        requestType=r.Content.RequestType,trackLanguage=r.Content.TrackLanguage,scope=r.Content.Scope,
        status=r.Status,archived=Rules.Archived(r.Status),votes=r.Votes.Count,voted=r.Votes.Contains(user.Id),mine=r.OwnerId==user.Id,
        posterPath=r.Content.PosterPath,imdbPosterUrl=r.Content.ImdbPosterUrl,
        imageItemIds=languages?.RequestImageIds(r.Content,user)??[],
        imdbId=r.Content.ImdbId,tmdbId=r.Content.TmdbId,tmdbKind=r.Content.TmdbKind,
        // Public catalogue identifiers only; no owner or voter identifiers.
        edit=r.OwnerId==user.Id && r.Status=="pending" ? r.Content : null
    };
    [HttpGet("page")]
    public IActionResult Page()=>Safe(()=>{
        Current();
        return File(PageAssets.Requests(),"text/html; charset=utf-8");
    });
    private IEnumerable<object> AdminRows(Data d)
    {
        var names=new Dictionary<Guid,string>();
        foreach(var r in d.Requests)
        {
            if(!names.TryGetValue(r.OwnerId,out var owner))names[r.OwnerId]=owner=users.GetUserById(r.OwnerId)?.Username??"(compte supprimé)";
            yield return new {id=r.Id,owner,content=r.Content,status=r.Status,votes=r.Votes.Count,created=r.Created};
        }
    }
    [HttpGet("board")]
    public IActionResult Board()=>Safe(()=>{
        var user=Current();var d=store.Snapshot();
        return JsonOk(new {admin=IsAdmin(user),tmdbConfigured=d.TmdbToken.Length>0,imdbConfigured=d.OmdbKey.Length>0,categories=d.Categories.Select(c=>new {c.Id,c.Name,c.Enabled,c.TmdbMode}),requests=d.Requests.OrderByDescending(r=>r.Created).Select(r=>Public(r,d,user)),adminRequests=IsAdmin(user)?AdminRows(d):null});
    });
    [HttpGet("search")]
    public Task<IActionResult> Search([FromQuery]string category,[FromQuery]string q,[FromQuery]string? kind,[FromQuery]string? source,CancellationToken ct)=>SafeAsync(async()=>{
        Current();var d=store.Snapshot();
        return JsonOk(await search.Search(d,Rules.GetCategory(d,category),q,kind,source,ct));
    });
    [HttpGet("library-search")]
    public IActionResult LibrarySearch([FromQuery]string q)=>Safe(()=>JsonOk(LanguageService().Search(Current(),q)));
    [HttpGet("language-options/{id:guid}")]
    public IActionResult LanguageOptions(Guid id)=>Safe(()=>JsonOk(LanguageService().Details(Current(),id)));
    private LanguageRequests LanguageService()=>languages??throw new RequestException("Service linguistique indisponible.",503);
    [HttpPost("requests")]
    [RequestSizeLimit(16000)]
    public Task<IActionResult> Create([FromBody]RequestInput input,CancellationToken ct)=>SafeAsync(async()=>{
        var user=Current();var before=store.Snapshot();
        if(LanguageRequests.IsLanguage(input)){
            var prepared=LanguageService().Prepare(user,before,input);
            var lid=store.Change(d=>{var c=Rules.GetCategory(d,prepared.CategoryId);RequestStore.CheckDuplicate(d,prepared,c);var r=new MediaRequest{OwnerId=user.Id,Content=prepared};d.Requests.Add(r);return r.Id;});
            return JsonOk(new{id=lid});
        }
        var id=await CreateContent(user,input,before,ct);
        return JsonOk(new{id});
    });
    private async Task<Guid> CreateContent(User user,RequestInput input,Data before,CancellationToken ct)
    {
        if(!LanguageRequests.ValidShape(input)||input.RequestType!="content")throw new RequestException("Type de demande invalide.");
        var cat=Rules.GetCategory(before,input.CategoryId);
        Rules.Validate(input,cat);await tmdb.Enrich(before,cat,input,ct);
        return store.Change(d=>{
            var c=Rules.GetCategory(d,input.CategoryId);Rules.Validate(input,c);
            RequestStore.CheckDuplicate(d,input,c);
            if(matcher.Exists(input,c))throw new RequestException("Ce contenu est déjà présent sur le serveur Jellyfin. Utilisez une demande de langue si une piste manque.",409,code:"already_available");
            var r=new MediaRequest{OwnerId=user.Id,Content=input};
            d.Requests.Add(r);return r.Id;
        });
    }
    // Public, versioned integration contract. Session identity always comes from Jellyfin.
    public sealed record IntegrationInput(string? TmdbId=null,string? ImdbId=null,string? Kind="movie",string? Title=null,int? Year=null,string? CategoryId=null);
    private static bool IntegrationCategory(Category cat,string kind)=>cat.Enabled&&Rules.Allows(cat,kind)&&cat.ItemKinds.Contains(kind=="movie"?"Movie":"Series");
    [HttpGet("/MediaSupport/integration/v1")]
    public IActionResult IntegrationInfo()=>Safe(()=>{
        Current();var d=store.Snapshot();
        return JsonOk(new{version=1,requests="/MediaSupport/integration/v1/requests",categories=d.Categories.Where(c=>IntegrationCategory(c,"movie")||IntegrationCategory(c,"tv")).Select(c=>new{id=c.Id,name=c.Name,kinds=new[]{"movie","tv"}.Where(k=>IntegrationCategory(c,k))})});
    });
    [HttpPost("/MediaSupport/integration/v1/requests")]
    [RequestSizeLimit(16000)]
    public Task<IActionResult> IntegrationCreate([FromBody]IntegrationInput input,CancellationToken ct)=>SafeAsync(async()=>{
        var user=Current();var before=store.Snapshot();
        var kind=(input.Kind??"movie").Trim().ToLowerInvariant();
        if(kind is not ("movie" or "tv"))throw new RequestException("Type de contenu invalide (movie ou tv).");
        var imdb=string.IsNullOrWhiteSpace(input.ImdbId)?null:input.ImdbId.Trim().ToLowerInvariant();
        var tmdbId=string.IsNullOrWhiteSpace(input.TmdbId)?null:input.TmdbId.Trim();
        if((imdb==null&&tmdbId==null)||(imdb!=null&&!Rules.IsImdb(imdb))||(tmdbId!=null&&!Rules.IsTmdb(tmdbId)))throw new RequestException("Identifiant IMDb ou TMDB valide requis.");
        var cat=string.IsNullOrWhiteSpace(input.CategoryId)?
            before.Categories.FirstOrDefault(c=>c.Id==(kind=="movie"?"film":"serie")&&IntegrationCategory(c,kind))??before.Categories.FirstOrDefault(c=>IntegrationCategory(c,kind)):
            before.Categories.FirstOrDefault(c=>c.Id==input.CategoryId&&IntegrationCategory(c,kind));
        if(cat==null)throw new RequestException("Aucune catégorie compatible activée.");
        var title=input.Title??"";var year=input.Year??0;
        SearchHit? hit=null;
        if(string.IsNullOrWhiteSpace(title)||year==0)
        {
            // Missing descriptive metadata can be resolved only by an exact provider identifier.
            var hits=await search.Search(before,cat,imdb??tmdbId!,kind,"auto",ct);
            var exact=hits.Where(h=>h.TmdbKind==kind&&(imdb==null||h.ImdbId==imdb)&&(tmdbId==null||h.TmdbId==tmdbId)).ToArray();
            if(exact.Length!=1)throw new RequestException("Métadonnées introuvables ou ambiguës. Fournissez le titre et l’année.",422,code:"metadata_required");
            hit=exact[0];title=hit.Title;year=hit.Year;
        }
        var request=new RequestInput{CategoryId=cat.Id,Title=title,Year=year,ImdbId=imdb??hit?.ImdbId,TmdbId=tmdbId??hit?.TmdbId,TmdbKind=kind,PosterPath=hit?.PosterPath,ImdbPosterUrl=hit?.ImdbPosterUrl};
        var id=await CreateContent(user,request,before,ct);
        return StatusCode(201,new{id,status="pending",created=true});
    });
    [HttpPut("requests/{id:guid}")]
    [RequestSizeLimit(16000)]
    public Task<IActionResult> Edit(Guid id,[FromBody]RequestInput input,CancellationToken ct)=>SafeAsync(async()=>{
        var user=Current();var admin=IsAdmin(user);var before=store.Snapshot();
        var old=RequestStore.Find(before,id); RequestStore.RequireEdit(old,user.Id,admin);
        if(LanguageRequests.IsLanguage(old.Content)||LanguageRequests.IsLanguage(input)){
            if(!LanguageRequests.IsLanguage(old.Content)||!LanguageRequests.IsLanguage(input))throw new RequestException("Le type de demande ne peut pas être converti.");
            var prepared=LanguageService().Prepare(users.GetUserById(old.OwnerId)??user,before,input);
            store.Change(d=>{var r=RequestStore.Find(d,id);RequestStore.RequireEdit(r,user.Id,admin);RequestStore.CheckDuplicate(d,prepared,Rules.GetCategory(d,prepared.CategoryId),id);r.Content=prepared;r.Updated=DateTimeOffset.UtcNow;return 0;});
            return JsonOk(new{ok=true});
        }
        if(!LanguageRequests.ValidShape(input))throw new RequestException("Type de demande invalide.");
        var cat=Rules.GetCategory(before,input.CategoryId,input.CategoryId!=old.Content.CategoryId);Rules.Validate(input,cat);
        await tmdb.Enrich(before,cat,input,ct);
        store.Change(d=>{
            var r=RequestStore.Find(d,id);RequestStore.RequireEdit(r,user.Id,admin);
            var c=Rules.GetCategory(d,input.CategoryId,input.CategoryId!=r.Content.CategoryId);Rules.Validate(input,c);
            RequestStore.CheckDuplicate(d,input,c,id);
            if(r.Status!="available" && matcher.Exists(input,c)) throw new RequestException("Ce contenu est déjà présent dans Jellyfin.",409);
            r.Content=input;r.Updated=DateTimeOffset.UtcNow;return 0;
        });return JsonOk(new {ok=true});
    });
    [HttpDelete("requests/{id:guid}")]
    public IActionResult Delete(Guid id)=>Safe(()=>{
        var user=Current();
        store.Change(d=>{var r=RequestStore.Find(d,id);RequestStore.RequireEdit(r,user.Id,IsAdmin(user));d.Requests.Remove(r);return 0;});
        return JsonOk(new {ok=true});
    });
    public sealed record VoteInput(bool Vote);
    [HttpPut("requests/{id:guid}/vote")]
    public IActionResult Vote(Guid id,[FromBody]VoteInput input)=>Safe(()=>{
        var user=Current();
        return JsonOk(store.Change(d=>{
            var r=RequestStore.Find(d,id);
            if(Rules.Archived(r.Status)) throw new RequestException("Cette demande est archivée.",409);
            if(r.OwnerId==user.Id) throw new RequestException("Vous ne pouvez pas voter pour votre propre demande.",409);
            if(input.Vote) r.Votes.Add(user.Id); else r.Votes.Remove(user.Id);
            return new {votes=r.Votes.Count,voted=r.Votes.Contains(user.Id)};
        }));
    });
    [HttpGet("admin/requests")]
    public IActionResult AdminRequests()=>Safe(()=>{
        Admin();var d=store.Snapshot();
        return JsonOk(AdminRows(d));
    });
    [HttpGet("admin/statistics")]
    public IActionResult Statistics()=>Safe(()=>{
        Admin();var d=store.Snapshot();var requests=d.Requests;
        var now=DateTime.UtcNow;var month=new DateTime(now.Year,now.Month,1,0,0,0,DateTimeKind.Utc);
        return JsonOk(new {
            total=requests.Count,
            statuses=Rules.Statuses.ToDictionary(status=>status,status=>requests.Count(r=>r.Status==status)),
            votes=requests.Sum(r=>r.Votes.Count),
            requesters=requests.Select(r=>r.OwnerId).Distinct().Count(),
            voters=requests.SelectMany(r=>r.Votes).Distinct().Count(),
            byType=new[]{ "content","audio","subtitle" }.Select(t=>new{name=t,count=requests.Count(r=>r.Content.RequestType==t)}),
            byCategory=d.Categories.Select(c=>new {name=c.Name,count=requests.Count(r=>r.Content.CategoryId==c.Id)}).OrderByDescending(c=>c.count),
            byMonth=Enumerable.Range(-5,6).Select(i=>month.AddMonths(i)).Select(m=>new {
                month=m.ToString("yyyy-MM",System.Globalization.CultureInfo.InvariantCulture),
                count=requests.Count(r=>r.Created.UtcDateTime>=m && r.Created.UtcDateTime<m.AddMonths(1))
            }),
            byUser=requests.GroupBy(r=>r.OwnerId).Select(g=>new {name=users.GetUserById(g.Key)?.Username??"(compte supprimé)",count=g.Count(),available=g.Count(r=>r.Status=="available")}).OrderByDescending(x=>x.count)
        });
    });
    public sealed record StatusInput(string Status);
    [HttpPut("admin/requests/{id:guid}/status")]
    public IActionResult SetStatus(Guid id,[FromBody]StatusInput input)=>Safe(()=>{
        Admin();if(!Rules.Statuses.Contains(input.Status)) throw new RequestException("Statut invalide.");
        return JsonOk(store.Change(d=>{var r=RequestStore.Find(d,id);r.Status=input.Status;r.Updated=DateTimeOffset.UtcNow;return new {ok=true,status=r.Status,archived=Rules.Archived(r.Status)};}));
    });
    [HttpGet("admin/settings")]
    public IActionResult Settings()=>Safe(()=>{
        Admin();var d=store.Snapshot();
        return JsonOk(new {categories=d.Categories,tmdbConfigured=d.TmdbToken.Length>0,imdbConfigured=d.OmdbKey.Length>0,d.Language,d.ScanMinutes,d.AutoDetect,allowedKinds=Rules.AllowedKinds});
    });
    [HttpPut("admin/settings")]
    [RequestSizeLimit(150000)]
    public IActionResult SaveSettings([FromBody]SettingsInput input)=>Safe(()=>{
        Admin();
        store.Change(d=>{
            Rules.ValidateSettings(d,input);d.Categories=input.Categories;
            d.Language=input.Language;d.ScanMinutes=input.ScanMinutes;d.AutoDetect=input.AutoDetect;
            if(input.ClearTmdbToken)d.TmdbToken="";
            else if(!string.IsNullOrWhiteSpace(input.TmdbToken))d.TmdbToken=input.TmdbToken;
            if(input.ClearOmdbKey)d.OmdbKey="";
            else if(!string.IsNullOrWhiteSpace(input.OmdbKey))d.OmdbKey=input.OmdbKey;
            return 0;
        });return JsonOk(new {ok=true});
    });
    [HttpPost("admin/scan")]
    public IActionResult Scan()=>Safe(()=>{Admin();return JsonOk(new {updated=maintenance.Scan()});});
    [HttpGet("admin/backup")]
    public IActionResult Backup()=>Safe(()=>{
        Admin();var d=store.Snapshot();d.TmdbToken="";d.OmdbKey="";
        return File(JsonSerializer.SerializeToUtf8Bytes(d,new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true}),"application/json","content-requests-backup.json");
    });
}
