using System.Text.Json;

namespace ContentRequests;

// OMDb is an independent metadata provider which supports IMDb identifiers.
public sealed class OmdbClient : IDisposable
{
    private readonly HttpClient http;
    private readonly SemaphoreSlim slots=new(4);
    private readonly MetadataCache cache=new();
    public object CacheStatistics()=>cache.Statistics();
    public void ClearCache()=>cache.Clear();
    public OmdbClient():this(new HttpClient(new HttpClientHandler { AllowAutoRedirect=false })) {}
    public OmdbClient(HttpClient client)
    {
        http=client;http.BaseAddress=new Uri("https://www.omdbapi.com/");http.Timeout=TimeSpan.FromSeconds(10);
    }
    public void Dispose(){http.Dispose();slots.Dispose();}
    private static string? S(JsonElement e,string key) =>
        e.ValueKind==JsonValueKind.Object && e.TryGetProperty(key,out var p) && p.ValueKind==JsonValueKind.String ? p.GetString():null;
    private async Task<JsonDocument?> Get(Data d,string route,CancellationToken ct,bool bypassCache)
    {
        if(string.IsNullOrWhiteSpace(d.OmdbKey)) throw new RequestException("La recherche IMDb (OMDb) n'est pas configurée.",503);
        var key=MetadataCache.Key(d.OmdbKey,route);
        if(!bypassCache&&cache.Get(key) is {} cached)return cached;
        if(!await slots.WaitAsync(TimeSpan.FromSeconds(2),ct)) throw new RequestException("Recherche occupée. Réessayez.",429);
        try
        {
            using var res=await http.GetAsync("?apikey="+Uri.EscapeDataString(d.OmdbKey)+"&r=json&"+route,ct);
            if(!res.IsSuccessStatusCode) throw new RequestException("OMDb indisponible ou clé API invalide.",502);
            var body=await res.Content.ReadAsStringAsync(ct);
            var doc=JsonDocument.Parse(body);
            if(S(doc.RootElement,"Response")=="True"){cache.Put(key,body,TimeSpan.FromMinutes(10));return doc;}
            var error=S(doc.RootElement,"Error")??"";
            doc.Dispose();
            if(error.Contains("not found",StringComparison.OrdinalIgnoreCase) || error.Contains("Incorrect IMDb ID",StringComparison.OrdinalIgnoreCase)) return null;
            throw new RequestException("OMDb n'a pas pu répondre (clé, quota, recherche trop large ou service indisponible).",502);
        }
        catch(HttpRequestException){throw new RequestException("OMDb inaccessible.",502);}
        catch(TaskCanceledException) when(!ct.IsCancellationRequested){throw new RequestException("OMDb ne répond pas.",504);}
        catch(JsonException){throw new RequestException("Réponse OMDb invalide.",502);}
        finally{slots.Release();}
    }
    private static SearchHit? Hit(JsonElement e,Category cat,string? kind)
    {
        var mediaKind=S(e,"Type") switch {"movie"=>"movie","series"=>"tv",_=>null};
        var id=S(e,"imdbID");var title=S(e,"Title");var date=S(e,"Year");
        if(mediaKind==null || !Rules.Allows(cat,mediaKind) || (kind!=null&&kind!=mediaKind) || !Rules.IsImdb(id) || string.IsNullOrWhiteSpace(title))return null;
        int year=date?.Length>=4 && int.TryParse(date[..4],out var y)?y:0;
        var poster=S(e,"Poster");
        return new(title,year,null,mediaKind,id,null,"imdb",Rules.IsImdbPoster(poster)?poster:null);
    }
    public async Task<List<SearchHit>> Search(Data d,Category cat,string term,string? kind,CancellationToken ct,bool bypassCache=false)
    {
        var results=new List<SearchHit>();
        if(Rules.IsImdb(term.ToLowerInvariant()))
        {
            using var doc=await Get(d,"i="+term.ToLowerInvariant(),ct,bypassCache);
            if(doc!=null && Hit(doc.RootElement,cat,kind) is {} h)results.Add(h);
        }
        else
        {
            // Search both types if configured, but never include incompatible results.
            foreach(var k in new[]{"movie","tv"}.Where(k=>Rules.Allows(cat,k)&&(kind==null||kind==k)))
            {
                using var doc=await Get(d,"s="+Uri.EscapeDataString(term)+"&type="+(k=="tv"?"series":"movie")+"&page=1",ct,bypassCache);
                if(doc!=null && doc.RootElement.TryGetProperty("Search",out var arr) && arr.ValueKind==JsonValueKind.Array)
                    foreach(var e in arr.EnumerateArray())if(Hit(e,cat,k) is {} h)results.Add(h);
            }
        }
        return results.DistinctBy(r=>r.ImdbId).Take(40).ToList();
    }
}

