using System.Text;
using Jellyfin.Plugin.MusicVideos.Naming;
using Xunit;

namespace Jellyfin.Plugin.MusicVideos.Tests;

public class NameParserTests
{
    private const string Root = "/media/music-videos";

    private static ParsedName P(string relative, bool splitAmp = false)
        => NameParser.Parse(Root + "/" + relative, Root, new NameParserOptions { SplitAmpersand = splitAmp });

    [Fact]
    public void ArtistFolderAndTitle()
    {
        var r = P("Toto/Africa.mp4");
        Assert.Equal(new[] { "Toto" }, r.Artists);
        Assert.Equal("Africa", r.Title);
        Assert.Null(r.Year);
    }

    [Fact]
    public void TitleFolderInsideArtistFolder()
    {
        var r = P("Queen/Bohemian Rhapsody/Bohemian Rhapsody.m4v");
        Assert.Equal(new[] { "Queen" }, r.Artists);
        Assert.Equal("Bohemian Rhapsody", r.Title);
    }

    [Theory]
    [InlineData("Toto/Africa/Africa [1982].m4v", "Africa", 1982)]
    [InlineData("Toto/Africa/Africa (Live).m4v", "Africa (Live)", null)]
    [InlineData("Toto/Africa [1982]/Africa.m4v", "Africa", null)]
    [InlineData("Toto/Africa/Africa (Official Video) [1982].m4v", "Africa", 1982)]
    public void FolderPerVideo(string relative, string title, int? year)
    {
        var r = P(relative);
        Assert.Equal(new[] { "Toto" }, r.Artists);
        Assert.Equal(title, r.Title);
        Assert.Equal(year, r.Year);
    }

    [Fact]
    public void SquareBracketYear()
    {
        var r = P("Toto/Africa [1982].m4v");
        Assert.Equal("Africa", r.Title);
        Assert.Equal(1982, r.Year);
    }

    [Fact]
    public void SubfolderWithOtherNameIsTheArtist()
    {
        // Artist/Something/Title.ext, where Something isn't the title: the nearest folder is the artist.
        var r = P("Various/Queen/Bohemian Rhapsody.m4v");
        Assert.Equal(new[] { "Queen" }, r.Artists);
    }

    [Fact]
    public void FlatFileInLibraryRoot()
    {
        var r = P("Eminem feat. Rihanna - Love the Way You Lie.mkv");
        Assert.Equal(new[] { "Eminem", "Rihanna" }, r.Artists);
        Assert.Equal("Love the Way You Lie", r.Title);
    }

    [Fact]
    public void FlatFileWithoutDashHasNoArtist()
    {
        var r = P("Love the Way You Lie.mkv");
        Assert.Empty(r.Artists);
        Assert.Equal("Love the Way You Lie", r.Title);
    }

    [Fact]
    public void UnknownRootTreatsParentAsArtist()
    {
        var r = NameParser.Parse("/x/Simon & Garfunkel/The Boxer.mp4", null);
        Assert.Equal(new[] { "Simon & Garfunkel" }, r.Artists);
    }

    [Fact]
    public void LibraryRootWithTrailingSlash()
    {
        var r = NameParser.Parse(Root + "/Queen - Radio Ga Ga.mp4", Root + "/");
        Assert.Equal(new[] { "Queen" }, r.Artists);
        Assert.Equal("Radio Ga Ga", r.Title);
    }

    [Theory]
    [InlineData("Toto - Africa", "Toto", "Africa")]
    [InlineData("Simon - The Boxer", "Simon & Garfunkel", "The Boxer")]
    [InlineData("Simon & Garfunkel - The Boxer", "Simon & Garfunkel", "The Boxer")]
    [InlineData("TOTO - Africa", "Toto", "Africa")]
    [InlineData("Someone Else - Song", "Toto", "Someone Else - Song")]
    [InlineData("Toto - ", "Toto", "Toto")]
    public void DropsLeadingArtistThatRepeatsTheFolder(string file, string folder, string title)
    {
        var r = P(folder + "/" + file + ".m4v");
        Assert.Equal(title, r.Title);
    }

