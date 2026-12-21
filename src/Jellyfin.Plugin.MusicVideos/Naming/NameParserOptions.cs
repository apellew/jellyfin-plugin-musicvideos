namespace Jellyfin.Plugin.MusicVideos.Naming;

/// <summary>
/// Options for <see cref="NameParser"/>.
/// </summary>
public sealed class NameParserOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether <c>&amp;</c> and <c>and</c> split the main artist.
    /// Off by default, because <c>Simon &amp; Garfunkel</c> is one act.
    /// </summary>
    public bool SplitAmpersand { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether run-together titles such as <c>WalkingOnAir</c>
    /// are split into words.
    /// </summary>
    public bool SplitCamelCase { get; set; } = true;
}
