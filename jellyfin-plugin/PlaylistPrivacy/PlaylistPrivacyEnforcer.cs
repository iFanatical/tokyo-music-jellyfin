using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PlaylistPrivacy;

/// <summary>Shared check-and-fix used by the event listener and the sweep task.</summary>
internal static class PrivacyRules
{
    public static HashSet<Guid> PrivateOwners()
    {
        var ids = new HashSet<Guid>();
        foreach (var raw in Plugin.Instance?.Configuration.PrivateOwnerIds ?? [])
        {
            if (Guid.TryParse(raw, out var id) && !id.Equals(Guid.Empty))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <summary>Makes the playlist private if its owner is listed. Returns true if it changed.</summary>
    public static async Task<bool> EnforceAsync(Playlist playlist, HashSet<Guid> owners, ILogger logger, CancellationToken cancellationToken)
    {
        if (!playlist.OpenAccess || !owners.Contains(playlist.OwnerUserId))
        {
            return false;
        }

        playlist.OpenAccess = false;
        await playlist.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Made playlist \"{Name}\" ({Id}) private; owner {Owner} is on the private list", playlist.Name, playlist.Id, playlist.OwnerUserId);
        return true;
    }
}

/// <summary>Catches playlists as they are created or switched to public.</summary>
public sealed class PlaylistPrivacyEnforcer : IHostedService
{
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<PlaylistPrivacyEnforcer> _logger;

    public PlaylistPrivacyEnforcer(ILibraryManager libraryManager, ILogger<PlaylistPrivacyEnforcer> logger)
    {
        _libraryManager = libraryManager;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnItemChanged;
        _libraryManager.ItemUpdated += OnItemChanged;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemChanged;
        _libraryManager.ItemUpdated -= OnItemChanged;
        return Task.CompletedTask;
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not Playlist playlist || !playlist.OpenAccess)
        {
            return;
        }

        var owners = PrivacyRules.PrivateOwners();
        if (!owners.Contains(playlist.OwnerUserId))
        {
            return;
        }

        // Leave the event handler before writing; the write raises ItemUpdated again,
        // which then finds the playlist private and stops.
        _ = Task.Run(async () =>
        {
            try
            {
                await PrivacyRules.EnforceAsync(playlist, owners, _logger, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not make playlist \"{Name}\" ({Id}) private", playlist.Name, playlist.Id);
            }
        });
    }
}

/// <summary>Sweeps every playlist at startup and daily, in case an event was missed.</summary>
public sealed class PlaylistPrivacySweepTask : IScheduledTask
{
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<PlaylistPrivacySweepTask> _logger;

    public PlaylistPrivacySweepTask(ILibraryManager libraryManager, ILogger<PlaylistPrivacySweepTask> logger)
    {
        _libraryManager = libraryManager;
        _logger = logger;
    }

    public string Name => "Enforce private playlists";

    public string Key => "PlaylistPrivacySweep";

    public string Description => "Turns public playlists owned by the Playlist Privacy plugin's listed users back to private.";

    public string Category => "Library";

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var owners = PrivacyRules.PrivateOwners();
        if (owners.Count == 0)
        {
            _logger.LogWarning("Playlist Privacy has no valid user IDs configured; nothing to enforce");
            progress.Report(100);
            return;
        }

        var playlists = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Playlist],
            Recursive = true,
        }).OfType<Playlist>().ToList();

        var changed = 0;
        for (var i = 0; i < playlists.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await PrivacyRules.EnforceAsync(playlists[i], owners, _logger, cancellationToken).ConfigureAwait(false))
            {
                changed++;
            }

            progress.Report(100.0 * (i + 1) / playlists.Count);
        }

        _logger.LogInformation("Playlist Privacy sweep checked {Count} playlists and made {Changed} private", playlists.Count, changed);
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger },
        new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(24).Ticks },
    ];
}

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddHostedService<PlaylistPrivacyEnforcer>();
    }
}