public sealed class MediaSearch(TmdbClient tmdb,OmdbClient imdb)
{
    public async Task<List<SearchHit>> Search(Data d,Category cat,string term,string? kind,string? source,CancellationToken ct)
    {
        source=string.IsNullOrEmpty(source)?"auto":source;
        term=(term??"").Trim();kind=string.IsNullOrEmpty(kind)?null:kind;
        if(term.Length is <1 or >200)throw new RequestException("Recherche invalide.");
        if(source is not ("auto" or "imdb" or "tmdb"))throw new RequestException("Source de recherche invalide.");
        if(cat.TmdbMode=="none")throw new RequestException("Cette catégorie utilise la saisie manuelle.");
        if(kind!=null && !Rules.Allows(cat,kind))throw new RequestException("Type de contenu invalide.");
        // A numeric query is also a possible title; IMDb is always queried, TMDB handles its numeric ID.
        if(source=="tmdb")return await tmdb.Search(d,cat,term,kind,ct);
        if(source=="imdb")return await imdb.Search(d,cat,term,kind,ct);
        var tasks=new List<Task<(List<SearchHit> Hits,RequestException? Error)>>();
        async Task<(List<SearchHit>,RequestException?)> Try(Func<Task<List<SearchHit>>> f)
        {
            try{return(await f(),null);}
            catch(RequestException ex) when(ex.Status>=429){return([],ex);}
        }
        if(!string.IsNullOrWhiteSpace(d.OmdbKey))tasks.Add(Try(()=>imdb.Search(d,cat,term,kind,ct)));
        if(!string.IsNullOrWhiteSpace(d.TmdbToken))tasks.Add(Try(()=>tmdb.Search(d,cat,term,kind,ct)));
        if(tasks.Count==0)throw new RequestException("La recherche n'est pas disponible. Vous pouvez saisir la demande manuellement.",503);
        var results=await Task.WhenAll(tasks);
        if(results.All(r=>r.Error!=null))throw new RequestException("La recherche est momentanément indisponible.",502);
        var all=results.SelectMany(r=>r.Hits).ToList();
        // TMDB search results do not carry IMDb IDs; fetch details only for plausible overlaps.
        // Match by provider ID, then original/localised title + year + kind (when no conflicting IDs).
        var omdbHits=all.Where(r=>r.Source=="imdb").ToList();
        var candidates=all.Where(r=>r.Source=="tmdb"&&r.ImdbId==null&&r.TmdbId!=null&&omdbHits.Any(i=>i.TmdbKind==r.TmdbKind&&(i.Year==0||r.Year==0||Math.Abs(i.Year-r.Year)<=1||Rules.Normalize(i.Title)==Rules.Normalize(r.Title)))).ToArray();
        // Bounded sequential batches; the API client itself caps concurrency.
        using var enrichment=CancellationTokenSource.CreateLinkedTokenSource(ct);
        enrichment.CancelAfter(TimeSpan.FromSeconds(8));
        foreach(var batch in candidates.Chunk(4))
        {
            if(enrichment.IsCancellationRequested)break;
            await Task.WhenAll(batch.Select(async hit=>{
                try{
                    var detail=await tmdb.Detail(d,hit.TmdbKind,hit.TmdbId!,enrichment.Token);
                    if(detail?.ImdbId!=null)lock(all){var i=all.IndexOf(hit);if(i>=0)all[i]=hit with {ImdbId=detail.ImdbId};}
                }catch(RequestException){ /* keep the original result, without inventing an ID */ }
                catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
            }));
        }
        ct.ThrowIfCancellationRequested();
        return Merge(all);
    }
    public static List<SearchHit> Merge(IEnumerable<SearchHit> hits)
    {
        var list=hits.ToList();
        var merged=new List<SearchHit>();
        SearchHit Combine(SearchHit a,SearchHit b)
        {
            var preferred=b.Source=="tmdb"?b:a;
            return preferred with {ImdbId=a.ImdbId??b.ImdbId,TmdbId=a.TmdbId??b.TmdbId,
                PosterPath=a.PosterPath??b.PosterPath,ImdbPosterUrl=a.ImdbPosterUrl??b.ImdbPosterUrl,Source=a.Source==b.Source?a.Source:"both"};
        }
        // First pass: authoritative IDs. Never merge across incompatible IMDb or TMDB IDs.
        foreach(var h in list)
        {
            int index=merged.FindIndex(r=>SameIds(r,h));
            if(index>=0)merged[index]=Combine(merged[index],h);else merged.Add(h);
        }
        // Second pass: title/known year/type, only for a unique one-to-one cross-source match.
        var groups=merged.Where(x=>x.Year>0).GroupBy(x=>(x.TmdbKind,x.Year,Rules.Normalize(x.Title))).ToList();
        foreach(var group in groups)
        {
            var g=group.ToList();
            if(g.Count!=2||g[0].Source==g[1].Source||g.Any(r=>r.Source=="both")||Conflicts(g[0],g[1]))continue;
            int index=merged.IndexOf(g[0]);merged[index]=Combine(g[0],g[1]);merged.Remove(g[1]);
        }
        return merged;
    }
    private static bool Conflicts(SearchHit a,SearchHit b) =>
        a.TmdbKind!=b.TmdbKind||(a.ImdbId!=null&&b.ImdbId!=null&&a.ImdbId!=b.ImdbId)||
        (a.TmdbId!=null&&b.TmdbId!=null&&a.TmdbId!=b.TmdbId);
    private static bool SameIds(SearchHit a,SearchHit b) => !Conflicts(a,b)&&
        ((a.ImdbId!=null&&a.ImdbId==b.ImdbId)||(a.TmdbId!=null&&a.TmdbId==b.TmdbId));
}
