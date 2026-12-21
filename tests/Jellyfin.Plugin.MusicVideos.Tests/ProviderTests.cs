using System;
using System.Linq;
using Jellyfin.Plugin.MusicVideos.MusicBrainz;
using Jellyfin.Plugin.MusicVideos.Naming;
using Jellyfin.Plugin.MusicVideos.Providers;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.MusicVideos.Tests;

public class ProviderTests
{
    private static MetadataResult<MusicVideo> New() => new() { Item = new MusicVideo() };

    [Fact]
    public void FillsFromNames()
    {
        var r = New();
        MusicVideoMetadataProvider.Fill(r, new ParsedName(new[] { "A", "B" }, "Song", 1985), null);
        Assert.True(r.HasMetadata);
        Assert.Equal("Song", r.Item.Name);
        Assert.Equal(new[] { "A", "B" }, r.Item.Artists);
        Assert.Equal(1985, r.Item.ProductionYear);
        Assert.Equal(new DateTime(1985, 1, 1), r.Item.PremiereDate!.Value.Date);
    }

    [Fact]
    public void KeepsExistingArtists()
    {
        var r = New();
        MusicVideoMetadataProvider.Fill(r, new ParsedName(new[] { "Folder" }, "Song", null), new[] { "Typed" });
        Assert.Equal(new[] { "Typed" }, r.Item.Artists);
        Assert.Null(r.Item.ProductionYear);
    }

    [Theory]
    [InlineData("Africa (Official Video)", "/m/Toto/Africa (Official Video).mp4", true)]
    [InlineData("Africa", "/m/Toto/Africa (Official Video).mp4", false)]
    [InlineData(null, "/m/a/x.mp4", true)]
    public void RecognisesRawFileNames(string? name, string path, bool raw)
    {
        Assert.Equal(raw, MusicVideoMetadataProvider.IsRawFileName(name, path));
    }

    [Fact]
    public void RawFileNameComparisonIgnoresUnicodeForm()
    {
        var nfd = "Sigur Rós".Normalize(System.Text.NormalizationForm.FormD);
        Assert.True(MusicVideoMetadataProvider.IsRawFileName("Sigur Rós", "/m/" + nfd + ".mp4"));
    }

    [Fact]
    public void GenresComeFromTheRecordingThenTheArtist()
    {
        var rec = new[] { new MbGenre("synth-pop", 5), new MbGenre("new wave", 7), new MbGenre("pop", 1), new MbGenre("rock", 0) };
        Assert.Equal(new[] { "New Wave", "Synth-Pop", "Pop" }, MusicVideoMetadataProvider.PickGenres(rec, Array.Empty<MbGenre>()));
        Assert.Equal(new[] { "Pop" }, MusicVideoMetadataProvider.PickGenres(Array.Empty<MbGenre>(), new[] { new MbGenre("pop", 2) }));
    }

    [Fact]
    public void FillsFromARecording()
    {
        var rec = new MbRecording(
            "0f3f1b4e-0000-4000-8000-000000000001", "Love the Way You Lie\u2019s", string.Empty, false, "2010", 100,
            new[] { new MbCredit("0f3f1b4e-0000-4000-8000-000000000002", "Eminem", " feat. "), new MbCredit("0f3f1b4e-0000-4000-8000-000000000003", "Rihanna", string.Empty) },
            Array.Empty<MbRelease>(), Array.Empty<MbGenre>(), Array.Empty<string>());
        var album = new MbRelease("r", "Recovery\u2019s", "Official", "2010", "0f3f1b4e-0000-4000-8000-000000000004", "Recovery\u2019s", "Album", Array.Empty<string>());
        var r = New();
        MusicVideoMetadataProvider.FillFromRecording(r, rec, 2010, album, new[] { "Hip Hop" }, keepArtists: false, keepYear: false);
        Assert.Equal("Love the Way You Lie's", r.Item.Name);
        Assert.Equal(new[] { "Eminem", "Rihanna" }, r.Item.Artists);
        Assert.Equal(2010, r.Item.ProductionYear);
        Assert.Equal("Recovery's", r.Item.Album);
        Assert.Equal(new[] { "Hip Hop" }, r.Item.Genres);
        Assert.Equal(rec.Id, r.Item.GetProviderId(MetadataProvider.MusicBrainzRecording));
        Assert.Equal("0f3f1b4e-0000-4000-8000-000000000002", r.Item.GetProviderId(MetadataProvider.MusicBrainzArtist));
        Assert.Equal("0f3f1b4e-0000-4000-8000-000000000004", r.Item.GetProviderId(MetadataProvider.MusicBrainzReleaseGroup));
    }

