using System;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.MusicVideos.Organise;
using Xunit;

namespace Jellyfin.Plugin.MusicVideos.Tests;

public class OrganisePlannerTests
{
    private const string Root = "/m";

    private static OrganiseVideo V(string rel, string? title, string[] artists, int? year = null, bool trusted = false, bool matched = false)
        => new(Root + "/" + rel, Root, title, artists, year, trusted, matched);

    private static OrganiseStep One(OrganiseVideo v, bool requireMatch = false, bool failed = false, Func<string, bool>? exists = null)
        => OrganisePlanner.Plan(new[] { v }, requireMatch, failed, exists ?? (_ => false)).Single();

    [Fact]
    public void RenamesToTheConvention()
    {
        var s = One(V("Toto/Africa (Official Video).mp4", "Africa", new[] { "Toto" }, 1982, trusted: true));
        Assert.Equal(OrganiseAction.Rename, s.Action);
        Assert.Equal("/m/Toto/Africa/Africa [1982].mp4", s.To);
    }

    [Fact]
    public void LeavesAnUntrustedYearOut()
    {
        Assert.Equal("/m/Toto/Africa/Africa.mp4", One(V("Toto - Africa.mp4", "Africa", new[] { "Toto" }, 2026)).To);
    }

    [Fact]
    public void KeepsWhatIsAlreadyNamed()
    {
        Assert.Equal(OrganiseAction.Keep, One(V("Toto/Africa/Africa [1982].mp4", "Africa", new[] { "Toto" }, 1982, true)).Action);
    }

    [Fact]
    public void SeveralArtistsShareAFolder()
    {
        Assert.Equal("/m/Queen, David Bowie/Under Pressure/Under Pressure.mkv", One(V("x.mkv", "Under Pressure", new[] { "Queen", "David Bowie" })).To);
    }

    [Fact]
    public void UnnameableIsSkippedOrMovedToIngestFailed()
    {
        var v = V("Odd/clip.mp4", "clip", Array.Empty<string>());
        Assert.Equal(OrganiseAction.Skip, One(v).Action);
        var s = One(v, failed: true);
        Assert.Equal(OrganiseAction.IngestFailed, s.Action);
        Assert.Equal("/m/zz ingest-failed/Odd/clip.mp4", s.To);
    }

    [Fact]
    public void OnlineModesNeedAMatch()
    {
        var v = V("Queen, Toto/Africa/Africa.mp4", "Africa", new[] { "Queen", "Toto" });
        Assert.Equal(OrganiseAction.Keep, One(v).Action);
        Assert.Equal(OrganiseAction.Skip, One(v, requireMatch: true).Action);
        Assert.Equal(OrganiseAction.IngestFailed, One(v, requireMatch: true, failed: true).Action);
    }

    [Fact]
    public void AlreadyInIngestFailedStaysUnlessNowNamed()
    {
        Assert.Equal(OrganiseAction.Skip, One(V("zz ingest-failed/Odd/clip.mp4", "clip", Array.Empty<string>()), failed: true).Action);
        var s = One(V("zz ingest-failed/Toto/Africa.mp4", "Africa", new[] { "Toto" }), failed: true);
        Assert.Equal(OrganiseAction.Rename, s.Action);
        Assert.Equal("/m/Toto/Africa/Africa.mp4", s.To);
    }

    [Fact]
    public void ClashesAreLeftAlone()
    {
        var steps = OrganisePlanner.Plan(
            new[] { V("Toto/Africa.mp4", "Africa", new[] { "Toto" }), V("Toto - Africa.mp4", "Africa", new[] { "Toto" }) },
            false,
            false,
            _ => false);
        Assert.All(steps, s => Assert.Equal(OrganiseAction.Conflict, s.Action));
        Assert.Equal(OrganiseAction.Conflict, One(V("Toto/Africa.mp4", "Africa", new[] { "Toto" }), exists: p => p == "/m/Toto/Africa/Africa.mp4").Action);
    }

    [Theory]
    [InlineData("AC/DC", "AC-DC")]
    [InlineData("Song: Part 2", "Song - Part 2")]
    [InlineData("D:Ream", "D-Ream")]
    [InlineData("Why?", "Why")]
    [InlineData("Say \"Hi\"", "Say 'Hi'")]
    [InlineData("...", "_")]
    [InlineData("Mr. ", "Mr")]
    public void NamesAreSafe(string name, string safe)
    {
        Assert.Equal(safe, OrganisePlanner.SafeName(name));
    }

