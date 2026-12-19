using ContentRequests;
using System.Reflection;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

var path=Path.Combine(Path.GetTempPath(),"cr-tests-"+Guid.NewGuid(),"requests.json");
try {
    var store=new RequestStore(path);
    var d=store.Snapshot();
    void Check(bool success,string label){ if(!success)throw new Exception(label);Console.WriteLine("PASS "+label); }
    T Proxy<T>(Func<MethodInfo,object?[]?,object?> f) where T:class {var p=DispatchProxy.Create<T,MockProxy>();((MockProxy)(object)p).InvokeFunc=f;return p;}
    var owner=new User("Owner", "Jellyfin","Jellyfin"){Id=Guid.NewGuid()};
    var other=new User("Other", "Jellyfin","Jellyfin"){Id=Guid.NewGuid()};
    var admin=new User("Admin", "Jellyfin","Jellyfin"){Id=Guid.NewGuid()};admin.SetPermission(PermissionKind.IsAdministrator,true);
    var accounts=new[]{owner,other,admin};
    var users=Proxy<IUserManager>((method,args)=>method.Name=="GetUserById"?accounts.FirstOrDefault(u=>u.Id==(Guid)args![0]!):throw new NotSupportedException(method.Name));
    bool present=false;
    int libraryQueries=0;
    var lm=Proxy<ILibraryManager>((method,args)=>{
        if(method.Name!="GetItemsResult")throw new NotSupportedException(method.Name);
        libraryQueries++;
        var q=(InternalItemsQuery)args![0]!;
        BaseItem[] results=present && q.IncludeItemTypes.Contains(BaseItemKind.Movie) ? [new Movie { Name="Test Film",ProductionYear=2020 },new Movie { Name="Existing Film",ProductionYear=2021 }] : [];
        return new QueryResult<BaseItem>{Items=results,TotalRecordCount=results.Length};
    });
    var matcher=new LibraryMatcher(lm);
    var calls=new List<string>();bool imdbEmpty=false,imdbError=false;
    using var tmdb=new TmdbClient(new HttpClient(new StubHttp(req=>{
        calls.Add("tmdb");
        if(req.RequestUri!.AbsolutePath.EndsWith("/123"))return """{"id":123,"title":"Film TMDB","release_date":"2020-01-01","imdb_id":"tt1234567","poster_path":"/a.jpg"}""";
        if(req.RequestUri!.AbsolutePath.EndsWith("/124"))return """{"id":124,"title":"Uniquement TMDB","release_date":"2021-01-01","imdb_id":"tt9876543"}""";
        return """{"results":[{"id":123,"title":"Film TMDB","release_date":"2020-01-01","poster_path":"/a.jpg"},{"id":124,"title":"Uniquement TMDB","release_date":"2021-01-01"}]}""";
    })));
    using var omdb=new OmdbClient(new HttpClient(new StubHttp(req=>{
        calls.Add("imdb");
        if(imdbError)return """{"Response":"False","Error":"Invalid API key!"}""";
        if(imdbEmpty)return """{"Response":"False","Error":"Movie not found!"}""";
        if(req.RequestUri!.Query.Contains("i=tt1234567"))return """{"Response":"True","Title":"IMDb Film","Year":"2020","Type":"movie","imdbID":"tt1234567","Poster":"https://m.media-amazon.com/images/M/a.jpg"}""";
        return """{"Response":"True","Search":[{"Title":"IMDb Film","Year":"2020–2022","Type":"movie","imdbID":"tt1234567","Poster":"https://m.media-amazon.com/images/M/a.jpg"},{"Title":"Only IMDb","Year":"2022","Type":"movie","imdbID":"tt2345678"}]}""";
    })));
    var search=new MediaSearch(tmdb,omdb);
    var maintenance=new MaintenanceService(store,matcher,NullLogger<MaintenanceService>.Instance);
    RequestsController C(User? u)
    {
        var c=new RequestsController(store,matcher,tmdb,search,users,maintenance);
        c.ControllerContext=new ControllerContext{HttpContext=new DefaultHttpContext()};
        if(u!=null)c.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim("Jellyfin-UserId",u.Id.ToString())],"test"));
        return c;
    }
    int Code(IActionResult r)=>r switch {JsonResult j=>j.StatusCode??200,ObjectResult o=>o.StatusCode??200,_=>0};
    string Json(IActionResult r)=>JsonSerializer.Serialize(((JsonResult)r).Value,new JsonSerializerOptions(JsonSerializerDefaults.Web));
    RequestInput Input(string title="Test Film",int year=2020,string cat="film")=>new(){Title=title,Year=year,CategoryId=cat};
    Check(d.Categories.Count==6,"six configurable categories");
    Check(Rules.Normalize("Été : le film")=="etelefilm","normalisation");
    Check(Rules.AllowedKinds.All(k=>Enum.TryParse<BaseItemKind>(k,out _)),"all mapped kinds exist in Jellyfin 12.4");
    Check(Code(C(null).Board())==401,"unauthenticated board rejected");
    Check(Code(await C(owner).Create(Input(),default))==200,"owner creates request");
    var id=store.Snapshot().Requests.Single().Id;
    Check(Code(await C(other).Create(Input("test-film"),default))==409,"normalized duplicate blocked");
    Check(Code(await C(other).Create(Input("Test Film",2020,"animation"),default))==409,"duplicate across related categories");
    Check(Code(await C(other).Create(Input("Test Film",2020,"livre"),default))==200,"same-name book allowed");
    var publicJson=Json(C(other).Board());
    Check(!publicJson.Contains(owner.Id.ToString(),StringComparison.OrdinalIgnoreCase)&&!publicJson.Contains("Owner")&&!publicJson.Contains("ownerId")&&!publicJson.Contains("tmdbToken"),"public board omits identity and credentials");
    store.Change(data=>{var item=RequestStore.Find(data,id);item.Content.ImdbId="tt1234567";item.Content.TmdbId="1234";item.Content.TmdbKind="movie";return 0;});
    var catalogueJson=Json(C(other).Board());
    Check(catalogueJson.Contains("\"imdbId\":\"tt1234567\"")&&catalogueJson.Contains("\"tmdbId\":\"1234\"")&&catalogueJson.Contains("\"tmdbKind\":\"movie\""),"catalogue links exposed to non-owner");
    store.Change(data=>{var item=RequestStore.Find(data,id);item.Content.ImdbId=null;item.Content.TmdbId=null;item.Content.TmdbKind=null;return 0;});
    Check(Code(C(other).AdminRequests())==403,"non-admin private list rejected");
    Check(Code(C(other).Settings())==403,"non-admin settings rejected");
    Check(Code(C(other).Statistics())==403,"non-admin statistics rejected");
    Check(Code(C(other).Backup())==403,"non-admin backup rejected");
    Check(Code(await C(other).Edit(id,Input("changed"),default))==403,"non-owner edit rejected");
    Check(Code(C(other).Delete(id))==403,"non-owner deletion rejected");
    Check(Code(C(other).SetStatus(id,new("accepted")))==403,"non-admin status change rejected");
    Check(Code(C(owner).Vote(id,new(true)))==409,"self-vote rejected");
    Check(Code(C(other).Vote(id,new(true)))==200 && Code(C(other).Vote(id,new(true)))==200 && store.Snapshot().Requests.First(r=>r.Id==id).Votes.Count==1,"idempotent vote");
    Check(Code(C(other).Vote(id,new(false)))==200&&store.Snapshot().Requests.First(r=>r.Id==id).Votes.Count==0,"vote removal");
    Check(Code(await C(owner).Edit(id,Input("test film"),default))==200,"owner edits pending");
    Check(Json(C(admin).AdminRequests()).Contains("Owner"),"administrator sees request origin");
    Check(Json(C(admin).Board()).Contains("Owner")&&Json(C(other).Board()).Contains("\"adminRequests\":null"),"board includes private rows only for administrators");
    var detached=store.Snapshot();detached.Categories[0].ItemKinds.Clear();detached.Requests[0].Content.Title="Changed";detached.Requests[0].Votes.Add(Guid.NewGuid());
    var fresh=store.Snapshot();
    Check(fresh.Categories[0].ItemKinds.Count>0&&fresh.Requests[0].Content.Title!="Changed"&&fresh.Requests[0].Votes.Count==0,"snapshot deeply isolates mutable request data");
    var sharedBatch=new LibraryMatcher.ScanBatch();var queryBaseline=libraryQueries;
    matcher.Exists(Input("Absent A"),fresh.Categories[0],sharedBatch);matcher.Exists(Input("Absent B"),fresh.Categories[0],sharedBatch);
    Check(libraryQueries-queryBaseline==1,"same year and media kinds load once per scan");
    matcher.Exists(Input("Absent B"),fresh.Categories[0],new LibraryMatcher.ScanBatch());
    Check(libraryQueries-queryBaseline==2,"new scan refreshes library data");
    Check(Code(C(admin).SetStatus(id,new("accepted")))==200,"administrator accepts");
    Check(Code(C(owner).Delete(id))==403,"owner cannot delete accepted");
    present=true;
    Check(Code(await C(other).Create(Input("Existing Film",2021,"theatre"),default))==409,"present library content blocked");
    Check(maintenance.Scan()==1&&store.Snapshot().Requests.First(r=>r.Id==id).Status=="available","automatic scan archives available");
    Check(Code(C(other).Vote(id,new(true)))==409,"archived vote rejected");
    Check(new RequestStore(path).Snapshot().Requests.Count==2,"reload persisted data");
    Check(File.Exists(path+".bak"),"atomic backup exists");
    var cfg=new SettingsInput{Categories=store.Snapshot().Categories,Language="fr-FR",ScanMinutes=15,AutoDetect=true,TmdbToken="secret",OmdbKey="omdbsecret"};
    cfg.Categories.Add(new Category{Id="manga",Name="Manga",TmdbMode="none",ItemKinds=["Book"]});
    Check(Code(C(admin).SaveSettings(cfg))==200,"add category without rebuild");
    Check(!Json(C(admin).Settings()).Contains("secret"),"API credentials never returned");
    Check(!Json(C(other).Board()).Contains("secret"),"public board never leaks token");
    Check(store.Snapshot().OmdbKey=="omdbsecret","OMDb key saved");
    var backup=(FileContentResult)C(admin).Backup();
    Check(!System.Text.Encoding.UTF8.GetString(backup.FileContents).Contains("secret"),"both API credentials omitted from backup");
    using(var statsDoc=JsonDocument.Parse(Json(C(admin).Statistics()))){
        var stats=statsDoc.RootElement;
        Check(stats.GetProperty("total").GetInt32()==2 && stats.GetProperty("statuses").GetProperty("available").GetInt32()==1
            && stats.GetProperty("statuses").GetProperty("pending").GetInt32()==1 && stats.GetProperty("requesters").GetInt32()==2
            && stats.GetProperty("votes").GetInt32()==0 && stats.GetProperty("byMonth").GetArrayLength()==6,"administrator statistics accurate");
    }
    var data=store.Snapshot(); var film=Rules.GetCategory(data,"film");
    var hits=await search.Search(data,film,"Film",null,"auto",default);
    Check(hits.Count==3&&hits.Any(h=>h.Source=="both"&&h.TmdbId=="123"&&h.ImdbId=="tt1234567"&&h.Title=="Film TMDB")
        &&hits.Any(h=>h.TmdbId=="124")&&hits.Any(h=>h.ImdbId=="tt2345678")&&calls.Contains("imdb")&&calls.Contains("tmdb"),"both sources, translated duplicate merged, unique titles retained");
    calls.Clear();var cachedHits=await search.Search(data,film,"Film",null,"auto",default);
    Check(cachedHits.SequenceEqual(hits)&&calls.Count==0,"repeat search reuses both provider caches including detail");
    var cachedKey=data.OmdbKey;data.OmdbKey="changed-key";calls.Clear();
    await omdb.Search(data,film,"Film",null,default);
    Check(calls.SequenceEqual(new[]{"imdb"}),"provider credentials isolate cached responses");
    data.OmdbKey=cachedKey;calls.Clear();
    await omdb.Search(data,film,"Film",null,default,true);
    Check(calls.SequenceEqual(new[]{"imdb"}),"diagnostic bypasses cached responses");
    calls.Clear();var cacheClock=new TestClock();
    var small=new MetadataCache(2,cacheClock);small.Put("a","{}",TimeSpan.FromMinutes(10));small.Put("b","{}",TimeSpan.FromMinutes(10));using(var a=small.Get("a"))Check(a!=null,"cache stores success");small.Put("c","{}",TimeSpan.FromMinutes(10));
    Check(small.Get("b")==null,"cache bounded by LRU");cacheClock.Advance(TimeSpan.FromMinutes(11));Check(small.Get("a")==null,"cache expires");
    var sameTitle=new[]{new SearchHit("Same",2020,null,"movie","tt1111111",null,"imdb"),new SearchHit("Same",2020,"42","movie","tt2222222",null,"tmdb")};
    Check(MediaSearch.Merge(sameTitle).Count==2,"conflicting external IDs never merged");
    Check(MediaSearch.Merge([sameTitle[0],sameTitle[1] with {ImdbId=null}]).Count==1,"unique same title and year merged without conflicting IDs");
    Check(MediaSearch.Merge([sameTitle[0],sameTitle[0] with {ImdbId="tt3333333"},sameTitle[1] with {ImdbId=null}]).Count==3,"ambiguous titles remain separate");
    calls.Clear();hits=await search.Search(data,film,"tt1234567",null,"imdb",default);
    Check(hits.Single().ImdbId=="tt1234567" && calls.SequenceEqual(new[]{"imdb"}),"direct IMDb lookup");
    calls.Clear();omdb.ClearCache();tmdb.ClearCache();imdbEmpty=true;hits=await search.Search(data,film,"Film",null,"auto",default);
    Check(hits.Count==2&&hits.All(h=>h.Source=="tmdb")&&calls.Contains("imdb")&&calls.Contains("tmdb"),"both sources with IMDb no result");
    calls.Clear();tmdb.ClearCache();imdbError=true;hits=await search.Search(data,film,"Film",null,"auto",default);
    Check(hits.Count==2&&hits.All(h=>h.Source=="tmdb")&&calls.Contains("imdb")&&calls.Contains("tmdb"),"TMDB survives OMDb failure");
    imdbError=false;calls.Clear();hits=await search.Search(data,film,"Film",null,"imdb",default);
    Check(hits.Count==0&&calls.SequenceEqual(new[]{"imdb"}),"legacy explicit IMDb endpoint remains compatible");
    imdbEmpty=false;calls.Clear();tmdb.ClearCache();hits=await search.Search(data,film,"Film",null,"tmdb",default);
    Check(hits.Count==2&&calls.SequenceEqual(new[]{"tmdb"}),"legacy explicit TMDB endpoint remains compatible");
    data.OmdbKey="";calls.Clear();tmdb.ClearCache();hits=await search.Search(data,film,"Film",null,"auto",default);
    Check(hits.Count==2&&calls.SequenceEqual(new[]{"tmdb"}),"automatic uses configured TMDB alone");
    data.OmdbKey="omdbsecret";data.TmdbToken="";calls.Clear();hits=await search.Search(data,film,"Film",null,"auto",default);
    Check(hits.Count==2&&hits.All(h=>h.Source=="imdb")&&calls.SequenceEqual(new[]{"imdb"}),"automatic uses configured IMDb alone");
    Check(!Rules.IsImdbPoster("https://m.media-amazon.com.evil.example/a.jpg")&&!Rules.IsImdbPoster("https://m.media-amazon.com/a.jpg?key=secret")
        && !Rules.IsImdbPoster("http://m.media-amazon.com/a.jpg"),"untrusted poster URLs rejected");
    Check(Code(await C(other).Search("film","Film",null,"invalid",default))==400,"invalid search provider rejected");
    cfg.ClearOmdbKey=true;cfg.OmdbKey=null;
    Check(Code(C(admin).SaveSettings(cfg))==200&&store.Snapshot().OmdbKey=="","OMDb key can be cleared");
    Check(Code(C(admin).Delete(id))==200,"admin deletes archived request");
    Check(new RequestStore(path).Snapshot().Requests.Count==1,"persistent admin delete");
    // Independent issue store, actual Jellyfin 12.4 types, simulated library and sessions.
    var issuePath=Path.Combine(Path.GetDirectoryName(path)!,"issues.json");
    var issueStore=new IssueStore(issuePath);
    var file=Path.Combine(Path.GetDirectoryName(path)!,"film.mkv");File.WriteAllText(file,"old");
    var movie=new Movie{Id=Guid.NewGuid(),Name="Signalé",ProductionYear=2020,Path=file,ProviderIds=new Dictionary<string,string>{{"Imdb","tt1234567"}}};
    var media=new Dictionary<Guid,BaseItem>{{movie.Id,movie}};bool deny=false;
    var il=Proxy<ILibraryManager>((m,a)=>{
        if(m.Name=="GetItemById"){
            if(deny&&a!.Length>1)return null;
            return media.GetValueOrDefault((Guid)a![0]!);
        }
        if(m.Name=="GetItemsResult")return new QueryResult<BaseItem>{Items=media.Values.ToArray(),TotalRecordCount=media.Count};
        throw new NotSupportedException(m.Name);
    });
    var sessionList=new List<SessionInfo>();
    var sm=Proxy<ISessionManager>((m,a)=>m.Name=="get_Sessions"?sessionList:throw new NotSupportedException(m.Name));
    var issues=new IssueService(issueStore,il,sm);
    var activeSession=new SessionInfo(sm,NullLogger.Instance){UserId=owner.Id,DeviceId="dev1",Client="Jellyfin Web",DeviceName="Test device",LastActivityDate=DateTime.UtcNow,NowPlayingItem=new BaseItemDto{Id=movie.Id}};
    sessionList.Add(activeSession);
    var context=issues.Context(owner,"dev1");
    Check(context.Client=="Jellyfin Web"&&context.Device=="Test device","session context includes device and client only");
    Check(issues.Context(other,"dev1").Device==null&&issues.Context(owner,"other-device").Client==null,"no session data from another user or device");
    sessionList.Clear();
    IssuesController I(User? u)
    {
        var c=new IssuesController(issueStore,issues,il,users);
        c.ControllerContext=new ControllerContext{HttpContext=new DefaultHttpContext()};
        if(u!=null)c.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim("Jellyfin-UserId",u.Id.ToString())],"test"));
        return c;
    }
    int Count(IActionResult r)=>JsonDocument.Parse(Json(r)).RootElement.GetProperty("count").GetInt32();
    Check(Code(I(null).Role())==401 && Code(I(other).List())==403 && Code(I(other).Statistics())==403,"issue authentication and administrator isolation");
    Check(Code(I(owner).Create(new("Global","Problème global",null,null)))==200,"global report allowed");
    Check(Code(I(owner).Create(new("","",movie.Id,null)))==400,"invalid report rejected");
    deny=true;Check(Code(I(owner).Create(new("Interdit","Détail",movie.Id,null)))==404&&Code(I(owner).Warning(movie.Id))==404,"media access enforced");deny=false;
    Check(Code(I(owner).Create(new("Audio","Détail privé",movie.Id,null)))==200,"item report created");
    var issueId=issueStore.Snapshot().Issues.Single(x=>x.Linked!=null).Id;
    Check(!Json(I(admin).List()).Contains("timeTicks")&&!Json(I(admin).List()).Contains("playMethod"),"no playback fields exposed");
    Check(Code(I(other).Create(new("Autre","Problème indépendant",movie.Id,null)))==200&&Count(I(other).Warning(movie.Id))==2,"multiple reports counted without merging");
    var warning=Json(I(other).Warning(movie.Id));
    Check(!warning.Contains("Détail privé")&&!warning.Contains("Owner")&&!warning.Contains(file),"public warning reveals no private context");
    Check(Code(I(other).SetStatus(issueId,new("resolved")))==403&&Code(I(other).SetHidden(issueId,new(true)))==403&&Code(I(other).Delete(issueId))==403,"non-admin mutation forbidden");
    Check(Code(I(admin).SetHidden(issueId,new(true)))==200&&Count(I(other).Warning(movie.Id))==1,"hidden report removed from warning");
    I(admin).SetHidden(issueId,new(false));I(admin).SetStatus(issueId,new("resolved"));
    Check(Count(I(other).Warning(movie.Id))==2,"resolved warning remains within configured period");
    issueStore.Change(d=>{IssueStore.Find(d,issueId).ResolvedAt=DateTimeOffset.UtcNow.AddDays(-13);return 0;});
    Check(Count(I(other).Warning(movie.Id))==1,"resolved warning expires after twelve days");
    I(admin).SetStatus(issueId,new("rejected"));Check(Count(I(other).Warning(movie.Id))==1,"rejected warning removed immediately");
    I(admin).SetStatus(issueId,new("open"));
    File.WriteAllText(file,"replacement content");
    issues.Reconcile();
    Check(issueStore.Snapshot().Issues.Single(x=>x.Id==issueId).ReplacementDetected,"file replacement same Jellyfin ID detected");
    var old=movie.Id;media.Clear();issues.Reconcile();
    Check(issueStore.Snapshot().Issues.Single(x=>x.Id==issueId).Missing,"deleted item report preserved");
    var newMovie=new Movie{Id=Guid.NewGuid(),Name="Nouveau film",ProductionYear=2020,Path=file,ProviderIds=new Dictionary<string,string>{{"Imdb","tt1234567"}}};
    var ambiguous=new Movie{Id=Guid.NewGuid(),Name="Ambiguous",ProviderIds=new Dictionary<string,string>{{"Imdb","tt1234567"}}};
    media[newMovie.Id]=newMovie;media[ambiguous.Id]=ambiguous;issues.Reconcile();
    Check(issueStore.Snapshot().Issues.Single(x=>x.Id==issueId).Missing,"ambiguous replacement not automatically linked");
    media.Remove(ambiguous.Id);issues.Reconcile();
    var linked=issueStore.Snapshot().Issues.Single(x=>x.Id==issueId);
    Check(linked.Linked!.Id==newMovie.Id&&linked.Original!.Id==old&&!linked.Missing&&linked.Status=="open","unique replacement relinked, original and status preserved");
    Check(Code(I(admin).Link(issueId,new(newMovie.Id)))==200&&Code(I(other).Link(issueId,new(newMovie.Id)))==403,"manual relink administrator only");
    var episode=new IssueSnapshot{Id=Guid.NewGuid(),Kind="Episode",Name="Épisode",Season=2,Episode=3,SeriesId=newMovie.Id,SeasonId=Guid.NewGuid(),SeriesProviders=new(){{"Tmdb","10"}}};
    Check(IssueService.Related(episode,newMovie.Id)&&IssueService.Related(episode,episode.SeasonId!.Value),"episode related to series and season");
    // Simulated visible episode to exercise anonymized reduced warning payload.
    media[episode.Id]=new Movie{Id=episode.Id,Name="Episode"};
    issueStore.Change(d=>{d.Issues.Add(new MediaIssue{OwnerId=owner.Id,OwnerName=owner.Username,Title="Episode secret",Explanation="Private",Original=episode,Linked=episode});return 0;});
    var parentWarning=Json(I(owner).Warning(newMovie.Id));Check(parentWarning.Contains("\"season\":2")&&parentWarning.Contains("\"episode\":3")&&!parentWarning.Contains("Episode secret"),"parent warning identifies only season and episode");
    Check(Code(I(admin).Settings(new(3)))==200&&new IssueStore(issuePath).Snapshot().ResolvedDays==3,"issue settings survive restart");
    Check(Code(I(admin).Statistics())==200&&Json(I(admin).Statistics()).Contains("byMonth"),"issue statistics available to admin");
    Check(Code(I(admin).Delete(issueId))==200&&new IssueStore(issuePath).Snapshot().Issues.All(x=>x.Id!=issueId),"administrator deletion persisted");
    sessionList.Add(activeSession);
    Check(Code(I(owner).Create(new("Fiche","Décalage",newMovie.Id,"dev1")))==200,"media report submitted without playback");
    var personalIssue=issueStore.Snapshot().Issues.Single(x=>x.Title=="Fiche");
    Check(personalIssue.Context.Client=="Jellyfin Web"&&personalIssue.Context.Device=="Test device","device and client retained");
    var mine=Json(I(owner).Mine());
    Check(mine.Contains("Fiche")&&mine.Contains("Global")&&!mine.Contains("Autre")&&!mine.Contains(file)&&!mine.Contains("providers"),"mine lists own global and media reports without server paths or foreign reports");
    Check(Code(I(other).EditMine(personalIssue.Id,new("Intrusion","No")))==404&&Code(I(other).DeleteMine(personalIssue.Id))==404,"other users cannot edit or delete personal reports");
    Check(Code(I(owner).EditMine(personalIssue.Id,new("","Invalid")))==400,"personal edit validates fields");
    I(admin).SetStatus(personalIssue.Id,new("resolved"));
    Check(Code(I(owner).EditMine(personalIssue.Id,new("Titre modifié","Explication modifiée")))==200,"owner can edit own media report");
    var edited=issueStore.Snapshot().Issues.Single(x=>x.Id==personalIssue.Id);
    Check(edited.Title=="Titre modifié"&&edited.Explanation=="Explication modifiée"&&edited.Status=="resolved"&&edited.Context.Device=="Test device"&&edited.Linked!.Id==newMovie.Id,"personal edit preserves status, context and relationship");
    var globalId=issueStore.Snapshot().Issues.Single(x=>x.Title=="Global").Id;
    Check(Code(I(owner).EditMine(globalId,new("Global modifié","Texte")))==200,"owner can edit global report");
    Check(Code(I(owner).DeleteMine(globalId))==200&&Code(I(owner).DeleteMine(personalIssue.Id))==200&&new IssueStore(issuePath).Snapshot().Issues.All(x=>x.Id!=globalId&&x.Id!=personalIssue.Id),"owner can delete own global and media reports persistently");
    Check(Code(I(null).Mine())==401,"personal list requires authentication");
    // Legacy context fields deserialize harmlessly. Existing reports retain identity and status.
    var legacyPath=Path.Combine(Path.GetDirectoryName(path)!,"legacy-issues.json");
    var legacyId=Guid.NewGuid();
    File.WriteAllText(legacyPath,"{\"schema\":1,\"resolvedDays\":12,\"issues\":[{\"id\":\""+legacyId+"\",\"ownerId\":\""+owner.Id+"\",\"title\":\"Ancien\",\"explanation\":\"Texte\",\"status\":\"resolved\",\"context\":{\"device\":\"PC\",\"client\":\"Web\",\"timeTicks\":123,\"audio\":\"French\",\"subtitle\":\"None\",\"playMethod\":\"DirectPlay\"}}]}");
    var legacy=new IssueStore(legacyPath);Check(legacy.Snapshot().Issues.Single().Id==legacyId&&legacy.Snapshot().Issues.Single().Context.Device=="PC"&&legacy.Snapshot().Issues.Single().Status=="resolved","legacy issue migration preserves remaining data");
    legacy.Change(d=>0);Check(!File.ReadAllText(legacyPath).Contains("timeTicks"),"legacy playback fields removed on next write");
    var backups=new BackupService(store,issueStore);
    var combinedBackup=backups.Export();var beforeRequests=combinedBackup.Requests!.Requests.Count;var beforeIssues=combinedBackup.Reports!.Issues.Count;
    Check(combinedBackup.Requests.TmdbToken==""&&combinedBackup.Requests.OmdbKey=="","combined backup excludes keys");
    var key=store.Snapshot().OmdbKey;
    issueStore.Change(d=>{d.Issues.Clear();return 0;});
    backups.Restore(combinedBackup);Check(issueStore.Snapshot().Issues.Count==beforeIssues&&store.Snapshot().Requests.Count==beforeRequests&&store.Snapshot().OmdbKey==key,"combined restore preserves keys and both stores");
    var bad=backups.Export();bad.Reports!.ResolvedDays=-1;
    try{backups.Restore(bad);Check(false,"invalid backup refused");}catch(RequestException){Check(issueStore.Snapshot().Issues.Count==beforeIssues,"invalid backup refused before writes");}
    AdministrationController A(User? u){var c=new AdministrationController(backups,store,issueStore,maintenance,users,tmdb,omdb);c.ControllerContext=new ControllerContext{HttpContext=new DefaultHttpContext()};if(u!=null)c.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim("Jellyfin-UserId",u.Id.ToString())],"test"));return c;}
    Check(Code(A(null).Diagnostic())==401&&Code(A(other).Backup())==403&&Code(A(other).Restore(JsonDocument.Parse("{}").RootElement))==403,"admin diagnostic and backups protected");
    Check(Code(A(admin).Diagnostic())==200&&Code(A(admin).Restore(JsonDocument.Parse("{}").RootElement))==400,"admin diagnostic and incomplete backup validation");
    var exported=(FileContentResult)A(admin).Backup();
    using var exportedJson=JsonDocument.Parse(exported.FileContents);
    Check(Code(A(admin).Restore(exportedJson.RootElement))==200,"administrator can restore actual exported JSON");
    // Language requests: authorization, version coverage, canonical codes and duplicates.
    var langMovie=new Movie{Id=Guid.NewGuid(),Name="Film VO",ProductionYear=2020};
    var alt=new Movie{Id=Guid.NewGuid(),Name="Version VF",ProductionYear=2020};
    var langLibrary=Proxy<ILibraryManager>((m,a)=>m.Name=="GetItemById"?(Guid)a![0]! ==langMovie.Id?langMovie:(Guid)a[0]! ==alt.Id&&((User)a[1]!).Id==admin.Id?alt:null:throw new NotSupportedException(m.Name));
    bool french=false;
    int mediaInspections=0;
    List<MediaSourceInfo> StaticSources(){mediaInspections++;return new List<MediaSourceInfo>{
        new(){Id=langMovie.Id.ToString("N"),MediaStreams=[new(){Language="eng",Type=MediaBrowser.Model.Entities.MediaStreamType.Audio},new(){Language=french?"fre":"und",Type=MediaBrowser.Model.Entities.MediaStreamType.Audio}]},
        new(){Id=alt.Id.ToString("N"),MediaStreams=[new(){Language="fra",Type=MediaBrowser.Model.Entities.MediaStreamType.Audio}]}
    };}
    var langMedia=Proxy<IMediaSourceManager>((m,a)=>m.Name=="GetStaticMediaSources"?StaticSources():throw new NotSupportedException(m.Name));
    var fr=new MediaBrowser.Model.Globalization.CultureDto("French","French","fr",["fra","fre"]);
    var en=new MediaBrowser.Model.Globalization.CultureDto("English","English","en",["eng"]);
    var ja=new MediaBrowser.Model.Globalization.CultureDto("Japanese","Japanese","ja",["jpn"]);
    var de=new MediaBrowser.Model.Globalization.CultureDto("German","German","de",["deu","ger"]);
    var loc=Proxy<MediaBrowser.Model.Globalization.ILocalizationManager>((m,a)=>m.Name=="FindLanguageInfo"?(a![0] as string) switch {"fr" or "fra" or "fre"=>fr,"en" or "eng"=>en,"ja" or "jpn"=>ja,"de" or "deu" or "ger"=>de,_=>null}:m.Name=="GetCultures"?new[]{fr,en}:throw new NotSupportedException(m.Name));
    var ls=new LanguageRequests(langLibrary,langMedia,loc,users);
    Check(ls.Languages("en").Select(x=>x.Code).SequenceEqual(new[]{"fr","en"}),"English original merges with English");
    Check(ls.Languages("fr").Select(x=>x.Code).SequenceEqual(new[]{"fr","en"}),"French original merges with French");
    Check(ls.Languages("ja").Select(x=>x.Code).SequenceEqual(new[]{"fr","en","ja"}),"third original language added without others");
    Check(ls.Languages(null).Select(x=>x.Code).SequenceEqual(new[]{"fr","en"}),"unknown original does not invent a language");
    RequestInput Lang(string language,string type="audio")=>new(){RequestType=type,ItemId=langMovie.Id,TrackLanguage=language};
    try{ls.Prepare(owner,store.Snapshot(),Lang("de"));Check(false,"unrelated language rejected");}catch(RequestException e){Check(e.Status==400&&e.Message.Contains("Seuls"),"unrelated language rejected by backend");}
    var missing=ls.Prepare(owner,store.Snapshot(),Lang("fre"));
    Check(ls.RequestImageIds(missing,owner).SequenceEqual(new[]{langMovie.Id}),"existing language request uses native poster");
    Check(ls.RequestImageIds(new RequestInput{RequestType="audio",ItemId=alt.Id},owner).Length==0,"poster id not exposed for inaccessible media");
    Check(ls.RequestImageIds(new RequestInput{RequestType="content",ItemId=langMovie.Id},owner).Length==0,"ordinary requests retain external poster behavior");
    Check(missing.TrackLanguage=="fr"&&missing.Title=="Film VO"&&missing.Scope=="Movie"&&LanguageRequests.ValidShape(missing),"missing track normalized, inaccessible alternate excluded");
    try{ls.Prepare(admin,store.Snapshot(),Lang("fr"));Check(false,"available on accessible version blocked");}catch(RequestException e){Check(e.Status==409,"available on accessible alternate version blocked");}
    try{ls.Prepare(owner,store.Snapshot(),Lang("en"));Check(false,"existing audio blocked");}catch(RequestException e){Check(e.Status==409,"existing audio blocked");}
    Check(ls.Prepare(owner,store.Snapshot(),Lang("en","subtitle")).RequestType=="subtitle","audio and subtitles independently checked");
    var lr=new MediaRequest{OwnerId=owner.Id,Content=missing};
    Check(!ls.Available(lr),"missing track not auto marked available");
    french=true;Check(ls.Available(lr),"added track detected automatically");
    var batch=new LanguageRequests.AnalysisBatch();mediaInspections=0;
    Check(ls.Available(lr,batch)&&ls.Available(lr,batch)&&mediaInspections==1,"same media and user analysed once per scan");
    var differentUser=new MediaRequest{OwnerId=admin.Id,Content=missing};
    Check(ls.Available(differentUser,batch)&&mediaInspections==2,"language scan cache isolates users");
    french=false;Check(!ls.Available(lr,new LanguageRequests.AnalysisBatch()),"next scan reads fresh media streams");french=true;
    var sid=Guid.NewGuid();
    RequestInput Scope(string scope,int? season=null,int? episode=null)=>new(){RequestType="audio",TrackLanguage="fr",Scope=scope,SeriesId=sid,ItemId=Guid.NewGuid(),SeasonNumber=season,EpisodeNumber=episode};
    var series=Scope("Series");var season=Scope("Season",1);var ep=Scope("Episode",1,2);
    Check(LanguageRequests.Covers(series,ep)&&LanguageRequests.Covers(season,ep)&&!LanguageRequests.Covers(ep,series)&&!LanguageRequests.Covers(season,Scope("Episode",2,2)),"series and season cover only matching descendants");
    var ldata=store.Snapshot();ldata.Requests.Add(lr);
    try{RequestStore.CheckDuplicate(ldata,missing,Rules.GetCategory(ldata,missing.CategoryId));Check(false,"language duplicate rejected");}catch(RequestException e){Check(e.Status==409&&e.ExistingId==lr.Id,"language duplicate returns existing request for voting");}
    store.Change(t=>{t.Requests.Add(lr);return 0;});
    Check(new RequestStore(path).Snapshot().Requests.Any(r=>r.Id==lr.Id&&r.Content.TrackLanguage=="fr"),"language request persists after reload");
    backups.Restore(backups.Export());Check(store.Snapshot().Requests.Any(r=>r.Id==lr.Id&&r.Content.RequestType=="audio"),"backup retains language requests");
    // Integration API uses the same storage and authorization as standard creation.
    var integration=new RequestsController.IntegrationInput(TmdbId:"123",Title:"Integration Film",Year:2020);
    Check(Code(C(null).IntegrationInfo())==401&&Code(await C(null).IntegrationCreate(integration,default))==401,"integration requires user session");
    var keyController=C(admin);keyController.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim("Jellyfin-UserId",admin.Id.ToString()),new Claim("Jellyfin-IsApiKey","true")],"test"));
    Check(Code(await keyController.IntegrationCreate(integration,default))==401,"integration rejects server API key");
    Check(Code(C(owner).IntegrationInfo())==200&&Json(C(owner).IntegrationInfo()).Contains("movie"),"integration exposes compatible categories");
    Check(Code(await C(owner).IntegrationCreate(new(Title:"No ID",Year:2020),default))==400,"integration requires external identifier");
    Check(Code(await C(owner).IntegrationCreate(new(TmdbId:"123",Title:"Bad category",Year:2020,CategoryId:"livre"),default))==400,"integration rejects incompatible category");
    present=true;
    var already=await C(owner).IntegrationCreate(new(TmdbId:"654321",Title:"Existing Film",Year:2021),default);
    Check(Code(already)==409&&JsonSerializer.Serialize(((ObjectResult)already).Value).Contains("already_available"),"integration rejects existing content with machine-readable code");
    var integrated=await C(owner).IntegrationCreate(integration,default);
    Check(Code(integrated)==201,"integration creates content request");
    var storedIntegration=store.Snapshot().Requests.Single(r=>r.Content.TmdbId=="123");
    Check(storedIntegration.OwnerId==owner.Id&&storedIntegration.Status=="pending"&&storedIntegration.Content.CategoryId=="film","integration keeps connected owner and pending status");
    var repeated=await C(other).IntegrationCreate(integration,default);
    Check(Code(repeated)==409&&JsonSerializer.Serialize(((ObjectResult)repeated).Value).Contains(storedIntegration.Id.ToString())&&store.Snapshot().Requests.Single(r=>r.Id==storedIntegration.Id).Votes.Count==0,"integration duplicate returns existing id without voting");
    var resolved=await C(other).IntegrationCreate(new(TmdbId:"124"),default);
    Check(Code(resolved)==201&&store.Snapshot().Requests.Any(r=>r.Content.TmdbId=="124"&&r.Content.Title=="Uniquement TMDB"),"integration fills missing title and year from exact metadata");
    Check(backups.CheckIntegrity().Ok,"integrity validates persisted stores");
    var intact=File.ReadAllText(path);File.WriteAllText(path,"{corrupt");
    Check(!backups.CheckIntegrity().Ok&&File.ReadAllText(path)=="{corrupt","integrity detects corruption without modifying data");
    try{store.Change(t=>{t.Requests.Clear();return 0;});Check(false,"ordinary write blocks damaged store");}catch(RequestException e){Check(e.Status==409&&File.ReadAllText(path)=="{corrupt","ordinary write blocks damaged store");}
    File.WriteAllText(path,intact);Check(backups.CheckIntegrity().Ok,"integrity recovers after manual restore");
    var recovery=backups.Export();File.WriteAllText(path,"{corrupt");File.WriteAllText(issuePath,"{damaged");
    try{issueStore.Change(t=>{t.Issues.Clear();return 0;});Check(false,"issue write blocks damaged store");}catch(RequestException e){Check(e.Status==409&&File.ReadAllText(issuePath)=="{damaged","issue write blocks damaged store");}
    backups.Restore(recovery);
    Check(backups.CheckIntegrity().Ok&&Directory.GetFiles(Path.GetDirectoryName(path)!,"*.damaged-*").Length==2,"explicit valid restore recovers both stores and preserves damaged files");
    Check(store.Snapshot().Requests.Count==recovery.Requests!.Requests.Count&&issueStore.Snapshot().Issues.Count==recovery.Reports!.Issues.Count,"recovery preserves data");
    var privateCopy=issueStore.Snapshot();if(privateCopy.Issues.Count>0){privateCopy.Issues[0].Context.Device="mutated";Check(issueStore.Snapshot().Issues[0].Context.Device!="mutated","issue snapshots are isolated");}
    Check(Code(A(other).Integrity())==403&&Code(A(admin).Integrity())==200,"integrity endpoint administrator only");
    Check(System.Text.Encoding.UTF8.GetString(PageAssets.Requests()).Contains("function draw()")&&System.Text.Encoding.UTF8.GetString(PageAssets.Issues()).Contains("function drawList()")&&!System.Text.Encoding.UTF8.GetString(PageAssets.Requests()).Contains("<!--MEDIA_SUPPORT_SCRIPT-->"),"modular page assets render inline");
    Console.WriteLine("ALL TESTS PASSED");
} finally { Directory.Delete(Path.GetDirectoryName(path)!,true); }

public class MockProxy:DispatchProxy {
  public Func<MethodInfo,object?[]?,object?>? InvokeFunc {get;set;}
  protected override object? Invoke(MethodInfo? m,object?[]? args)=>InvokeFunc!(m!,args);
}

public class StubHttp(Func<HttpRequestMessage,string> response):HttpMessageHandler {
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(response(req))});
}

public sealed class TestClock:TimeProvider{private DateTimeOffset now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>now;public void Advance(TimeSpan span)=>now+=span;}
