using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Globalization;

namespace ContentRequests;
public sealed record LanguageOption(string Code,string Name);
public sealed class LanguageRequests(ILibraryManager library,IMediaSourceManager sources,ILocalizationManager localization,IUserManager users)
{
    public static bool IsLanguage(RequestInput r)=>r.RequestType is "audio" or "subtitle";
    public static bool ValidShape(RequestInput r)=>r.RequestType=="content"?r.ItemId==null&&r.TrackLanguage==null&&r.Scope==null&&r.SeriesId==null&&r.SeasonNumber==null&&r.EpisodeNumber==null:
        IsLanguage(r)&&r.ItemId is { } id&&id!=Guid.Empty&&r.Scope is ("Movie" or "Video" or "Series" or "Season" or "Episode")&&
        r.TrackLanguage is {Length:>=2 and <=3} code&&code.All(c=>c is >= 'a' and <= 'z')&&
        (r.Scope is "Season" or "Episode"?r.SeriesId is { } series&&series!=Guid.Empty&&r.SeasonNumber!=null:true)&&
        (r.Scope=="Episode"?r.EpisodeNumber!=null:true);
    public string? Normalize(string? code)
    {
        if(string.IsNullOrWhiteSpace(code)||code.Length>30)return null;
        var culture=localization.FindLanguageInfo(code.Trim());
        if(culture==null)return null;
        var c=culture.TwoLetterISOLanguageName;
        if(string.IsNullOrWhiteSpace(c))c=culture.ThreeLetterISOLanguageName;
        return c?.ToLowerInvariant() is {Length:>=2 and <=3} v&&v.All(x=>x is >= 'a' and <= 'z')&&v!="und"&&v!="zxx"&&v!="mul"?v:null;
    }
    public LanguageOption[] Languages(string? originalLanguage)
    {
        var codes=new[]{"fr","en",originalLanguage}.Where(c=>c!=null).Distinct(StringComparer.Ordinal);
        return codes.Select(c=>new LanguageOption(c!,localization.FindLanguageInfo(c!)?.DisplayName??c!)).ToArray();
    }
    // Return only native image IDs visible to this viewer. Episode cards use the series poster.
    private Guid[] ImageIds(BaseItem item,User user)
    {
        var series=SeriesId(item);
        var ids=item is Episode?new Guid?[]{series,item.Id}:new Guid?[]{item.Id,series};
        return ids.Where(id=>id.HasValue&&id.Value!=Guid.Empty).Select(id=>id!.Value).Distinct()
            .Where(id=>id==item.Id||library.GetItemById<BaseItem>(id,user)!=null).ToArray();
    }
    public Guid[] RequestImageIds(RequestInput input,User user)
    {
        if(!IsLanguage(input))return [];
        if(input.ItemId is {} id&&library.GetItemById<BaseItem>(id,user) is {} item&&Supported(item))return ImageIds(item,user);
        if(input.SeriesId is {} sid&&library.GetItemById<BaseItem>(sid,user) is Series series)return [series.Id];
        return [];
    }
    private BaseItem Visible(Guid id,User user)=>library.GetItemById<BaseItem>(id,user) is { } item&&Supported(item)?item:throw new RequestException("Contenu vidéo introuvable ou inaccessible.",404);
    private static bool Supported(BaseItem item)=>item is Video or Series or Season;
    private static string Scope(BaseItem i)=>i is Episode?"Episode":i is Season?"Season":i is Series?"Series":i.GetType().Name=="Movie"?"Movie":"Video";
    private static string Title(BaseItem i)=>i is Episode ep?$"{ep.SeriesName} · Saison {ep.ParentIndexNumber} · Épisode {ep.IndexNumber} · {i.Name}":i is Season se?$"{se.SeriesName} · {i.Name}":i.Name;
    private static Guid? SeriesId(BaseItem i)=>i is Episode ep?ep.SeriesId:i is Season se?se.SeriesId:i is Series?i.Id:null;
    private static string? Id(BaseItem i,string provider)=>i.ProviderIds!=null&&i.ProviderIds.TryGetValue(provider,out var value)?value:null;
    public object[] Search(User user,string q)
    {
        q=(q??"").Trim();if(q.Length is <2 or >200)throw new RequestException("Saisissez au moins deux caractères.");
        if(Guid.TryParse(q,out var id)){var item=Visible(id,user);return [Summary(item,user)];}
        var items=library.GetItemsResult(new InternalItemsQuery{User=user,Recursive=true,IsVirtualItem=false,SearchTerm=q,IncludeItemTypes=[BaseItemKind.Movie,BaseItemKind.Series,BaseItemKind.Season,BaseItemKind.Episode,BaseItemKind.Video],Limit=40,EnableTotalRecordCount=false}).Items;
        return items.Where(Supported).Select(i=>Summary(i,user)).ToArray();
    }
    private object Summary(BaseItem i,User user)=>new{id=i.Id,title=Title(i),year=i.ProductionYear,scope=Scope(i),imageItemIds=ImageIds(i,user)};
    // One batch lives only for a single analysis or availability scan; never reuse stale permissions/pistes.
    public sealed class AnalysisBatch
    {
        internal readonly Dictionary<(Guid User,Guid Item),BaseItem[]> Episodes=new();
        internal readonly Dictionary<(Guid User,Guid Item),(HashSet<string> Audio,HashSet<string> Subtitle)> Tracks=new();
        internal readonly Dictionary<(Guid User,Guid Item),(int Total,Dictionary<string,int> Audio,Dictionary<string,int> Subtitle)> Counts=new();
        internal readonly Dictionary<string,string?> Codes=new(StringComparer.OrdinalIgnoreCase);
    }
    private BaseItem[] Episodes(Guid ancestor,User user,AnalysisBatch batch)
    {
        var key=(user.Id,ancestor);
        if(batch.Episodes.TryGetValue(key,out var existing))return existing;
        var q=new InternalItemsQuery{User=user,Recursive=true,IsVirtualItem=false,AncestorIds=[ancestor],IncludeItemTypes=[BaseItemKind.Episode],IncludeAlternateVersions=true,EnableTotalRecordCount=false};
        return batch.Episodes[key]=library.GetItemsResult(q).Items.OfType<Episode>().Where(e=>!e.IsVirtualItem).Cast<BaseItem>().ToArray();
    }
    private BaseItem[] Units(BaseItem item,User user,AnalysisBatch batch)
    {
        if(item is Episode ep&&ep.SeriesId!=Guid.Empty&&ep.ParentIndexNumber!=null&&ep.IndexNumber!=null)
        {
            var peers=Episodes(ep.SeriesId,user,batch).OfType<Episode>()
                .Where(e=>e.SeriesId==ep.SeriesId&&e.ParentIndexNumber==ep.ParentIndexNumber&&e.IndexNumber==ep.IndexNumber&&!e.IsVirtualItem).Cast<BaseItem>();
            return peers.Append(item).DistinctBy(e=>e.Id).ToArray();
        }
        if(item is Video)return [item];
        return Episodes(item.Id,user,batch);
    }
    // Group multiple copies of the same numbered episode; at least one source must have the language.
    private static string UnitKey(BaseItem i)=>i is Episode e&&e.ParentIndexNumber!=null&&e.IndexNumber!=null?$"{e.SeriesId}:{e.ParentIndexNumber}:{e.IndexNumber}":i.Id.ToString();
    private IEnumerable<MediaBrowser.Model.Entities.MediaStream> Streams(BaseItem item,User user)
    {
        foreach(var source in sources.GetStaticMediaSources(item,false,user))
        {
            if(Guid.TryParse(source.Id,out var id)&&id!=item.Id&&library.GetItemById<BaseItem>(id,user)==null)continue;
            foreach(var stream in source.MediaStreams??[])yield return stream;
        }
    }
    private (HashSet<string> Audio,HashSet<string> Subtitle) Tracks(BaseItem video,User user,AnalysisBatch batch)
    {
        var key=(user.Id,video.Id);
        if(batch.Tracks.TryGetValue(key,out var existing))return existing;
        var a=new HashSet<string>();var s=new HashSet<string>();
        foreach(var stream in Streams(video,user))
        {
            if(stream.Type is not (MediaBrowser.Model.Entities.MediaStreamType.Audio or MediaBrowser.Model.Entities.MediaStreamType.Subtitle))continue;
            var raw=stream.Language;
            if(string.IsNullOrWhiteSpace(raw))continue;
            if(!batch.Codes.TryGetValue(raw,out var lang))batch.Codes[raw]=lang=Normalize(raw);
            if(lang==null)continue;
            (stream.Type==MediaBrowser.Model.Entities.MediaStreamType.Audio?a:s).Add(lang);
        }
        return batch.Tracks[key]=(a,s);
    }
    private (int Total,Dictionary<string,int> Audio,Dictionary<string,int> Subtitle) Inspect(BaseItem item,User user,AnalysisBatch? batch=null)
    {
        batch??=new();
        var key=(user.Id,item.Id);
        if(batch.Counts.TryGetValue(key,out var existing))return existing;
        var audio=new Dictionary<string,int>();var sub=new Dictionary<string,int>();var groups=Units(item,user,batch).GroupBy(UnitKey).ToArray();
        foreach(var group in groups)
        {
            var a=new HashSet<string>();var s=new HashSet<string>();
            foreach(var video in group){var tracks=Tracks(video,user,batch);a.UnionWith(tracks.Audio);s.UnionWith(tracks.Subtitle);}
            foreach(var k in a)audio[k]=audio.GetValueOrDefault(k)+1;
            foreach(var k in s)sub[k]=sub.GetValueOrDefault(k)+1;
        }
        return batch.Counts[key]=(groups.Length,audio,sub);
    }
    public object Details(User user,Guid id)
    {
        var item=Visible(id,user);var counts=Inspect(item,user);
        var original=Normalize(item.GetInheritedOriginalLanguage());
        return new{item=Summary(item,user),originalLanguage=original,total=counts.Total,audio=counts.Audio,subtitle=counts.Subtitle,languages=Languages(original)};
    }
    public RequestInput Prepare(User user,Data data,RequestInput input)
    {
        if(!IsLanguage(input)||input.ItemId is not {} id||id==Guid.Empty)throw new RequestException("Choisissez un contenu existant et un type de piste.");
        var item=Visible(id,user);var lang=Normalize(input.TrackLanguage)??throw new RequestException("Langue inconnue. Sélectionnez une langue précise.");
        var original=Normalize(item.GetInheritedOriginalLanguage());
        if(lang!="fr"&&lang!="en"&&lang!=original)throw new RequestException("Seuls le français, l’anglais et la langue originale sont proposés.");
        var counts=Inspect(item,user);
        if(counts.Total==0)throw new RequestException("Aucun épisode disponible. Demandez d'abord le contenu.");
        if((input.RequestType=="audio"?counts.Audio:counts.Subtitle).GetValueOrDefault(lang)==counts.Total)throw new RequestException("La langue demandée est déjà disponible sur tous les contenus concernés.",409);
        var scope=Scope(item);var series=SeriesId(item);
        var category=data.Categories.FirstOrDefault(c=>c.Enabled&&c.Id==input.CategoryId&&c.ItemKinds.Contains(series!=null?"Series":"Movie"))
            ??data.Categories.FirstOrDefault(c=>c.Enabled&&c.ItemKinds.Contains(series!=null?"Series":"Movie"))
            ??data.Categories.FirstOrDefault(c=>c.Enabled&&c.ItemKinds.Contains(scope))
            ??data.Categories.First(c=>c.Enabled);
        var identity=series!=null?library.GetItemById<BaseItem>(series.Value,user)??item:item;
        var imdb=Id(identity,"Imdb");var tmdb=Id(identity,"Tmdb");
        var r=new RequestInput{RequestType=input.RequestType,ItemId=item.Id,Scope=scope,SeriesId=series,SeasonNumber=item is Episode e?e.ParentIndexNumber:item is Season?item.IndexNumber:null,EpisodeNumber=item is Episode?item.IndexNumber:null,TrackLanguage=lang,CategoryId=category.Id,Title=Title(item) is var title&&title.Length>250?title[..250]:title,Year=item.ProductionYear??identity.ProductionYear??0,ImdbId=Rules.IsImdb(imdb)?imdb:null,TmdbId=Rules.IsTmdb(tmdb)?tmdb:null,TmdbKind=Rules.IsTmdb(tmdb)?(series!=null?"tv":"movie"):null};
        if(!ValidShape(r))throw new RequestException("Numérotation du contenu incomplète. Choisissez un autre niveau.");
        return r;
    }
    public static bool Covers(RequestInput parent,RequestInput child)
    {
        if(!IsLanguage(parent)||parent.RequestType!=child.RequestType||parent.TrackLanguage!=child.TrackLanguage)return false;
        if(parent.ItemId==child.ItemId)return true;
        bool sameSeries=parent.SeriesId!=null&&child.SeriesId!=null&&(parent.SeriesId==child.SeriesId||SameProvider(parent,child));
        if(sameSeries)return parent.Scope=="Series"||parent.SeasonNumber==child.SeasonNumber&&(parent.Scope=="Season"||parent.Scope=="Episode"&&child.Scope=="Episode"&&parent.EpisodeNumber==child.EpisodeNumber);
        return parent.SeriesId==null&&child.SeriesId==null&&SameProvider(parent,child);
    }
    private static bool SameProvider(RequestInput a,RequestInput b)=>(a.ImdbId!=null&&a.ImdbId==b.ImdbId)||(a.TmdbId!=null&&a.TmdbId==b.TmdbId&&a.TmdbKind==b.TmdbKind);
    public bool Available(MediaRequest r,AnalysisBatch? batch=null)
    {
        var c=r.Content;if(!IsLanguage(c)||c.ItemId==null)return false;
        var user=users.GetUserById(r.OwnerId);if(user==null)return false;
        var item=library.GetItemById<BaseItem>(c.ItemId.Value,user);if(item==null||!Supported(item))return false;
        var check=Inspect(item,user,batch);return check.Total>0&&(c.RequestType=="audio"?check.Audio:check.Subtitle).GetValueOrDefault(c.TrackLanguage!)==check.Total;
    }
}
