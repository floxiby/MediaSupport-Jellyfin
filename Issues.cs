using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;

namespace ContentRequests;
public sealed class IssueData
{
    internal IssueData Copy() { var d=(IssueData)MemberwiseClone(); d.Issues=Issues?.Select(x=>x?.Copy()!).ToList()!; return d; }
    public int Schema {get;set;}=1;
    public int ResolvedDays {get;set;}=12;
    public List<MediaIssue> Issues {get;set;}=[];
}
public sealed class IssueSnapshot
{
    internal IssueSnapshot Copy() { var s=(IssueSnapshot)MemberwiseClone(); s.Providers=Providers==null?null!:new(Providers,Providers.Comparer); s.SeriesProviders=SeriesProviders==null?null!:new(SeriesProviders,SeriesProviders.Comparer); return s; }
    public Guid Id {get;set;}
    public string Name {get;set;}="";
    public string Kind {get;set;}="";
    public int? Year {get;set;}
    public int? Season {get;set;}
    public int? Episode {get;set;}
    public Guid? SeriesId {get;set;}
    public Guid? SeasonId {get;set;}
    public string? SeriesName {get;set;}
    public Dictionary<string,string> Providers {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,string> SeriesProviders {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public string? Path {get;set;}
    public long? FileLength {get;set;}
    public DateTime? FileModified {get;set;}
}
public sealed class IssueContext
{
    internal IssueContext Copy() => (IssueContext)MemberwiseClone();
    public string? Client {get;set;}
    public string? Device {get;set;}
}
public sealed class MediaIssue
{
    internal MediaIssue Copy() { var r=(MediaIssue)MemberwiseClone(); r.Original=Original?.Copy(); r.Linked=Linked?.Copy(); r.Context=Context?.Copy()!; return r; }
    public Guid Id {get;set;}=Guid.NewGuid();
    public Guid OwnerId {get;set;}
    public string OwnerName {get;set;}="";
    public string Title {get;set;}="";
    public string Explanation {get;set;}="";
    public string Status {get;set;}="open";
    public bool Hidden {get;set;}
    public DateTimeOffset Created {get;set;}=DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt {get;set;}
    public IssueSnapshot? Original {get;set;}
    public IssueSnapshot? Linked {get;set;}
    public bool ReplacementDetected {get;set;}
    public bool Missing {get;set;}
    public IssueContext Context {get;set;}=new();
}
public sealed class IssueStore
{
    private readonly JsonStore<IssueData> storage;
    public IssueStore(IApplicationPaths paths):this(Path.Combine(paths.DataPath,"ContentRequests","issues.json")){}
    public IssueStore(string path) => storage=new(path,d=>d.Copy(),BackupService.ValidateIssues,d=>d.Schema);
    public IssueData Snapshot()=>storage.Snapshot();
    public IssueData VerifyPersisted()=>storage.VerifyPersisted();
    public T Change<T>(Func<IssueData,T> action)=>storage.Change(action);
    internal T Recover<T>(Func<IssueData,T> action)=>storage.Change(action,true);
    public static MediaIssue Find(IssueData d,Guid id)=>d.Issues.FirstOrDefault(x=>x.Id==id)??throw new RequestException("Signalement introuvable.",404);
}
public sealed class IssueService(IssueStore store,ILibraryManager library,ISessionManager sessions)
{
    public static readonly string[] Statuses=["open","progress","waiting","resolved","rejected"];
    private readonly object reconciliationGate=new();
    public IssueContext Context(User user,string? deviceId)
    {
        if(string.IsNullOrWhiteSpace(deviceId))return new();
        var candidates=sessions.Sessions.Where(x=>x.UserId==user.Id&&x.IsActive&&x.DeviceId==deviceId).Take(2).ToList();
        return candidates.Count==1?new(){Client=candidates[0].Client,Device=candidates[0].DeviceName}:new();
    }
    public BaseItem? Find(Guid id)=>library.GetItemById<BaseItem>(id);
    public BaseItem Visible(Guid id,User user)=>library.GetItemById<BaseItem>(id,user)??throw new RequestException("Contenu introuvable.",404);
    private static Dictionary<string,string> Ids(BaseItem? item)=>item?.ProviderIds?.Where(x=>!string.IsNullOrWhiteSpace(x.Value)).ToDictionary(x=>x.Key,x=>x.Value,StringComparer.OrdinalIgnoreCase)??new(StringComparer.OrdinalIgnoreCase);
    public static IssueSnapshot Capture(BaseItem item)=>Capture(item,true);
    private static IssueSnapshot Capture(BaseItem item,bool fileInfo)
    {
        var series=item is Episode e?e.Series:item is Season s?s.Series:null;
        var snap=new IssueSnapshot{Id=item.Id,Name=item.Name??"",Kind=item.GetType().Name,Year=item.ProductionYear,Path=item.Path,
            Season=item is Episode?item.ParentIndexNumber:item is Season?item.IndexNumber:null,
            Episode=item is Episode?item.IndexNumber:null,SeriesId=series?.Id,SeriesName=series?.Name,
            SeasonId=item is Episode ep?ep.SeasonId:item is Season?item.Id:null,Providers=Ids(item),SeriesProviders=Ids(series)};
        try{if(fileInfo&&!string.IsNullOrEmpty(item.Path)&&System.IO.Path.IsPathFullyQualified(item.Path)&&File.Exists(item.Path)){var f=new FileInfo(item.Path);snap.FileLength=f.Length;snap.FileModified=f.LastWriteTimeUtc;}}catch(IOException){}catch(UnauthorizedAccessException){}
        return snap;
    }
    public static bool Active(MediaIssue issue,int days,DateTimeOffset now)=>!issue.Hidden&&issue.Status!="rejected"&&(issue.Status!="resolved"||(issue.ResolvedAt!=null&&now<issue.ResolvedAt.Value.AddDays(days)));
    public static bool Related(IssueSnapshot s,Guid id)=>s.Id==id||s.SeriesId==id||s.SeasonId==id;
    public static int Priority(string status)=>status switch{"open"=>0,"progress"=>1,"waiting"=>2,"resolved"=>3,_=>4};
    private static readonly string[] StableKeys=["Imdb","Tmdb","Tvdb","MusicBrainzTrack","MusicBrainzRecording","MusicBrainzAlbum","MusicBrainzArtist","MusicBrainzReleaseGroup","AudioDbAlbum","AudioDbArtist","AniDB","ISBN","OpenLibrary","TvMaze","TvRage","Zap2It","TmdbCollection"];
    private static IEnumerable<string> Common(Dictionary<string,string> a,Dictionary<string,string> b)=>StableKeys.Where(k=>a.Keys.Any(x=>x.Equals(k,StringComparison.OrdinalIgnoreCase))&&b.Keys.Any(x=>x.Equals(k,StringComparison.OrdinalIgnoreCase)));
    private static string Value(Dictionary<string,string> d,string key)=>d.First(x=>x.Key.Equals(key,StringComparison.OrdinalIgnoreCase)).Value;
    private static bool Conflicting(Dictionary<string,string> a,Dictionary<string,string> b)=>Common(a,b).Any(k=>!Value(a,k).Equals(Value(b,k),StringComparison.OrdinalIgnoreCase));
    public static bool SharedIds(Dictionary<string,string> a,Dictionary<string,string> b)
    {
        // Only stable external IDs; ambiguous paths/titles never trigger automatic relinking.
        return Common(a,b).Any()&&!Conflicting(a,b);
    }
    private static Dictionary<string,string> SpecificIds(IssueSnapshot s)
    {
        var keys=s.Kind switch {
            "Audio"=>new[]{"MusicBrainzTrack","MusicBrainzRecording"},
            "MusicAlbum"=>new[]{"MusicBrainzAlbum","AudioDbAlbum"},
            "MusicArtist"=>new[]{"MusicBrainzArtist","AudioDbArtist"},
            "Book" or "AudioBook"=>new[]{"ISBN","OpenLibrary"},
            "BoxSet"=>new[]{"TmdbCollection"},
            _=>new[]{"Imdb","Tmdb","Tvdb","AniDB","TvMaze","TvRage","Zap2It"}
        };
        return s.Providers.Where(p=>keys.Contains(p.Key,StringComparer.OrdinalIgnoreCase)).ToDictionary(x=>x.Key,x=>x.Value,StringComparer.OrdinalIgnoreCase);
    }
    public static bool Matches(IssueSnapshot a,IssueSnapshot b)
    {
        if(a.Kind!=b.Kind)return false;
        // Episode/season IDs can be inherited; require series identity and episode numbering when using parent IDs.
        if(a.Kind is "Episode" or "Season")
        {
            if(a.Season==null||a.Season!=b.Season||a.Episode!=b.Episode)return false;
            return !Conflicting(a.Providers,b.Providers)&&!Conflicting(a.SeriesProviders,b.SeriesProviders)&&(SharedIds(a.Providers,b.Providers)||SharedIds(a.SeriesProviders,b.SeriesProviders));
        }
        return SharedIds(SpecificIds(a),SpecificIds(b));
    }
    private IEnumerable<BaseItem> Candidates(IssueSnapshot a)
    {
        if(!Enum.TryParse<BaseItemKind>(a.Kind,out var kind))return [];
        var result=new Dictionary<Guid,BaseItem>();
        void Query(Dictionary<string,string> ids,BaseItemKind type,Guid[]? ancestor=null)
        {
            if(ids.Count==0&&ancestor==null)return;
            var q=new InternalItemsQuery{Recursive=true,IsVirtualItem=false,IncludeItemTypes=[type],EnableTotalRecordCount=false};
            if(ids.Count>0)q.HasAnyProviderId=ids;
            if(ancestor!=null)q.AncestorIds=ancestor;
            foreach(var item in library.GetItemsResult(q).Items)result[item.Id]=item;
        }
        Query(SpecificIds(a),kind);
        if(kind is BaseItemKind.Episode or BaseItemKind.Season && a.SeriesProviders.Count>0)
        {
            var series=library.GetItemsResult(new InternalItemsQuery{Recursive=true,IsVirtualItem=false,IncludeItemTypes=[BaseItemKind.Series],HasAnyProviderId=a.SeriesProviders,EnableTotalRecordCount=false}).Items;
            var ids=series.Where(x=>SharedIds(a.SeriesProviders,Ids(x))).Select(x=>x.Id).ToArray();
            if(ids.Length>0)Query([],kind,ids);
        }
        return result.Values;
    }
    public void Reconcile()
    {
        lock(reconciliationGate)
        {
            var d=store.Snapshot();
            var updates=new List<(Guid IssueId,Guid CurrentId,IssueSnapshot? New,bool Missing,bool Changed)>();
            var snapshots=new Dictionary<Guid,IssueSnapshot?>();
            var candidates=new Dictionary<string,IssueSnapshot?>();
            static string Identity(IssueSnapshot s)=>System.Text.Json.JsonSerializer.Serialize(new{
                s.Kind,s.Season,s.Episode,Providers=s.Providers.OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase),
                SeriesProviders=s.SeriesProviders.OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase)});
            foreach(var issue in d.Issues.Where(x=>x.Linked!=null))
            {
                var old=issue.Linked!;
                if(!snapshots.TryGetValue(old.Id,out var snap)){var item=Find(old.Id);snap=item==null?null:Capture(item);snapshots[old.Id]=snap;}
                if(snap!=null)
                {
                    bool changed=(old.FileLength.HasValue&&snap.FileLength.HasValue&&(old.FileLength!=snap.FileLength||old.FileModified!=snap.FileModified))||
                        !string.Equals(old.Path,snap.Path,StringComparison.OrdinalIgnoreCase);
                    if(changed||issue.Missing)updates.Add((issue.Id,old.Id,snap,false,changed));
                }
                else
                {
                    var identity=Identity(old);
                    if(!candidates.TryGetValue(identity,out var match)){
                        var matches=Candidates(old).Where(x=>Matches(old,Capture(x,false))).DistinctBy(x=>x.Id).Take(2).ToList();
                        candidates[identity]=match=matches.Count==1?Capture(matches[0]):null;
                    }
                    if(match!=null)updates.Add((issue.Id,old.Id,match,false,true));else if(!issue.Missing)updates.Add((issue.Id,old.Id,null,true,false));
                }
            }
            if(updates.Count==0)return;
            store.Change(d=>{var byId=d.Issues.ToDictionary(x=>x.Id);foreach(var u in updates){if(!byId.TryGetValue(u.IssueId,out var r)||r.Linked?.Id!=u.CurrentId)continue;r.Missing=u.Missing;if(u.New!=null)r.Linked=u.New;r.ReplacementDetected|=u.Changed;}return 0;});
        }
    }
}