    [Theory]
    [InlineData("Song (Official Video)", "Song")]
    [InlineData("Song (Official Music Video)", "Song")]
    [InlineData("Song [HD]", "Song")]
    [InlineData("Song (Official Video) [4K]", "Song")]
    [InlineData("Song (Lyric Video)", "Song")]
    [InlineData("Waterloo - Eurovision1974", "Waterloo")]
    [InlineData("Song - Eurovision 2012", "Song")]
    [InlineData("Song '06", "Song '06")]
    [InlineData("Song (Live)", "Song (Live)")]
    [InlineData("Song (US Version)", "Song (US Version)")]
    [InlineData("Song (Original Mix)", "Song (Original Mix)")]
    [InlineData("Song (From \"Some Film\")", "Song (From \"Some Film\")")]
    [InlineData("Under_Score_Title", "Under Score Title")]
    [InlineData("(Official Video)", "(Official Video)")]
    public void CleansTitles(string file, string expected)
    {
        Assert.Equal(expected, P("Artist/" + file + ".mp4").Title);
    }

    [Theory]
    [InlineData("Waterloo - Eurovision1974", "Waterloo", "Eurovision 1974")]
    [InlineData("Song - Eurovision 2012", "Song", "Eurovision 2012")]
    [InlineData("Song (Eurovision 2012) [1999]", "Song", "Eurovision 2012")]
    [InlineData("Song - Melodifestivalen2023 (Official Video)", "Song", "Melodifestivalen 2023")]
    public void EventsBecomeTags(string file, string title, string tag)
    {
        var r = P("Artist/" + file + ".mp4");
        Assert.Equal(title, r.Title);
        Assert.Equal(new[] { tag }, r.Tags);
    }

    [Theory]
    [InlineData("Toto/Africa [mbid-00000000-0000-4000-8000-000000000abc].m4v")]
    [InlineData("Toto/Africa/Africa [1982] [mbid-00000000-0000-4000-8000-000000000ABC].m4v")]
    [InlineData("Toto/Africa [mbid-00000000-0000-4000-8000-000000000abc]/Africa.m4v")]
    public void MusicBrainzIdInTheName(string relative)
    {
        var r = P(relative);
        Assert.Equal("00000000-0000-4000-8000-000000000abc", r.RecordingMbid);
        Assert.Equal("Africa", r.Title);
        Assert.Equal(new[] { "Toto" }, r.Artists);
    }

    [Fact]
    public void NoIdNoTags()
    {
        var r = P("Toto/Africa.m4v");
        Assert.Null(r.RecordingMbid);
        Assert.Empty(r.Tags);
    }

    [Theory]
    [InlineData("Song (1985)", "Song", 1985)]
    [InlineData("Song (Official Video) (1995)", "Song", 1995)]
    [InlineData("Song (1995) (Official Video)", "Song", 1995)]
    [InlineData("1999", "1999", null)]
    [InlineData("Song (1885)", "Song (1885)", null)]
    public void TakesTheYear(string file, string title, int? year)
    {
        var r = P("Artist/" + file + ".mp4");
        Assert.Equal(title, r.Title);
        Assert.Equal(year, r.Year);
    }

    [Theory]
    [InlineData("WalkingOnAir", "Walking On Air")]
    [InlineData("ABBA", "ABBA")]
    [InlineData("TiK ToK", "TiK ToK")]
    [InlineData("McFly", "McFly")]
    [InlineData("TikTok", "TikTok")]
    public void SplitsRunTogetherTitles(string file, string expected)
    {
        Assert.Equal(expected, P("Artist/" + file + ".mp4").Title);
    }