    [Fact]
    public void KeepsNameYearAndExistingArtistsOverMusicBrainz()
    {
        var rec = new MbRecording("0f3f1b4e-0000-4000-8000-000000000001", "Song", string.Empty, false, null, 0,
            new[] { new MbCredit("0f3f1b4e-0000-4000-8000-000000000002", "Other", string.Empty) },
            Array.Empty<MbRelease>(), Array.Empty<MbGenre>(), Array.Empty<string>());
        var r = New();
        MusicVideoMetadataProvider.Fill(r, new ParsedName(new[] { "Mine" }, "Song", 2025), new[] { "Mine" });
        MusicVideoMetadataProvider.FillFromRecording(r, rec, 1996, null, Array.Empty<string>(), keepArtists: true, keepYear: true);
        Assert.Equal(new[] { "Mine" }, r.Item.Artists);
        Assert.Equal(2025, r.Item.ProductionYear);
    }

    [Theory]
    [InlineData("Jay\u2010Z", "Jay-Z")]
    [InlineData("\u201CHi\u201D", "\"Hi\"")]
    public void PlainCharacters(string input, string expected)
    {
        Assert.Equal(expected, MusicVideoMetadataProvider.Plain(input));
    }

    [Fact]
    public void QuotesSearchValues()
    {
        Assert.Equal("\"say \\\"hi\\\"\"", MusicBrainzClient.Quote("say \"hi\""));
        Assert.Contains("( https://github.com/apellew/jellyfin-plugin-musicvideos )", MusicBrainzClient.UserAgent, StringComparison.Ordinal);
        Assert.DoesNotContain("@", MusicBrainzClient.UserAgent, StringComparison.Ordinal);
    }
}

public class FileNameTitleFixerTests
{
    [Theory]
    [InlineData("Africa (Official Video)", "/m/Toto/Africa (Official Video).mp4", "Africa", "Africa")]
    [InlineData("Africa", "/m/Toto/Africa (Official Video).mp4", "Africa", null)]
    [InlineData("A Typed Title", "/m/Toto/Africa (Official Video).mp4", "Africa", null)]
    [InlineData("Africa", "/m/Toto/Africa.mp4", "Africa", null)]
    [InlineData("Africa (Official Video)", "/m/Toto/Africa (Official Video).mp4", null, null)]
    public void ReplacesOnlyTheRawFileName(string current, string path, string? cleaned, string? expected)
    {
        Assert.Equal(expected, FileNameTitleFixer.NewTitle(current, path, cleaned));
    }

    [Theory]
    [InlineData(2026, null, 1974, 1974)]
    [InlineData(2026, 2026, 1974, null)]
    [InlineData(1974, null, 1974, null)]
    [InlineData(1974, null, 1980, null)]
    [InlineData(null, null, 1974, null)]
    [InlineData(2026, null, null, null)]
    public void ReplacesALaterYearWithTheMatchedOne(int? current, int? nameYear, int? matched, int? expected)
    {
        Assert.Equal(expected, FileNameTitleFixer.NewYear(current, nameYear, matched));
    }

    [Fact]
    public void OnlyWhereThePluginIsAFetcher()
    {
        var on = new MediaBrowser.Model.Configuration.LibraryOptions
        {
            TypeOptions = new[] { new MediaBrowser.Model.Configuration.TypeOptions { Type = "MusicVideo", MetadataFetchers = new[] { "Music Video Metadata" } } },
        };
        var off = new MediaBrowser.Model.Configuration.LibraryOptions
        {
            TypeOptions = new[] { new MediaBrowser.Model.Configuration.TypeOptions { Type = "MusicVideo", MetadataFetchers = Array.Empty<string>() } },
        };
        Assert.True(FileNameTitleFixer.IsEnabled(on));
        Assert.False(FileNameTitleFixer.IsEnabled(off));
        Assert.False(FileNameTitleFixer.IsEnabled(null));
    }
}

public class PluginInfoTests
{
    private static string RepoFile(string relative)
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "manifest.json")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, relative));
    }

    [Fact]
    public void DescriptionIsTheSameEverywhere()
    {
        var meta = System.Text.Json.JsonDocument.Parse(RepoFile("src/Jellyfin.Plugin.MusicVideos/meta.json")).RootElement;
        var manifest = System.Text.Json.JsonDocument.Parse(RepoFile("manifest.json")).RootElement[0];
        Assert.Equal(Plugin.PluginDescription, meta.GetProperty("description").GetString());
        Assert.Equal(Plugin.PluginDescription, manifest.GetProperty("description").GetString());
        Assert.Equal(meta.GetProperty("overview").GetString(), manifest.GetProperty("overview").GetString());
        Assert.Contains("MusicBrainz", Plugin.PluginDescription, StringComparison.Ordinal);
        Assert.Contains("CC BY-NC-SA", Plugin.PluginDescription, StringComparison.Ordinal);
    }

    [Fact]
    public void MetaJsonNamesTheIcon()
    {
        var meta = System.Text.Json.JsonDocument.Parse(RepoFile("src/Jellyfin.Plugin.MusicVideos/meta.json")).RootElement;
        Assert.Equal("banner.png", meta.GetProperty("imagePath").GetString());
    }
}
