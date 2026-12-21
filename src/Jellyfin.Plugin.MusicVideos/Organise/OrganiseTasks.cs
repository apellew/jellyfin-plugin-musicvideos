using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.MusicVideos.Organise;

/// <summary>
/// "Organise music videos": renames videos to <c>Artist/Title/Title [year].ext</c>. Run by hand
/// only. A dry run, the default, just writes the plan shown on the plugin's settings page.
/// </summary>
public class OrganiseTask : IScheduledTask
{
    private readonly Organiser _organiser;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrganiseTask"/> class.
    /// </summary>
    /// <param name="organiser">The organiser.</param>
    public OrganiseTask(Organiser organiser) => _organiser = organiser;

    /// <inheritdoc />
    public string Name => "Organise music videos";

    /// <inheritdoc />
    public string Key => "MusicVideoMetadataOrganise";

    /// <inheritdoc />
    public string Description => "Renames music videos to Artist/Title/Title [year], with their .nfo, artwork and subtitles. "
        + "With \"Dry run\" ticked in the plugin's settings it only lists what it would do.";

    /// <inheritdoc />
    public string Category => Plugin.PluginName;

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) => _organiser.OrganiseAsync(progress, cancellationToken);

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => Array.Empty<TaskTriggerInfo>();
}

/// <summary>"Undo the last music video organise": moves everything back.</summary>
public class OrganiseUndoTask : IScheduledTask
{
    private readonly Organiser _organiser;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrganiseUndoTask"/> class.
    /// </summary>
    /// <param name="organiser">The organiser.</param>
    public OrganiseUndoTask(Organiser organiser) => _organiser = organiser;

    /// <inheritdoc />
    public string Name => "Undo the last music video organise";

    /// <inheritdoc />
    public string Key => "MusicVideoMetadataOrganiseUndo";

    /// <inheritdoc />
    public string Description => "Moves the videos the last \"Organise music videos\" run renamed back where they were.";

    /// <inheritdoc />
    public string Category => Plugin.PluginName;

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) => _organiser.UndoAsync(progress, cancellationToken);

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => Array.Empty<TaskTriggerInfo>();
}
