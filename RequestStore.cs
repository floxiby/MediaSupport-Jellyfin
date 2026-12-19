using MediaBrowser.Common.Configuration;

namespace ContentRequests;
public sealed class RequestStore
{
    private readonly JsonStore<Data> storage;
    public RequestStore(IApplicationPaths paths) : this(Path.Combine(paths.DataPath,"ContentRequests","requests.json")) { }
    public RequestStore(string path) => storage=new(path,d=>d.Copy(),BackupService.ValidateRequests,d=>d.Schema);
    public Data Snapshot()=>storage.Snapshot();
    public Data VerifyPersisted()=>storage.VerifyPersisted();
    public T Change<T>(Func<Data,T> change)=>storage.Change(change);
    internal T Recover<T>(Func<Data,T> change)=>storage.Change(change,true);
    public static MediaRequest Find(Data d, Guid id) => d.Requests.FirstOrDefault(r=>r.Id==id)
        ?? throw new RequestException("Demande introuvable.",404);
    public static void CheckDuplicate(Data d, RequestInput input, Category cat, Guid? except = null)
    {
        var duplicate=d.Requests.FirstOrDefault(r=>r.Id!=except && (LanguageRequests.IsLanguage(input)?!Rules.Archived(r.Status)&&LanguageRequests.Covers(r.Content,input):!LanguageRequests.IsLanguage(r.Content)&&Rules.Same(input,cat,r.Content,Rules.GetCategory(d,r.Content.CategoryId,false))));
            if(duplicate!=null) throw new RequestException(LanguageRequests.IsLanguage(input)?"Cette langue fait déjà l’objet d’une demande. Vous pouvez la soutenir.":"Ce contenu a déjà été demandé. Consultez les demandes et les archives.",409,duplicate.Id);
    }
    public static void RequireEdit(MediaRequest r, Guid user, bool admin)
    {
        if (!admin && (r.OwnerId!=user || r.Status!="pending")) throw new RequestException("Demande non modifiable.",403);
    }
}
