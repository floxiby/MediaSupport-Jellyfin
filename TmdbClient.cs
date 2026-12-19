using System.Net.Http.Headers;
using System.Text.Json;

namespace ContentRequests;
public sealed record SearchHit(string Title,int Year,string? TmdbId,string TmdbKind,string? ImdbId,string? PosterPath,string Source="tmdb",string? ImdbPosterUrl=null);
public sealed class TmdbClient : IDisposable
{
    private readonly HttpClient http;
    public TmdbClient():this(new HttpClient()) {}
    public TmdbClient(HttpClient client) { http=client;http.BaseAddress=new Uri("https://api.themoviedb.org/3/");http.Timeout=TimeSpan.FromSeconds(10); }
    private readonly SemaphoreSlim slots = new(4);
    private readonly MetadataCache cache=new();
    public object CacheStatistics()=>cache.Statistics();
    public void ClearCache()=>cache.Clear();
    public void Dispose() { http.Dispose(); slots.Dispose(); }
    private async Task<JsonDocument> Get(Data d,string route,CancellationToken ct,bool bypassCache)
    {
        if (string.IsNullOrWhiteSpace(d.TmdbToken)) throw new RequestException("La recherche TMDB n'est pas configurée. Utilisez la saisie manuelle.",503);
        var key=MetadataCache.Key(d.TmdbToken,route);
        if(!bypassCache&&cache.Get(key) is {} cached)return cached;
        if (!await slots.WaitAsync(TimeSpan.FromSeconds(2),ct)) throw new RequestException("Recherche occupée. Réessayez.",429);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, route);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer",d.TmdbToken);
            using var res = await http.SendAsync(req,ct);
            if (!res.IsSuccessStatusCode) throw new RequestException(res.StatusCode==System.Net.HttpStatusCode.NotFound ? "Contenu TMDB introuvable." : "TMDB indisponible ou jeton invalide.",res.StatusCode==System.Net.HttpStatusCode.NotFound?404:502);
            var body=await res.Content.ReadAsStringAsync(ct);
            var doc=JsonDocument.Parse(body);
            // HTTP success alone does not guarantee a valid metadata response.
            if(doc.RootElement.ValueKind==JsonValueKind.Object&&(!doc.RootElement.TryGetProperty("success",out var success)||success.ValueKind!=JsonValueKind.False))cache.Put(key,body,TimeSpan.FromMinutes(10));
            return doc;
        }
        catch (HttpRequestException) { throw new RequestException("TMDB inaccessible.",502); }
        catch (TaskCanceledException) when(!ct.IsCancellationRequested) { throw new RequestException("TMDB ne répond pas.",504); }
        catch (JsonException) { throw new RequestException("Réponse TMDB invalide.",502); }
        finally { slots.Release(); }
    }
    private static string? S(JsonElement e,string key) =>
        e.TryGetProperty(key,out var p) && p.ValueKind==JsonValueKind.String ? p.GetString() : null;
    private static SearchHit? Hit(JsonElement e,string kind,string? knownImdb=null)
    {
        if (!e.TryGetProperty("id",out var id) || !id.TryGetInt64(out var number) || number<1) return null;
        if (e.TryGetProperty("adult",out var adult) && adult.ValueKind==JsonValueKind.True) return null;
        string? title = S(e,kind=="movie"?"title":"name"), date = S(e,kind=="movie"?"release_date":"first_air_date");
        if (string.IsNullOrWhiteSpace(title)) return null;
        int year = date?.Length>=4 && int.TryParse(date[..4],out var y) ? y : 0;
        var imdb = knownImdb ?? S(e,"imdb_id");
        if (imdb==null && e.TryGetProperty("external_ids",out var ext) && ext.ValueKind==JsonValueKind.Object) imdb=S(ext,"imdb_id");
        var poster=S(e,"poster_path");
        return new(title,year,number.ToString(System.Globalization.CultureInfo.InvariantCulture),kind,Rules.IsImdb(imdb)?imdb:null,Rules.IsPoster(poster)?poster:null);
    }
    public async Task<List<SearchHit>> Search(Data d,Category category,string term,string? kind,CancellationToken ct,bool bypassCache=false)
    {
        if (category.TmdbMode=="none") throw new RequestException("Cette catégorie utilise la saisie manuelle.");
        term=(term??"").Trim();
        if (term.Length is < 1 or > 200) throw new RequestException("Recherche invalide.");
        var kinds = new[]{"movie","tv"}.Where(k=>Rules.Allows(category,k) && (string.IsNullOrEmpty(kind)||k==kind)).ToList();
        if(kinds.Count==0) throw new RequestException("Type TMDB invalide.");
        var lang=Uri.EscapeDataString(d.Language);
        var results=new List<SearchHit>();
        if (Rules.IsImdb(term.ToLowerInvariant()))
        {
            using var doc=await Get(d,"find/"+term.ToLowerInvariant()+"?external_source=imdb_id&language="+lang,ct,bypassCache);
            foreach(var k in kinds)
                if(doc.RootElement.TryGetProperty(k=="movie"?"movie_results":"tv_results",out var arr) && arr.ValueKind==JsonValueKind.Array)
                    foreach(var e in arr.EnumerateArray()) if(Hit(e,k,term.ToLowerInvariant()) is {} h) results.Add(h);
        }
        else if(Rules.IsTmdb(term))
        {
            foreach(var k in kinds)
            {
                try { if(await Detail(d,k,term,ct,bypassCache) is {} h) results.Add(h); }
                catch(RequestException ex) when(ex.Status==404) { }
            }
        }
        else
        {
            foreach(var k in kinds)
            {
                using var doc=await Get(d,"search/"+k+"?query="+Uri.EscapeDataString(term)+"&language="+lang+"&include_adult=false&page=1",ct,bypassCache);
                if(doc.RootElement.TryGetProperty("results",out var arr) && arr.ValueKind==JsonValueKind.Array)
                    foreach(var e in arr.EnumerateArray()) if(Hit(e,k) is {} h) results.Add(h);
            }
        }
        return results.Take(40).ToList();
    }
    public async Task<SearchHit?> Detail(Data d,string kind,string id,CancellationToken ct,bool bypassCache=false)
    {
        if (kind is not ("movie" or "tv") || !Rules.IsTmdb(id)) throw new RequestException("Identifiant TMDB invalide.");
        using var doc=await Get(d,kind+"/"+id+"?language="+Uri.EscapeDataString(d.Language)+"&append_to_response=external_ids",ct,bypassCache);
        return Hit(doc.RootElement,kind);
    }
    public async Task Enrich(Data d,Category cat,RequestInput input,CancellationToken ct)
    {
        if (d.TmdbToken.Length==0 || cat.TmdbMode=="none") return;
        try
        {
            SearchHit? result = null;
            if(input.TmdbId!=null && input.TmdbKind!=null) result=await Detail(d,input.TmdbKind,input.TmdbId,ct);
            else if(input.ImdbId!=null)
            {
                var h=await Search(d,cat,input.ImdbId,null,ct);
                if(h.Count==1) result=h[0];
            }
            if(result!=null)
            {
                if(input.ImdbId!=null && result.ImdbId!=null && input.ImdbId!=result.ImdbId) throw new RequestException("Les identifiants IMDb et TMDB ne correspondent pas.");
                input.ImdbId ??= result.ImdbId;
                input.TmdbId ??= result.TmdbId;
                input.TmdbKind ??= result.TmdbKind;
                input.PosterPath = result.PosterPath;
            }
        }
        catch(RequestException ex) when(ex.Status!=400) { /* Manual entry must remain possible when metadata is unavailable. */ }
    }
}
