using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace ContentRequests;
public sealed class Config : BasePluginConfiguration { }
public sealed class Plugin(IApplicationPaths paths, IXmlSerializer serializer)
    : BasePlugin<Config>(paths, serializer), IHasWebPages
{
    public const string PluginGuid = "5504e762-c80d-4c12-8afa-738f7bd4f9bd";
    public override Guid Id => new(PluginGuid);
    public override string Name => "Media Support";
    public override string Description => "Demandes de contenu et signalements pour Jellyfin.";
    public IEnumerable<PluginPageInfo> GetPages() =>
        [new() { Name = Name, EmbeddedResourcePath = "ContentRequests.config.html" }];
}
public sealed class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost applicationHost)
    {
        services.AddSingleton<RequestStore>();
        services.AddSingleton<IssueStore>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<IssueService>();
        services.AddSingleton<LibraryMatcher>();
        services.AddSingleton<LanguageRequests>();
        services.AddSingleton(_=>new TmdbClient());
        services.AddSingleton(_=>new OmdbClient());
        services.AddSingleton<MediaSearch>();
        services.AddSingleton<MaintenanceService>();
        services.AddHostedService(sp => sp.GetRequiredService<MaintenanceService>());
    }
}
