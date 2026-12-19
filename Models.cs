using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Jellyfin.Data.Enums;

namespace ContentRequests;
public sealed class RequestException(string message, int status = 400, Guid? existingId = null, string? code = null) : Exception(message)
{
    public int Status { get; } = status;
    public Guid? ExistingId { get; } = existingId;
    public string? Code { get; } = code;
}
public sealed class Category
{
    internal Category Copy() { var c=(Category)MemberwiseClone(); c.ItemKinds=ItemKinds?.ToList()!; return c; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string TmdbMode { get; set; } = "none";
    public List<string> ItemKinds { get; set; } = [];
}
public sealed class RequestInput
{
    internal RequestInput Copy() => (RequestInput)MemberwiseClone();
    public string CategoryId { get; set; } = "";
    public string RequestType {get;set;}="content";
    public Guid? ItemId {get;set;}
    public string? Scope {get;set;}
    public Guid? SeriesId {get;set;}
    public int? SeasonNumber {get;set;}
    public int? EpisodeNumber {get;set;}
    public string? TrackLanguage {get;set;}
    public string Title { get; set; } = "";
    public int Year { get; set; }
    public string? ImdbId { get; set; }
    public string? TmdbId { get; set; }
    public string? TmdbKind { get; set; }
    public string? PosterPath { get; set; }
    public string? ImdbPosterUrl { get; set; }
}
public sealed class MediaRequest
{
    internal MediaRequest Copy() { var r=(MediaRequest)MemberwiseClone(); r.Content=Content?.Copy()!; r.Votes=Votes==null?null!:new(Votes); return r; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnerId { get; set; }
    public RequestInput Content { get; set; } = new();
    public string Status { get; set; } = "pending";
    public HashSet<Guid> Votes { get; set; } = [];
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.UtcNow;
}
public sealed class Data
{
    internal Data Copy() { var d=(Data)MemberwiseClone(); d.Categories=Categories?.Select(x=>x?.Copy()!).ToList()!; d.Requests=Requests?.Select(x=>x?.Copy()!).ToList()!; return d; }
    public int Schema { get; set; } = 1;
    public List<Category> Categories { get; set; } = Rules.DefaultCategories();
    public List<MediaRequest> Requests { get; set; } = [];
    public string TmdbToken { get; set; } = "";
    public string OmdbKey { get; set; } = "";
    public string Language { get; set; } = "fr-FR";
    public int ScanMinutes { get; set; } = 15;
    public bool AutoDetect { get; set; } = true;
}
public sealed class SettingsInput
{
    public List<Category> Categories { get; set; } = [];
    public string? TmdbToken { get; set; }
    public bool ClearTmdbToken { get; set; }
    public string? OmdbKey { get; set; }
    public bool ClearOmdbKey { get; set; }
    public string Language { get; set; } = "fr-FR";
    public int ScanMinutes { get; set; } = 15;
    public bool AutoDetect { get; set; } = true;
}
public static class Rules
{
    public static List<Category> DefaultCategories() => [
        new() { Id="film", Name="Film", TmdbMode="movie", ItemKinds=["Movie","Video"] },
        new() { Id="serie", Name="Série", TmdbMode="tv", ItemKinds=["Series"] },
        new() { Id="theatre", Name="Théâtre", TmdbMode="movie", ItemKinds=["Movie","Video"] },
        new() { Id="spectacle", Name="Spectacle", TmdbMode="movie", ItemKinds=["Movie","Video"] },
        new() { Id="livre", Name="Livre", TmdbMode="none", ItemKinds=["Book","AudioBook"] },
        new() { Id="animation", Name="Dessin animé", TmdbMode="both", ItemKinds=["Movie","Series","Video"] }
    ];
    public static readonly string[] Statuses = ["pending","accepted","refused","available"];
    public static readonly string[] Modes = ["none","movie","tv","both"];
    public static readonly string[] AllowedKinds = ["Movie","Series","Video","Book","AudioBook","Episode","Season","BoxSet","MusicAlbum","Audio","MusicVideo","Photo","Trailer","PhotoAlbum","Playlist","Recording","Program","TvProgram","LiveTvProgram"];
    public static bool Archived(string status) => status is "refused" or "available";
    public static string Normalize(string? value)
    {
        var sb = new StringBuilder();
        foreach (var c in (value ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
    public static bool IsPoster(string? path) => path != null && Regex.IsMatch(path, @"^/[A-Za-z0-9_-]{1,120}\.(jpg|jpeg|png|webp)$", RegexOptions.IgnoreCase);
    public static bool IsImdbPoster(string? url) =>
        url is { Length: > 0 and <= 1000 } && Uri.TryCreate(url,UriKind.Absolute,out var uri)
        && uri.Scheme=="https" && uri.IsDefaultPort && uri.UserInfo.Length==0
        && uri.Host is ("m.media-amazon.com" or "ia.media-imdb.com" or "images-na.ssl-images-amazon.com")
        && uri.Query.Length==0 && uri.Fragment.Length==0
        && Regex.IsMatch(uri.AbsolutePath,@"^/[A-Za-z0-9_./%+@-]+\.(jpg|jpeg|png|webp)$",RegexOptions.IgnoreCase);
    public static bool IsImdb(string? id) => id != null && Regex.IsMatch(id, "^tt[0-9]{5,12}$");
    public static bool IsTmdb(string? id) => id != null && Regex.IsMatch(id, "^[1-9][0-9]{0,9}$");
    public static bool Allows(Category cat, string kind) => (kind == "movie" || kind == "tv") && (cat.TmdbMode == "both" || cat.TmdbMode == kind);
    public static Category GetCategory(Data d, string id, bool enabled = true) =>
        d.Categories.FirstOrDefault(c => c.Id == id && (!enabled || c.Enabled)) ?? throw new RequestException("Catégorie inconnue ou désactivée.");
    public static void Validate(RequestInput input, Category cat)
    {
        input.Title = (input.Title ?? "").Trim();
        if (input.Title.Length is < 1 or > 250 || Normalize(input.Title).Length == 0) throw new RequestException("Le titre est obligatoire (250 caractères maximum).");
        if (input.Year < 1 || input.Year > DateTime.UtcNow.Year + 10) throw new RequestException("Année invalide.");
        input.ImdbId = input.ImdbId?.Trim().ToLowerInvariant();
        input.TmdbId = input.TmdbId?.Trim();
        input.TmdbKind = input.TmdbKind?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(input.ImdbId)) input.ImdbId = null;
        if (string.IsNullOrEmpty(input.TmdbId)) input.TmdbId = null;
        if (input.ImdbId != null && !IsImdb(input.ImdbId)) throw new RequestException("Identifiant IMDb invalide (tt suivi de chiffres).");
        if (input.TmdbId != null)
        {
            if (!IsTmdb(input.TmdbId)) throw new RequestException("Identifiant TMDB invalide.");
            if (cat.TmdbMode is "movie" or "tv") input.TmdbKind = cat.TmdbMode;
            if (input.TmdbKind == null || !Allows(cat,input.TmdbKind)) throw new RequestException("Sélectionnez le type TMDB : film ou série.");
        }
        else input.TmdbKind = null;
        if (!IsPoster(input.PosterPath) || input.TmdbId == null) input.PosterPath = null;
        if (!IsImdbPoster(input.ImdbPosterUrl) || input.ImdbId == null) input.ImdbPosterUrl = null;
    }
    public static bool Same(RequestInput a, Category ac, RequestInput b, Category bc)
    {
        if (a.ImdbId != null && a.ImdbId == b.ImdbId) return true;
        if (a.TmdbId != null && a.TmdbId == b.TmdbId && a.TmdbKind == b.TmdbKind) return true;
        if (a.ImdbId != null && b.ImdbId != null && a.ImdbId != b.ImdbId) return false;
        if (a.TmdbKind != null && b.TmdbKind != null && a.TmdbKind != b.TmdbKind) return false;
        if (a.TmdbId != null && b.TmdbId != null && a.TmdbKind == b.TmdbKind && a.TmdbId != b.TmdbId) return false;
        return a.Year == b.Year && Normalize(a.Title)==Normalize(b.Title)
            && (ac.Id == bc.Id || ac.ItemKinds.Intersect(bc.ItemKinds).Any());
    }
    public static void ValidateSettings(Data d, SettingsInput s)
    {
        if (s.Categories == null || s.Categories.Count is < 1 or > 100) throw new RequestException("Entre 1 et 100 catégories.");
        foreach (var c in s.Categories)
        {
            if (c == null || !Regex.IsMatch(c.Id ?? "", "^[a-z0-9_-]{1,60}$")) throw new RequestException("Identifiant de catégorie invalide.");
            c.Name = (c.Name ?? "").Trim();
            if (c.Name.Length is < 1 or > 80 || !Modes.Contains(c.TmdbMode))
                throw new RequestException("Nom ou type de recherche invalide.");
            if (c.ItemKinds == null || c.ItemKinds.Count == 0 || c.ItemKinds.Any(k => !AllowedKinds.Contains(k)))
                throw new RequestException("Choisissez au moins un type Jellyfin reconnu par catégorie.");
            c.ItemKinds = c.ItemKinds.Distinct().ToList();
        }
        if (s.Categories.Select(c=>c.Id).Distinct().Count()!=s.Categories.Count || s.Categories.Select(c=>Normalize(c.Name)).Distinct().Count()!=s.Categories.Count)
            throw new RequestException("Identifiants ou noms de catégorie en double.");
        if (!s.Categories.Any(c=>c.Enabled)) throw new RequestException("Activez au moins une catégorie.");
        if (d.Requests.Any(r=>!s.Categories.Any(c=>c.Id==r.Content.CategoryId))) throw new RequestException("Désactivez les catégories déjà utilisées au lieu de les supprimer.");
        if (!Regex.IsMatch(s.Language ?? "", "^[a-z]{2}-[A-Z]{2}$") || s.ScanMinutes is < 5 or > 1440)
            throw new RequestException("Langue ou intervalle invalide (5 à 1440 minutes).");
        if (s.TmdbToken?.Length > 4096 || (s.TmdbToken?.Any(char.IsWhiteSpace) == true)) throw new RequestException("Jeton TMDB invalide.");
        if (!string.IsNullOrEmpty(s.OmdbKey) && !Regex.IsMatch(s.OmdbKey, "^[a-zA-Z0-9_-]{1,128}$")) throw new RequestException("Clé OMDb invalide.");
    }
}