    [Fact]
    public void CamelCaseSplitCanBeTurnedOff()
    {
        var r = NameParser.Parse(Root + "/A/WalkingOnAir.mp4", Root, new NameParserOptions { SplitCamelCase = false });
        Assert.Equal("WalkingOnAir", r.Title);
    }

    [Theory]
    [InlineData("Queen, David Bowie", new[] { "Queen", "David Bowie" })]
    [InlineData("Artist One Vs. Artist Two", new[] { "Artist One", "Artist Two" })]
    [InlineData("Eminem Feat. Rihanna", new[] { "Eminem", "Rihanna" })]
    [InlineData("Eminem ft. Rihanna", new[] { "Eminem", "Rihanna" })]
    [InlineData("A Feat. B & C", new[] { "A", "B", "C" })]
    [InlineData("A Feat. B, C and D", new[] { "A", "B", "C", "D" })]
    [InlineData("Simon & Garfunkel", new[] { "Simon & Garfunkel" })]
    [InlineData("Sonny & Cher", new[] { "Sonny & Cher" })]
    [InlineData("Peter And Gordon", new[] { "Peter And Gordon" })]
    [InlineData("Earth, Wind & Fire", new[] { "Earth, Wind & Fire" })]
    [InlineData("Crosby, Stills, Nash & Young", new[] { "Crosby, Stills, Nash & Young" })]
    [InlineData("Artist One x Artist Two", new[] { "Artist One", "Artist Two" })]
    [InlineData("Lil Nas X", new[] { "Lil Nas X" })]
    [InlineData("A Vs. B Feat. C", new[] { "A", "B", "C" })]
    public void SplitsCollaborations(string folder, string[] expected)
    {
        Assert.Equal(expected, NameParser.SplitArtists(folder, false));
    }

    [Theory]
    [InlineData("Simon & Garfunkel", new[] { "Simon", "Garfunkel" })]
    [InlineData("Artist One & Artist Two", new[] { "Artist One", "Artist Two" })]
    [InlineData("Earth, Wind & Fire", new[] { "Earth", "Wind", "Fire" })]
    public void SplitsAmpersandWhenAsked(string folder, string[] expected)
    {
        Assert.Equal(expected, NameParser.SplitArtists(folder, true));
    }

    [Fact]
    public void FeaturedArtistInTitleMovesToArtists()
    {
        var r = P("Eminem/Love the Way You Lie (feat. Rihanna).mp4");
        Assert.Equal("Love the Way You Lie", r.Title);
        Assert.Equal(new[] { "Eminem", "Rihanna" }, r.Artists);

        r = P("Main Artist/Song ft. A & B (Official Video).mp4");
        Assert.Equal("Song", r.Title);
        Assert.Equal(new[] { "Main Artist", "A", "B" }, r.Artists);
    }

    [Fact]
    public void DecomposedUnicodeFoldersAreComposed()
    {
        var nfd = "Sigur Rós".Normalize(NormalizationForm.FormD);
        var r = P(nfd + "/" + nfd + " - Example Song.m4v");
        Assert.Equal(new[] { "Sigur Rós" }, r.Artists);
        Assert.Equal("Example Song", r.Title);
        Assert.True(r.Artists[0].IsNormalized(NormalizationForm.FormC));
    }

    [Fact]
    public void TitleFolderMatchIgnoresAccentsAndCase()
    {
        var r = P("Sigur Ros/Example Song/example sóng.mkv");
        Assert.Equal(new[] { "Sigur Ros" }, r.Artists);
        Assert.Equal("example sóng", r.Title);
    }

    [Theory]
    [InlineData("Simon & Garfunkel", "simon and garfunkel")]
    [InlineData("Sigur Rós", "sigur ros")]
    [InlineData("Guns N' Roses", "guns n roses")]
    [InlineData("Jay-Z", "jay z")]
    [InlineData("Jay\u2010Z", "jay z")]
    public void Normalises(string input, string expected)
    {
        Assert.Equal(expected, NameParser.Normalise(input));
    }
}
