using System.IO;
using System.Linq;
using Jellyfin.Plugin.MusicVideos.MusicBrainz;
using Xunit;

namespace Jellyfin.Plugin.MusicVideos.Tests;

public class RecordingMatcherTests
{
    private const int Threshold = 85;

    private static MbRecording[] Search(string name)
        => MbJson.ParseSearch(File.ReadAllText(Path.Combine("Fixtures", "musicbrainz", "search-" + name + ".json"))).ToArray();

    private static MatchResult? M(string fixture, string title, params string[] artists)
        => RecordingMatcher.Match(new MatchQuery(artists, title), Search(fixture), Threshold);

    [Theory]
    [InlineData("africa", "Africa", 1982, "Toto")]
    [InlineData("under-pressure", "Under Pressure", 1981, "Queen", "David Bowie")]
    [InlineData("mrs-robinson", "Mrs. Robinson", 1968, "Simon & Garfunkel")]
    [InlineData("love-the-way-you-lie", "Love the Way You Lie", 2010, "Eminem", "Rihanna")]
    [InlineData("waterloo", "Waterloo", 1974, "ABBA")]
    public void FindsTheSongAndItsFirstYear(string fixture, string title, int year, params string[] artists)
    {
        var m = M(fixture, title, artists);
        Assert.NotNull(m);
        Assert.Equal(year, m!.Year);
        Assert.False(m.Best.IsVideo);
        Assert.DoesNotContain("live", m.Best.Disambiguation, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnEarlierSearchFindsTheOriginal()
    {
        // 239 recordings: the 1975 original isn't on the first page of 100.
        var first = Search("bohemian-rhapsody");
        Assert.True(RecordingMatcher.Match(new MatchQuery(new[] { "Queen" }, "Bohemian Rhapsody"), first, Threshold)!.Year > 1975);

        var both = first.Concat(Search("bohemian-rhapsody-to-1980")).ToArray();
        var m = RecordingMatcher.Match(new MatchQuery(new[] { "Queen" }, "Bohemian Rhapsody"), both, Threshold);
        Assert.Equal(1975, m!.Year);
        Assert.DoesNotContain("live", m.Best.Disambiguation, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HyphenVariantsMatch()
    {
        Assert.Equal(1.0, RecordingMatcher.ArtistScore(new[] { "Toto" }, Search("africa")[0]));
        Assert.Equal(NameParser("jay z"), NameParser("Jay\u2010Z"));
    }

    private static string NameParser(string s) => Naming.NameParser.Normalise(s);

    [Fact]
    public void NoMatchFillsNothing()
    {
        Assert.Null(M("nomatch", "Nothing Here At All", "Zzqx Nonexistent"));
    }

    [Fact]
    public void AllOurArtistsMustBeCredited()
    {
        // Queen's own "Bohemian Rhapsody" is not a Queen and David Bowie recording.
        Assert.Null(M("bohemian-rhapsody", "Bohemian Rhapsody", "Queen", "David Bowie"));
        Assert.Null(M("africa", "Africa", "Toto", "Queen"));
    }

    [Fact]
    public void WrongTitleDoesNotMatch()
    {
        Assert.Null(M("africa", "Rosanna", "Toto"));
    }

    [Fact]
    public void LiveIsChosenWhenAskedFor()
    {
        var m = M("bohemian-rhapsody", "Bohemian Rhapsody (Live)", "Queen");
        Assert.NotNull(m);
        Assert.Contains("live", m!.Best.Disambiguation, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AlbumIsTheEarliestOfficialStudioAlbum()
    {
        var m = M("africa", "Africa", "Toto");
        Assert.NotNull(m!.Album);
        Assert.Equal("Album", m.Album!.PrimaryType);
        Assert.Empty(m.Album.SecondaryTypes);
    }

    [Theory]
    [InlineData("africa", "africa", 1.0)]
    [InlineData("", "x", 0.0)]
    public void Similarity(string a, string b, double expected)
    {
        Assert.Equal(expected, RecordingMatcher.Similarity(a, b));
    }

    [Fact]
    public void LookupReadsCreditsReleasesAndGenres()
    {
        var r = MbJson.ParseLookup(File.ReadAllText(Path.Combine("Fixtures", "musicbrainz", "lookup-4d89c734-db46-4418-86c0-3f00814412bd.json")));
        Assert.Equal("Africa", r.Title);
        Assert.Equal("Toto", r.CreditText);
        Assert.NotEmpty(r.Releases);
        Assert.Empty(r.Genres); // stripped from the fixture (CC BY-NC-SA)

        var withGenres = MbJson.ParseLookup("{\"id\":\"x\",\"title\":\"T\",\"genres\":[{\"name\":\"pop\",\"count\":3},{\"name\":\"soul\",\"count\":1}],"
            + "\"relations\":[{\"type\":\"music video\",\"recording\":{\"id\":\"v1\"}}]}");
        Assert.Equal(new[] { "pop", "soul" }, withGenres.Genres.Select(g => g.Name));
        Assert.Equal(new[] { "v1" }, withGenres.VideoRecordingIds);
    }
}
