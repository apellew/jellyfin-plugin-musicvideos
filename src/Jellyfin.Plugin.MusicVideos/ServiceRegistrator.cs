using Jellyfin.Plugin.MusicVideos.MusicBrainz;
using Jellyfin.Plugin.MusicVideos.TheAudioDb;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.MusicVideos;

/// <summary>
/// Registers the plugin's services with the server.
/// </summary>
public class ServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddHttpClient(nameof(MusicBrainzClient));
        serviceCollection.AddSingleton<MusicBrainzClient>();
        serviceCollection.AddHttpClient(nameof(TheAudioDbClient));
        serviceCollection.AddSingleton<TheAudioDbClient>();
        serviceCollection.AddSingleton<Organise.Organiser>();
    }
}