    [Theory]
    [InlineData(1982, 1982, false, null, true)]
    [InlineData(1982, null, true, "1982-01-01", true)]
    [InlineData(2026, null, true, "2026-11-30", false)]
    [InlineData(2026, null, false, "2026-01-01", false)]
    [InlineData(null, null, true, null, false)]
    public void YearTrust(int? year, int? nameYear, bool matched, string? premiere, bool trusted)
    {
        Assert.Equal(trusted, Organiser.YearIsTrusted(year, nameYear, matched, premiere is null ? null : DateTime.Parse(premiere, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void ArtistOrderComesFromTheName()
    {
        Assert.Equal(new[] { "Queen", "David Bowie" }, Organiser.ArtistOrder(new[] { "David Bowie", "Queen" }, new[] { "Queen", "David Bowie" }));
        Assert.Equal(new[] { "David Bowie", "Queen" }, Organiser.ArtistOrder(new[] { "David Bowie", "Queen" }, new[] { "Queen" }));
    }

    [Fact]
    public void EventTagsStayInTheName()
    {
        var v = V("ABBA/Waterloo/Waterloo - Eurovision1974.mp4", "Waterloo", new[] { "ABBA" }, 1974, true) with { EventTags = new[] { "Eurovision 1974" } };
        var to = One(v).To;
        Assert.Equal("/m/ABBA/Waterloo/Waterloo (Eurovision 1974) [1974].mp4", to);
        var back = Naming.NameParser.Parse(to, Root);
        Assert.Equal("Waterloo", back.Title);
        Assert.Equal(1974, back.Year);
        Assert.Equal(new[] { "Eurovision 1974" }, back.Tags);
        Assert.Equal(new[] { "ABBA" }, back.Artists);
    }
}

public class FileMoverTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mv-organise-" + Guid.NewGuid().ToString("N"));

    public FileMoverTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Touch(string rel)
    {
        var p = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, rel);
        return p;
    }

    [Fact]
    public void CompanionsFollowTheVideo()
    {
        var from = Touch("Toto/Africa.mp4");
        Touch("Toto/Africa.nfo");
        Touch("Toto/Africa-poster.jpg");
        Touch("Toto/Africa.en.srt");
        Touch("Toto/Africa (Live).mp4");
        Touch("Toto/Africa (Live).nfo");
        Touch("Toto/Africa-Live.mp4");
        Touch("Toto/Africa-Live.nfo");
        Touch("Toto/poster.jpg");
        var to = Path.Combine(_root, "Toto/Africa/Africa [1982].mp4");
        var c = FileMover.Companions(from, to, _root).Select(m => Path.GetRelativePath(_root, m.From) + " -> " + Path.GetRelativePath(_root, m.To)).OrderBy(x => x).ToList();
        Assert.Equal(
            new[]
            {
                "Toto/Africa-poster.jpg -> Toto/Africa/Africa [1982]-poster.jpg",
                "Toto/Africa.en.srt -> Toto/Africa/Africa [1982].en.srt",
                "Toto/Africa.nfo -> Toto/Africa/Africa [1982].nfo",
            },
            c);
    }

    [Fact]
    public void FolderArtMovesWhenTheVideoHasTheFolderToItself()
    {
        var from = Touch("Toto/Africa (Official Video)/Africa (Official Video).mp4");
        Touch("Toto/Africa (Official Video)/poster.jpg");
        Touch("Toto/Africa (Official Video)/notes.txt");
        var to = Path.Combine(_root, "Toto/Africa/Africa.mp4");
        var c = FileMover.Companions(from, to, _root);
        Assert.Equal(new[] { Path.Combine(_root, "Toto/Africa/poster.jpg") }, c.Select(m => m.To));

        FileMover.Move(from, to);
        foreach (var m in c)
        {
            FileMover.Move(m.From, m.To);
        }

        FileMover.RemoveEmptyFolders(Path.Combine(_root, "Toto/Africa (Official Video)"), _root);
        Assert.True(File.Exists(to));
        Assert.True(Directory.Exists(Path.Combine(_root, "Toto/Africa (Official Video)")));
    }

    [Fact]
    public void EmptyFoldersAreRemovedUpToTheLibrary()
    {
        var from = Touch("A/B/c.mp4");
        FileMover.Move(from, Path.Combine(_root, "X/Y/c.mp4"));
        FileMover.RemoveEmptyFolders(Path.Combine(_root, "A/B"), _root);
        Assert.False(Directory.Exists(Path.Combine(_root, "A")));
        Assert.True(Directory.Exists(_root));
    }

    [Fact]
    public void ACaseOnlyRenameWorks()
    {
        var from = Touch("Toto/africa.mp4");
        var to = Path.Combine(_root, "Toto/Africa.mp4");
        FileMover.Move(from, to);
        Assert.Contains("Africa.mp4", Directory.GetFiles(Path.Combine(_root, "Toto")).Select(Path.GetFileName));
    }

    [Fact]
    public void NeverOverwrites()
    {
        var from = Touch("a.mp4");
        var to = Touch("b.mp4");
        Assert.Throws<IOException>(() => FileMover.Move(from, to));
    }
}
