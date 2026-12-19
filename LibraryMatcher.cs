using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using Jellyfin.Data.Enums;

namespace ContentRequests;
public sealed class LibraryMatcher(ILibraryManager library)
{
    public sealed class ScanBatch
    {
        internal readonly Dictionary<(string Kinds,string Field,string Value),BaseItem[]> Items=new();
    }
    public bool Exists(RequestInput input, Category category, ScanBatch? batch=null)
    {
        var kinds = category.ItemKinds.Select(k=>Enum.TryParse<BaseItemKind>(k,out var parsed)?(BaseItemKind?)parsed:null)
            .OfType<BaseItemKind>().Distinct().Order().ToArray();
        // Fail closed on invalid mappings: do not accidentally search unrestricted item types.
        if (kinds.Length == 0) throw new RequestException("Configuration de catégorie invalide.",503);
        InternalItemsQuery Query() => new()
        {
            Recursive = true,
            IsVirtualItem = false,
            IncludeItemTypes = kinds,
            EnableTotalRecordCount = false
        };
        var kindKey=string.Join(",",kinds);
        BaseItem[] Items(InternalItemsQuery query,string field,string value)
        {
            if(batch==null)return library.GetItemsResult(query).Items.ToArray();
            var key=(kindKey,field,value);
            if(!batch.Items.TryGetValue(key,out var items))batch.Items[key]=items=library.GetItemsResult(query).Items.ToArray();
            return items;
        }
        bool SameId(string key,string id)
        {
            var q = Query();
            q.HasAnyProviderId = new Dictionary<string,string> { [key] = id };
            return Items(q,key,id).Any(item => item.ProviderIds != null &&
                item.ProviderIds.TryGetValue(key,out var v) && string.Equals(id,v,StringComparison.OrdinalIgnoreCase)
                && (key!="Tmdb" || input.TmdbKind==null || (input.TmdbKind=="tv" ? item is Series : item is not Series)));
        }
        if (input.ImdbId != null && SameId("Imdb",input.ImdbId)) return true;
        if (input.TmdbId != null && SameId("Tmdb",input.TmdbId)) return true;
        var title = Rules.Normalize(input.Title);
        var byYear = Query();
        byYear.Years = [input.Year];
        return Items(byYear,"year",input.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)).Any(item =>
            item.ProductionYear==input.Year &&
            (input.TmdbKind==null || (input.TmdbKind=="tv" ? item is Series : item is not Series)) &&
            (Rules.Normalize(item.Name)==title || Rules.Normalize(item.OriginalTitle)==title) &&
            (input.ImdbId==null || item.ProviderIds==null || !item.ProviderIds.TryGetValue("Imdb",out var imdb) || string.IsNullOrEmpty(imdb) || imdb==input.ImdbId) &&
            (input.TmdbId==null || item.ProviderIds==null || !item.ProviderIds.TryGetValue("Tmdb",out var tmdb) || string.IsNullOrEmpty(tmdb) || tmdb==input.TmdbId));
    }
}
