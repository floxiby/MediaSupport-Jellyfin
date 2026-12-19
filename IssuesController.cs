using System.Security.Claims;
using Jellyfin.Data;
using System.Text.Json;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ContentRequests;
[ApiController]
[Authorize]
[Route("MediaSupport/issues")]
public sealed class IssuesController(IssueStore store,IssueService service,ILibraryManager library,IUserManager users):ControllerBase
{
    private User Current(bool admin=false)=>SessionAuthorization.Require(User,users,admin);
    private static JsonResult JsonOk(object obj)=>new(obj,SessionAuthorization.Json);
    private IActionResult Safe(Func<IActionResult> action)
    {
        Response.Headers.CacheControl="no-store";
        try{return action();}catch(RequestException ex){return StatusCode(ex.Status,new{error=ex.Message});}
    }
    [HttpGet("page")]
    public IActionResult Page()=>Safe(()=>{Current();return File(PageAssets.Issues(),"text/html; charset=utf-8");});
    [HttpGet("role")]
    public IActionResult Role()=>Safe(()=>JsonOk(new{admin=Current().HasPermission(PermissionKind.IsAdministrator)}));
    public sealed record Input(string Title,string Explanation,Guid? ItemId,string? DeviceId);
    public sealed record TextInput(string Title,string Explanation);
    private static (string Title,string Explanation) ValidateText(string? title,string? explanation)
    {
        title=(title??"").Trim();explanation=(explanation??"").Trim();
        if(title.Length is <1 or >150||explanation.Length is <1 or >4000)throw new RequestException("Le titre et l'explication sont obligatoires (150 et 4 000 caractères maximum).");
        return(title,explanation);
    }
    private string? Device(string? provided)
    {
        var claim=User.FindFirstValue("Jellyfin-DeviceId");
        return !string.IsNullOrWhiteSpace(claim)?claim:provided is {Length: >0 and <=250}?provided:null;
    }
    [HttpPost]
    [RequestSizeLimit(16000)]
    public IActionResult Create([FromBody]Input input)=>Safe(()=>{
        var user=Current();var (title,explanation)=ValidateText(input.Title,input.Explanation);
        if(input.ItemId==Guid.Empty)throw new RequestException("Contenu invalide.");
        var snap=input.ItemId.HasValue?IssueService.Capture(service.Visible(input.ItemId.Value,user)):null;
        var context=service.Context(user,Device(input.DeviceId));
        context.Client??=User.FindFirstValue("Jellyfin-Client");context.Device??=User.FindFirstValue("Jellyfin-Device");
        var issue=new MediaIssue{OwnerId=user.Id,OwnerName=user.Username,Title=title,Explanation=explanation,Original=snap,Linked=snap,Context=context};
        return JsonOk(store.Change(d=>{d.Issues.Add(issue);return new{id=issue.Id};}));
    });
    [HttpGet("admin/settings")]
    public IActionResult GetSettings()=>Safe(()=>{Current(true);return JsonOk(new{resolvedDays=store.Snapshot().ResolvedDays});});
    // User-facing projection deliberately excludes paths, provider IDs and administrator-only data.
    private static object? PersonalMedia(IssueSnapshot? s)=>s==null?null:new{s.Name,s.Kind,s.Year,s.Season,s.Episode,s.SeriesName};
    [HttpGet("mine")]
    public IActionResult Mine()=>Safe(()=>{
        var user=Current();var d=store.Snapshot();
        return JsonOk(d.Issues.Where(r=>r.OwnerId==user.Id).OrderByDescending(r=>r.Created).Select(r=>{
            var linked=r.Linked!=null&&CanView(r.Linked.Id,user)?r.Linked:null;
            return new{r.Id,r.Title,r.Explanation,r.Status,r.Created,original=PersonalMedia(r.Original),
                linkedId=linked?.Id,linked=PersonalMedia(linked),unavailable=r.Linked!=null&&linked==null};
        }));
    });
    private static MediaIssue Own(IssueData d,Guid id,Guid owner)=>d.Issues.FirstOrDefault(r=>r.Id==id&&r.OwnerId==owner)??throw new RequestException("Signalement introuvable.",404);
    [HttpPut("mine/{id:guid}")]
    [RequestSizeLimit(16000)]
    public IActionResult EditMine(Guid id,[FromBody]TextInput input)=>Safe(()=>{
        var user=Current();var (title,explanation)=ValidateText(input.Title,input.Explanation);
        store.Change(d=>{var r=Own(d,id,user.Id);r.Title=title;r.Explanation=explanation;return 0;});
        return JsonOk(new{ok=true});
    });
    [HttpDelete("mine/{id:guid}")]
    public IActionResult DeleteMine(Guid id)=>Safe(()=>{
        var user=Current();store.Change(d=>{d.Issues.Remove(Own(d,id,user.Id));return 0;});
        return JsonOk(new{ok=true});
    });
    [HttpGet("warning/{id:guid}")]
    public IActionResult Warning(Guid id)=>Safe(()=>{
        var user=Current();service.Visible(id,user);var d=store.Snapshot();
        var active=d.Issues.Where(x=>x.Linked!=null&&!x.Missing&&IssueService.Active(x,d.ResolvedDays,DateTimeOffset.UtcNow)&&IssueService.Related(x.Linked,id))
            .Where(x=>x.Linked!.Id==id||CanView(x.Linked.Id,user)).ToList();
        var episodes=active.Where(x=>x.Linked!.Id!=id&&x.Linked.Episode!=null).GroupBy(x=>new{x.Linked!.Season,x.Linked.Episode})
            .Select(g=>new{season=g.Key.Season,episode=g.Key.Episode,count=g.Count(),status=g.OrderBy(x=>IssueService.Priority(x.Status)).First().Status}).OrderBy(x=>x.season).ThenBy(x=>x.episode);
        return JsonOk(new{count=active.Count,status=active.OrderBy(x=>IssueService.Priority(x.Status)).FirstOrDefault()?.Status,episodes});
    });
    private bool CanView(Guid id,User user)=>library.GetItemById<BaseItem>(id,user)!=null;
    [HttpGet("admin/list")]
    public IActionResult List()=>Safe(()=>{
        Current(true);
        var d=store.Snapshot();
        // Re-evaluate absence at read time; maintain links independently of status.
        var presence=d.Issues.Where(x=>x.Linked!=null).Select(x=>x.Linked!.Id).Distinct().ToDictionary(id=>id,id=>service.Find(id)!=null);
        foreach(var x in d.Issues.Where(x=>x.Linked!=null))x.Missing=!presence[x.Linked!.Id];
        return JsonOk(new{issues=d.Issues.OrderByDescending(x=>x.Created),resolvedDays=d.ResolvedDays});
    });
    public sealed record StatusInput(string Status);
    [HttpPut("admin/{id:guid}/status")]
    public IActionResult SetStatus(Guid id,[FromBody]StatusInput input)=>Safe(()=>{
        Current(true);if(!IssueService.Statuses.Contains(input.Status))throw new RequestException("Statut invalide.");
        store.Change(d=>{var r=IssueStore.Find(d,id);if(r.Status!=input.Status){r.Status=input.Status;r.ResolvedAt=input.Status=="resolved"?DateTimeOffset.UtcNow:null;}return 0;});return JsonOk(new{ok=true});
    });
    public sealed record HiddenInput(bool Hidden);
    [HttpPut("admin/{id:guid}/hidden")]
    public IActionResult SetHidden(Guid id,[FromBody]HiddenInput input)=>Safe(()=>{
        Current(true);store.Change(d=>{IssueStore.Find(d,id).Hidden=input.Hidden;return 0;});return JsonOk(new{ok=true});
    });
    [HttpDelete("admin/{id:guid}")]
    public IActionResult Delete(Guid id)=>Safe(()=>{
        Current(true);store.Change(d=>{d.Issues.Remove(IssueStore.Find(d,id));return 0;});return JsonOk(new{ok=true});
    });
    public sealed record DaysInput(int Days);
    [HttpPut("admin/settings")]
    public IActionResult Settings([FromBody]DaysInput input)=>Safe(()=>{
        Current(true);if(input.Days is <0 or >365)throw new RequestException("Durée comprise entre 0 et 365 jours.");
        store.Change(d=>{d.ResolvedDays=input.Days;return 0;});return JsonOk(new{ok=true});
    });
    [HttpGet("admin/candidates")]
    public IActionResult Candidates([FromQuery]string q)=>Safe(()=>{
        Current(true);q=(q??"").Trim();if(q.Length is <2 or >200)throw new RequestException("Recherchez un titre ou un identifiant Jellyfin.");
        if(Guid.TryParse(q,out var id)){var item=service.Find(id);return JsonOk(item==null?Array.Empty<IssueSnapshot>():new[]{IssueService.Capture(item)});}
        return JsonOk(library.GetItemsResult(new InternalItemsQuery{Recursive=true,IsVirtualItem=false,SearchTerm=q,Limit=30,EnableTotalRecordCount=false}).Items.Select(IssueService.Capture));
    });
    public sealed record LinkInput(Guid ItemId);
    [HttpPut("admin/{id:guid}/link")]
    public IActionResult Link(Guid id,[FromBody]LinkInput input)=>Safe(()=>{
        Current(true);var item=service.Find(input.ItemId)??throw new RequestException("Contenu introuvable.",404);
        var snap=IssueService.Capture(item);
        store.Change(d=>{var r=IssueStore.Find(d,id);if(r.Original==null)throw new RequestException("Un signalement global ne peut pas être rattaché.");
            if(r.Original.Kind!=snap.Kind)throw new RequestException("Le type de contenu doit correspondre au signalement d'origine.");
            r.Linked=snap;r.Missing=false;r.ReplacementDetected=true;return 0;});return JsonOk(new{ok=true});
    });
    [HttpPost("admin/reconcile")]
    public IActionResult Reconcile()=>Safe(()=>{Current(true);service.Reconcile();return JsonOk(new{ok=true});});
    [HttpGet("admin/statistics")]
    public IActionResult Statistics()=>Safe(()=>{
        Current(true);var d=store.Snapshot();var rows=d.Issues;
        var now=DateTime.UtcNow;var month=new DateTime(now.Year,now.Month,1,0,0,0,DateTimeKind.Utc);
        var missingIds=rows.Where(x=>x.Linked!=null).Select(x=>x.Linked!.Id).Distinct().Where(id=>service.Find(id)==null).ToHashSet();
        return JsonOk(new{
            total=rows.Count,statuses=IssueService.Statuses.ToDictionary(x=>x,x=>rows.Count(r=>r.Status==x)),hidden=rows.Count(x=>x.Hidden),
            missing=rows.Count(x=>x.Linked!=null&&missingIds.Contains(x.Linked.Id)),
            byType=rows.GroupBy(x=>x.Original?.Kind??"Global").Select(g=>new{name=g.Key,count=g.Count()}).OrderByDescending(x=>x.count),
            byUser=rows.GroupBy(x=>x.OwnerId).Select(g=>new{name=users.GetUserById(g.Key)?.Username??g.First().OwnerName,count=g.Count()}).OrderByDescending(x=>x.count),
            byMonth=Enumerable.Range(-5,6).Select(i=>month.AddMonths(i)).Select(m=>new{month=m.ToString("yyyy-MM"),count=rows.Count(r=>r.Created.UtcDateTime>=m&&r.Created.UtcDateTime<m.AddMonths(1))}),
            top=rows.Where(x=>x.Linked!=null).GroupBy(x=>x.Linked!.Id).Select(g=>new{name=g.First().Linked!.Name,count=g.Count()}).OrderByDescending(x=>x.count).Take(10)
        });
    });
}
