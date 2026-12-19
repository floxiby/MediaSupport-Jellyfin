using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ContentRequests;

// Per-provider, process-local cache. No credentials in keys, no failed requests cached.
public sealed class MetadataCache(int capacity=256, TimeProvider? clock=null)
{
    private readonly object gate=new();
    private readonly Dictionary<string,(string Body,DateTimeOffset Expires,long Access)> entries=new();
    private readonly TimeProvider time=clock??TimeProvider.System;
    private long access,hits,misses;
    public static string Key(string credential,string route)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(credential)))+":"+route;
    public JsonDocument? Get(string key)
    {
        lock(gate)
        {
            if(entries.TryGetValue(key,out var entry)&&entry.Expires>time.GetUtcNow())
            {entries[key]=(entry.Body,entry.Expires,++access);hits++;return JsonDocument.Parse(entry.Body);}
            entries.Remove(key);misses++;return null;
        }
    }
    public void Put(string key,string body,TimeSpan ttl)
    {
        // At most 32 MiB of UTF-16 payload per provider plus bounded index overhead.
        if(body.Length>65536||capacity<=0)return;
        lock(gate)
        {
            var now=time.GetUtcNow();
            foreach(var expired in entries.Where(x=>x.Value.Expires<=now).Select(x=>x.Key).ToArray())entries.Remove(expired);
            if(!entries.ContainsKey(key)&&entries.Count>=capacity)entries.Remove(entries.MinBy(x=>x.Value.Access).Key);
            entries[key]=(body,now+ttl,++access);
        }
    }
    public object Statistics(){lock(gate)return new{entries=entries.Count(x=>x.Value.Expires>time.GetUtcNow()),hits,misses};}
    public void Clear(){lock(gate)entries.Clear();}
}
