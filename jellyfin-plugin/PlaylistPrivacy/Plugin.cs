using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.PlaylistPrivacy;

/// <summary>Keeps every playlist owned by the configured users private.</summary>
public class Plugin : BasePlugin<PluginConfiguration>
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Playlist Privacy";

    public override Guid Id => Guid.Parse("a180492d-951c-424b-b8f5-546965c21dbf");

    public override string Description =>
        "Turns public playlists owned by the listed users back to private.";
}

/// <summary>
/// Stored as plugins/configurations/Jellyfin.Plugin.PlaylistPrivacy.xml on the server.
/// Restart Jellyfin after editing it by hand.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Jellyfin user IDs whose playlists must stay private.</summary>
    public string[] PrivateOwnerIds { get; set; } = [];
}
