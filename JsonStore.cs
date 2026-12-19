using System.Security.Cryptography;
using System.Text.Json;

namespace ContentRequests;

// All stores use the same lock so backup/restore sees a consistent snapshot.
internal sealed class JsonStore<T> where T : class, new()
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string file;
    private readonly Func<T,T> copy;
    private readonly Action<T> validate;
    private T data;
    private byte[]? digest;

    internal JsonStore(string path, Func<T,T> copy, Action<T> validate, Func<T,int> schema)
    {
        file = Path.GetFullPath(path);
        this.copy = copy;
        this.validate = validate;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (File.Exists(file))
        {
            var bytes = File.ReadAllBytes(file);
            data = JsonSerializer.Deserialize<T>(bytes, Json) ?? throw new InvalidDataException("Données Media Support invalides.");
            digest = SHA256.HashData(bytes);
        }
        else data = new();
        if (schema(data) != 1) throw new InvalidDataException("Schéma Media Support non pris en charge.");
    }

    private void Verify()
    {
        if (!File.Exists(file))
        {
            if (digest != null) throw new InvalidDataException("Fichier Media Support absent.");
            return;
        }
        using var stream = File.OpenRead(file);
        if (digest == null || !SHA256.HashData(stream).AsSpan().SequenceEqual(digest))
            throw new InvalidDataException("Fichier Media Support modifié depuis son chargement.");
    }

    internal T Snapshot() { lock (StorageCoordinator.Gate) return copy(data); }
    internal T VerifyPersisted()
    {
        lock (StorageCoordinator.Gate) { Verify(); return copy(data); }
    }

    internal TResult Change<TResult>(Func<T,TResult> change, bool recovery = false)
    {
        lock (StorageCoordinator.Gate)
        {
            bool damaged = false;
            try { Verify(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                if (!recovery) throw new RequestException("Intégrité des données compromise. Vérifiez les sauvegardes avant de restaurer.",409);
                damaged = true;
            }
            var next = copy(data);
            if (!recovery)
            {
                try { validate(copy(next)); }
                catch (RequestException) { throw new RequestException("Données incohérentes. Vérifiez les sauvegardes avant de restaurer.",409); }
            }
            var result = change(next);
            // Do not let caller-owned mutable objects become part of the stored state.
            next = copy(next);
            validate(copy(next));
            var temp = file + ".tmp";
            try
            {
                byte[] nextDigest;
                using (var stream = new FileStream(temp,FileMode.Create,FileAccess.ReadWrite,FileShare.None))
                {
                    JsonSerializer.Serialize(stream,next,Json);
                    stream.Flush(true);
                    stream.Position = 0;
                    nextDigest = SHA256.HashData(stream);
                }
                if (File.Exists(file))
                    File.Replace(temp,file,damaged ? file+".damaged-"+Guid.NewGuid().ToString("N") : file+".bak",true);
                else File.Move(temp,file);
                data = next;
                digest = nextDigest;
                return result;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
